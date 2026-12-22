namespace Matinee.Core.Playback;

/// <summary>What became of a stream that stopped mid-file.</summary>
public enum ReconnectStatus
{
    /// <summary>Trying by itself.</summary>
    Trying,

    /// <summary>Gave up: the server doesn't answer.</summary>
    ServerUnreachable,

    /// <summary>Gave up: the server answers, but the stream doesn't open or stops again at once.</summary>
    StreamStopped,
}

/// <summary>Carries on after a dropped connection. mpv gives up on one at once, plays out its cache and stops, or waits on a
/// silent one, so the session loads the same file again where it stopped: a few tries by itself, then only when asked.</summary>
public sealed partial class PlaybackSession
{
    /// <summary>The wait before each try of a round.</summary>
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
        [TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(15)];

    /// <summary>The longest one try takes.</summary>
    public static readonly TimeSpan TryTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Buffering (or seeking) this long without any new data counts as a dropped connection.</summary>
    public static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(20);

    // Stopping again this close to where it resumed carries the round on. A file that is broken there would otherwise be
    // loaded again and again, without end.
    private static readonly TimeSpan Recovered = TimeSpan.FromSeconds(5);

    private CancellationTokenSource? _retrying;
    private int _tries;
    private TimeSpan _lostAt;
    private bool _pausedWhenLost;
    private bool _stoppedAgain;
    private ITimer? _stall;
    private TimeSpan? _stalledAt;

    /// <summary>Null while playback runs normally.</summary>
    public ReconnectStatus? Reconnect { get; private set; }

    /// <summary>Playback carries on after a drop. The player starts a loaded file without delays: they are the caller's to
    /// set again.</summary>
    public event Action? Reconnected;

    /// <summary>The last round of tries (tests await it).</summary>
    public Task? PendingReconnect { get; private set; }

    /// <summary>Another round, once the session gave up.</summary>
    public void TryAgain()
    {
        if (_stopped || _switching || Reconnect is null or ReconnectStatus.Trying) return;
        _tries = 0;
        StartRound();
    }

    private void OnConnectionLost()
    {
        if (Reconnect is ReconnectStatus.Trying) _stoppedAgain = true; // the round goes on once its load is done
        if (_stopped || _switching || _ended || _reporter is null || Reconnect is not null) return;
        var state = _player.State;
        if ((state.Position - _lostAt).Duration() > Recovered) _tries = 0;
        _lostAt = state.Position;
        _pausedWhenLost = state.IsPaused;
        StartRound();
    }

    private void StartRound()
    {
        ForgetStall();
        _retrying?.Dispose();
        _retrying = new CancellationTokenSource();
        Reconnect = ReconnectStatus.Trying;
        Changed?.Invoke();
        PendingReconnect = RetryAsync(_retrying.Token);
    }

    /// <summary>Closing, or playing something else: no try is left running.</summary>
    private void StopReconnecting()
    {
        ForgetStall();
        _retrying?.Cancel();
        Reconnect = null;
        _tries = 0;
        _lostAt = TimeSpan.Zero;
    }

    private async Task RetryAsync(CancellationToken ct)
    {
        var result = ReconnectStatus.StreamStopped;
        try
        {
            while (_tries < RetryDelays.Count)
            {
                var delay = RetryDelays[_tries++];
                if (delay > TimeSpan.Zero) await Task.Delay(delay, _time, ct);
                if (await TryAsync(ct) is not { } failure)
                {
                    Resume();
                    return;
                }
                result = failure;
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return; // closed, or something else plays
        }
        Reconnect = result;
        Changed?.Invoke();
    }

    /// <summary>Null when the stream plays again. The server is asked first: a load takes the last picture away, so it has to
    /// be likely to work.</summary>
    private async Task<ReconnectStatus?> TryAsync(CancellationToken ct)
    {
        using var limit = new CancellationTokenSource(TryTimeout, _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        try
        {
            await _server.GetPlaybackSourcesAsync(Current.Item.Id, both.Token);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return ReconnectStatus.ServerUnreachable;
        }
        ct.ThrowIfCancellationRequested();
        var media = PlayerMedia.From(Current with { Tracks = Tracks, StartPosition = _lostAt });
        _stoppedAgain = false;
        try
        {
            await _player.LoadAsync(media, both.Token);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return ReconnectStatus.StreamStopped;
        }
        ct.ThrowIfCancellationRequested();
        if (_stoppedAgain) return ReconnectStatus.StreamStopped;
        // Picked while it loaded.
        if (Tracks.AudioIndex != media.Tracks.AudioIndex) _player.SelectAudio(Tracks.AudioIndex);
        if (Tracks.SubtitleIndex != media.Tracks.SubtitleIndex) _player.SelectSubtitle(Tracks.SubtitleIndex);
        return null;
    }

    private void Resume()
    {
        if (_pausedWhenLost) _player.SetPaused(true);
        _lastPaused = _player.State.IsPaused;
        Reconnect = null;
        _reporter?.ReportStartAgain();
        Reconnected?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>A silent connection fails nothing for a minute: buffering, or a seek, without any new data is the sign.</summary>
    private void WatchForStall(PlayerState state)
    {
        if (!(state.IsBuffering || state.IsSeeking) || _ended || _stopped)
        {
            ForgetStall();
            return;
        }
        if (_stall is not null && state.BufferedUntil == _stalledAt) return;
        ForgetStall();
        _stalledAt = state.BufferedUntil;
        ITimer? timer = null;
        _stall = timer = _time.CreateTimer(_ => Post(() =>
        {
            if (timer is not null && _stall == timer) OnConnectionLost();
        }), null, StallTimeout, Timeout.InfiniteTimeSpan);
    }

    private void ForgetStall()
    {
        _stall?.Dispose();
        _stall = null;
    }
}
