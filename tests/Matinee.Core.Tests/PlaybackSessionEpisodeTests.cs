using Matinee.Core.Playback;

namespace Matinee.Core.Tests;

public sealed class PlaybackSessionEpisodeTests : PlaybackSessionTestBase
{
    private static readonly MediaItem E1 = Episode("ep1", 1, 1);
    private static readonly MediaItem E2 = Episode("ep2", 1, 2);
    private static readonly MediaItem E3 = Episode("ep3", 2, 1);

    public PlaybackSessionEpisodeTests() => Server.Episodes = _ => [E3, E1, E2];

    private async Task<PlaybackSession> Play(MediaItem item)
    {
        var session = Session();
        await session.StartAsync(Request(item), CancellationToken.None);
        return session;
    }

    private async Task EndOfFile(PlaybackSession session)
    {
        At(TimeSpan.FromMinutes(24), TimeSpan.FromMinutes(24));
        Player.RaiseEnded();
        await session.PendingEnd!;
    }

    private IReadOnlyList<string> ReportCalls() =>
        Server.Calls.Where(c => c.StartsWith("ReportPlayback", StringComparison.Ordinal) && !c.StartsWith(Progress, StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task EpisodesRefetchedOnEachStart()
    {
        var session = await Play(E1);
        var watched = E1 with { Played = true };
        Server.Episodes = _ => [E3, watched, E2];

        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        Assert.Equal(2, Count(nameof(IMediaServer.GetEpisodesAsync)));
        Assert.Equal([E3, watched, E2], session.Episodes);
    }

    [Fact]
    public async Task RefetchComesAfterStoppedReport()
    {
        var session = await Play(E1);
        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        var calls = Server.Calls.ToList();
        var stopped = calls.FindIndex(c => c.StartsWith(nameof(IMediaServer.ReportPlaybackStoppedAsync), StringComparison.Ordinal));
        var refetch = calls.FindLastIndex(c => c.StartsWith(nameof(IMediaServer.GetEpisodesAsync), StringComparison.Ordinal));
        Assert.True(stopped >= 0 && refetch > stopped, string.Join("; ", calls));
    }

    [Fact]
    public async Task RefetchFailureKeepsPreviousList()
    {
        var session = await Play(E1);
        Server.Throws[nameof(IMediaServer.GetEpisodesAsync)] = new HttpRequestException("down");

        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        Assert.Equal([E3, E1, E2], session.Episodes);
        Assert.Equal(E3, session.NextEpisode);
    }

    /// <summary>Holds the <paramref name="n"/>th episode fetch (1-based) until the returned source is completed.</summary>
    private TaskCompletionSource HoldEpisodeFetch(int n)
    {
        var hold = new TaskCompletionSource();
        var seen = Count(nameof(IMediaServer.GetEpisodesAsync));
        Server.BeforeCall = (member, _) =>
            member == nameof(IMediaServer.GetEpisodesAsync) && ++seen == n ? hold.Task : Task.CompletedTask;
        return hold;
    }

    [Fact]
    public async Task ListKeptWhileRefetchInFlight()
    {
        var session = await Play(E1);
        var hold = HoldEpisodeFetch(2);
        Server.Episodes = _ => [E1];

        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        Assert.Equal([E3, E1, E2], session.Episodes);
        // The fetch resumes off this thread (ConfigureAwait(false)); wait for the Changed that applies it.
        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Changed += () =>
        {
            if (session.Episodes.Count == 1) applied.TrySetResult();
        };
        hold.SetResult();
        await applied.Task.WaitAsync(Wait.DefaultTimeout);
        Assert.Equal([E1], session.Episodes);
    }

    [Fact]
    public async Task StaleRefetchIsDropped()
    {
        // Runs posts inline, and signals once the held fetch has posted its (stale) result.
        var armed = false;
        var stalePosted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = Session(a =>
        {
            a();
            if (armed) stalePosted.TrySetResult();
        });
        await session.StartAsync(Request(E1), CancellationToken.None);
        var hold = HoldEpisodeFetch(2);
        await session.PlayEpisodeAsync(E2, CancellationToken.None); // its fetch is held
        Server.Episodes = _ => [E2, E3];
        await session.PlayEpisodeAsync(E3, CancellationToken.None); // its fetch returns at once

        Server.Episodes = _ => [E1]; // what the held, older fetch now returns
        armed = true;
        hold.SetResult();
        await stalePosted.Task.WaitAsync(Wait.DefaultTimeout);

        Assert.Equal([E2, E3], session.Episodes);
    }

    [Fact]
    public async Task AutoplayUsesRefetchedList()
    {
        var session = await Play(E1);
        var x = Episode("epX", 1, 3);
        Server.Episodes = _ => [E1, E2, x, E3];
        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        await EndOfFile(session);

        Assert.Equal(x, session.Next!.Episode);
    }

    [Fact]
    public async Task EpisodeListAppliedOnTheSessionThread()
    {
        // Like segments, the list lands through the session's post, not on whatever thread the fetch finished on.
        var posted = new Queue<Action>();
        var session = Session(posted.Enqueue);
        var changes = 0;
        session.Changed += () => changes++;

        await session.StartAsync(Request(E1), CancellationToken.None);
        var before = changes;

        Assert.Empty(session.Episodes);
        while (posted.TryDequeue(out var action)) action();
        Assert.Equal([E3, E1, E2], session.Episodes);
        Assert.True(changes > before);
    }

    [Fact]
    public async Task MovieHasNoEpisodes()
    {
        var session = await Play(Movie());
        Assert.Empty(session.Episodes);
        Assert.Equal(0, Count(nameof(IMediaServer.GetEpisodesAsync)));
    }

    [Fact]
    public async Task NextEpisodeIsKnownMidEpisode()
    {
        var session = await Play(E1);
        Assert.Equal(E2, session.NextEpisode);
    }

    [Fact]
    public async Task NextEpisodeCrossesSeasons()
    {
        var session = await Play(E2);
        Assert.Equal(E3, session.NextEpisode);
    }

    [Fact]
    public async Task NoNextEpisodeForLastOrMovie()
    {
        Assert.Null((await Play(E3)).NextEpisode);
        Assert.Null((await Play(Movie())).NextEpisode);
    }

    [Fact]
    public async Task PlayNextEpisodePlaysItMidEpisode()
    {
        var session = await Play(E1);
        At(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(24));

        await session.PlayNextEpisodeAsync();

        Assert.Equal("ep2", session.Current.Item.Id);
        Assert.Equal(2, Player.Loads.Count);
    }

    private static PlaybackSource Version(string itemId, int height) => Source(itemId) with
    {
        MediaSourceId = $"{itemId}-{height}",
        StreamUri = new Uri($"http://fake/Videos/{itemId}/stream?static=true&mediaSourceId={itemId}-{height}"),
        Version = new MediaVersion(null, height * 16 / 9, height, "hevc", "SDR", null, "mkv"),
    };

    [Fact]
    public async Task NextEpisodePlaysTheVersionLikeTheOnePlaying()
    {
        Server.Versions = id => [Version(id, 2160), Version(id, 1080)];
        var session = Session();
        await session.StartAsync(Request(E1, Version("ep1", 1080)), CancellationToken.None);
        At(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(24));

        await session.PlayNextEpisodeAsync();

        Assert.Equal("ep2-1080", session.Current.Source.MediaSourceId);
        Assert.Contains("mediaSourceId=ep2-1080", Player.Loads[^1].StreamUri.ToString());
        Assert.Equal("ep2-1080", Server.Reports.Last(r => r.ItemId == "ep2").MediaSourceId);
    }

    [Fact]
    public async Task PlayNextEpisodeTwiceLoadsOnce()
    {
        var session = await Play(E1);
        var loaded = new TaskCompletionSource();
        Player.LoadBehaviour = _ => loaded.Task;

        var first = session.PlayNextEpisodeAsync();
        var second = session.PlayNextEpisodeAsync(); // pressed again while the first switch is still loading
        loaded.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(2, Player.Loads.Count);
        Assert.Equal("ep2", session.Current.Item.Id);
    }

    [Fact]
    public async Task PlayNextEpisodeDuringCountdownStopsIt()
    {
        var session = await Play(E1);
        await EndOfFile(session);

        await session.PlayNextEpisodeAsync();
        Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(2, Player.Loads.Count);
        Assert.Null(session.Next);
    }

    [Fact]
    public async Task PlayNextEpisodeOnLastDoesNothing()
    {
        var session = await Play(E3);

        await session.PlayNextEpisodeAsync();

        Assert.Single(Player.Loads);
    }

    [Fact]
    public async Task EndReportsStoppedAtDuration()
    {
        var session = await Play(E1);
        await EndOfFile(session);

        Assert.Equal(1, Count(Stopped));
        Assert.Equal(TimeSpan.FromMinutes(24), Server.Reports.Last(r => r.ItemId == "ep1").Position);
    }

    [Fact]
    public async Task EndOfEpisodeOffersNextWithTenSecondCountdown()
    {
        var session = await Play(E1);
        await EndOfFile(session);

        Assert.Equal(new PlaybackSession.UpNext(E2, TimeSpan.FromSeconds(10)), session.Next);
        Time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(TimeSpan.FromSeconds(7), session.Next?.CountdownLeft);
    }

    [Fact]
    public async Task CountdownExpiryPlaysNextWithUpdatedMemory()
    {
        var session = await Play(E1);
        session.SelectSubtitle(Basic);
        await EndOfFile(session);

        Time.Advance(TimeSpan.FromSeconds(10));
        await session.PendingSwitch!;

        Assert.Equal("ep2", session.Current.Item.Id);
        Assert.Equal(new TrackSelection(1, 4), Player.Loads[^1].Tracks);
        Assert.Null(session.Next);
    }

    [Fact]
    public async Task AutoplayOffOffersNextWithoutCountdown()
    {
        Settings = Settings with { AutoplayNext = false };
        var session = await Play(E1);
        await EndOfFile(session);

        Assert.Equal(new PlaybackSession.UpNext(E2, null), session.Next);
        Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Single(Player.Loads);
    }

    [Fact]
    public async Task LastEpisodeEndRaisesFinished()
    {
        var session = await Play(E3);
        var finished = 0;
        session.Finished += () => finished++;

        await EndOfFile(session);

        Assert.Equal(1, finished);
        Assert.Null(session.Next);
    }

    [Fact]
    public async Task MovieEndRaisesFinished()
    {
        var session = await Play(Movie());
        var finished = 0;
        session.Finished += () => finished++;

        await EndOfFile(session);

        Assert.Equal(1, finished);
    }

    [Fact]
    public async Task CancelUpNextStopsCountdown()
    {
        var session = await Play(E1);
        await EndOfFile(session);

        session.CancelUpNext();
        Time.Advance(TimeSpan.FromSeconds(30));

        Assert.Equal(new PlaybackSession.UpNext(E2, null), session.Next);
        Assert.Single(Player.Loads);
    }

    [Fact]
    public async Task PlayNextNowAndCountdownTogetherLoadNextOnce()
    {
        var session = await Play(E1);
        await EndOfFile(session);
        var loaded = new TaskCompletionSource();
        Player.LoadBehaviour = _ => loaded.Task;

        var now = session.PlayNextNowAsync();
        var again = session.PlayNextNowAsync();
        Time.Advance(TimeSpan.FromSeconds(10));
        loaded.SetResult();
        await Task.WhenAll(now, again);

        Assert.Equal(2, Player.Loads.Count);
        Assert.Equal("ep2", Player.Loads[^1].StreamUri.Segments[2].TrimEnd('/'));
    }

    [Fact]
    public async Task EpisodeJumpReportsStopOnceThenStartsTheOther()
    {
        var session = await Play(E1);

        await session.PlayEpisodeAsync(E3, CancellationToken.None);

        Assert.Equal([$"{Playing}(ep1)", $"{Stopped}(ep1)", $"{Playing}(ep3)"], ReportCalls());
        Assert.Equal("ep3", session.Current.Item.Id);
    }

    [Fact]
    public async Task PlayerFailureReportsStopAndRaisesFailed()
    {
        var session = await Play(E1);
        string? failure = null;
        session.Failed += m => failure = m;

        Player.RaiseFailed("The stream stopped: loading failed");
        await session.PendingEnd!;

        Assert.Equal("Couldn't keep playing Episode 1.", failure);
        Assert.Equal(1, Count(Stopped));
    }

    [Fact]
    public async Task LoadFailureWhenSwitchingRaisesFailed()
    {
        var session = await Play(E1);
        string? failure = null;
        session.Failed += m => failure = m;
        Player.LoadBehaviour = _ => throw new PlayerException("Couldn't open the stream: loading failed");

        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        Assert.Equal("Couldn't open the stream: loading failed", failure);
    }

    [Fact]
    public async Task PlanningFailureWhenSwitchingRaisesFailed()
    {
        var session = await Play(E1);
        string? failure = null;
        session.Failed += m => failure = m;
        Server.Throws[nameof(IMediaServer.GetPlaybackSourcesAsync)] = new HttpRequestException("down");

        await session.PlayEpisodeAsync(E2, CancellationToken.None);

        Assert.Equal("Couldn't start the next episode.", failure);
    }

    [Fact]
    public async Task EpisodeListFailureMeansNoAutoplayButPlaybackContinues()
    {
        Server.Throws[nameof(IMediaServer.GetEpisodesAsync)] = new HttpRequestException("down");
        var session = await Play(E1);
        var finished = 0;
        session.Finished += () => finished++;

        Assert.Empty(session.Episodes);
        Assert.Equal(1, Count(Playing));
        await EndOfFile(session);
        Assert.Equal(1, finished);
    }

    [Fact]
    public async Task CloseDuringEpisodeSwitchLoadsNothing()
    {
        var session = await Play(E1);
        var plan = new TaskCompletionSource();
        Server.BeforeCall = (member, _) => member == nameof(IMediaServer.GetPlaybackSourcesAsync) ? plan.Task : Task.CompletedTask;
        string? failure = null;
        session.Failed += m => failure = m;

        var switching = session.PlayEpisodeAsync(E2, CancellationToken.None);
        await session.StopAsync();
        plan.SetResult();
        await switching;

        Assert.Single(Player.Loads);
        Assert.Null(failure);
    }

    [Fact]
    public async Task CloseDuringSwitchLoadIsQuiet()
    {
        var session = await Play(E1);
        var load = new TaskCompletionSource();
        Player.LoadBehaviour = _ => load.Task;
        string? failure = null;
        session.Failed += m => failure = m;

        var switching = session.PlayEpisodeAsync(E2, CancellationToken.None);
        await session.StopAsync();
        load.SetCanceled();
        await switching;

        Assert.Null(failure);
    }

    [Fact]
    public async Task SeekBackDuringTheEndReportCancelsAutoplay()
    {
        var session = await Play(E1);
        var stopped = new TaskCompletionSource();
        Server.BeforeCall = (member, _) => member == Stopped ? stopped.Task : Task.CompletedTask;

        At(TimeSpan.FromMinutes(24), TimeSpan.FromMinutes(24));
        Player.RaiseEnded();
        At(TimeSpan.FromSeconds(60)); // seeked back while the end is still being reported
        stopped.SetResult();
        await session.PendingEnd!;

        Assert.Null(session.Next);
        Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Single(Player.Loads);
    }

    [Fact]
    public async Task QueuedCountdownTickAfterPlayNowDoesNothing()
    {
        var queued = new List<Action>();
        var session = Session(queued.Add);
        await session.StartAsync(Request(E1), CancellationToken.None);
        await EndOfFile(session);

        Time.Advance(TimeSpan.FromSeconds(10)); // every tick, the last one included, is queued and not yet run
        await session.PlayNextNowAsync();
        Assert.Equal(2, Player.Loads.Count);

        foreach (var action in queued.ToList()) action();
        if (session.PendingSwitch is { } pending) await pending;
        Assert.Equal(2, Player.Loads.Count);
    }

    [Fact]
    public async Task StopDuringEndOfFileReportCancelsUpNext()
    {
        var session = await Play(E1);
        var stopped = new TaskCompletionSource();
        Server.BeforeCall = (member, _) => member == Stopped ? stopped.Task : Task.CompletedTask;

        At(TimeSpan.FromMinutes(24), TimeSpan.FromMinutes(24));
        Player.RaiseEnded();
        var stop = session.StopAsync();
        stopped.SetResult();
        await session.PendingEnd!;
        await stop;

        Assert.Null(session.Next);
        Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Single(Player.Loads);
    }

    [Fact]
    public async Task EpisodePickDuringEndOfFileReportDoesNotArmCountdown()
    {
        var session = await Play(E1);
        var stopped = new TaskCompletionSource();
        Server.BeforeCall = (member, _) => member == Stopped ? stopped.Task : Task.CompletedTask;

        At(TimeSpan.FromMinutes(24), TimeSpan.FromMinutes(24));
        Player.RaiseEnded();
        var pick = session.PlayEpisodeAsync(E3, CancellationToken.None);
        Server.BeforeCall = null;
        stopped.SetResult();
        await session.PendingEnd!;
        await pick;

        Assert.Equal("ep3", session.Current.Item.Id);
        Assert.Null(session.Next);
        Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(2, Player.Loads.Count);
        Assert.Equal("ep3", session.Current.Item.Id);
    }

    [Fact]
    public async Task FailureAfterStopRaisesNothing()
    {
        var session = await Play(E1);
        string? failure = null;
        session.Failed += m => failure = m;
        await session.StopAsync();

        Player.RaiseFailed("The stream stopped before the end.");
        await session.PendingEnd!;

        Assert.Null(failure);
    }

    [Fact]
    public async Task SeekingBackFromEndScreenCancelsUpNextAndResumesReporting()
    {
        var session = await Play(E1);
        await EndOfFile(session);
        Assert.NotNull(session.Next);

        At(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(24));

        Assert.Null(session.Next);
        Time.Advance(TimeSpan.FromSeconds(30));
        Assert.Single(Player.Loads);
        Assert.Equal(2, Server.Calls.Count(c => c == $"{Playing}(ep1)"));
    }

    [Fact]
    public async Task EndScreenIgnoresPositionsAtTheEnd()
    {
        var session = await Play(E1);
        await EndOfFile(session);

        At(TimeSpan.FromMinutes(24) - TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(24));

        Assert.NotNull(session.Next);
    }
}
