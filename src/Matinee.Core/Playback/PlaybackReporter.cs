namespace Matinee.Core.Playback;

/// <summary>
/// Tells the server what's playing, so resume positions and watched status match the web UI: Playing once loaded,
/// Progress every 10 s (and at once on pause, unpause or a track change), Stopped once at the end. Reports go out one
/// at a time in order; a failed one never interrupts playback. The first of a run of failures
/// is handed to <c>onError</c>: an outage would otherwise repeat itself every few seconds.
/// </summary>
public sealed class PlaybackReporter(IMediaServer server, TimeProvider time, Action<Exception>? onError = null)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

    private readonly Lock _gate = new();
    private Task _tail = Task.CompletedTask;
    private Func<PlaybackReport>? _snapshot;
    private ITimer? _timer;
    private Task? _stop;
    private bool _failing; // only touched by the reports, which run one after another

    /// <summary>Queues Playing now, then Progress every <see cref="Interval"/>.</summary>
    public void Start(Func<PlaybackReport> snapshot)
    {
        lock (_gate)
        {
            if (_snapshot is not null || _stop is not null) return;
            _snapshot = snapshot;
            Enqueue(server.ReportPlaybackStartAsync, snapshot());
            _timer = time.CreateTimer(_ => Tick(), null, Interval, Interval);
        }
    }

    /// <summary>Queues Progress now and restarts the interval.</summary>
    public void ReportNow()
    {
        lock (_gate)
        {
            if (_snapshot is null || _stop is not null) return;
            Enqueue(server.ReportPlaybackProgressAsync, _snapshot());
            _timer?.Change(Interval, Interval);
        }
    }

    /// <summary>Queues Playing again: the stream came back after a drop, and a server that restarted has forgotten it.</summary>
    public void ReportStartAgain()
    {
        lock (_gate)
        {
            if (_snapshot is null || _stop is not null) return;
            Enqueue(server.ReportPlaybackStartAsync, _snapshot());
            _timer?.Change(Interval, Interval);
        }
    }

    private void Tick()
    {
        lock (_gate)
        {
            if (_snapshot is null || _stop is not null) return;
            Enqueue(server.ReportPlaybackProgressAsync, _snapshot());
        }
    }

    /// <summary>Stops the timer and queues Stopped (with <paramref name="final"/>, or the current snapshot). Waits at most
    /// <see cref="StopTimeout"/> for the queue to drain. Later calls return the same task.</summary>
    public Task StopAsync(PlaybackReport? final = null)
    {
        lock (_gate)
        {
            if (_stop is not null) return _stop;
            _timer?.Dispose();
            _timer = null;
            if (_snapshot is null) return _stop = Task.CompletedTask;
            Enqueue(server.ReportPlaybackStoppedAsync, final ?? _snapshot());
            return _stop = DrainAsync(_tail);
        }
    }

    private async Task DrainAsync(Task tail)
    {
        try
        {
            await tail.WaitAsync(StopTimeout, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The server didn't answer in time; leaving matters more than the report.
        }
    }

    // Under _gate. The report is captured now; it's sent once everything before it has finished.
    private void Enqueue(Func<PlaybackReport, CancellationToken, Task> send, PlaybackReport report)
    {
        var previous = _tail;
        _tail = SendAfterAsync(previous, send, report);
    }

    private async Task SendAfterAsync(Task previous, Func<PlaybackReport, CancellationToken, Task> send, PlaybackReport report)
    {
        await previous.ConfigureAwait(false);
        try
        {
            await send(report, CancellationToken.None).ConfigureAwait(false);
            _failing = false;
        }
        catch (Exception e)
        {
            if (!_failing) onError?.Invoke(e);
            _failing = true;
        }
    }
}
