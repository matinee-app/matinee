using System.Net;
using Matinee.App.Images;

namespace Matinee.App.Tests;

public sealed class DiskImageCacheTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>Serves fixed bytes per URI; can hold every request until released; tracks concurrency.</summary>
    private sealed class ImageServer : HttpMessageHandler
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inFlight;
        private int _requests;

        public bool Blocking { get; init; }
        /// <summary>A held request ignores its cancellation (a server slow to notice a dropped request), so a cancelled
        /// download stays in flight until released.</summary>
        public bool IgnoreCancellation { get; init; }
        public int Size { get; init; } = 1000;
        /// <summary>The size of the n-th request's image (1-based); <see cref="Size"/> when null.</summary>
        public Func<int, int>? SizeFor { get; init; }
        public HashSet<string> Missing { get; } = [];
        public int MaxInFlight { get; private set; }
        public int Requests => _requests;
        public int InFlight => Volatile.Read(ref _inFlight);

        public void Release() => _gate.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var number = Interlocked.Increment(ref _requests);
            var now = Interlocked.Increment(ref _inFlight);
            lock (this) MaxInFlight = Math.Max(MaxInFlight, now);
            try
            {
                if (Blocking) await (IgnoreCancellation ? _gate.Task : _gate.Task.WaitAsync(ct));
                if (Missing.Contains(request.RequestUri!.AbsolutePath)) return new HttpResponseMessage(HttpStatusCode.NotFound);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[SizeFor?.Invoke(number) ?? Size]) };
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }

    private DiskImageCache Create(ImageServer server, long capacity = 500L * 1024 * 1024) =>
        new(_dir.Path, new HttpClient(server), capacity);

    private static Uri Url(string key) => new($"http://pi/Items/{key}/Images/Primary");

    [Fact]
    public async Task MissDownloadsAndHitDoesNotDownloadAgain()
    {
        var server = new ImageServer();
        var cache = Create(server);

        var first = await cache.GetFileAsync(Url("a"), "a_Primary_t1_320", CancellationToken.None);
        var second = await cache.GetFileAsync(Url("a"), "a_Primary_t1_320", CancellationToken.None);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(1000, new FileInfo(first).Length);
        Assert.Equal(1, server.Requests);

        var fromNewInstance = await Create(server).GetFileAsync(Url("a"), "a_Primary_t1_320", CancellationToken.None);
        Assert.Equal(first, fromNewInstance);
        Assert.Equal(1, server.Requests); // a new instance finds it on disk too
    }

    [Fact]
    public async Task ConcurrentRequestsForSameKeyDownloadOnce()
    {
        var server = new ImageServer { Blocking = true };
        var cache = Create(server);

        var calls = Enumerable.Range(0, 10).Select(_ => cache.GetFileAsync(Url("a"), "a", CancellationToken.None)).ToArray();
        server.Release();
        var paths = await Task.WhenAll(calls);

        Assert.Equal(1, server.Requests);
        Assert.Single(paths.Distinct());
    }

    [Fact]
    public async Task NeverMoreThanFourDownloadsInFlight()
    {
        var server = new ImageServer { Blocking = true };
        var cache = Create(server);

        var calls = Enumerable.Range(0, 20).Select(i => cache.GetFileAsync(Url($"k{i}"), $"k{i}", CancellationToken.None)).ToArray();
        // Each call runs as far as it gets before it returns: to the server, or to its wait for a turn.
        Assert.Equal(4, server.InFlight);
        server.Release();
        await Task.WhenAll(calls);

        Assert.Equal(4, server.MaxInFlight);
        Assert.Equal(20, server.Requests);
    }

    [Fact]
    public async Task NotFoundReturnsNull()
    {
        var server = new ImageServer();
        server.Missing.Add("/Items/gone/Images/Primary");

        Assert.Null(await Create(server).GetFileAsync(Url("gone"), "gone", CancellationToken.None));
    }

    [Fact]
    public async Task CancelledDownloadLeavesNoPartialFile()
    {
        var server = new ImageServer { Blocking = true };
        var cache = Create(server);
        using var cts = new CancellationTokenSource();

        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cache.AfterDownload = () => finished.TrySetResult();

        var call = cache.GetFileAsync(Url("a"), "a", cts.Token);
        await Wait.Until(() => server.InFlight == 1, "the request");
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await finished.Task.WaitAsync(Wait.DefaultTimeout); // the cancelled download's own cleanup
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task CancellingOneCallerKeepsDownloadForOthers()
    {
        var server = new ImageServer { Blocking = true };
        var cache = Create(server);
        using var cts = new CancellationTokenSource();

        var leaving = cache.GetFileAsync(Url("a"), "a", cts.Token);
        var staying = cache.GetFileAsync(Url("a"), "a", CancellationToken.None);
        cts.Cancel();
        server.Release();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        Assert.NotNull(await staying);
    }

    [Fact]
    public async Task EvictsOldestBeyondCapacity()
    {
        var server = new ImageServer { Size = 1000 };
        var cache = Create(server, capacity: 3500);

        var a = await cache.GetFileAsync(Url("a"), "a", CancellationToken.None);
        File.SetLastAccessTimeUtc(a!, DateTime.UtcNow.AddHours(-3));
        var b = await cache.GetFileAsync(Url("b"), "b", CancellationToken.None);
        File.SetLastAccessTimeUtc(b!, DateTime.UtcNow.AddHours(-2));
        var c = await cache.GetFileAsync(Url("c"), "c", CancellationToken.None);
        File.SetLastAccessTimeUtc(c!, DateTime.UtcNow.AddHours(-1));
        await cache.GetFileAsync(Url("d"), "d", CancellationToken.None); // 4000 > 3500 → evict down to ≤ 3150

        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b));
        Assert.True(File.Exists(c));
    }

    [Fact]
    public async Task EvictionErrorStillReturnsTheDownloadedFile()
    {
        var server = new ImageServer { Size = 1000 };
        var cache = Create(server, capacity: 1500);
        var a = await cache.GetFileAsync(Url("a"), "a", CancellationToken.None);
        File.SetLastAccessTimeUtc(a!, DateTime.UtcNow.AddHours(-3));
        cache.BeforeEvict = () => throw new IOException("scan failed");

        var b = await cache.GetFileAsync(Url("b"), "b", CancellationToken.None); // 2000 > 1500: eviction runs, and fails

        Assert.NotNull(b);
        Assert.True(File.Exists(b));
        File.SetLastAccessTimeUtc(b!, DateTime.UtcNow.AddHours(-2));

        cache.BeforeEvict = null;
        await cache.GetFileAsync(Url("c"), "c", CancellationToken.None); // the next eviction runs again
        Assert.False(File.Exists(a));
    }

    [Fact]
    public async Task JoiningACancelledDownloadStartsANewOne()
    {
        // Scrolling past a poster and straight back: the first load is cancelled, then asked for again before its
        // download has cleaned up.
        var server = new ImageServer { Blocking = true, IgnoreCancellation = true };
        var cache = Create(server);
        // The cancelled download keeps running after `back` returns (the server ignores the cancellation); wait for
        // both, or the temp folder's cleanup races its .tmp file ("Directory not empty").
        var finished = 0;
        var bothFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cache.AfterDownload = () =>
        {
            if (Interlocked.Increment(ref finished) == 2) bothFinished.TrySetResult();
        };
        using var cts = new CancellationTokenSource();

        var leaving = cache.GetFileAsync(Url("a"), "a", cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        var back = cache.GetFileAsync(Url("a"), "a", CancellationToken.None);
        server.Release();

        Assert.NotNull(await back);
        Assert.Equal(2, server.Requests);
        await bothFinished.Task.WaitAsync(Wait.DefaultTimeout);
    }

    [Fact]
    public async Task CancelledDownloadThatStillMovesIntoPlaceIsCountedOnce()
    {
        // Scrolled past and straight back: the first download had already finished writing when it was cancelled,
        // so it still lands, over the file the second download put there.
        var server = new ImageServer { Size = 1000 };
        var cache = Create(server);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        cache.BeforeMove = async _ =>
        {
            if (Interlocked.Increment(ref calls) != 1) return;
            entered.TrySetResult();
            await gate.Task;
        };
        var finished = 0;
        var bothFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cache.AfterDownload = () =>
        {
            if (Interlocked.Increment(ref finished) == 2) bothFinished.TrySetResult();
        };
        using var cts = new CancellationTokenSource();

        var leaving = cache.GetFileAsync(Url("a"), "a", cts.Token);
        await entered.Task.WaitAsync(Wait.DefaultTimeout);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        Assert.NotNull(await cache.GetFileAsync(Url("a"), "a", CancellationToken.None));
        gate.SetResult();
        await bothFinished.Task.WaitAsync(Wait.DefaultTimeout); // the first download moved in and cleaned up

        Assert.Equal(2, server.Requests);
        Assert.Equal(Directory.GetFiles(_dir.Path, "*.img").Sum(f => new FileInfo(f).Length), cache.TrackedBytes);
        Assert.Equal(1000, cache.TrackedBytes);
    }

    [Fact]
    public async Task EvictionSubtractsTheSizeOfTheFileItDeletes()
    {
        // While an eviction is choosing what to delete, a cancelled download of the same image lands with a different
        // size: the eviction must uncount what it actually deletes, not the size it listed.
        var server = new ImageServer { SizeFor = n => n == 2 ? 600 : 1000 };
        var cache = Create(server, capacity: 1500);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var moves = 0;
        cache.BeforeMove = async _ =>
        {
            if (Interlocked.Increment(ref moves) != 1) return;
            entered.TrySetResult();
            await gate.Task;
        };
        using var cts = new CancellationTokenSource();
        var leaving = cache.GetFileAsync(Url("a"), "a", cts.Token); // request 1: 1000 bytes, held before its move
        await entered.Task.WaitAsync(Wait.DefaultTimeout);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        var a = await cache.GetFileAsync(Url("a"), "a", CancellationToken.None); // request 2: 600 bytes
        File.SetLastAccessTimeUtc(a!, DateTime.UtcNow.AddHours(-3));
        var released = false;
        cache.BeforeEvictDelete = path =>
        {
            if (released || path != a) return;
            released = true;
            gate.SetResult(); // the held download of "a" now lands its 1000 bytes over the 600
            var deadline = DateTime.UtcNow + Wait.DefaultTimeout;
            while (Directory.GetFiles(_dir.Path, "*.tmp").Length > 0 && DateTime.UtcNow < deadline) Thread.Sleep(10);
        };

        var b = await cache.GetFileAsync(Url("b"), "b", CancellationToken.None); // request 3: 1600 > 1500, evicts "a"

        Assert.True(File.Exists(b));
        Assert.Equal(Directory.GetFiles(_dir.Path, "*.img").Sum(f => new FileInfo(f).Length), cache.TrackedBytes);
    }

    [Fact]
    public async Task ConcurrentEvictionsCountEachFileOnce()
    {
        var server = new ImageServer { Size = 1024 };
        var cache = Create(server, capacity: 10 * 1024);

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            Task.Run(() => cache.GetFileAsync(Url($"k{i}"), $"k{i}", CancellationToken.None))));

        var onDisk = Directory.GetFiles(_dir.Path, "*.img").Sum(f => new FileInfo(f).Length);
        Assert.Equal(onDisk, cache.TrackedBytes);
        Assert.True(onDisk <= 10 * 1024, $"{onDisk} bytes on disk");
    }

    [Fact]
    public async Task UnwritableCacheReturnsNull()
    {
        var server = new ImageServer();
        var cache = Create(server);
        Directory.CreateDirectory(Path.Combine(_dir.Path, "a.img")); // the file can't be moved into place

        Assert.Null(await cache.GetFileAsync(Url("a"), "a", CancellationToken.None));
    }
}
