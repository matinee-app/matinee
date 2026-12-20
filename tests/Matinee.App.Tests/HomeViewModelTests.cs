using Matinee.App.Features.Home;
using Matinee.App.Features.Shell;
using Matinee.App.Features.Cards;
using Matinee.Core;
using Matinee.Core.Settings;
using Matinee.Jellyfin;

namespace Matinee.App.Tests;

public sealed class HomeViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private async Task<HomeViewModel> Loaded(ShellViewModel? shell = null)
    {
        shell ??= new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        await home.OnNavigatedToAsync(CancellationToken.None);
        return home;
    }

    [Fact]
    public async Task PlaylistsAndCollectionsGetNoLatestRow()
    {
        _f.Server.Libraries =
        [
            new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies),
            new MediaLibrary("lib-boxsets", "Collections", LibraryKind.Collections),
            new MediaLibrary("lib-playlists", "Playlists", LibraryKind.Playlists),
        ];

        await Loaded();

        Assert.Equal(["GetLatestAsync(lib-movies, 16)"], _f.Server.Calls.Where(c => c.StartsWith("GetLatestAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task HomeFailureLeavesNoUnobservedFault()
    {
        const string marker = "home-down-probe";
        using var probe = new UnobservedFaults(marker);
        foreach (var member in new[] { "GetLibrariesAsync", "GetNextUpAsync", "GetResumeAsync" })
            _f.Server.Throws[member] = new HttpRequestException($"{marker} {member}");
        HomeViewModel? home = null;

        var unobserved = await probe.AfterAsync(async () =>
        {
            home = new HomeViewModel(_f.Context, new ShellViewModel(_f.Context));
            await home.RetryCommand.ExecuteAsync(null);
        });

        Assert.Empty(unobserved);
        Assert.Equal("Can't reach Pi.", home!.ErrorMessage);
    }

    [Fact]
    public async Task LatestRowsDontWaitForNextUp()
    {
        var nextUpGate = new TaskCompletionSource();
        var latestStarted = new TaskCompletionSource();
        _f.Server.Libraries = [new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies)];
        _f.Server.BeforeCall = async (member, _) =>
        {
            if (member == "GetLatestAsync") latestStarted.TrySetResult();
            if (member == "GetNextUpAsync") await nextUpGate.Task;
        };

        var load = Loaded();
        var started = await Task.WhenAny(latestStarted.Task, Task.Delay(TimeSpan.FromSeconds(5))) == latestStarted.Task;
        nextUpGate.SetResult();
        await load;

        Assert.True(started, "Latest should start while Next Up is still loading");
    }

    [Fact]
    public async Task HomeLoadsAllSectionsConcurrently()
    {
        var started = new List<string>();
        var gate = new TaskCompletionSource();
        _f.Server.Libraries = [new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies)];
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        _f.Server.Resume = [ShellFixture.Item("movie-2")];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        _f.Server.BeforeCall = async (member, _) =>
        {
            lock (started) started.Add(member);
            if (member != "GetLatestAsync") await gate.Task;
        };

        var load = Loaded();
        await Wait.Until(() => { lock (started) return started.Count >= 3; }, "three sections to start loading");
        lock (started) Assert.Equal(["GetLibrariesAsync", "GetNextUpAsync", "GetResumeAsync"], started.Order());
        gate.SetResult();
        var home = await load;

        Assert.Equal(["ep-1"], home.NextUp().Select(c => c.Item.Id));
        Assert.Equal(["movie-2"], home.ContinueWatching().Select(c => c.Item.Id));
        var row = Assert.Single(home.Rows, r => r.Id.StartsWith("latest:", StringComparison.Ordinal));
        Assert.Equal("Recently added in Movies", row.Title);
        Assert.Equal(["movie-3"], row.Items.Select(c => c.Item.Id));
    }

    [Fact]
    public async Task EmptyRowsAreHidden()
    {
        _f.Server.Libraries =
        [
            new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies),
            new MediaLibrary("lib-shows", "Shows", LibraryKind.Shows),
        ];
        _f.Server.Latest = id => id == "lib-movies" ? [ShellFixture.Item("movie-3")] : [];

        var home = await Loaded();

        Assert.Empty(home.NextUp());
        Assert.Empty(home.ContinueWatching());
        Assert.Equal(["Recently added in Movies"], home.Rows.Select(r => r.Title));
    }

    [Fact]
    public async Task HomeShowsErrorWithRetryWhenServerUnreachable()
    {
        _f.Server.Throws["GetNextUpAsync"] = new HttpRequestException("No route to host");
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;

        Assert.Equal("Can't reach Pi.", home.ErrorMessage);
        Assert.True(home.RetryCommand.CanExecute(null));
    }

    [Fact]
    public async Task TimeoutCountsAsUnreachable()
    {
        _f.Server.Throws["GetResumeAsync"] = new TaskCanceledException("timeout");
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;

        Assert.Equal("Can't reach Pi.", home.ErrorMessage);
    }

    [Fact]
    public async Task RetryReloads()
    {
        _f.Server.Throws["GetNextUpAsync"] = new HttpRequestException("down");
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;

        _f.Server.Throws.Clear();
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        await home.RetryCommand.ExecuteAsync(null);

        Assert.Null(home.ErrorMessage);
        Assert.Single(home.NextUp());
    }

    [Fact]
    public async Task RetryDoesNotDuplicateRows()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        var home = await Loaded();

        await home.OnNavigatedToAsync(CancellationToken.None);

        Assert.Single(home.NextUp());
    }

    [Fact]
    public async Task PlayFromNextUpResumesAutomatically()
    {
        var resume = TimeSpan.FromMinutes(10);
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, resume, "s")];
        _f.Server.Sources = ShellFixture.Source;
        var home = await Loaded();

        await home.NextUp()[0].PlayCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(resume, request.StartPosition);
        Assert.Equal("ep-1", request.Item.Id);
    }

    [Fact]
    public async Task NextUpCardShowsSeriesNameAndLabel()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, TimeSpan.FromMinutes(22), "s")];

        var card = (await Loaded()).NextUp()[0];

        Assert.Equal("Show", card.Title);
        Assert.Equal("S1 E1 · ep-1 · 22 min left", card.Subtitle);
        Assert.Equal(0.5, card.Progress);
    }

    [Fact]
    public async Task AuthExpiredDuringHomeGoesToLogin()
    {
        _f.Server.Throws["GetNextUpAsync"] = new AuthExpiredException();

        await Loaded();

        Assert.Equal(1, _f.Root.LoginShown);
    }

    [Fact]
    public async Task PlayWithoutPlayableFileShowsNotice()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        var home = await Loaded();
        _f.Server.Throws["GetPlaybackSourcesAsync"] = new InvalidDataException("Item ep-1 has no media sources.");

        await home.NextUp()[0].PlayCommand.ExecuteAsync(null);

        Assert.Equal(["This item has no playable file."], _f.Notices);
        Assert.Empty(_f.Launcher.Requests);
    }

    [Fact]
    public async Task PlayWhenUnreachableShowsNotice()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        var home = await Loaded();
        _f.Server.Throws["GetPlaybackSourcesAsync"] = new HttpRequestException("down");

        await home.NextUp()[0].PlayCommand.ExecuteAsync(null);

        Assert.Equal(["Can't reach Pi."], _f.Notices);
        Assert.Empty(_f.Launcher.Requests);
    }

    [Fact]
    public async Task ContinueWatchingLeavesOutWhatNextUpShows()
    {
        // Jellyfin lists a partly watched episode in both; showing it twice reads as a mistake.
        var episode = ShellFixture.Item("ep-1", MediaItemKind.Episode, TimeSpan.FromMinutes(22), "s");
        var movie = ShellFixture.Item("movie-1", MediaItemKind.Movie, TimeSpan.FromMinutes(10));
        _f.Server.NextUp = [episode];
        _f.Server.Resume = [episode, movie];

        var home = await Loaded();

        Assert.Equal(["ep-1"], home.NextUp().Select(c => c.Item.Id));
        Assert.Equal(["movie-1"], home.ContinueWatching().Select(c => c.Item.Id));
    }

    [Fact]
    public async Task ContinueWatchingHiddenWhenEverythingIsInNextUp()
    {
        var episode = ShellFixture.Item("ep-1", MediaItemKind.Episode, TimeSpan.FromMinutes(22), "s");
        _f.Server.NextUp = [episode];
        _f.Server.Resume = [episode];

        var home = await Loaded();

        Assert.Empty(home.ContinueWatching());
    }

    [Fact]
    public async Task HomeReloadsOnReturnOnlyAfterAChange()
    {
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;
        int NextUpLoads() => _f.Server.Calls.Count(c => c.StartsWith("GetNextUpAsync", StringComparison.Ordinal));

        shell.Pages.Push(new HomeViewModel(_f.Context, shell)); // any page over Home
        await shell.Pages.Current!.CurrentLoad!;
        shell.Pages.GoBack();
        await home.CurrentLoad!;
        Assert.Equal(2, NextUpLoads()); // Home once, the page over it once: no reload without a change

        shell.Pages.Push(new HomeViewModel(_f.Context, shell));
        await shell.Pages.Current!.CurrentLoad!;
        await _f.Context.UserData.SetPlayedAsync(ShellFixture.Item("m1"), true);
        shell.Pages.GoBack();
        await home.CurrentLoad!;
        Assert.Equal(4, NextUpLoads());
    }

    [Fact]
    public async Task RecentlyAddedLoneEpisodeNamesItsShow()
    {
        _f.Server.Libraries = [new MediaLibrary("lib-shows", "Shows", LibraryKind.Shows)];
        _f.Server.Latest = _ => [new MediaItem("e1", "The Return", MediaItemKind.Episode, "s1", "Dragon Ball", 2, 5, null, null, false)];

        var home = await Loaded();

        var card = home.Rows.Single().Items.Single();
        Assert.Equal(("Dragon Ball", "S2 E5 · The Return"), (card.Title, card.Subtitle));
    }
    private HomeLayoutStore Store => _f.Context.HomeLayout!;

    private static readonly MediaLibrary MoviesLib = new("lib-movies", "Movies", LibraryKind.Movies);

    private int CallsTo(string member) => _f.Server.Calls.Count(c => c.StartsWith(member, StringComparison.Ordinal));

    [Fact]
    public async Task RowsFollowSavedOrder()
    {
        _f.Server.Libraries = [MoviesLib];
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        Store.Save([new("latest:lib-movies", true), new("next-up", true)]);

        var home = await Loaded();

        Assert.Equal(["latest:lib-movies", "next-up"], home.Rows.Select(r => r.Id));
        Assert.Equal(CardShape.Poster, home.Rows[0].Shape);
        Assert.Equal(CardShape.Landscape, home.Rows[1].Shape);
    }

    [Fact]
    public async Task HiddenRowsSendNoRequest()
    {
        _f.Server.Libraries = [MoviesLib];
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        Store.Save([new("next-up", false), new("latest:lib-movies", false)]);

        var home = await Loaded();

        Assert.Equal(0, CallsTo("GetNextUpAsync"));
        Assert.Equal(0, CallsTo("GetLatestAsync"));
        Assert.Empty(home.Rows);
    }

    [Fact]
    public async Task FavoritesHiddenByDefault()
    {
        _f.Server.Libraries = [MoviesLib];

        await Loaded();

        Assert.Equal(0, CallsTo("GetLibraryItemsAsync"));
    }

    [Fact]
    public async Task FavoritesRowWhenShown()
    {
        _f.Server.Libraries = [MoviesLib];
        LibraryQuery? asked = null;
        int askedLimit = 0;
        _f.Server.LibraryPage = (_, query, _, limit) =>
        {
            asked = query;
            askedLimit = limit;
            return new([ShellFixture.Item("fav-1")], 1);
        };
        Store.Save([new("favorites:lib-movies", true)]);

        var home = await Loaded();

        var row = Assert.Single(home.Rows, r => r.Id == "favorites:lib-movies");
        Assert.Equal("Favorites in Movies", row.Title);
        Assert.Equal(CardShape.Poster, row.Shape);
        Assert.Equal(["fav-1"], row.Items.Select(c => c.Item.Id));
        Assert.Equal(LibraryQuery.Default with { Sort = LibrarySort.DateAdded, Descending = true, FavoritesOnly = true }, asked);
        Assert.Equal(16, askedLimit);
    }

    [Fact]
    public async Task ContinueWatchingNotDedupedWhenNextUpHidden()
    {
        var episode = ShellFixture.Item("ep-1", MediaItemKind.Episode, TimeSpan.FromMinutes(22), "s");
        _f.Server.NextUp = [episode];
        _f.Server.Resume = [episode];
        Store.Save([new("next-up", false)]);

        var home = await Loaded();

        Assert.Equal(["ep-1"], home.ContinueWatching().Select(c => c.Item.Id));
    }

    [Fact]
    public async Task AllHiddenIsEmpty()
    {
        _f.Server.Libraries = [MoviesLib];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        Store.Save([new("next-up", false), new("continue-watching", false), new("latest:lib-movies", false)]);

        var home = await Loaded();

        Assert.Empty(home.Rows);
        Assert.True(home.IsEmpty);
    }

    [Fact]
    public async Task RowsThatComeBackEmptyAreNotIsEmpty()
    {
        // Nothing hidden, the server just has nothing yet: that isn't the "choose rows" state.
        var home = await Loaded();

        Assert.Empty(home.Rows);
        Assert.False(home.IsEmpty);
    }

    [Fact]
    public async Task RevealAfterLayoutChangeReloads()
    {
        _f.Server.Libraries = [MoviesLib];
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;
        Assert.Equal(["next-up", "latest:lib-movies"], home.Rows.Select(r => r.Id));

        shell.Pages.Push(new HomeViewModel(_f.Context, shell));
        await shell.Pages.Current!.CurrentLoad!;
        Store.Save([new("latest:lib-movies", true)]);
        shell.Pages.GoBack();
        await home.CurrentLoad!;

        Assert.Equal(["latest:lib-movies", "next-up"], home.Rows.Select(r => r.Id));
    }
    [Fact]
    public async Task HideRowSavesAndRemovesIt()
    {
        _f.Server.Libraries = [MoviesLib];
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;
        var calls = _f.Server.Calls.Count;

        home.HideRowCommand.Execute(home.Rows.Single(r => r.Id == "latest:lib-movies"));

        Assert.Equal(["next-up"], home.Rows.Select(r => r.Id));
        Assert.Equal(["next-up", "continue-watching", "latest:lib-movies", "favorites:lib-movies"], Store.Load().Select(c => c.Id));
        Assert.False(Store.Load().Single(c => c.Id == "latest:lib-movies").Visible);
        Assert.Equal(calls, _f.Server.Calls.Count);

        shell.Pages.Push(new HomeViewModel(_f.Context, shell));
        await shell.Pages.Current!.CurrentLoad!;
        calls = _f.Server.Calls.Count;
        shell.Pages.GoBack();
        await home.CurrentLoad!;
        Assert.Equal(calls, _f.Server.Calls.Count); // the page already shows the change: no reload for it
    }

    [Fact]
    public async Task HidingTheLastRowShowsTheEmptyState()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        Store.Save([new("continue-watching", false)]);
        var home = await Loaded();

        home.HideRowCommand.Execute(home.Rows.Single());

        Assert.True(home.IsEmpty);
    }
    [Fact]
    public async Task HideDuringAReloadSticks()
    {
        _f.Server.Libraries = [MoviesLib];
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        _f.Server.Resume = [ShellFixture.Item("movie-2", resume: TimeSpan.FromMinutes(5))];
        _f.Server.Latest = _ => [ShellFixture.Item("movie-3")];
        var home = await Loaded();
        var gate = new TaskCompletionSource();
        _f.Server.BeforeCall = async (member, _) => { if (member == "GetNextUpAsync") await gate.Task; };

        var reload = home.RetryCommand.ExecuteAsync(null); // the old rows stay on screen meanwhile
        home.HideRowCommand.Execute(home.Rows.Single(r => r.Id == "latest:lib-movies"));
        gate.SetResult();
        await reload;

        Assert.DoesNotContain("latest:lib-movies", home.Rows.Select(r => r.Id));
        home.HideRowCommand.Execute(home.Rows.Single(r => r.Id == "next-up"));
        var saved = Store.Load();
        Assert.False(saved.Single(c => c.Id == "latest:lib-movies").Visible);
        Assert.False(saved.Single(c => c.Id == "next-up").Visible);
        Assert.Equal(["continue-watching"], home.Rows.Select(r => r.Id));
    }
}

internal static class HomeRows
{
    public static IReadOnlyList<MediaCardViewModel> NextUp(this HomeViewModel home) => home.RowItems("next-up");

    public static IReadOnlyList<MediaCardViewModel> ContinueWatching(this HomeViewModel home) => home.RowItems("continue-watching");

    private static IReadOnlyList<MediaCardViewModel> RowItems(this HomeViewModel home, string id) =>
        home.Rows.SingleOrDefault(r => r.Id == id)?.Items ?? [];
}
