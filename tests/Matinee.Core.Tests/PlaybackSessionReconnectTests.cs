using Matinee.Core.Playback;
using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

/// <summary>A stream that drops mid-file: the session loads it again by itself, then waits to be asked.</summary>
public sealed class PlaybackSessionReconnectTests : PlaybackSessionTestBase
{
    private static readonly TimeSpan LostAt = TimeSpan.FromMinutes(10);
    private const string Ask = nameof(IMediaServer.GetPlaybackSourcesAsync);

    private async Task<PlaybackSession> Play()
    {
        var session = Session();
        await session.StartAsync(Request(Episode()), CancellationToken.None);
        At(LostAt);
        return session;
    }

    private void Drop() => Player.RaiseFailed("The stream stopped before the end.");

    private void ServerDown() => Server.Throws[Ask] = new HttpRequestException("down");

    private int Asked => Count(Ask);

    /// <summary>Passes the waits of a whole round, each one once the try before it is over.</summary>
    private async Task PassTheRound(PlaybackSession session)
    {
        var asked = Asked;
        foreach (var delay in PlaybackSession.RetryDelays.Skip(1))
        {
            Assert.Equal(ReconnectStatus.Trying, session.Reconnect);
            Time.Advance(delay);
            var expected = ++asked;
            await Wait.Until(() => Asked == expected, "the next try");
        }
        await session.PendingReconnect!.WaitAsync(Wait.DefaultTimeout);
    }

    [Fact]
    public async Task ADropCarriesOnWhereItStoppedWithTheSameTracks()
    {
        var session = await Play();
        session.SelectAudio(English);
        session.SelectSubtitle(null);
        string? failure = null;
        session.Failed += m => failure = m;

        Drop();
        await session.PendingReconnect!;

        Assert.Null(session.Reconnect);
        Assert.Null(failure);
        Assert.Equal((LostAt, new TrackSelection(2, null)), (Player.Loads[^1].Start, Player.Loads[^1].Tracks));
        Assert.Equal(2, Count(Playing)); // a restarted server has forgotten the first
        Assert.Equal(0, Count(Stopped));
    }

    [Fact]
    public async Task AVideoPausedWhenItDroppedStaysPaused()
    {
        var session = await Play();
        Player.SetPaused(true);

        Drop();
        await session.PendingReconnect!;

        Assert.True(Player.State.IsPaused);
    }

    [Fact]
    public async Task WhileTheServerIsDownThePictureStaysThenTryAgainStartsANewRound()
    {
        var session = await Play();
        ServerDown();

        Drop();
        await PassTheRound(session);

        Assert.Equal(ReconnectStatus.ServerUnreachable, session.Reconnect);
        Assert.Single(Player.Loads); // a load would have blanked the last picture

        session.TryAgain();
        Assert.Equal(ReconnectStatus.Trying, session.Reconnect);
        Server.Throws.Clear();
        Time.Advance(PlaybackSession.RetryDelays[1]);
        await session.PendingReconnect!.WaitAsync(Wait.DefaultTimeout);
        Assert.Null(session.Reconnect);
        Assert.Equal(LostAt, Player.Loads[^1].Start);
    }

    [Fact]
    public async Task ASilentServerDoesNotHoldATryUp()
    {
        var session = await Play();
        Server.BeforeCall = (member, ct) => member == Ask ? Wait.Forever(ct) : Task.CompletedTask;

        Drop();
        Assert.Equal(1, Asked);
        Server.BeforeCall = null;
        Time.Advance(PlaybackSession.TryTimeout);
        // The wait before the second try starts once the first has ended, on another thread: move the clock until it's over.
        await Wait.Until(() =>
        {
            Time.Advance(TimeSpan.FromSeconds(1));
            return session.PendingReconnect!.IsCompleted;
        }, "the second try");

        Assert.Null(session.Reconnect);
    }

    /// <summary>A file broken at one spot opens and stops there every time: without a limit it would be loaded forever.</summary>
    [Fact]
    public async Task AStreamThatStopsAtTheSameSpotEveryTimeIsGivenUp()
    {
        var session = await Play();
        Player.LoadBehaviour = _ =>
        {
            Player.RaiseFailed("The stream stopped before the end."); // before the load's own caller hears of it
            return Task.CompletedTask;
        };

        Drop();
        await PassTheRound(session);

        Assert.Equal(ReconnectStatus.StreamStopped, session.Reconnect);
        Assert.Equal(1 + PlaybackSession.RetryDelays.Count, Player.Loads.Count);
    }

    [Fact]
    public async Task BufferingWithoutNewDataCountsAsADropButASlowConnectionDoesNot()
    {
        var session = await Play();
        void Buffering(double until) =>
            Player.Emit(Player.State with { IsBuffering = true, BufferedUntil = LostAt + TimeSpan.FromSeconds(until) });
        var almost = PlaybackSession.StallTimeout - TimeSpan.FromSeconds(1);

        Buffering(1);
        Time.Advance(almost);
        Buffering(2); // slow, but it comes
        Time.Advance(almost);
        Assert.Null(session.PendingReconnect);

        Time.Advance(TimeSpan.FromSeconds(1));
        await session.PendingReconnect!;
        Assert.Equal(2, Player.Loads.Count);
    }

    /// <summary>mpv calls a seek that gets no data "seeking", not "buffering".</summary>
    [Fact]
    public async Task ASeekThatGetsNoDataCountsAsADropButOneThatLandsDoesNot()
    {
        var session = await Play();
        Player.Emit(Player.State with { IsSeeking = true });
        Player.Emit(Player.State with { IsSeeking = false });
        Time.Advance(PlaybackSession.StallTimeout);
        Assert.Null(session.PendingReconnect);

        Player.Emit(Player.State with { IsSeeking = true });
        Time.Advance(PlaybackSession.StallTimeout);
        await session.PendingReconnect!;
        Assert.Equal(2, Player.Loads.Count);
    }

    [Theory]
    [InlineData(false)] // waiting between two tries
    [InlineData(true)] // in the middle of one
    public async Task ClosingWhileReconnectingEndsItAtOnce(bool duringATry)
    {
        var session = await Play();
        ServerDown();
        if (duringATry) Server.BeforeCall = (member, ct) => member == Ask ? Wait.Forever(ct) : Task.CompletedTask;
        Drop();

        var stopped = session.StopAsync();

        await session.PendingReconnect!.WaitAsync(Wait.DefaultTimeout); // with the clock standing still
        await stopped;
        Server.BeforeCall = null;
        Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, Asked);
        Assert.Single(Player.Loads);
        Assert.Null(session.Reconnect);
    }

    [Fact]
    public async Task AnotherEpisodeEndsTheReconnecting()
    {
        var session = await Play();
        ServerDown();
        Drop();
        Server.Throws.Clear();

        await session.PlayEpisodeAsync(Episode("ep2", 1, 2), CancellationToken.None);
        await session.PendingReconnect!.WaitAsync(Wait.DefaultTimeout);
        Time.Advance(TimeSpan.FromMinutes(5));

        Assert.Null(session.Reconnect);
        Assert.Equal(["ep1", "ep2"], Player.Loads.Select(l => l.StreamUri.Segments[2].TrimEnd('/')));
    }

    [Fact]
    public async Task AnUndoneSkipStaysUndone()
    {
        Settings = Settings with { AutoSkip = AutoSkipMode.Intro };
        Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, LostAt, LostAt + TimeSpan.FromMinutes(1))];
        var session = await Play();
        session.UndoAutoSkip();
        At(LostAt + TimeSpan.FromSeconds(10));
        var seeks = Player.Seeks.Count;

        Drop();
        await session.PendingReconnect!;
        At(LostAt + TimeSpan.FromSeconds(11));

        Assert.Equal(seeks, Player.Seeks.Count);
    }
}
