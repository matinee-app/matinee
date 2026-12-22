using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class SeriesViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly ShellViewModel _shell;

    private static readonly MediaItem Series = new("series-1", "Northern Lights", MediaItemKind.Series, null, null, null, null, null, null, false);

    public SeriesViewModelTests()
    {
        _shell = new ShellViewModel(_f.Context);
        _f.Server.Details = id => new MediaItemDetails(Series, "Two detectives.", 2020, ["Crime"], null, null);
    }

    public void Dispose() => _f.Dispose();

    private static MediaItem Season(int n) =>
        new($"season-{n}", $"Season {n}", MediaItemKind.Season, "series-1", "Northern Lights", n, null, null, null, false);

    private static MediaItem Ep(string id, int season, int? episode, bool played = false, TimeSpan? resume = null) =>
        new(id, $"Episode {id}", MediaItemKind.Episode, "series-1", "Northern Lights", season, episode,
            TimeSpan.FromMinutes(44), resume, played);

    private async Task<SeriesViewModel> Loaded()
    {
        var vm = new SeriesViewModel(Series, _f.Context, _shell);
        await vm.OnNavigatedToAsync(CancellationToken.None);
        return vm;
    }

    [Fact]
    public async Task SeriesFailureLeavesNoUnobservedFault()
    {
        const string marker = "series-down-probe";
        using var probe = new UnobservedFaults(marker);
        _f.Server.Throws["GetSeasonsAsync"] = new HttpRequestException($"{marker} seasons");
        _f.Server.Throws["GetItemDetailsAsync"] = new HttpRequestException($"{marker} details");
        SeriesViewModel? vm = null;

        var unobserved = await probe.AfterAsync(async () =>
        {
            vm = new SeriesViewModel(Series, _f.Context, _shell);
            await vm.RetryCommand.ExecuteAsync(null);
        });

        Assert.Empty(unobserved);
        Assert.Equal("Can't reach Pi.", vm!.ErrorMessage);
    }

    [Fact]
    public async Task SeasonsListedWithCount()
    {
        _f.Server.Seasons = _ => [Season(1), Season(2), Season(3)];

        var vm = await Loaded();

        Assert.Equal(["Season 1", "Season 2", "Season 3"], vm.Seasons.Select(s => s.Title));
        Assert.Equal("3 seasons", vm.SeasonCount);
        Assert.Equal("Two detectives.", vm.Details?.Overview);
        Assert.Equal("2020", vm.Meta);
        Assert.True(vm.HasGenres);
        Assert.Equal(["Crime"], vm.Details?.Genres);
        Assert.False(vm.HasNoSeasons);

        _f.Server.Seasons = _ => [Season(1)];
        Assert.Equal("1 season", (await Loaded()).SeasonCount);
    }

    [Fact]
    public async Task GenreOpensThatGenresGrid()
    {
        var vm = await Loaded();

        vm.OpenGenreCommand.Execute("Crime");

        var grid = Assert.IsType<Features.Library.LibraryViewModel>(_shell.Pages.Current);
        Assert.Equal("Crime", grid.Title);
    }

    [Fact]
    public async Task SeriesWithNoSeasonsShowsEmptyState()
    {
        var vm = await Loaded();

        Assert.True(vm.HasNoSeasons);
        Assert.Empty(vm.Seasons);
    }

    [Fact]
    public async Task SeasonFiltersAndOrdersEpisodes()
    {
        _f.Server.Seasons = _ => [Season(1), Season(2)];
        _f.Server.Episodes = _ => [Ep("s2e2", 2, 2), Ep("s1e1", 1, 1), Ep("s2e1", 2, 1), Ep("s2e10", 2, 10)];
        var series = await Loaded();

        series.Seasons[1].OpenCommand.Execute(null);
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;

        Assert.Equal(["s2e1", "s2e2", "s2e10"], season.Episodes.Select(e => e.Item.Id));
        Assert.Equal("E1 · Episode s2e1", season.Episodes[0].Title);
        Assert.Equal("44 min", season.Episodes[0].Subtitle);
    }

    [Fact]
    public async Task SeasonPlacesSpecialsWhereTheyAired()
    {
        _f.Server.Seasons = _ => [Season(0), Season(2)];
        var special = Ep("sp", 0, 7) with { Name = "Videl's Crisis", Placement = new SpecialPlacement(2, null, 3) };
        _f.Server.Episodes = _ => [Ep("s2e3", 2, 3), special, Ep("s2e1", 2, 1), Ep("s2e2", 2, 2)];
        var series = await Loaded();

        series.Seasons[1].OpenCommand.Execute(null);
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;

        Assert.Equal(["s2e1", "s2e2", "sp", "s2e3"], season.Episodes.Select(e => e.Item.Id));
        Assert.Equal("Special · Videl's Crisis", season.Episodes[2].Title);
    }

    [Fact]
    public async Task SpecialsSeasonKeepsSpecialNumbers()
    {
        _f.Server.Seasons = _ => [Season(0), Season(2)];
        var special = Ep("sp", 0, 7) with { Placement = new SpecialPlacement(2, null, 3) };
        _f.Server.Episodes = _ => [Ep("s2e1", 2, 1), special];
        var series = await Loaded();

        series.Seasons[0].OpenCommand.Execute(null);
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;

        Assert.Equal(["E7 · Episode sp"], season.Episodes.Select(e => e.Title));
    }

    [Fact]
    public async Task EpisodesFetchedOncePerSeries()
    {
        _f.Server.Seasons = _ => [Season(1), Season(2)];
        _f.Server.Episodes = _ => [Ep("s1e1", 1, 1), Ep("s2e1", 2, 1)];
        var series = await Loaded();

        series.Seasons[0].OpenCommand.Execute(null);
        await _shell.Pages.Current!.CurrentLoad!;
        _shell.TryGoBack();
        series.Seasons[1].OpenCommand.Execute(null);
        await _shell.Pages.Current!.CurrentLoad!;

        Assert.Equal(1, _f.Server.Calls.Count(c => c.StartsWith("GetEpisodesAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task NextToWatchIsFirstUnplayed()
    {
        _f.Server.Episodes = _ => [Ep("e3", 1, 3), Ep("e1", 1, 1, played: true), Ep("e2", 1, 2)];
        var season = new SeasonViewModel(Season(1), _f.Context, _shell, ct => _f.Server.GetEpisodesAsync("series-1", ct));

        await season.OnNavigatedToAsync(CancellationToken.None);

        Assert.Equal("e2", season.NextToWatch?.Id);
    }

    [Fact]
    public async Task ContinuePlaysNextToWatch()
    {
        _f.Server.Episodes = _ => [Ep("e1", 1, 1, played: true), Ep("e2", 1, 2, resume: TimeSpan.FromMinutes(5))];
        _f.Server.Sources = ShellFixture.Source;
        var season = new SeasonViewModel(Season(1), _f.Context, _shell, ct => _f.Server.GetEpisodesAsync("series-1", ct));
        await season.OnNavigatedToAsync(CancellationToken.None);

        await season.ContinueCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(("e2", TimeSpan.FromMinutes(5)), (request.Item.Id, request.StartPosition));
    }

    [Fact]
    public async Task ShellOpensSeriesAndSeasonPages()
    {
        _shell.Open(Series);
        Assert.IsType<SeriesViewModel>(_shell.Pages.Current);

        _shell.Open(Season(1));
        Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await _shell.Pages.Current!.CurrentLoad!;
    }

    [Fact]
    public async Task SeriesToggleWatchedMarksTheSeries()
    {
        var vm = await Loaded();

        await vm.UserState.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.True(vm.UserState.IsPlayed);
        Assert.Contains("SetPlayedAsync(series-1, True)", _f.Server.Calls);
    }

    [Fact]
    public async Task SeriesListsContainingCollections()
    {
        _f.Server.Libraries = [new MediaLibrary("lib-coll", "Collections", LibraryKind.Collections)];
        _f.Server.LibraryPage = (_, _, _, _) => new PagedResult<MediaItem>(
            [new MediaItem("bs-db", "All Dragon Ball", MediaItemKind.Collection, null, null, null, null, null, null, false)], 1);
        _f.Server.CollectionPage = (_, _, _, _) => new PagedResult<MediaItem>([Series], 1);

        var vm = await Loaded();
        await vm.PendingPartOf!;

        Assert.Equal(["All Dragon Ball"], vm.PartOf.Select(c => c.Name));
        vm.OpenCollectionCommand.Execute(vm.PartOf[0]);
        Assert.IsType<Matinee.App.Features.Library.LibraryViewModel>(_shell.Pages.Current);
    }

    [Fact]
    public async Task SeasonWatchedMarksItsEpisodeCards()
    {
        var episodes = new[] { Ep("e1", 1, 1, played: true), Ep("e2", 1, 2), Ep("e3", 1, 3) };
        var season = new SeasonViewModel(Season(1), _f.Context, _shell, _ => Task.FromResult<IReadOnlyList<MediaItem>>(episodes));
        await season.OnNavigatedToAsync(CancellationToken.None);
        Assert.Equal("e2", season.NextToWatch!.Id);

        await season.UserState.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.All(season.Episodes, card => Assert.True(card.Played));
        Assert.Null(season.NextToWatch);

        await season.UserState.ToggleWatchedCommand.ExecuteAsync(null); // and back
        Assert.All(season.Episodes, card => Assert.False(card.Played));
        Assert.Equal("e1", season.NextToWatch!.Id);
    }

    [Fact]
    public async Task SeriesWatchedMarksItsSeasonCards()
    {
        _f.Server.Seasons = _ => [Season(1), Season(2)];
        var vm = await Loaded();

        await vm.UserState.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.All(vm.Seasons, card => Assert.True(card.Played));
    }

    [Fact]
    public void SeasonPageLinksBackToItsShow()
    {
        var season = new SeasonViewModel(Season(1), _f.Context, _shell, ct => _f.Server.GetEpisodesAsync("series-1", ct));

        Assert.True(season.HasSeriesLink);
        season.OpenSeriesCommand.Execute(null);
        Assert.Equal("series-1", Assert.IsType<SeriesViewModel>(_shell.Pages.Current).Series.Id);
    }

    [Fact]
    public void SeasonWithoutASeriesHasNoLink()
    {
        var orphan = Season(1) with { SeriesId = null };
        Assert.False(new SeasonViewModel(orphan, _f.Context, _shell, _ => Task.FromResult<IReadOnlyList<MediaItem>>([])).HasSeriesLink);
    }

    private async Task<SeasonViewModel> OpenSeason2FromSeries()
    {
        _f.Server.Seasons = _ => [Season(1), Season(2), Season(3)];
        var special = Ep("sp", 0, 1) with { Placement = new SpecialPlacement(1, null, 2) }; // season 1's page lists it
        _f.Server.Episodes = _ => [special, Ep("a", 1, 1), Ep("b", 1, 2), Ep("c", 2, 1), Ep("d", 2, 2), Ep("e", 2, 3)];
        var series = await Loaded();
        series.Seasons[1].OpenCommand.Execute(null);
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;
        return season;
    }

    [Fact]
    public async Task SeasonPageListsSiblingSeasonsWithCounts()
    {
        var season = await OpenSeason2FromSeries();

        Assert.Equal(["Season 1", "Season 2", "Season 3"], season.SiblingSeasons.Select(c => c.Title));
        Assert.Equal(["3 episodes", "3 episodes", "0 episodes"], season.SiblingSeasons.Select(c => c.Subtitle));
        Assert.Equal(1, season.CurrentSeasonIndex);
        Assert.Equal([false, true, false], season.SiblingSeasons.Select(c => c.IsCurrent));
        Assert.True(season.HasSiblingSeasons);
        Assert.Equal(1, _f.Server.Calls.Count(c => c.StartsWith("GetSeasonsAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SiblingSeasonOpensWithCachedEpisodes()
    {
        var season = await OpenSeason2FromSeries();

        season.SiblingSeasons[2].OpenCommand.Execute(null);

        var next = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        Assert.Equal("season-3", next.Season.Id);
        await next.CurrentLoad!;
        Assert.Equal(1, _f.Server.Calls.Count(c => c.StartsWith("GetEpisodesAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ASingleSeasonOrNoSeriesIdHidesTheRow()
    {
        _f.Server.Seasons = _ => [Season(1)];
        var series = await Loaded();
        series.Seasons[0].OpenCommand.Execute(null);
        var only = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await only.CurrentLoad!;
        Assert.False(only.HasSiblingSeasons);

        var orphan = new SeasonViewModel(Season(1) with { SeriesId = null }, _f.Context, _shell, _ => Task.FromResult<IReadOnlyList<MediaItem>>([]));
        await orphan.OnNavigatedToAsync(CancellationToken.None);
        Assert.False(orphan.HasSiblingSeasons);
        Assert.Null(orphan.ErrorMessage);
    }

    [Fact]
    public async Task SeasonsFetchFailureHidesRowOnly()
    {
        _f.Server.Episodes = _ => [Ep("a", 1, 1)];
        _f.Server.Throws["GetSeasonsAsync"] = new HttpRequestException("down");
        _shell.Open(Season(1));
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;

        Assert.Null(season.ErrorMessage);
        Assert.Single(season.Episodes);
        Assert.False(season.HasSiblingSeasons);
    }

    [Fact]
    public async Task CurrentSeasonMissingFromList()
    {
        var season = new SeasonViewModel(Season(2), _f.Context, _shell, _ => Task.FromResult<IReadOnlyList<MediaItem>>([]),
            seriesSeasons: _ => Task.FromResult<IReadOnlyList<MediaItem>>([Season(1), Season(3)]));
        await season.OnNavigatedToAsync(CancellationToken.None);

        Assert.Null(season.CurrentSeasonIndex);
        Assert.All(season.SiblingSeasons, c => Assert.False(c.IsCurrent));
    }

    [Fact]
    public async Task SeasonsAuthExpiredGoesToLogin()
    {
        _f.Server.Episodes = _ => [Ep("a", 1, 1)];
        _f.Server.Throws["GetSeasonsAsync"] = new Matinee.Jellyfin.AuthExpiredException();
        _shell.Open(Season(1));
        await _shell.Pages.Current!.CurrentLoad!;

        Assert.Equal(1, _f.Root.LoginShown);
    }

    [Fact]
    public async Task OpeningTheCurrentSeasonCardStaysPut()
    {
        var season = await OpenSeason2FromSeries();

        season.SiblingSeasons[1].OpenCommand.Execute(null);

        Assert.Same(season, _shell.Pages.Current);
    }

    private static readonly IReadOnlyList<MediaItem> OneEpisode = [Ep("a", 1, 1)];

    private SeasonViewModel SeasonWith(Func<CancellationToken, Task<IReadOnlyList<MediaItem>>> seasons) =>
        new(Season(1), _f.Context, _shell, _ => Task.FromResult(OneEpisode), seriesSeasons: seasons);

    [Fact]
    public async Task ReloadKeepsTheSeasonsRowVisibleWhileTheNewFetchIsPending()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<MediaItem>>();
        var first = true;
        var season = SeasonWith(_ =>
        {
            if (first) { first = false; return Task.FromResult<IReadOnlyList<MediaItem>>([Season(1), Season(2)]); }
            return pending.Task;
        });
        await season.OnNavigatedToAsync(CancellationToken.None);

        var reload = season.OnNavigatedToAsync(CancellationToken.None);

        Assert.False(reload.IsCompleted);
        Assert.True(season.HasSiblingSeasons);
        Assert.Equal(2, season.SiblingSeasons.Count);
        Assert.Equal(0, season.CurrentSeasonIndex);

        pending.SetResult([Season(1), Season(2), Season(3)]);
        await reload;
        Assert.True(season.HasSiblingSeasons);
        Assert.Equal(3, season.SiblingSeasons.Count);
    }

    [Fact]
    public async Task AnOlderSeasonsFillFinishingAfterANewerOneIsIgnored()
    {
        var gates = new[]
        {
            new TaskCompletionSource<IReadOnlyList<MediaItem>>(),
            new TaskCompletionSource<IReadOnlyList<MediaItem>>(),
        };
        var calls = 0;
        var season = SeasonWith(_ => gates[calls++].Task);

        var older = season.OnNavigatedToAsync(CancellationToken.None);
        var newer = season.OnNavigatedToAsync(CancellationToken.None);
        gates[1].SetResult([Season(1), Season(2), Season(3)]);
        await newer;
        gates[0].SetResult([Season(1), Season(2)]);
        await older;

        Assert.Equal(3, season.SiblingSeasons.Count);
    }

    [Fact]
    public async Task SeasonHopsFromAShellOpenedPageFetchNothingAgain()
    {
        _f.Server.Seasons = _ => [Season(1), Season(2)];
        _f.Server.Episodes = _ => [Ep("a", 1, 1), Ep("b", 2, 1)];
        _shell.Open(Season(1));
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;

        season.SiblingSeasons[1].OpenCommand.Execute(null);
        var next = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await next.CurrentLoad!;

        Assert.Equal("season-2", next.Season.Id);
        Assert.Equal(1, _f.Server.Calls.Count(c => c.StartsWith("GetEpisodesAsync", StringComparison.Ordinal)));
        Assert.Equal(1, _f.Server.Calls.Count(c => c.StartsWith("GetSeasonsAsync", StringComparison.Ordinal)));
        Assert.Equal(2, next.SiblingSeasons.Count);
    }

    private static MediaItem InSeason(MediaItem episode) => episode with { SeasonId = $"season-{episode.SeasonNumber}" };

    /// <summary>A show page with one of its season pages over it, both in the shell's stack.</summary>
    private async Task<(SeriesViewModel Show, SeasonViewModel Season)> OpenShowAndSeason(int number)
    {
        _f.Server.Seasons = _ => [Season(1), Season(2)];
        _f.Server.Episodes = _ => [InSeason(Ep("a", 1, 1)), InSeason(Ep("b", 1, 2)), InSeason(Ep("c", 2, 1)), InSeason(Ep("d", 2, 2))];
        _shell.Open(Series);
        var show = Assert.IsType<SeriesViewModel>(_shell.Pages.Current);
        await show.CurrentLoad!;
        show.Seasons[number - 1].OpenCommand.Execute(null);
        return (show, await CurrentSeason());
    }

    private async Task<SeasonViewModel> CurrentSeason()
    {
        var season = Assert.IsType<SeasonViewModel>(_shell.Pages.Current);
        await season.CurrentLoad!;
        return season;
    }

    /// <summary>What the server says once season 1 was watched to its end and episode "c" was left halfway.</summary>
    private void WatchSeason1AndHalfOfC()
    {
        _f.Server.Seasons = _ => [Season(1) with { Played = true }, Season(2)];
        _f.Server.Episodes = _ =>
        [
            InSeason(Ep("a", 1, 1, played: true)), InSeason(Ep("b", 1, 2, played: true)),
            InSeason(Ep("c", 2, 1, resume: TimeSpan.FromMinutes(20))), InSeason(Ep("d", 2, 2)),
        ];
    }

    private int EpisodeFetches => _f.Server.Calls.Count(c => c.StartsWith("GetEpisodesAsync", StringComparison.Ordinal));

    [Theory]
    [InlineData(false)] // the player closed
    [InlineData(true)] // the refresh button or F5
    public async Task ARefreshShowsTheNewWatchedStateOnTheSeasonAndTheShow(bool button)
    {
        var (show, season) = await OpenShowAndSeason(1);
        Assert.Equal("a", season.NextToWatch!.Id);
        WatchSeason1AndHalfOfC();

        if (button) await _shell.ReloadAllCommand.ExecuteAsync(null);
        else _shell.Refresh();
        await season.CurrentLoad!;

        Assert.All(season.Episodes, card => Assert.True(card.Played));
        Assert.Null(season.NextToWatch);
        Assert.True(season.UserState.IsPlayed);
        Assert.Equal([true, false], season.SiblingSeasons.Select(c => c.Played));

        season.SiblingSeasons[1].OpenCommand.Execute(null);
        Assert.True((await CurrentSeason()).Episodes[0].HasProgress);
        _shell.TryGoBack();
        _shell.TryGoBack();
        await show.CurrentLoad!;
        Assert.Equal([true, false], show.Seasons.Select(c => c.Played));
        Assert.Equal(2, EpisodeFetches);
    }

    [Fact]
    public async Task ASeasonPageUnderTheOnePlayedFromIsFreshOnReturn()
    {
        var (_, season) = await OpenShowAndSeason(1);
        season.SiblingSeasons[1].OpenCommand.Execute(null);
        await CurrentSeason();
        _shell.TryGoBack();
        Assert.Equal(1, EpisodeFetches); // nothing changed: no reload
        season.SiblingSeasons[1].OpenCommand.Execute(null);
        var over = await CurrentSeason();
        WatchSeason1AndHalfOfC();
        _shell.Refresh();
        await over.CurrentLoad!;

        _shell.TryGoBack();
        await season.CurrentLoad!;

        Assert.All(season.Episodes, card => Assert.True(card.Played));
        Assert.Null(season.NextToWatch);
    }

    /// <summary>The marks are still on their way to the server when the other season opens, so asking it again would
    /// bring back the old state.</summary>
    [Fact]
    public async Task EpisodesMarkedInAnotherSeasonShowWhenHoppingThere()
    {
        var (_, season) = await OpenShowAndSeason(2);
        var answer = new TaskCompletionSource();
        _f.Server.BeforeCall = (member, _) => member == nameof(IMediaServer.SetPlayedAsync) ? answer.Task : Task.CompletedTask;
        var marking = season.Episodes[0].MarkWatchedUpToHereCommand.ExecuteAsync(null);

        season.SiblingSeasons[0].OpenCommand.Execute(null);
        var other = await CurrentSeason();

        Assert.All(other.Episodes, card => Assert.True(card.Played));
        Assert.Null(other.NextToWatch);
        Assert.Equal(1, EpisodeFetches);
        answer.SetResult();
        await marking;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeasonMarkedOnItsCardOpensWatched(bool fromTheShowPage)
    {
        var (show, season) = await OpenShowAndSeason(1);
        if (fromTheShowPage) _shell.TryGoBack();
        var card = fromTheShowPage ? show.Seasons[1] : season.SiblingSeasons[1];
        await card.ToggleWatchedCommand.ExecuteAsync(null);

        card.OpenCommand.Execute(null);
        var opened = await CurrentSeason();

        Assert.True(opened.UserState.IsPlayed);
        Assert.All(opened.Episodes, episode => Assert.True(episode.Played));
        Assert.Equal([false, true], opened.SiblingSeasons.Select(c => c.Played));
        Assert.Equal(1, EpisodeFetches);
    }

    [Fact]
    public async Task ASeasonThatCouldNotBeMarkedKeepsItsWatchedEpisodes()
    {
        var (_, season) = await OpenShowAndSeason(1);
        await season.Episodes[0].ToggleWatchedCommand.ExecuteAsync(null);
        _f.Server.Episodes = _ => [InSeason(Ep("a", 1, 1, played: true)), InSeason(Ep("b", 1, 2)), InSeason(Ep("c", 2, 1))];
        season.SiblingSeasons[1].OpenCommand.Execute(null);
        var other = await CurrentSeason();
        _f.Server.Throws["SetPlayedAsync"] = new InvalidOperationException("nope");
        await other.SiblingSeasons[0].ToggleWatchedCommand.ExecuteAsync(null);

        other.SiblingSeasons[0].OpenCommand.Execute(null);

        Assert.Equal([true, false], (await CurrentSeason()).Episodes.Select(card => card.Played));
    }
}
