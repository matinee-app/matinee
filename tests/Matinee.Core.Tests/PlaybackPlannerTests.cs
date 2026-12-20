using System.Globalization;
using Matinee.Core.Playback;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;

namespace Matinee.Core.Tests;

public sealed class PlaybackPlannerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeMediaServer _server = new();
    private readonly TrackMemoryStore _memory;
    private TrackPreference _defaults = new("ger", SubtitleMode.Off, null);

    private static readonly PlaybackSource Source = new(
        "item", "ms", new Uri("http://fake/Videos/item/stream?static=true&mediaSourceId=ms"),
        new Dictionary<string, string>(), null, TimeSpan.FromMinutes(22),
        [new AudioTrack(1, "ger", null, true), new AudioTrack(2, "jpn", null, false)],
        [new SubtitleTrack(3, "eng", null, false, false, false, null)],
        []);

    private static MediaItem Episode(TimeSpan? resume = null) =>
        new("item", "E1", MediaItemKind.Episode, "series-1", "Show", 1, 1, TimeSpan.FromMinutes(22), resume, false);

    private static MediaItem Movie() =>
        new("item", "Film", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);

    public PlaybackPlannerTests()
    {
        _memory = new TrackMemoryStore(_dir);
        _server.Sources = _ => Source;
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private PlaybackPlanner Planner() => new(_server, _memory, () => _defaults);

    [Fact]
    public void EpisodeUsesSeriesMemory()
    {
        _memory.Set("series-1", new TrackPreference("jpn", SubtitleMode.Full, "eng"));

        var request = Planner().Plan(Episode(), Source, ResumeChoice.Resume);

        Assert.Equal(new TrackSelection(2, 3), request.Tracks);
    }

    [Fact]
    public void MovieIgnoresMemoryAndUsesDefaults()
    {
        _memory.Set("series-1", new TrackPreference("jpn", SubtitleMode.Full, "eng"));
        _defaults = new TrackPreference("ger", SubtitleMode.Full, "eng");

        var request = Planner().Plan(Movie(), Source, ResumeChoice.Resume);

        Assert.Equal(new TrackSelection(1, 3), request.Tracks);
    }

    [Fact]
    public void DefaultsAreReadAtPlanTime()
    {
        var planner = Planner();
        _defaults = new TrackPreference("jpn", SubtitleMode.Off, null);

        Assert.Equal(2, planner.Plan(Movie(), Source, ResumeChoice.Resume).Tracks.AudioIndex);
    }

    [Fact]
    public void ResumeUsesServerPositionAndStartOverUsesZero()
    {
        var item = Episode(TimeSpan.FromMinutes(18) + TimeSpan.FromSeconds(40));

        Assert.Equal(TimeSpan.Parse("00:18:40", CultureInfo.InvariantCulture), Planner().Plan(item, Source, ResumeChoice.Resume).StartPosition);
        Assert.Equal(TimeSpan.Zero, Planner().Plan(item, Source, ResumeChoice.StartOver).StartPosition);
        Assert.Equal(TimeSpan.Zero, Planner().Plan(Episode(null), Source, ResumeChoice.Resume).StartPosition);
    }

    [Fact]
    public async Task PlanAsyncFetchesSourceOnce()
    {
        var request = await Planner().PlanAsync(Episode(), ResumeChoice.Resume, CancellationToken.None);

        Assert.Equal(["GetPlaybackSourcesAsync(item)"], _server.Calls);
        Assert.Same(Source, request.Source);
        Assert.Equal("item", request.Item.Id);
    }

    private static PlaybackSource Version(string id, int height, string? name = null) => Source with
    {
        MediaSourceId = id,
        Version = new MediaVersion(name, height * 16 / 9, height, "hevc", "SDR", null, "mkv"),
    };

    [Fact]
    public async Task PlanAsyncTakesTheFirstVersionWithoutAHint()
    {
        _server.Versions = _ => [Version("4k", 2160), Version("hd", 1080)];

        var request = await Planner().PlanAsync(Episode(), ResumeChoice.Resume, CancellationToken.None);

        Assert.Equal("4k", request.Source.MediaSourceId);
    }

    [Fact]
    public async Task PlanAsyncTakesTheVersionLikeTheHint()
    {
        _server.Versions = _ => [Version("4k", 2160), Version("hd", 1080)];

        var request = await Planner().PlanAsync(Episode(), ResumeChoice.Resume, CancellationToken.None, like: Version("prev", 1080));

        Assert.Equal("hd", request.Source.MediaSourceId);
    }

    [Fact]
    public void KeptPickWinsOverMemoryAndDefaults()
    {
        _memory.Set("series-1", new TrackPreference("ger", SubtitleMode.Off, null));

        var request = Planner().Plan(Episode(), Source, ResumeChoice.Resume, keep: new TrackPreference("jpn", SubtitleMode.Full, "eng"));

        Assert.Equal(new TrackSelection(2, 3), request.Tracks);
    }

    private static PlaybackSource Version(string id, int width, int height, string range, string? name = null) =>
        Source with { MediaSourceId = id, Version = new MediaVersion(name, width, height, "hevc", range, null, "mkv") };

    [Fact]
    public async Task PlanAsyncPlaysThePreferredVersion()
    {
        _server.Versions = _ => [Version("4k", 3840, 2160, "HDR10"), Version("hd", 1920, 1080, "SDR")];
        var preference = new VersionPreference(MaxResolution.FullHd, false);
        var planner = new PlaybackPlanner(_server, _memory, () => _defaults, () => preference);

        Assert.Equal("hd", (await planner.PlanAsync(Movie(), ResumeChoice.Resume, CancellationToken.None)).Source.MediaSourceId);

        preference = VersionPreference.None;
        Assert.Equal("4k", (await planner.PlanAsync(Movie(), ResumeChoice.Resume, CancellationToken.None)).Source.MediaSourceId);
    }

    [Fact]
    public async Task PlanAsyncHintBeatsThePreference()
    {
        _server.Versions = _ => [Version("4k", 3840, 2160, "HDR10", "4K Remux"), Version("hd", 1920, 1080, "SDR")];
        var planner = new PlaybackPlanner(_server, _memory, () => _defaults, () => new VersionPreference(MaxResolution.FullHd, false));

        var request = await planner.PlanAsync(Episode(), ResumeChoice.Resume, CancellationToken.None,
            like: Version("prev", 3840, 2160, "HDR10", "4K Remux"));

        Assert.Equal("4k", request.Source.MediaSourceId);
    }

    [Fact]
    public void PreferredUsesTheCurrentPreference()
    {
        var planner = new PlaybackPlanner(_server, _memory, () => _defaults, () => new VersionPreference(MaxResolution.Any, true));

        Assert.Equal("hd", planner.Preferred([Version("4k", 3840, 2160, "DOVI"), Version("hd", 1920, 1080, "SDR")]).MediaSourceId);
        Assert.Equal("4k", Planner().Preferred([Version("4k", 3840, 2160, "DOVI"), Version("hd", 1920, 1080, "SDR")]).MediaSourceId);
    }
}
