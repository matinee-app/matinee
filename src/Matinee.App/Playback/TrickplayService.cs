using System.Collections.Concurrent;
using Matinee.Core.Playback;
using Matinee.Core.Trickplay;

namespace Matinee.App.Playback;

/// <summary>Where preview frames come from: the hidden mpv, or the server's trickplay tiles.</summary>
public interface IFrameSource : IAsyncDisposable
{
    /// <summary>Gets ready to grab (the hidden mpv opens the stream), so the first hover doesn't wait for it. A failure
    /// here means previews can't work for this video.</summary>
    Task OpenAsync(CancellationToken ct);

    Task<VideoFrame> GetAsync(TimeSpan position, CancellationToken ct);
}

/// <summary>
/// Seek-bar previews for one video, as fixed slots (<see cref="PreviewSlots"/>): one thumbnail per slot, made once
/// and never replaced, so hovering anywhere in a slot always shows the same picture. Saved thumbnails come from the
/// store first; the source is opened at once only if some are missing. Then, one grab at a time: the slot under the
/// pointer and its neighbours (unless playback is stalled), the background fill in halving order while playback has
/// room (<see cref="PreviewGate"/>), and one retry of each slot that failed. Once nothing is left to make the source is
/// closed: the hidden mpv holds a lot of memory. Only a failed open turns previews off.
/// </summary>
public sealed class TrickplayService : IAsyncDisposable
{
    private readonly IFrameSource _source;
    private readonly IPlayer _player;
    private readonly Action<Action> _post;
    private readonly IPreviewStore? _store;
    private readonly Func<PlayerState, bool>? _cacheFull;
    private readonly Action<Exception>? _log;
    private readonly Func<VideoFrame, byte[]> _encode;
    private readonly bool _fill;
    private readonly SlotTable _table;
    private readonly ConcurrentDictionary<int, byte[]> _images = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wake = new(0);
    private Task? _loop;
    private int _wakes;
    private int _settledWakes = -1; // how many wakes the loop had seen when it last found nothing to do
    private int _disposed;

    /// <param name="store">Where thumbnails are kept between plays; null keeps them for this play only.</param>
    /// <param name="cacheFull">Whether the player's cache can hold no more (a high-bitrate file may never reach 10 s
    /// ahead); null means never.</param>
    /// <param name="encode">Frame to thumbnail bytes; a JPEG by default.</param>
    /// <param name="fill">False for the server's tiles: only the hovered slot and its neighbours are fetched.</param>
    /// <param name="neighbour">Whether a hover on the first slot also makes the second, one of its neighbours; null
    /// makes both (see <see cref="SlotTable"/>). The server's tiles take only one on the same sheet.</param>
    public TrickplayService(IFrameSource source, PreviewSlots slots, IPlayer player, Action<Action> post,
        IPreviewStore? store = null, Func<PlayerState, bool>? cacheFull = null, Action<Exception>? log = null,
        Func<VideoFrame, byte[]>? encode = null, bool fill = true, Func<int, int, bool>? neighbour = null)
    {
        _source = source;
        Slots = slots;
        _player = player;
        _post = post;
        _store = store;
        _cacheFull = cacheFull;
        _log = log;
        _encode = encode ?? (frame => PreviewJpeg.Encode(frame));
        _fill = fill;
        _table = new SlotTable(slots, neighbour);
        player.StateChanged += OnPlayerState;
    }

    public PreviewSlots Slots { get; }

    /// <summary>A slot's thumbnail is ready (its index). Posted.</summary>
    public event Action<int>? SlotReady;

    /// <summary>Previews can't work for this video (the source wouldn't open). Posted, once.</summary>
    public event Action? Failed;

    public void Start() => _loop ??= Task.Run(() => RunAsync(_cts.Token));

    /// <summary>The loop has ended, or has looked at every hover and player state so far and found nothing to make (tests:
    /// what it hasn't done by now, it won't do).</summary>
    internal bool IsIdle => _loop is { IsCompleted: true } || Volatile.Read(ref _settledWakes) == Volatile.Read(ref _wakes);

    /// <summary>The slot's thumbnail, or null while it isn't made.</summary>
    public byte[]? ImageFor(int slot) => _images.GetValueOrDefault(slot);

    /// <summary>The pointer is over <paramref name="position"/> (null: it left the bar). Its slot, then the slot on
    /// each side, are made next; only the newest hover counts.</summary>
    public void Hover(TimeSpan? position)
    {
        _table.SetHover(position is { } at && Slots.Count > 0 ? Slots.IndexOf(at) : null);
        Wake();
    }

    private void OnPlayerState(PlayerState state) => Wake();

    private void Wake()
    {
        Interlocked.Increment(ref _wakes);
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            if (_store is not null)
                foreach (var (slot, image) in _store.Load())
                {
                    if (slot < 0 || slot >= Slots.Count) continue;
                    _images[slot] = image;
                    _table.MarkReady(slot);
                }
            if (_table.MissingCount == 0) return; // everything came from disk: the stream is never opened

            try
            {
                await _source.OpenAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                _log?.Invoke(e);
                Post(() => Failed?.Invoke());
                return;
            }

            while (!_table.IsFinished)
            {
                ct.ThrowIfCancellationRequested();
                var wakes = Volatile.Read(ref _wakes);
                var state = _player.State;
                var canFill = _fill && PreviewGate.CanFill(state, _cacheFull?.Invoke(state) ?? false, Slots.Duration);
                if (_table.Next(canFill, PreviewGate.CanHover(state)) is not { } slot)
                {
                    Volatile.Write(ref _settledWakes, wakes);
                    await _wake.WaitAsync(ct).ConfigureAwait(false);
                    continue;
                }
                byte[] image;
                try
                {
                    image = _encode(await _source.GetAsync(Slots.Middle(slot), ct).ConfigureAwait(false));
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    _log?.Invoke(e);
                    _table.Completed(slot, succeeded: false);
                    continue;
                }
                _images[slot] = image;
                _store?.Save(slot, image);
                _table.Completed(slot, succeeded: true);
                Post(() => SlotReady?.Invoke(slot));
            }
            await _source.DisposeAsync().ConfigureAwait(false); // DisposeAsync does it again, which is harmless
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested)
        {
        }
    }

    private void Post(Action action) => _post(() =>
    {
        if (Volatile.Read(ref _disposed) == 0) action();
    });

    /// <summary>Stops the loop (a grab in flight is cancelled), then disposes the source. Nothing is posted after this
    /// returns. Idempotent.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _player.StateChanged -= OnPlayerState;
        _cts.Cancel();
        // The source first: disposing it fails a grab in flight, which ends the loop.
        await _source.DisposeAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.WaitAsync(LoopStopTimeout).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or TimeoutException or ObjectDisposedException)
            {
                // A source that ignores cancellation can't hold this up; nothing it returns is posted.
            }
        }
    }

    private static readonly TimeSpan LoopStopTimeout = TimeSpan.FromSeconds(5);
}
