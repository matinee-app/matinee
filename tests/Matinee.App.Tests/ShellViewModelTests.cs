using Matinee.App.Features.Home;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class ShellViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    /// <summary>The rail's libraries, then its collections and playlists.</summary>
    private static IEnumerable<RailItem> Entries(ShellViewModel shell) => shell.Libraries.Concat(shell.Collections);

    private sealed class ClosingPage(ShellContext context) : ServerPageViewModel(context)
    {
        public int Changes { get; private set; }
        public bool ClosedHookRan { get; private set; }
        protected override Task LoadAsync(CancellationToken ct) => Task.CompletedTask;
        protected override void OnUserDataChanged(Core.UserData.UserDataChange change) => Changes++;
        protected override void OnPageClosed() => ClosedHookRan = true;
    }

    [Fact]
    public async Task ClosedPageStopsListeningAndRunsItsHook()
    {
        var page = new ClosingPage(_f.Context);
        page.Close();
        await _f.Context.UserData.SetPlayedAsync(ShellFixture.Item("m1"), true);

        Assert.True(page.ClosedHookRan);
        Assert.Equal(0, page.Changes);
    }

    [Fact]
    public async Task RailBuiltFromLibrariesInOrderWithIcons()
    {
        _f.Server.Libraries =
        [
            new MediaLibrary("lib-shows", "Shows", LibraryKind.Shows),
            new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies),
            new MediaLibrary("lib-home", "Home Videos", LibraryKind.Other),
        ];
        var shell = new ShellViewModel(_f.Context);

        await shell.StartAsync();

        Assert.Equal(["Shows", "Movies", "Home Videos"], Entries(shell).Select(r => r.Label));
        Assert.Equal(["IconShows", "IconMovies", "IconFolder"], Entries(shell).Select(r => r.IconKey));
        Assert.Equal(("Settings", "IconSettings"), (shell.SettingsItem.Label, shell.SettingsItem.IconKey));
    }

    [Fact]
    public void NothingIsRequestedBeforeStart()
    {
        _ = new ShellViewModel(_f.Context);

        Assert.Empty(_f.Server.Calls);
    }

    [Fact]
    public async Task StartShowsHome()
    {
        var shell = new ShellViewModel(_f.Context);

        await shell.StartAsync();

        Assert.IsType<HomeViewModel>(shell.Pages.Current);
        Assert.Equal("Home", shell.Selected?.Label);
    }

    [Fact]
    public async Task SelectingRailResetsNavigator()
    {
        _f.Server.Libraries = [new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies)];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        shell.Open(ShellFixture.Item("movie-1"));
        Assert.True(shell.Pages.CanGoBack);

        shell.Selected = shell.Libraries[0];

        Assert.False(shell.Pages.CanGoBack);
        Assert.NotNull(shell.Pages.Current);
        Assert.IsType<Matinee.App.Features.Library.LibraryViewModel>(shell.Pages.Current);
    }

    [Fact]
    public async Task BackGoesBackWithinTheShell()
    {
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        shell.Open(ShellFixture.Item("movie-1"));

        Assert.True(shell.TryGoBack());
        Assert.IsType<HomeViewModel>(shell.Pages.Current);
        Assert.False(shell.TryGoBack());
    }

    [Fact]
    public async Task ReselectingCurrentRailItemPopsToItsRoot()
    {
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        var home = shell.Pages.Current;
        shell.Open(ShellFixture.Item("movie-1"));

        shell.SelectCommand.Execute(shell.Home);

        Assert.Same(home, shell.Pages.Current); // same page, not reloaded
        Assert.False(shell.Pages.CanGoBack);
    }

    [Fact]
    public async Task SelectCommandSwitchesRailItem()
    {
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();

        shell.SelectCommand.Execute(shell.Search);

        Assert.Same(shell.Search, shell.Selected);
        Assert.True(shell.Search.IsSelected);
        Assert.False(shell.Home.IsSelected);
    }

    [Fact]
    public async Task HomeRetryAfterOutageFillsTheRail()
    {
        _f.Server.Throws["GetLibrariesAsync"] = new HttpRequestException("Pi asleep");
        _f.Server.Libraries = [new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies)];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        var home = Assert.IsType<HomeViewModel>(shell.Pages.Current);
        await home.CurrentLoad!;
        Assert.Empty(Entries(shell));

        _f.Server.Throws.Clear();
        await home.RetryCommand.ExecuteAsync(null);

        Assert.Equal(["Movies"], Entries(shell).Select(r => r.Label));
        await home.RetryCommand.ExecuteAsync(null);
        Assert.Single(Entries(shell)); // filled once
    }

    [Fact]
    public async Task LibraryLoadFailureLeavesTheRailWithoutLibraries()
    {
        _f.Server.Throws["GetLibrariesAsync"] = new HttpRequestException("down");
        var shell = new ShellViewModel(_f.Context);

        await shell.StartAsync();

        Assert.Empty(Entries(shell));
    }

    [Fact]
    public async Task CollectionsLibraryGetsRailEntryButNoHomeRow()
    {
        _f.Server.Libraries =
        [
            new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies),
            new MediaLibrary("lib-coll", "Collections", LibraryKind.Collections),
        ];
        var shell = new ShellViewModel(_f.Context);

        await shell.StartAsync();
        await shell.Pages.Current!.CurrentLoad!;

        Assert.Contains(Entries(shell), r => r.Label == "Collections" && r.IconKey == "IconCollections");
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetLatestAsync(lib-coll", StringComparison.Ordinal));
        Assert.Contains(_f.Server.Calls, c => c.StartsWith("GetLatestAsync(lib-movies", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpeningACollectionShowsItsMembers()
    {
        var collection = ShellFixture.Item("bs-1", MediaItemKind.Collection);
        _f.Server.CollectionPage = (_, _, _, _) => new PagedResult<MediaItem>([ShellFixture.Item("m1"), ShellFixture.Item("s1", MediaItemKind.Series)], 2);
        var shell = new ShellViewModel(_f.Context);

        shell.Open(collection);
        var page = Assert.IsType<Matinee.App.Features.Library.LibraryViewModel>(shell.Pages.Current);
        await page.CurrentLoad!;

        Assert.Same(collection, page.Collection);
        Assert.Equal(2, page.Items.Count);
        Assert.Contains("GetCollectionItemsAsync(bs-1, 0, 100)", _f.Server.Calls);
    }

    [Fact]
    public async Task CollectionPageHasHeartButNoWatched()
    {
        var shell = new ShellViewModel(_f.Context);
        shell.Open(ShellFixture.Item("bs-1", MediaItemKind.Collection));
        var page = Assert.IsType<Matinee.App.Features.Library.LibraryViewModel>(shell.Pages.Current);
        await page.CurrentLoad!;

        Assert.NotNull(page.UserState);
        Assert.False(page.UserState!.CanMarkWatched);
        await page.UserState.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.True(page.UserState.IsFavorite);
        Assert.Contains("SetFavoriteAsync(bs-1, True)", _f.Server.Calls);
    }

    private static readonly MediaLibrary MoviesLib = new("lib-movies", "Movies", LibraryKind.Movies);
    private static readonly MediaLibrary ShowsLib = new("lib-shows", "Shows", LibraryKind.Shows);
    private static readonly MediaLibrary BoxSets = new("lib-coll", "Collections", LibraryKind.Collections);

    [Fact]
    public async Task TheRailStartsInTheSavedOrderWithoutHiddenLibraries()
    {
        _f.Context.RailLayout!.Save([new("lib-shows", true), new("lib-coll", false), new("lib-movies", true)]);
        _f.Server.Libraries = [MoviesLib, BoxSets, ShowsLib];
        var shell = new ShellViewModel(_f.Context);

        await shell.StartAsync();

        Assert.Equal(["Shows", "Movies"], shell.Libraries.Select(r => r.Label));
        Assert.Empty(shell.Collections);
    }

    [Fact]
    public async Task ArrangingTheRailKeepsTheOpenPageAndItsEntry()
    {
        _f.Server.Libraries = [MoviesLib, ShowsLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        var movies = shell.Libraries[0];
        shell.Selected = movies;
        var page = shell.Pages.Current;
        var load = page!.CurrentLoad;

        _f.Context.RailLayout!.Save([new("lib-shows", true), new("lib-movies", true)]);
        Assert.Equal(["Shows", "Movies"], shell.Libraries.Select(r => r.Label));

        _f.Context.RailLayout.Save([new("lib-movies", false)]);
        Assert.Equal(["Shows"], shell.Libraries.Select(r => r.Label));

        _f.Context.RailLayout.Save([new("lib-movies", true)]);
        Assert.Same(movies, shell.Libraries[0]);
        Assert.True(movies.IsSelected);
        Assert.Same(page, shell.Pages.Current);
        Assert.Same(load, page.CurrentLoad); // not reloaded either
    }

    [Fact]
    public async Task HidingALibraryKeepsTheRestOfTheOrder()
    {
        _f.Context.RailLayout!.Save([new("lib-shows", true), new("gone", false), new("lib-movies", true)]);
        _f.Server.Libraries = [MoviesLib, ShowsLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();

        shell.Libraries[0].HideCommand!.Execute(null);

        Assert.Equal(["Movies"], shell.Libraries.Select(r => r.Label));
        Assert.Equal([new("lib-shows", false), new("lib-movies", true), new("gone", false)], _f.Context.RailLayout.Load());
    }

    [Fact]
    public async Task HidingALibraryWhileTheLayoutFileIsLockedSavesNothingAndSaysSo()
    {
        var path = Path.Combine(_f.DataDirectory, "rail-layout.json");
        await File.WriteAllTextAsync(path, """{ "rows": [ { "id": "lib-shows" }, { "id": "lib-movies" } ] }""");
        _f.Server.Libraries = [MoviesLib, ShowsLib];
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var shell = new ShellViewModel(_f.Context);
            await shell.StartAsync();
            shell.Libraries[0].HideCommand!.Execute(null);
            Assert.Equal(2, shell.Libraries.Count);
        }

        Assert.Equal(["Couldn't read your side rail layout."], _f.Notices);
        Assert.Equal(["lib-shows", "lib-movies"], _f.Context.RailLayout!.Load().Select(c => c.Id));
    }

    [Fact]
    public async Task CustomizeOpensTheRailsSettings()
    {
        _f.Server.Libraries = [MoviesLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();

        shell.Libraries[0].CustomizeCommand!.Execute(null);
        var settings = Assert.IsType<Features.Settings.SettingsViewModel>(shell.Pages.Current);
        Assert.Equal(Features.Settings.SettingsCategory.SideRail, settings.Category);

        await settings.RailLayout.LoadCommand.ExecutionTask!;
        _f.Server.Libraries = [MoviesLib, ShowsLib];
        await shell.ReloadAllCommand.ExecuteAsync(null);
        await settings.CurrentLoad!;
        await settings.RailLayout.LoadCommand.ExecutionTask!;
        Assert.Equal(["Movies", "Shows"], settings.RailLayout.Libraries.Rows.Select(r => r.Title)); // F5 reaches the list too

        settings.Category = Features.Settings.SettingsCategory.About;
        shell.Libraries[0].CustomizeCommand!.Execute(null);
        Assert.Same(settings, shell.Pages.Current);
        Assert.Equal(Features.Settings.SettingsCategory.SideRail, settings.Category);
        Assert.Same(shell.RailState, settings.Rail); // the switch there and the rail's button agree
    }

    [Fact]
    public async Task AClosedShellNoLongerFollowsTheLayout()
    {
        _f.Server.Libraries = [MoviesLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();

        shell.Close();
        _f.Context.RailLayout!.Save([new("lib-movies", false)]);

        Assert.Single(shell.Libraries);
    }

    [Fact]
    public async Task ReloadAllPicksUpANewLibraryAndKeepsThePage()
    {
        _f.Server.Libraries = [MoviesLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        var movies = Entries(shell).Single(r => r.Label == "Movies");
        shell.Selected = movies;
        var page = shell.Pages.Current;

        _f.Server.Libraries = [MoviesLib, BoxSets];
        await shell.ReloadAllCommand.ExecuteAsync(null);

        Assert.Equal(["Movies", "Collections"], Entries(shell).Select(r => r.Label));
        Assert.Same(movies, shell.Selected);
        Assert.True(movies.IsSelected);
        Assert.Same(page, shell.Pages.Current);
    }

    [Fact]
    public async Task ReloadAllReloadsTheCurrentPage()
    {
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        var before = _f.Server.Calls.Count(c => c.StartsWith("GetNextUpAsync", StringComparison.Ordinal));

        await shell.ReloadAllCommand.ExecuteAsync(null);
        await shell.Pages.Current!.CurrentLoad!;

        Assert.Equal(before + 1, _f.Server.Calls.Count(c => c.StartsWith("GetNextUpAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ReloadAllKeepsTheBackStack()
    {
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        _f.Server.Details = id => new MediaItemDetails(ShellFixture.Item(id), null, null, [], null, null);
        shell.Open(ShellFixture.Item("m1"));
        var details = shell.Pages.Current;

        await shell.ReloadAllCommand.ExecuteAsync(null);

        Assert.True(shell.Pages.CanGoBack);
        Assert.Same(details, shell.Pages.Current);
    }

    [Fact]
    public async Task ReloadAllWhileOfflineKeepsTheRail()
    {
        _f.Server.Libraries = [MoviesLib, ShowsLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();

        _f.Server.Throws["GetLibrariesAsync"] = new HttpRequestException("down");
        await shell.ReloadAllCommand.ExecuteAsync(null);

        Assert.Equal(["Movies", "Shows"], Entries(shell).Select(r => r.Label));
    }

    [Fact]
    public async Task ReloadAllDropsARemovedLibrary()
    {
        _f.Server.Libraries = [MoviesLib, ShowsLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();

        _f.Server.Libraries = [ShowsLib];
        await shell.ReloadAllCommand.ExecuteAsync(null);

        Assert.Equal(["Shows"], Entries(shell).Select(r => r.Label));
    }

    [Fact]
    public async Task ReloadAllRebuildsTheCollectionIndex()
    {
        var collection = new MediaItem("bs-1", "Anime", MediaItemKind.Collection, null, null, null, null, null, null, false);
        IReadOnlyList<MediaItem> members = [];
        _f.Server.Libraries = [BoxSets];
        _f.Server.LibraryPage = (_, _, _, _) => new PagedResult<MediaItem>([collection], 1);
        _f.Server.CollectionPage = (_, _, _, _) => new PagedResult<MediaItem>(members, members.Count);
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        Assert.Empty(await _f.Context.Collections.ContainingAsync("m1", CancellationToken.None));

        members = [ShellFixture.Item("m1")];
        await shell.ReloadAllCommand.ExecuteAsync(null);

        Assert.Equal(["Anime"], (await _f.Context.Collections.ContainingAsync("m1", CancellationToken.None)).Select(c => c.Name));
    }

    [Fact]
    public async Task ReloadAllRenamesALibraryAndKeepsItSelected()
    {
        _f.Server.Libraries = [MoviesLib];
        var shell = new ShellViewModel(_f.Context);
        await shell.StartAsync();
        var entry = Entries(shell).Single(r => r.Label == "Movies");
        shell.Selected = entry;
        var page = shell.Pages.Current;

        _f.Server.Libraries = [MoviesLib with { Name = "Films" }];
        await shell.ReloadAllCommand.ExecuteAsync(null);

        Assert.Equal(["Films"], Entries(shell).Select(r => r.Label));
        Assert.Same(entry, shell.Selected);
        Assert.Same(page, shell.Pages.Current);
        Assert.Equal("Films", entry.Library!.Name);
        shell.Pages.Reset(entry.Create()); // a page opened from the entry from now on uses the new name
        Assert.Equal("Films", Assert.IsType<Features.Library.LibraryViewModel>(shell.Pages.Current).Title);
    }

    private void TwoVersions(string id) => _f.Server.Versions = _ =>
    [
        ShellFixture.Source(id) with { MediaSourceId = "ms-4k", Version = new MediaVersion(null, 3840, 2160, "hevc", "HDR10", null, "mkv") },
        ShellFixture.Source(id) with { MediaSourceId = "ms-hd", Version = new MediaVersion(null, 1920, 1080, "h264", "SDR", null, "mp4") },
    ];

    [Fact]
    public async Task CardPlayFollowsTheVersionPreference()
    {
        await _f.Settings.SaveAsync(Core.Settings.AppSettings.Default with { MaxResolution = Core.Playback.MaxResolution.FullHd }, CancellationToken.None);
        TwoVersions("m1");
        var shell = new ShellViewModel(_f.Context);

        await shell.PlayAsync(ShellFixture.Item("m1"));
        await shell.PlayQueueAsync(_ => Task.FromResult(Core.Playback.PlayQueue.Of([ShellFixture.Item("m1")], shuffle: false)));

        Assert.Equal(["ms-hd", "ms-hd"], _f.Launcher.Requests.Select(r => r.Source.MediaSourceId));
    }
}
