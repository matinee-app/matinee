using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.Core.Tests;

/// <summary>Shared setup for the session tests: a fake player and server, a temp-dir track memory, fake time.</summary>
public abstract class PlaybackSessionTestBase : IAsyncDisposable
{
    protected const string Playing = nameof(IMediaServer.ReportPlaybackStartAsync);
    protected const string Progress = nameof(IMediaServer.ReportPlaybackProgressAsync);
    protected const string Stopped = nameof(IMediaServer.ReportPlaybackStoppedAsync);

    protected readonly string DataDirectory = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    protected readonly FakeMediaServer Server = new();
    protected readonly FakePlayer Player = new();
    protected readonly FakeTimeProvider Time = new();
    protected readonly TrackMemoryStore Memory;
    protected AppSettings Settings = AppSettings.Default;

    protected static readonly SubtitleTrack Stylized = new(3, "eng", "Stylized", false, false, false, null, "Stylized");
    protected static readonly SubtitleTrack Basic = new(4, "eng", "Basic", false, false, false, null, "Basic");
    protected static readonly AudioTrack Japanese = new(1, "jpn", null, true);
    protected static readonly AudioTrack English = new(2, "eng", null, false);

    protected PlaybackSessionTestBase()
    {
        Memory = new TrackMemoryStore(DataDirectory);
        Server.Sources = id => Source(id);
    }

    public async ValueTask DisposeAsync()
    {
        // A track pick is saved in the background. Saves run one at a time, so a session's last one ends after the others.
        foreach (var session in _sessions)
            if (session.PendingSave is { } save) await save;
        if (Directory.Exists(DataDirectory)) Directory.Delete(DataDirectory, recursive: true);
        GC.SuppressFinalize(this);
    }

    protected static PlaybackSource Source(string itemId, TimeSpan? duration = null, IReadOnlyList<Chapter>? chapters = null) => new(
        itemId, "ms-" + itemId, new Uri($"http://fake/Videos/{itemId}/stream?static=true&mediaSourceId=ms-{itemId}"),
        new Dictionary<string, string> { ["Authorization"] = "MediaBrowser Token=\"t\"" }, null, duration ?? TimeSpan.FromMinutes(24),
        [Japanese, English], [Stylized, Basic], chapters ?? []);

    protected static MediaItem Episode(string id = "ep1", int season = 1, int episode = 1, TimeSpan? resume = null) =>
        new(id, $"Episode {episode}", MediaItemKind.Episode, "series-1", "Show", season, episode, TimeSpan.FromMinutes(24), resume, false);

    protected static MediaItem Movie() =>
        new("movie", "Film", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);

    protected PlaybackPlanner Planner() => new(Server, Memory, () => Settings.DefaultTracks);

    private readonly List<PlaybackSession> _sessions = [];

    /// <param name="post">The session's post to the UI thread; inline by default.</param>
    protected PlaybackSession Session(Action<Action>? post = null)
    {
        var session = new PlaybackSession(Player, Server, Planner(), Memory, () => Settings, Time, post ?? (a => a()));
        _sessions.Add(session);
        return session;
    }

    protected static PlayRequest Request(MediaItem item, PlaybackSource? source = null, TrackSelection? tracks = null, TimeSpan start = default) =>
        new(item, source ?? Source(item.Id), tracks ?? new TrackSelection(1, 3), start);

    protected int Count(string member) => Server.Calls.Count(c => c.StartsWith(member + "(", StringComparison.Ordinal));

    protected void At(TimeSpan position, TimeSpan? duration = null) =>
        Player.Emit(Player.State with { Position = position, Duration = duration ?? Player.State.Duration ?? TimeSpan.FromMinutes(24) });
}

public sealed class PlaybackSessionTests : PlaybackSessionTestBase
{
    [Fact]
    public async Task PlayingIsReportedBeforeSegmentsArrive()
    {
        // A slow segments fetch (the Pi, busy) mustn't hold up the start report.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Server.BeforeCall = (member, _) => member == nameof(IMediaServer.GetSegmentsAsync) ? release.Task : Task.CompletedTask;
        Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(100))];
        var session = Session();
        // The segments resolve on the fetch's thread (this session posts inline): wait for the Changed that announces
        // them, rather than polling Segments and then reading a counter that thread may not have bumped yet.
        var announced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await session.StartAsync(Request(Episode()), CancellationToken.None).WaitAsync(Wait.DefaultTimeout);
        session.Changed += () =>
        {
            if (session.Segments.Count > 0) announced.TrySetResult();
        };

        Assert.Equal(1, Count(Playing));
        Assert.Empty(session.Segments);

        release.SetResult();
        await announced.Task.WaitAsync(Wait.DefaultTimeout);
        Assert.Equal([new SkipSegment(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(100))], session.Segments);
    }

    [Fact]
    public async Task StartLoadsStreamHeadersTracksAndStartPosition()
    {
        var request = Request(Episode(), start: TimeSpan.FromMinutes(3));

        await Session().StartAsync(request, CancellationToken.None);

        var media = Assert.Single(Player.Loads);
        Assert.Equal(request.Source.StreamUri, media.StreamUri);
        Assert.Equal("MediaBrowser Token=\"t\"", media.Headers["Authorization"]);
        Assert.Equal(new TrackSelection(1, 3), media.Tracks);
        Assert.Equal(TimeSpan.FromMinutes(3), media.Start);
        Assert.Equal([Stylized, Basic], media.Subtitles);
    }

    [Fact]
    public async Task StartReportsPlayingAfterLoad()
    {
        var loaded = new TaskCompletionSource();
        Player.LoadBehaviour = _ => loaded.Task;

        var start = Session().StartAsync(Request(Episode()), CancellationToken.None);
        Assert.Equal(0, Count(Playing));

        loaded.SetResult();
        await start;
        Assert.Equal(1, Count(Playing));
    }

    [Fact]
    public async Task ServerSegmentsAreUsed()
    {
        Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(100))];
        var session = Session();

        await session.StartAsync(Request(Episode()), CancellationToken.None);
        At(TimeSpan.FromSeconds(1));

        Assert.Equal([new SkipSegment(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(100))], session.Segments);
    }

    [Fact]
    public async Task ZeroRuntimeStillGetsSegmentsFromPlayerDuration()
    {
        var source = Source("ep1", TimeSpan.Zero, [new Chapter("Intro", TimeSpan.Zero), new Chapter("Episode", TimeSpan.FromSeconds(90))]);
        var session = Session();

        await session.StartAsync(Request(Episode(), source), CancellationToken.None);
        Assert.Empty(session.Segments);
        At(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1400));

        Assert.Equal([new SkipSegment(SegmentKind.Intro, TimeSpan.Zero, TimeSpan.FromSeconds(90))], session.Segments);
    }

    [Fact]
    public async Task SegmentFetchFailureFallsBackToChapters()
    {
        Server.Throws[nameof(IMediaServer.GetSegmentsAsync)] = new HttpRequestException("down");
        var source = Source("ep1", chapters: [new Chapter("Opening", TimeSpan.Zero), new Chapter("Part A", TimeSpan.FromSeconds(85))]);
        var session = Session();

        await session.StartAsync(Request(Episode(), source), CancellationToken.None);
        At(TimeSpan.FromSeconds(1));

        Assert.Equal([new SkipSegment(SegmentKind.Intro, TimeSpan.Zero, TimeSpan.FromSeconds(85))], session.Segments);
    }

    [Fact]
    public async Task ActiveSegmentFollowsPosition()
    {
        Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(90))];
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);
        var changes = 0;
        session.Changed += () => changes++;

        At(TimeSpan.FromSeconds(5));
        Assert.Null(session.ActiveSegment);
        At(TimeSpan.FromSeconds(30));
        Assert.Equal(SegmentKind.Intro, session.ActiveSegment?.Kind);
        var afterEntering = changes;
        At(TimeSpan.FromSeconds(31));
        Assert.Equal(afterEntering, changes);
        At(TimeSpan.FromSeconds(95));
        Assert.Null(session.ActiveSegment);
        Assert.Equal(afterEntering + 1, changes);
    }

    [Fact]
    public async Task SkipSeeksToSegmentEnd()
    {
        Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(90))];
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);
        At(TimeSpan.FromSeconds(30));

        session.Skip();

        Assert.Equal([TimeSpan.FromSeconds(90)], Player.Seeks);
    }

    private static readonly SkipSegment Intro = new(SegmentKind.Intro, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(90));
    private static readonly SkipSegment Outro = new(SegmentKind.Outro, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(22));

    private async Task<(PlaybackSession Session, List<SkipSegment> Skipped)> AutoSkipping(AutoSkipMode mode)
    {
        Settings = Settings with { AutoSkip = mode };
        Server.Segments = _ => [Intro, Outro];
        var session = Session();
        var skipped = new List<SkipSegment>();
        session.AutoSkipped += skipped.Add;
        await session.StartAsync(Request(Episode()), CancellationToken.None);
        return (session, skipped);
    }

    [Fact]
    public async Task AutoSkipOffOnlyOffersTheButton()
    {
        var (session, skipped) = await AutoSkipping(AutoSkipMode.Off);
        At(TimeSpan.FromSeconds(30));

        Assert.Empty(Player.Seeks);
        Assert.Empty(skipped);
        Assert.Equal(Intro, session.ActiveSegment);
    }

    [Fact]
    public async Task AutoSkipIntroSkipsIntrosOnly()
    {
        var (_, skipped) = await AutoSkipping(AutoSkipMode.Intro);

        At(TimeSpan.FromSeconds(11));
        Assert.Equal([TimeSpan.FromSeconds(90)], Player.Seeks);
        Assert.Equal([Intro], skipped);

        At(TimeSpan.FromMinutes(21));
        Assert.Single(Player.Seeks);
    }

    [Fact]
    public async Task AutoSkipIntroAndCreditsSkipsBoth()
    {
        var (_, skipped) = await AutoSkipping(AutoSkipMode.IntroAndCredits);

        At(TimeSpan.FromSeconds(11));
        At(TimeSpan.FromSeconds(91));
        At(TimeSpan.FromMinutes(20));

        Assert.Equal([TimeSpan.FromSeconds(90), TimeSpan.FromMinutes(22)], Player.Seeks);
        Assert.Equal([Intro, Outro], skipped);
    }

    [Fact]
    public async Task AutoSkipHappensOncePerSegment()
    {
        var (session, skipped) = await AutoSkipping(AutoSkipMode.Intro);
        At(TimeSpan.FromSeconds(11));
        At(TimeSpan.FromSeconds(12)); // the seek hasn't landed yet
        At(TimeSpan.FromSeconds(91));
        At(TimeSpan.FromSeconds(40)); // the user seeks back into it

        Assert.Single(Player.Seeks);
        Assert.Single(skipped);
        Assert.Equal(Intro, session.ActiveSegment); // the button instead
    }

    [Fact]
    public async Task UndoAutoSkipGoesBackToTheSegmentStart()
    {
        var (session, _) = await AutoSkipping(AutoSkipMode.Intro);
        At(TimeSpan.FromSeconds(11));

        session.UndoAutoSkip();
        At(Player.State.Position);

        Assert.Equal([TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(10)], Player.Seeks);
        Assert.Equal(Intro, session.ActiveSegment);

        session.UndoAutoSkip(); // only once
        Assert.Equal(2, Player.Seeks.Count);
    }

    [Fact]
    public async Task AUserSeekIntoASegmentIsNotAutoSkipped()
    {
        var (session, skipped) = await AutoSkipping(AutoSkipMode.IntroAndCredits);
        At(TimeSpan.FromSeconds(5));

        session.Seek(TimeSpan.FromMinutes(21));
        At(TimeSpan.FromSeconds(5)); // the seek hasn't landed yet
        At(TimeSpan.FromMinutes(21));
        At(TimeSpan.FromMinutes(21.5));

        Assert.Equal([TimeSpan.FromMinutes(21)], Player.Seeks);
        Assert.Empty(skipped);
        Assert.Equal(Outro, session.ActiveSegment); // the button instead
    }

    [Fact]
    public async Task AUserSeekIntoASegmentBeforeSegmentsResolveIsNotAutoSkipped()
    {
        Settings = Settings with { AutoSkip = AutoSkipMode.Intro };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Server.BeforeCall = (member, _) => member == nameof(IMediaServer.GetSegmentsAsync) ? release.Task : Task.CompletedTask;
        Server.Segments = _ => [Intro, Outro];
        var session = Session();
        var skipped = new List<SkipSegment>();
        // The segments resolve on the fetch's thread (this session posts inline): wait for what that does with them.
        var resolved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.AutoSkipped += s =>
        {
            skipped.Add(s);
            resolved.TrySetResult();
        };
        await session.StartAsync(Request(Episode()), CancellationToken.None).WaitAsync(Wait.DefaultTimeout);
        session.Changed += () =>
        {
            if (session.ActiveSegment is not null) resolved.TrySetResult();
        };

        session.Seek(TimeSpan.FromSeconds(30));
        At(TimeSpan.FromSeconds(30));
        release.SetResult();
        await resolved.Task.WaitAsync(Wait.DefaultTimeout);
        At(TimeSpan.FromSeconds(31));

        Assert.Empty(skipped);
        Assert.Equal(Intro, session.ActiveSegment);
    }

    [Fact]
    public async Task PlayingIntoASegmentAfterAUserSeekStillAutoSkips()
    {
        var (session, skipped) = await AutoSkipping(AutoSkipMode.IntroAndCredits);

        session.Seek(TimeSpan.FromSeconds(30));
        At(TimeSpan.FromSeconds(30));
        At(TimeSpan.FromSeconds(91)); // played out of the intro
        At(TimeSpan.FromMinutes(20)); // and on into the credits

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(22)], Player.Seeks);
        Assert.Equal([Outro], skipped);
    }

    [Fact]
    public async Task PlayingBackIntoASegmentTheUserSeekedOutOfAutoSkips()
    {
        var (session, skipped) = await AutoSkipping(AutoSkipMode.Intro);

        session.Seek(TimeSpan.FromSeconds(30));
        At(TimeSpan.FromSeconds(30));
        session.Seek(TimeSpan.FromSeconds(2));
        At(TimeSpan.FromSeconds(2));
        At(TimeSpan.FromSeconds(10));

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(90)], Player.Seeks);
        Assert.Equal([Intro], skipped);
    }

    [Fact]
    public async Task AutoSkipStartsOverForTheNextItem()
    {
        var (session, skipped) = await AutoSkipping(AutoSkipMode.Intro);
        At(TimeSpan.FromSeconds(11));

        await session.StartAsync(Request(Episode("ep2", episode: 2)), CancellationToken.None);
        At(TimeSpan.FromSeconds(11));

        Assert.Equal(2, skipped.Count);
    }

    [Fact]
    public async Task SubtitleSwitchUpdatesSeriesMemoryWithTitle()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);

        session.SelectSubtitle(Basic);

        Assert.Equal(4, Player.SelectedSubtitle);
        Assert.Equal(new TrackSelection(1, 4), session.Tracks);
        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Full, "eng", "Basic"), Memory.Get("series-1"));
        await session.PendingSave!;
        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Full, "eng", "Basic"), new TrackMemoryStore(DataDirectory).Get("series-1"));
    }

    [Fact]
    public async Task SubtitleOffKeepsLanguageInMemory()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);

        session.SelectSubtitle(null);

        Assert.Null(Player.SelectedSubtitle);
        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Off, null, null), Memory.Get("series-1"));
    }

    [Fact]
    public async Task SubtitleOffAfterAPickKeepsThatLanguageAndTitle()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);

        session.SelectSubtitle(Basic);
        session.SelectSubtitle(null);

        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Off, "eng", "Basic"), Memory.Get("series-1"));
    }

    [Fact]
    public async Task AudioSwitchKeepsSubtitlePreference()
    {
        var session = Session();
        await session.StartAsync(Request(Episode(), tracks: new TrackSelection(1, 4)), CancellationToken.None);

        session.SelectAudio(English);

        Assert.Equal(2, Player.SelectedAudio);
        Assert.Equal(new TrackPreference("eng", SubtitleMode.Full, "eng", "Basic"), Memory.Get("series-1"));
    }

    [Fact]
    public async Task MovieTrackSwitchDoesNotTouchMemory()
    {
        var session = Session();
        await session.StartAsync(Request(Movie()), CancellationToken.None);

        session.SelectSubtitle(Basic);
        session.SelectAudio(English);

        Assert.Equal(new TrackSelection(2, 4), session.Tracks);
        Assert.Null(Memory.Get("series-1"));
        Assert.Null(session.PendingSave);
    }

    [Fact]
    public async Task TrackSwitchReportsProgressWithNewIndexes()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);

        session.SelectSubtitle(null);

        Assert.Equal(1, Count(Progress));
        Assert.Null(Server.Reports[^1].SubtitleIndex);
        Assert.Equal(1, Server.Reports[^1].AudioIndex);
    }

    [Fact]
    public async Task PauseChangeReportsImmediately()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);

        Player.SetPaused(true);

        Assert.Equal(1, Count(Progress));
        Assert.True(Server.Reports[^1].IsPaused);
        At(TimeSpan.FromSeconds(3));
        Assert.Equal(1, Count(Progress));
    }

    [Fact]
    public async Task StopReportsStoppedOnceAtCurrentPosition()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);
        At(TimeSpan.FromMinutes(7));

        await session.StopAsync();
        await session.StopAsync();

        Assert.Equal(1, Count(Stopped));
        Assert.Equal(TimeSpan.FromMinutes(7), Server.Reports[^1].Position);
    }

    [Fact]
    public async Task SegmentsUseConfiguredKeywords()
    {
        var source = Source("ep1", chapters: [new Chapter("Prologue", TimeSpan.Zero), new Chapter("Part A", TimeSpan.FromSeconds(60))]);
        var withDefaults = Session();
        await withDefaults.StartAsync(Request(Episode(), source), CancellationToken.None);
        Assert.Empty(withDefaults.Segments);

        Settings = Settings with { IntroKeywords = ["prologue"] };
        var configured = Session();
        await configured.StartAsync(Request(Episode(), source), CancellationToken.None);
        Assert.Equal([new SkipSegment(SegmentKind.Intro, TimeSpan.Zero, TimeSpan.FromSeconds(60))], configured.Segments);
    }
}
