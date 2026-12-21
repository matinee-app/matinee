using System.Globalization;
using Matinee.App.Features.Details;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

public sealed class DetailsViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static readonly AudioTrack Eng = new(1, "eng", "English - AC3 - 5.1", true);
    private static readonly AudioTrack Jpn = new(2, "jpn", "Japanese - AAC", false);
    private static readonly SubtitleTrack EngFull = new(3, "eng", "English - SUBRIP", false, false, false, null);
    private static readonly SubtitleTrack EngForced = new(4, "eng", "English Signs", false, true, false, null);
    private static readonly SubtitleTrack HunExternal = new(5, "hun", "Magyar", false, false, true, new Uri("http://fake/sub.srt"));

    private static PlaybackSource Source(string id) => new(id, "ms", new Uri($"http://fake/Videos/{id}/stream"),
        new Dictionary<string, string>(), 12_400_000, TimeSpan.FromMinutes(91), [Eng, Jpn], [EngFull, EngForced, HunExternal], []);

    private static MediaItem Episode(TimeSpan? resume = null) =>
        new("ep-1", "The Trial", MediaItemKind.Episode, "series-1", "Show", 2, 5, TimeSpan.FromMinutes(44), resume, false);

    private static MediaItem Movie(TimeSpan? resume = null) =>
        new("movie-1", "A Quiet Place", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(91), resume, false);

    private async Task<DetailsViewModel> Loaded(MediaItem item, bool withSource = true)
    {
        _f.Server.Details = _ => new MediaItemDetails(item, "Overview.", 2018, ["Horror"], "PG-13", withSource ? Source(item.Id) : null);
        var vm = new DetailsViewModel(item, _f.Context);
        await vm.OnNavigatedToAsync(CancellationToken.None);
        return vm;
    }

    private static readonly AudioTrack Ger = new(1, "ger", "Deutsch - AAC", true);
    private static readonly AudioTrack EngStereo = new(2, "eng", "English - AAC", false);

    private static PlaybackSource UhdSource(string id) => Source(id) with
    {
        MediaSourceId = "ms-4k",
        Version = new MediaVersion("Remux", 3840, 2160, "hevc", "HDR10", 58_200_000_000, "mkv"),
        Bitrate = 71_000_000,
    };

    private static PlaybackSource HdSource(string id) => Source(id) with
    {
        MediaSourceId = "ms-hd",
        StreamUri = new Uri($"http://fake/Videos/{id}/stream?mediaSourceId=ms-hd"),
        Version = new MediaVersion(null, 1920, 1080, "h264", "SDR", 9_800_000_000, "mp4"),
        Bitrate = 11_000_000,
        AudioTracks = [Ger, EngStereo],
        SubtitleTracks = [EngFull],
    };

    private async Task<DetailsViewModel> LoadedWithVersions(MediaItem item)
    {
        _f.Server.Details = _ => new MediaItemDetails(item, null, null, [], null, UhdSource(item.Id), [UhdSource(item.Id), HdSource(item.Id)]);
        var vm = new DetailsViewModel(item, _f.Context);
        await vm.OnNavigatedToAsync(CancellationToken.None);
        return vm;
    }

    [Fact]
    public async Task OneVersionHidesThePicker()
    {
        var vm = await Loaded(Movie());

        Assert.False(vm.HasVersions);
    }

    [Fact]
    public async Task VersionsAreListedWithTheFirstSelected()
    {
        var vm = await LoadedWithVersions(Movie());

        Assert.True(vm.HasVersions);
        Assert.Equal(["Remux · 4K · HDR10 · HEVC · 58.2 GB", "1080p · H.264 · 9.8 GB"], vm.Versions.Select(v => v.Label));
        Assert.Equal("ms-4k", vm.SelectedVersion?.Source.MediaSourceId);
        Assert.Contains("71 Mbps", vm.Meta);
    }

    [Fact]
    public async Task SwitchingVersionReloadsTracksKeepingThePickByLanguage()
    {
        var vm = await LoadedWithVersions(Movie());
        vm.Tracks.SelectedAudio = vm.Tracks.AudioOptions.Single(o => o.Audio == Eng);
        vm.Tracks.SelectedSubtitle = vm.Tracks.SubtitleOptions.Single(o => o.Subtitle == EngFull);

        vm.SelectedVersion = vm.Versions[1];

        Assert.Equal([Ger, EngStereo], vm.Tracks.AudioOptions.Select(o => o.Audio));
        Assert.Same(EngStereo, vm.Tracks.SelectedAudio?.Audio);
        Assert.Same(EngFull, vm.Tracks.SelectedSubtitle?.Subtitle);
        Assert.Contains("11 Mbps", vm.Meta);
    }

    [Fact]
    public async Task ChosenVersionIsWhatPlays()
    {
        var vm = await LoadedWithVersions(Movie());
        vm.SelectedVersion = vm.Versions[1];

        await vm.PlayCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal("ms-hd", request.Source.MediaSourceId);
        Assert.Equal(EngStereo.Index, request.Tracks.AudioIndex);
    }

    [Fact]
    public async Task ReloadKeepsTheChosenVersion()
    {
        var vm = await LoadedWithVersions(Movie());
        vm.SelectedVersion = vm.Versions[1];

        await vm.OnNavigatedToAsync(CancellationToken.None);

        Assert.Equal("ms-hd", vm.SelectedVersion?.Source.MediaSourceId);
        Assert.Equal([Ger, EngStereo], vm.Tracks.AudioOptions.Select(o => o.Audio));
    }

    [Fact]
    public async Task SwitchingVersionOfAnEpisodeDoesNotChangeTheSeriesMemory()
    {
        _f.Memory.Set("series-1", new TrackPreference("jpn", SubtitleMode.Off, null));
        var vm = await LoadedWithVersions(Episode());

        vm.SelectedVersion = vm.Versions[1];

        Assert.Equal("jpn", _f.Memory.Get("series-1")?.AudioLanguage);
    }

    [Fact]
    public async Task PreselectsFromSeriesMemory()
    {
        _f.Memory.Set("series-1", new TrackPreference("jpn", SubtitleMode.Full, "eng"));

        var vm = await Loaded(Episode());

        Assert.Same(Jpn, vm.Tracks.SelectedAudio?.Audio);
        Assert.Same(EngFull, vm.Tracks.SelectedSubtitle?.Subtitle);
    }

    [Fact]
    public async Task MoviePreselectsFromDefaults()
    {
        _f.Memory.Set("series-1", new TrackPreference("jpn", SubtitleMode.Full, "eng"));
        await _f.Settings.SaveAsync(AppSettings.Default with { DefaultTracks = new TrackPreference("eng", SubtitleMode.ForcedOnly, "eng") }, CancellationToken.None);

        var vm = await Loaded(Movie());

        Assert.Same(Eng, vm.Tracks.SelectedAudio?.Audio);
        Assert.Same(EngForced, vm.Tracks.SelectedSubtitle?.Subtitle);
    }

    [Fact]
    public async Task ChangingEpisodeTracksUpdatesSeriesMemory()
    {
        var vm = await Loaded(Episode());

        vm.Tracks.SelectedAudio = vm.Tracks.AudioOptions.Single(o => o.Audio == Jpn);
        vm.Tracks.SelectedSubtitle = vm.Tracks.SubtitleOptions.Single(o => o.Subtitle == EngForced);
        await vm.PendingSave!;

        Assert.Equal(new TrackPreference("jpn", SubtitleMode.ForcedOnly, "eng", "English Signs"), _f.Memory.Get("series-1"));
        Assert.Equal(new TrackPreference("jpn", SubtitleMode.ForcedOnly, "eng", "English Signs"), new Core.Tracks.TrackMemoryStore(_f.DataDirectory).Get("series-1"));
    }

    [Fact]
    public async Task ChangingMovieTracksDoesNotTouchMemory()
    {
        var vm = await Loaded(Movie());

        vm.Tracks.SelectedAudio = vm.Tracks.AudioOptions.Single(o => o.Audio == Jpn);

        Assert.Null(vm.PendingSave);
        Assert.Null(_f.Memory.Get("movie-1"));
    }

    [Fact]
    public async Task PreselectionDoesNotWriteMemory()
    {
        await Loaded(Episode());

        Assert.Null(_f.Memory.Get("series-1"));
    }

    [Fact]
    public async Task ResumeLaunchesAtResumePositionWithPickedTracks()
    {
        var vm = await Loaded(Episode(TimeSpan.Parse("00:18:40", CultureInfo.InvariantCulture)));
        vm.Tracks.SelectedAudio = vm.Tracks.AudioOptions.Single(o => o.Audio == Jpn);
        vm.Tracks.SelectedSubtitle = vm.Tracks.SubtitleOptions.Single(o => o.Subtitle == HunExternal);

        await vm.ResumeCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(TimeSpan.Parse("00:18:40", CultureInfo.InvariantCulture), request.StartPosition);
        Assert.Equal(new TrackSelection(2, 5), request.Tracks);
        Assert.Equal("Resume from 18:40", vm.ResumeLabel);
        await vm.PendingSave!;
    }

    [Fact]
    public async Task StartOverLaunchesAtZero()
    {
        var vm = await Loaded(Episode(TimeSpan.Parse("00:18:40", CultureInfo.InvariantCulture)));

        await vm.StartOverCommand.ExecuteAsync(null);

        Assert.Equal(TimeSpan.Zero, Assert.Single(_f.Launcher.Requests).StartPosition);
    }

    [Fact]
    public async Task NoResumeShowsPlayOnly()
    {
        var vm = await Loaded(Movie());

        Assert.Null(vm.ResumeLabel);
        Assert.False(vm.HasResume);
        await vm.PlayCommand.ExecuteAsync(null);
        Assert.Equal(TimeSpan.Zero, Assert.Single(_f.Launcher.Requests).StartPosition);
    }

    [Fact]
    public async Task SubtitleOptionsStartWithOffAndMarkForcedAndExternal()
    {
        var vm = await Loaded(Movie());

        Assert.Equal(["Off", "English - SUBRIP", "English Signs (Forced)", "Magyar (External)"], vm.Tracks.SubtitleOptions.Select(o => o.Label));
        Assert.Null(vm.Tracks.SubtitleOptions[0].Subtitle);
        Assert.Same(vm.Tracks.SubtitleOptions[0], vm.Tracks.SelectedSubtitle); // defaults: subtitles off
    }

    [Fact]
    public async Task MarksAreNotRepeatedWhenTitleAlreadySaysSo()
    {
        var forced = new SubtitleTrack(4, "eng", "English Forced - SUBRIP", false, true, false, null);
        var source = Source("movie-1") with { SubtitleTracks = [forced] };
        _f.Server.Details = _ => new MediaItemDetails(Movie(), null, null, [], null, source);
        var vm = new DetailsViewModel(Movie(), _f.Context);
        await vm.OnNavigatedToAsync(CancellationToken.None);

        Assert.Equal("English Forced - SUBRIP", vm.Tracks.SubtitleOptions[1].Label);
    }

    [Fact]
    public async Task MetaLineShowsYearRuntimeRatingAndBitrate()
    {
        var vm = await Loaded(Movie());

        Assert.Equal("2018 · 1 h 31 min · PG-13 · 12.4 Mbps", vm.Meta);
    }

    [Fact]
    public async Task ItemWithoutSourceDisablesPlay()
    {
        var vm = await Loaded(Movie(TimeSpan.FromMinutes(5)), withSource: false);

        Assert.False(vm.CanPlay);
        Assert.Equal("This item has no playable file.", vm.UnplayableMessage);
        Assert.False(vm.PlayCommand.CanExecute(null));
        Assert.False(vm.ResumeCommand.CanExecute(null));
        Assert.False(vm.StartOverCommand.CanExecute(null));
    }

    [Fact]
    public async Task DetailsToggleWatchedUpdatesButtonAndCallsServer()
    {
        var vm = await Loaded(Movie());
        Assert.False(vm.UserState.IsPlayed);
        Assert.False(vm.UserState.IsFavorite);

        await vm.UserState.ToggleWatchedCommand.ExecuteAsync(null);
        await vm.UserState.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.True(vm.UserState.IsPlayed);
        Assert.True(vm.UserState.IsFavorite);
        Assert.Contains("SetPlayedAsync(movie-1, True)", _f.Server.Calls);
        Assert.Contains("SetFavoriteAsync(movie-1, True)", _f.Server.Calls);
    }

    [Fact]
    public async Task DetailsButtonsFollowAChangeMadeElsewhere()
    {
        var vm = await Loaded(Movie());

        await _f.Context.UserData.SetFavoriteAsync(Movie(), true);

        Assert.True(vm.UserState.IsFavorite);
    }

    private void InCollections(string itemId, params string[] names)
    {
        _f.Server.Libraries = [new MediaLibrary("lib-coll", "Collections", LibraryKind.Collections)];
        _f.Server.LibraryPage = (_, _, _, _) => new PagedResult<MediaItem>(
            names.Select(n => new MediaItem(n, n, MediaItemKind.Collection, null, null, null, null, null, null, false)).ToList(), names.Length);
        _f.Server.CollectionPage = (id, _, _, _) => new PagedResult<MediaItem>([Movie() with { Id = itemId }], 1);
    }

    [Fact]
    public async Task MovieDetailsListsContainingCollections()
    {
        InCollections("movie-1", "Horror", "A24");
        var vm = await Loaded(Movie());
        await vm.PendingPartOf!;

        Assert.Equal(["A24", "Horror"], vm.PartOf.Select(c => c.Name));
        Assert.True(vm.HasPartOf);
    }

    [Fact]
    public async Task EpisodeDetailsHasNoPartOf()
    {
        InCollections("ep-1", "Anime");
        var vm = await Loaded(Episode());

        Assert.Null(vm.PendingPartOf);
        Assert.Empty(vm.PartOf);
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetLibrariesAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PartOfFailureDoesNotFailThePage()
    {
        _f.Server.Throws["GetLibrariesAsync"] = new HttpRequestException("down");
        var vm = await Loaded(Movie());
        await vm.PendingPartOf!;

        Assert.Null(vm.ErrorMessage);
        Assert.Empty(vm.PartOf);
        Assert.True(vm.CanPlay);
    }

    [Fact]
    public async Task PageIsInteractiveBeforePartOfArrives()
    {
        InCollections("movie-1", "Horror");
        var gate = new TaskCompletionSource();
        _f.Server.BeforeCall = (member, _) => member == "GetLibrariesAsync" ? gate.Task : Task.CompletedTask;

        var vm = await Loaded(Movie());

        Assert.True(vm.CanPlay);
        Assert.Empty(vm.PartOf);
        gate.SetResult();
        await vm.PendingPartOf!;
        Assert.Single(vm.PartOf);
    }

    private static readonly MediaItem DbSeason =
        new("season-2", "Season 2", MediaItemKind.Season, "s1", "Dragon Ball", 2, null, null, null, false);

    private static MediaItem DbEpisode(string? seasonId = "season-2") =>
        new("e1", "The Return", MediaItemKind.Episode, "s1", "Dragon Ball", 2, 5, null, null, false,
            SeasonId: seasonId, SeasonName: seasonId is null ? null : "Season 2");

    private async Task<(ShellViewModel shell, DetailsViewModel details)> OpenedFromShell(MediaItem item)
    {
        _f.Server.Details = id => id == item.Id
            ? new MediaItemDetails(item, null, null, [], null, Source(item.Id))
            : new MediaItemDetails(new MediaItem(id, "Dragon Ball", MediaItemKind.Series, null, null, null, null, null, null, false),
                null, null, [], null, null);
        _f.Server.Seasons = _ => [DbSeason];
        var shell = new ShellViewModel(_f.Context);
        shell.Open(item);
        var details = Assert.IsType<DetailsViewModel>(shell.Pages.Current);
        await details.CurrentLoad!;
        return (shell, details);
    }

    [Fact]
    public async Task EpisodeLinksOpenItsShowAndSeason()
    {
        var (shell, details) = await OpenedFromShell(DbEpisode());

        Assert.Equal(("Dragon Ball", "Season 2", "S2 E5"), (details.SeriesName, details.SeasonLabel, details.EpisodeCode));
        Assert.True(details.HasSeriesLink);
        Assert.True(details.HasSeasonLink);

        await details.OpenSeasonCommand.ExecuteAsync(null);
        Assert.Equal("season-2", Assert.IsType<SeasonViewModel>(shell.Pages.Current).Season.Id);

        shell.Pages.GoBack();
        details.OpenSeriesCommand.Execute(null);
        Assert.Equal("s1", Assert.IsType<SeriesViewModel>(shell.Pages.Current).Series.Id);
    }

    [Fact]
    public async Task EpisodeWithoutSeasonIdHidesOnlyTheSeasonLink()
    {
        var (_, details) = await OpenedFromShell(DbEpisode(seasonId: null));

        Assert.True(details.HasSeriesLink);
        Assert.False(details.HasSeasonLink);
    }

    [Fact]
    public async Task MovieHasNoEpisodeLinks()
    {
        var (_, details) = await OpenedFromShell(Movie());

        Assert.False(details.HasSeriesLink);
        Assert.False(details.HasSeasonLink);
        Assert.Null(details.SeriesName);
    }

    [Fact]
    public async Task OpenSeasonWhileOfflineNotifies()
    {
        var (shell, details) = await OpenedFromShell(DbEpisode());
        _f.Server.Throws["GetSeasonsAsync"] = new HttpRequestException("down");

        await details.OpenSeasonCommand.ExecuteAsync(null);

        Assert.Same(details, shell.Pages.Current);
        Assert.Contains("Can't reach Pi.", _f.Notices);
    }

    [Fact]
    public async Task SeasonLookupFinishingAfterLeavingOpensNothing()
    {
        var (shell, details) = await OpenedFromShell(DbEpisode());
        var hold = new TaskCompletionSource();
        _f.Server.BeforeCall = (name, _) => name == "GetSeasonsAsync" ? hold.Task : Task.CompletedTask;

        var opening = details.OpenSeasonCommand.ExecuteAsync(null);
        shell.Open(Movie()); // the user moves on before the server answers
        var now = shell.Pages.Current;
        hold.SetResult();
        await opening;

        Assert.Same(now, shell.Pages.Current);
    }

    [Fact]
    public async Task SeasonNoLongerOnTheServerNotifies()
    {
        var (shell, details) = await OpenedFromShell(DbEpisode());
        _f.Server.Seasons = _ => [];

        await details.OpenSeasonCommand.ExecuteAsync(null);

        Assert.Same(details, shell.Pages.Current);
        Assert.Contains("This season is no longer on the server.", _f.Notices);
    }

    // --- episodes row ---

    private sealed class RecordingActions : Matinee.App.Features.Cards.ICardActions
    {
        public List<string> Opened { get; } = [];
        public void Open(MediaItem item) => Opened.Add(item.Id);
        public Task PlayAsync(MediaItem item) => Task.CompletedTask;
        public Task SetPlayedAsync(MediaItem item, bool played) => Task.CompletedTask;
        public Task SetFavoriteAsync(MediaItem item, bool favorite) => Task.CompletedTask;
    }

    private static MediaItem Ep(string id, string name, int? season, int? number, string? seasonId = null) =>
        new(id, name, MediaItemKind.Episode, "s1", "Show", season, number, null, null, false,
            SeasonId: seasonId, SeasonName: seasonId is null ? null : $"Season {season}");

    private async Task<DetailsViewModel> EpisodePage(MediaItem current, RecordingActions? actions = null)
    {
        _f.Server.Details = _ => new MediaItemDetails(current, null, null, [], null, Source(current.Id));
        var vm = new DetailsViewModel(current, _f.Context, actions ?? new RecordingActions(), new ShellViewModel(_f.Context));
        await vm.OnNavigatedToAsync(CancellationToken.None);
        if (vm.PendingSiblings is { } p) await p;
        return vm;
    }

    [Fact]
    public async Task EpisodePageListsItsSeasonInOrder()
    {
        _f.Server.Episodes = _ =>
        [
            Ep("a", "A", 1, 1, "season-1"), Ep("c", "C", 2, 2, "season-2"), Ep("b", "B", 2, 1, "season-2"),
            Ep("n", "Extra", 2, null, "season-2"), Ep("d", "D", 3, 1, "season-3"),
        ];
        var vm = await EpisodePage(Ep("c", "C", 2, 2, "season-2"));

        Assert.Equal(["S2 E1 · B", "S2 E2 · C", "Extra"], vm.SeasonEpisodes.Select(c => c.Title));
        Assert.Equal(1, vm.CurrentEpisodeIndex);
        Assert.Equal(["C"], vm.SeasonEpisodes.Where(c => c.IsCurrent).Select(c => c.Item.Name));
        Assert.True(vm.HasSeasonEpisodes);
        Assert.Equal(vm.SeasonLabel, vm.SeasonRowTitle);
    }

    [Fact]
    public async Task EpisodeRowIncludesSpecialsPlacedInItsSeason()
    {
        var special = Ep("sp", "Videl's Crisis", 0, 7, "season-0") with { Placement = new SpecialPlacement(2, null, 2) };
        _f.Server.Episodes = _ => [Ep("b", "B", 2, 1, "season-2"), Ep("c", "C", 2, 2, "season-2"), special];
        var vm = await EpisodePage(Ep("c", "C", 2, 2, "season-2"));

        Assert.Equal(["S2 E1 · B", "Special · Videl's Crisis", "S2 E2 · C"], vm.SeasonEpisodes.Select(c => c.Title));
        Assert.Equal(2, vm.CurrentEpisodeIndex);
    }

    [Fact]
    public async Task EpisodesWithoutSeasonIdMatchByNumber()
    {
        _f.Server.Episodes = _ => [Ep("a", "A", 1, 1), Ep("c", "C", 2, 2), Ep("b", "B", 2, 1), Ep("d", "D", 3, 1)];
        var vm = await EpisodePage(Ep("c", "C", 2, 2));

        Assert.Equal(["S2 E1 · B", "S2 E2 · C"], vm.SeasonEpisodes.Select(c => c.Title));
        Assert.Equal(1, vm.CurrentEpisodeIndex);
        Assert.Equal("Episodes", vm.SeasonRowTitle);
    }

    [Fact]
    public async Task EpisodesFetchFailureHidesRowOnly()
    {
        _f.Server.Throws["GetEpisodesAsync"] = new HttpRequestException("down");
        var vm = await EpisodePage(Ep("c", "C", 2, 2, "season-2"));

        Assert.Null(vm.ErrorMessage);
        Assert.True(vm.CanPlay);
        Assert.False(vm.HasSeasonEpisodes);
        Assert.Empty(vm.SeasonEpisodes);
    }

    [Fact]
    public async Task EpisodesAuthExpiredGoesToLogin()
    {
        _f.Server.Throws["GetEpisodesAsync"] = new Matinee.Jellyfin.AuthExpiredException();
        await EpisodePage(Ep("c", "C", 2, 2, "season-2"));

        Assert.Equal(1, _f.Root.LoginShown);
    }

    [Fact]
    public async Task MoviesHaveNoEpisodeRow()
    {
        _f.Server.Details = _ => new MediaItemDetails(Movie(), null, null, [], null, Source("movie-1"));
        var vm = new DetailsViewModel(Movie(), _f.Context, new RecordingActions(), new ShellViewModel(_f.Context));
        await vm.OnNavigatedToAsync(CancellationToken.None);

        Assert.Null(vm.PendingSiblings);
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetEpisodesAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpeningTheCurrentEpisodeCardDoesNothingElseOpens()
    {
        _f.Server.Episodes = _ => [Ep("b", "B", 2, 1), Ep("c", "C", 2, 2)];
        var actions = new RecordingActions();
        var vm = await EpisodePage(Ep("c", "C", 2, 2), actions);

        vm.SeasonEpisodes[1].OpenCommand.Execute(null);
        Assert.Empty(actions.Opened);
        vm.SeasonEpisodes[0].OpenCommand.Execute(null);
        Assert.Equal(["b"], actions.Opened);
    }

    [Fact]
    public async Task ReloadKeepsTheRowVisibleWhileTheNewFetchIsPending()
    {
        var current = Ep("c", "C", 2, 2, "season-2");
        _f.Server.Episodes = _ => [Ep("b", "B", 2, 1, "season-2"), current];
        var vm = await EpisodePage(current);
        var gate = new TaskCompletionSource();
        var reached = new TaskCompletionSource();
        _f.Server.BeforeCall = async (member, _) =>
        {
            if (member != "GetEpisodesAsync") return;
            reached.TrySetResult();
            await gate.Task;
        };
        _f.Server.Episodes = _ => [Ep("b", "B", 2, 1, "season-2"), current, Ep("d", "D", 2, 3, "season-2")];

        await vm.OnNavigatedToAsync(CancellationToken.None);
        await reached.Task;

        Assert.True(vm.HasSeasonEpisodes);
        Assert.Equal(2, vm.SeasonEpisodes.Count);
        Assert.Equal(1, vm.CurrentEpisodeIndex);

        gate.SetResult();
        await vm.PendingSiblings!;
        Assert.True(vm.HasSeasonEpisodes);
        Assert.Equal(3, vm.SeasonEpisodes.Count);
    }

    [Fact]
    public async Task AnOlderFillFinishingAfterANewerOneIsIgnored()
    {
        var current = Ep("c", "C", 2, 2, "season-2");
        var stale = new[] { Ep("x", "X", 2, 1, "season-2"), current };
        var fresh = new[] { Ep("b", "B", 2, 1, "season-2"), current, Ep("d", "D", 2, 3, "season-2") };
        _f.Server.Details = _ => new MediaItemDetails(current, null, null, [], null, Source(current.Id));
        var gates = new[] { new TaskCompletionSource(), new TaskCompletionSource() };
        var reached = new[] { new TaskCompletionSource(), new TaskCompletionSource() };
        var calls = 0;
        _f.Server.BeforeCall = async (member, _) =>
        {
            if (member != "GetEpisodesAsync") return;
            var n = Interlocked.Increment(ref calls) - 1;
            reached[n].TrySetResult();
            await gates[n].Task;
        };
        var vm = new DetailsViewModel(current, _f.Context, new RecordingActions(), new ShellViewModel(_f.Context));

        await vm.OnNavigatedToAsync(CancellationToken.None);
        var first = vm.PendingSiblings!;
        await reached[0].Task;
        await vm.OnNavigatedToAsync(CancellationToken.None);
        var second = vm.PendingSiblings!;
        await reached[1].Task;

        _f.Server.Episodes = _ => fresh;
        gates[1].SetResult();
        await second;
        _f.Server.Episodes = _ => stale;
        gates[0].SetResult();
        await first;

        Assert.Equal(["b", "c", "d"], vm.SeasonEpisodes.Select(c => c.Item.Id));
    }

    [Fact]
    public async Task DefaultVersionFollowsThePreference()
    {
        await _f.Settings.SaveAsync(Core.Settings.AppSettings.Default with { PreferSdr = true }, CancellationToken.None);

        var vm = await LoadedWithVersions(Movie());

        Assert.Equal("ms-hd", vm.SelectedVersion?.Source.MediaSourceId);
        Assert.Equal(["Remux · 4K · HDR10 · HEVC · 58.2 GB", "1080p · H.264 · 9.8 GB"], vm.Versions.Select(v => v.Label));
    }
}
