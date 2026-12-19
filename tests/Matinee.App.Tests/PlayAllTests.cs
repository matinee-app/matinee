using Matinee.App.Features.Library;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Tests;

public sealed class PlayAllTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly ShellViewModel _shell;

    private static readonly MediaItem Series = new("series-1", "Northern Lights", MediaItemKind.Series, null, null, null, null, null, null, false);
    private static readonly MediaItem Season2 = new("season-2", "Season 2", MediaItemKind.Season, "series-1", "Northern Lights", 2, null, null, null, false);

    private static MediaItem Ep(string id, int season, int episode) =>
        new(id, id, MediaItemKind.Episode, "series-1", "Northern Lights", season, episode, TimeSpan.FromMinutes(44), null, false);

    private static readonly MediaItem S1E1 = Ep("1x1", 1, 1), S1E2 = Ep("1x2", 1, 2), S2E1 = Ep("2x1", 2, 1), S2E2 = Ep("2x2", 2, 2);
    private static readonly MediaItem Special = Ep("0x1", 0, 1);

    public PlayAllTests()
    {
        _shell = new ShellViewModel(_f.Context);
        _f.Server.Sources = ShellFixture.Source;
        _f.Server.Details = _ => new MediaItemDetails(Series, "", 2020, [], null, null);
        _f.Server.Episodes = _ => [S2E2, Special, S1E2, S2E1, S1E1];
    }

    public void Dispose() => _f.Dispose();

    private static IEnumerable<string> Ids(PlayRequest r) => r.Queue!.Items.Select(i => i.Id);

    [Fact]
    public async Task SeriesPlayAllQueuesTheShowInAiredOrderFromTheFirstEpisode()
    {
        var vm = new SeriesViewModel(Series, _f.Context, _shell);
        await vm.OnNavigatedToAsync(CancellationToken.None);

        await vm.PlayAllCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(["1x1", "1x2", "2x1", "2x2"], Ids(request));
        Assert.Equal(S1E1, request.Item);
    }

    [Fact]
    public async Task SeriesShuffleQueuesTheSameEpisodesStartingWithTheFirstQueued()
    {
        var vm = new SeriesViewModel(Series, _f.Context, _shell);
        await vm.OnNavigatedToAsync(CancellationToken.None);

        await vm.ShuffleCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(["1x1", "1x2", "2x1", "2x2"], Ids(request).Order());
        Assert.Equal(request.Queue!.First, request.Item);
    }

    [Fact]
    public async Task SeasonPlayAllQueuesThatSeason()
    {
        var vm = new SeasonViewModel(Season2, _f.Context, _shell, ct => _f.Context.Server.GetEpisodesAsync("series-1", ct));
        await vm.OnNavigatedToAsync(CancellationToken.None);

        await vm.PlayAllCommand.ExecuteAsync(null);

        Assert.Equal(["2x1", "2x2"], Ids(Assert.Single(_f.Launcher.Requests)));
    }

    [Fact]
    public async Task CollectionPlayAllPagesTheGridAndExpandsShows()
    {
        var movie1 = ShellFixture.Item("m1");
        var movie2 = ShellFixture.Item("m2");
        var queries = new List<(LibraryQuery Query, int Start)>();
        var members = Enumerable.Range(0, 150).Select(i => ShellFixture.Item($"x{i}")).Prepend(Series).Prepend(movie1).Append(movie2).ToList();
        _f.Server.CollectionPage = (_, query, start, count) =>
        {
            lock (queries) queries.Add((query, start));
            return new PagedResult<MediaItem>(members.Skip(start).Take(count).ToList(), members.Count);
        };
        await _f.Context.Grids.SaveQuery("box-1", LibraryQuery.Default with { UnwatchedOnly = true });
        var collection = new MediaItem("box-1", "Box", MediaItemKind.Collection, null, null, null, null, null, null, false);
        var vm = LibraryViewModel.ForCollection(collection, _f.Context, _shell);
        Assert.True(vm.CanPlayAll);

        await vm.PlayAllCommand.ExecuteAsync(null);

        var ids = Ids(Assert.Single(_f.Launcher.Requests)).ToList();
        Assert.Equal(["m1", "1x1", "1x2", "2x1", "2x2", "x0"], ids.Take(6));
        Assert.Equal("m2", ids[^1]);
        Assert.Equal(156, ids.Count);
        Assert.All(queries, q => Assert.True(q.Query.UnwatchedOnly));
    }

    [Fact]
    public void LibraryGridsHaveNoPlayAll()
    {
        var vm = new LibraryViewModel(new MediaLibrary("lib", "Movies", LibraryKind.Movies), _f.Context, _shell);

        Assert.False(vm.CanPlayAll);
    }

    [Fact]
    public async Task NothingToPlayGivesANotice()
    {
        await _shell.PlayQueueAsync(_ => Task.FromResult(PlayQueue.Of([], shuffle: false)));

        Assert.Empty(_f.Launcher.Requests);
        Assert.Equal(["Nothing to play here."], _f.Notices);
    }

    private async Task<SeasonViewModel> SeasonPage(MediaItem season)
    {
        var vm = new SeasonViewModel(season, _f.Context, _shell, ct => _f.Context.Server.GetEpisodesAsync("series-1", ct));
        await vm.OnNavigatedToAsync(CancellationToken.None);
        return vm;
    }

    [Fact]
    public async Task MarkWatchedUpToHereMarksEarlierSeasonsTooButNotWatchedOnesAgain()
    {
        _f.Server.Episodes = _ => [S2E2, Special, S1E2 with { Played = true }, S2E1, S1E1];
        var vm = await SeasonPage(Season2);
        var card = vm.Episodes.Single(c => c.Item.Id == "2x1");
        Assert.True(card.CanMarkWatchedUpToHere);

        await card.MarkWatchedUpToHereCommand.ExecuteAsync(null);

        Assert.Equal(["SetPlayedAsync(1x1, True)", "SetPlayedAsync(2x1, True)"], _f.Server.Calls.Where(c => c.StartsWith("SetPlayed", StringComparison.Ordinal)));
        Assert.True(card.Played);
        Assert.False(vm.Episodes.Single(c => c.Item.Id == "2x2").Played);
        Assert.Equal("2x2", vm.NextToWatch!.Id);
    }

    [Fact]
    public async Task MarkWatchedUpToHereInSpecialsStaysInSpecials()
    {
        var special2 = Ep("0x2", 0, 2);
        _f.Server.Episodes = _ => [S1E1, special2, Special];
        var specials = Season2 with { Id = "season-0", Name = "Specials", SeasonNumber = 0 };
        var vm = await SeasonPage(specials);

        await vm.Episodes.Single(c => c.Item.Id == "0x2").MarkWatchedUpToHereCommand.ExecuteAsync(null);

        Assert.Equal(["SetPlayedAsync(0x1, True)", "SetPlayedAsync(0x2, True)"], _f.Server.Calls.Where(c => c.StartsWith("SetPlayed", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task MarkWatchedUpToHereFailureNoticesAndPutsBack()
    {
        var vm = await SeasonPage(Season2);
        _f.Server.Throws["SetPlayedAsync"] = new InvalidOperationException("nope");
        var card = vm.Episodes.Single(c => c.Item.Id == "2x2");

        await card.MarkWatchedUpToHereCommand.ExecuteAsync(null);

        Assert.False(card.Played);
        Assert.Equal(["Couldn't mark those episodes watched."], _f.Notices);
        Assert.Equal("2x1", vm.NextToWatch!.Id);
    }

    [Fact]
    public async Task SeriesPageReloadsOnReturnAfterEpisodesWereMarked()
    {
        var season1 = Season2 with { Id = "season-1", Name = "Season 1", SeasonNumber = 1 };
        _f.Server.Seasons = _ => [season1, Season2];
        var series = new SeriesViewModel(Series, _f.Context, _shell);
        await series.OnNavigatedToAsync(CancellationToken.None);
        series.OnRevealed(); // nothing changed: no reload
        Assert.Equal(1, _f.Server.Calls.Count(c => c.StartsWith("GetSeasonsAsync", StringComparison.Ordinal)));

        await _f.Context.UserData.SetPlayedAsync([S1E1, S1E2], true);
        _f.Server.Seasons = _ => [season1 with { Played = true }, Season2];
        series.OnRevealed();
        await series.CurrentLoad!;

        Assert.True(series.Seasons[0].Played);
        Assert.Equal(2, _f.Server.Calls.Count(c => c.StartsWith("GetSeasonsAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public void OtherCardsHaveNoMarkUpToHere() =>
        Assert.False(new Features.Cards.MediaCardViewModel(S1E1, Features.Cards.CardShape.Landscape, _shell).CanMarkWatchedUpToHere);

    [Fact]
    public async Task UnreachableServerGivesANotice()
    {
        _f.Server.Throws["GetEpisodesAsync"] = new HttpRequestException("down");
        var vm = new SeasonViewModel(Season2, _f.Context, _shell, ct => _f.Context.Server.GetEpisodesAsync("series-1", ct));

        await vm.PlayAllCommand.ExecuteAsync(null);

        Assert.Empty(_f.Launcher.Requests);
        Assert.Equal(["Can't reach Pi."], _f.Notices);
    }
}
