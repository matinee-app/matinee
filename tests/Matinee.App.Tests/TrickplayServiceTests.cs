using System.Collections.Concurrent;
using Matinee.App.Playback;
using Matinee.Core.Playback;
using Matinee.Core.Trickplay;
using Matinee.Tests.Fakes;

namespace Matinee.App.Tests;

public sealed class TrickplayServiceTests : IAsyncDisposable
{
    private static readonly PreviewSlots Episode = new(TimeSpan.FromMinutes(24), TimeSpan.FromSeconds(10)); // 144 slots
    private static readonly PlayerState Healthy = PlayerState.Initial with { IsPaused = false, BufferedAhead = TimeSpan.FromSeconds(60) };
    private static readonly PlayerState LowBuffer = Healthy with { BufferedAhead = TimeSpan.FromSeconds(5) };
    private readonly FakePlayer _player = new();
    private readonly FakeSource _source = new();
    private readonly FakeStore _store = new();
    private readonly ConcurrentQueue<int> _ready = new();
    private int _failures;
    private TrickplayService? _service;

    public async ValueTask DisposeAsync()
    {
        if (_service is not null) await _service.DisposeAsync();
    }

    /// <summary>Answers each grab when the test says so, or at once when <see cref="Auto"/>; optionally fails some.</summary>
    private sealed class FakeSource : IFrameSource
    {
        private readonly ConcurrentDictionary<TimeSpan, TaskCompletionSource<VideoFrame>> _pending = new();
        public ConcurrentQueue<TimeSpan> Requests { get; } = new();
        public int Opens;
        public Exception? OpenFails { get; set; }
        public Func<TimeSpan, bool> Fails { get; set; } = _ => false;
        public bool Auto { get; set; }
        public bool Disposed { get; private set; }

        public Task OpenAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Opens);
            return OpenFails is null ? Task.CompletedTask : Task.FromException(OpenFails);
        }

        public Task<VideoFrame> GetAsync(TimeSpan position, CancellationToken ct)
        {
            Requests.Enqueue(position);
            if (Fails(position)) return Task.FromException<VideoFrame>(new InvalidOperationException("no frame"));
            if (Auto) return Task.FromResult(Frame(position));
            var tcs = _pending.GetOrAdd(position, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        }

        public void Complete(TimeSpan position) => _pending[position].TrySetResult(Frame(position));

        private static VideoFrame Frame(TimeSpan position) => new(position, 4, 2, 16, new byte[32]);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeStore : IPreviewStore
    {
        public Dictionary<int, byte[]> Saved { get; } = [];
        public ConcurrentQueue<int> Saves { get; } = new();

        public IReadOnlyDictionary<int, byte[]> Load()
        {
            lock (Saved) return new Dictionary<int, byte[]>(Saved);
        }

        public void Save(int slot, byte[] jpeg)
        {
            Saves.Enqueue(slot);
            lock (Saved) Saved[slot] = jpeg;
        }
    }

    /// <summary>The fake encoder: the thumbnail of slot n is [n % 256, n / 256].</summary>
    private static byte[] Encode(VideoFrame frame) =>
        [(byte)(Episode.IndexOf(frame.Position) % 256), (byte)(Episode.IndexOf(frame.Position) / 256)];

    private TrickplayService Start(bool fill = true, bool withStore = true, Func<int, int, bool>? neighbour = null)
    {
        _service = new TrickplayService(_source, Episode, _player, a => a(), withStore ? _store : null,
            encode: Encode, fill: fill, neighbour: neighbour);
        _service.SlotReady += _ready.Enqueue;
        _service.Failed += () => Interlocked.Increment(ref _failures);
        _service.Start();
        return _service;
    }


    /// <summary>Waits until the service's loop has dealt with everything so far: whatever it was (wrongly) going to do, it has
    /// done.</summary>
    private Task Settle() => Wait.Until(() => _service!.IsIdle, "the previews to have nothing left to do");

    private static TimeSpan At(int slot) => Episode.Middle(slot);

    [Fact]
    public async Task SavedSlotsShowWithoutOpeningTheSource()
    {
        for (var i = 0; i < Episode.Count; i++) _store.Saved[i] = [(byte)(i % 256), 9];
        _player.Emit(Healthy);
        var service = Start();

        await Wait.Until(() => service.ImageFor(143) is not null, "the saved slots");
        Assert.Equal([143 % 256, 9], service.ImageFor(143));
        await Settle();
        Assert.Equal(0, _source.Opens);
        Assert.Empty(_source.Requests);
    }

    [Fact]
    public async Task OpensAsSoonAsStartedWhenSlotsAreMissing()
    {
        _player.Emit(LowBuffer); // nothing may be grabbed yet
        Start();

        await Wait.Until(() => _source.Opens == 1, "the open");
        await Settle();
        Assert.Empty(_source.Requests);
    }

    [Fact]
    public async Task FailedOpenTurnsPreviewsOff()
    {
        _source.OpenFails = new InvalidOperationException("no mpv");
        _player.Emit(Healthy);
        Start();

        await Wait.Until(() => _failures == 1, "previews off");
        await Settle();
        Assert.Empty(_source.Requests);
        Assert.Equal(1, _failures);
    }

    [Fact]
    public async Task FillsInHalvingOrderWhileHealthy()
    {
        _source.Auto = true;
        _player.Emit(Healthy);
        var service = Start();

        await Wait.Until(() => _ready.Count >= 3, "three thumbnails");
        var order = Episode.FillOrder();
        Assert.Equal(order.Take(3).Select(At), _source.Requests.Take(3));
        Assert.Equal(order.Take(3), _ready.Take(3));
        Assert.Equal(order.Take(3), _store.Saves.Take(3));
        Assert.Equal([(byte)order[0], 0], service.ImageFor(order[0]));
    }

    [Fact]
    public async Task FillsEverySlotThenStops()
    {
        _source.Auto = true;
        _player.Emit(Healthy);
        Start();

        await Wait.Until(() => _ready.Count == Episode.Count, "all thumbnails");
        await Settle();
        Assert.Equal(Episode.Count, _source.Requests.Count);
    }

    /// <summary>The hidden mpv holds hundreds of MB on a 4K file, so it mustn't stay for the rest of the video.</summary>
    [Fact]
    public async Task ClosesTheSourceOnceEverySlotIsMade()
    {
        _source.Auto = true;
        _player.Emit(Healthy);
        var service = Start();

        await Wait.Until(() => _source.Disposed, "the source to close");
        Assert.Equal(Episode.Count, _ready.Count);
        service.Hover(At(10)); // still served, from memory
        Assert.Equal([10, 0], service.ImageFor(10));
        Assert.Equal(Episode.Count, _source.Requests.Count);
    }

    [Fact]
    public async Task ClosesTheSourceWhenTheSlotsLeftHaveFailedForGood()
    {
        _source.Auto = true;
        _source.Fails = at => at == At(10);
        _player.Emit(Healthy);
        Start();

        await Wait.Until(() => _source.Disposed, "the source to close");
        Assert.Equal(Episode.Count - 1, _ready.Count);
        Assert.Equal(2, _source.Requests.Count(at => at == At(10))); // its retry came first
    }

    [Fact]
    public async Task KeepsTheSourceWhileSlotsAreMissing()
    {
        _source.Auto = true;
        _player.Emit(LowBuffer); // no fill: only what's hovered
        var service = Start();
        service.Hover(At(10));

        await Wait.Until(() => _ready.Count == 3, "the hovered slot and its neighbours");
        await Settle();
        Assert.False(_source.Disposed);
    }

    [Fact]
    public async Task FillWaitsWhileTheBufferIsLow()
    {
        _source.Auto = true;
        _player.Emit(LowBuffer);
        Start();
        await Settle();
        Assert.Empty(_source.Requests);

        _player.Emit(Healthy with { BufferedAhead = TimeSpan.FromSeconds(12) });

        await Wait.Until(() => !_source.Requests.IsEmpty, "the fill");
    }

    [Fact]
    public async Task HoverGrabsTheSlotThenItsNeighboursEvenOnALowBuffer()
    {
        _source.Auto = true;
        _player.Emit(LowBuffer);
        var service = Start();
        await Wait.Until(() => _source.Opens == 1, "the open");

        service.Hover(TimeSpan.FromSeconds(100));

        await Wait.Until(() => _source.Requests.Count == 3, "the hover and its neighbours");
        Assert.Equal([At(10), At(9), At(11)], _source.Requests);
        await Settle();
        Assert.Equal(3, _source.Requests.Count); // the fill still waits
    }

    [Fact]
    public async Task HoverDuringAStallWaitsForRecovery()
    {
        _source.Auto = true;
        _player.Emit(LowBuffer with { IsBuffering = true });
        var service = Start();
        await Wait.Until(() => _source.Opens == 1, "the open");

        service.Hover(TimeSpan.FromSeconds(100));
        await Settle();
        Assert.Empty(_source.Requests);

        _player.Emit(LowBuffer);
        await Wait.Until(() => _source.Requests.Contains(At(10)), "the hover after recovery");
    }

    [Fact]
    public async Task HoverThatLeftDuringAStallIsNotGrabbedLater()
    {
        _source.Auto = true;
        _player.Emit(LowBuffer with { IsBuffering = true });
        var service = Start();
        await Wait.Until(() => _source.Opens == 1, "the open");

        service.Hover(TimeSpan.FromSeconds(100));
        service.Hover(null);
        _player.Emit(LowBuffer); // recovered, but the fill still may not run
        await Settle();

        Assert.Empty(_source.Requests);
    }

    [Fact]
    public async Task NoFillWhenFillIsOff()
    {
        _source.Auto = true;
        _player.Emit(Healthy);
        var service = Start(fill: false, withStore: false);
        await Settle();
        Assert.Empty(_source.Requests);

        service.Hover(TimeSpan.FromSeconds(100));

        await Wait.Until(() => _source.Requests.Count == 3, "the hover and its neighbours");
        await Settle();
        Assert.Equal(3, _source.Requests.Count);
    }

    /// <summary>Previews item 6: on the tile path, a neighbour on another sheet isn't fetched.</summary>
    [Fact]
    public async Task ANeighbourTheFilterRefusesIsNotFetched()
    {
        _source.Auto = true;
        _player.Emit(Healthy);
        var manifest = new TrickplayManifest(320, 180, 10, 10, 144, TimeSpan.FromSeconds(10)); // 100 slots a sheet
        var service = Start(fill: false, withStore: false, neighbour: AppServices.SameSheet(manifest, Episode));

        service.Hover(At(100)); // the first slot of the second sheet: 99 is on the first

        await Wait.Until(() => _source.Requests.Count == 2, "the hover and its neighbour on the same sheet");
        await Settle();
        Assert.Equal([At(100), At(101)], _source.Requests);
    }

    [Fact]
    public async Task FailedSlotRetriedOnceThenLeftEmpty()
    {
        var bad = Episode.FillOrder()[0];
        _source.Auto = true;
        _source.Fails = p => p == At(bad);
        _player.Emit(Healthy);
        var service = Start();

        await Wait.Until(() => _ready.Count == Episode.Count - 1, "every other slot");
        await Settle();
        Assert.Equal(2, _source.Requests.Count(r => r == At(bad)));
        Assert.Null(service.ImageFor(bad));
        Assert.Equal(0, _failures);
    }

    [Fact]
    public async Task CloseWhileGrabbingDisposesSourceAndPostsNothing()
    {
        _player.Emit(Healthy);
        Start();
        await Wait.Until(() => _source.Requests.Count == 1, "grab started");

        await _service!.DisposeAsync();
        _service = null;

        Assert.True(_source.Disposed);
        Assert.Empty(_ready);
        Assert.Equal(0, _failures);
    }

    [Fact]
    public void ZeroDurationMakesNothing()
    {
        var service = new TrickplayService(_source, new PreviewSlots(TimeSpan.Zero, TimeSpan.FromSeconds(10)), _player, a => a());
        Assert.Equal(-1, service.Slots.IndexOf(TimeSpan.Zero));
        Assert.Null(service.ImageFor(0));
    }
}
