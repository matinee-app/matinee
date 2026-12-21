using System.Diagnostics;
using System.Security.Cryptography;
using Matinee.Core.Playback;
using Matinee.Mpv.Tests.Support;

namespace Matinee.Mpv.Tests;

public sealed class MpvFrameGrabberTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private const string Header = "MediaBrowser Client=\"Matinee\", Token=\"tok-abc\"";
    private readonly LocalMediaServer _server = new();

    public void Dispose() => _server.Dispose();

    private static Uri Video => new(TestVideo.Path ?? throw new InvalidOperationException($"No test video: {TestVideo.LastError}"));

    private static string Hash(Core.Trickplay.VideoFrame f) => Convert.ToHexString(SHA256.HashData(f.Bgra));

    private static async Task<MpvFrameGrabber> Opened(Uri? uri = null, IReadOnlyDictionary<string, string>? headers = null)
    {
        var grabber = MpvFrameGrabber.Create();
        await grabber.OpenAsync(uri ?? Video, headers ?? new Dictionary<string, string>(), CancellationToken.None).WaitAsync(Timeout);
        return grabber;
    }

    [Fact]
    public async Task GrabsDifferentFramesAtDifferentTimes()
    {
        await using var grabber = await Opened();

        var a = await grabber.GrabAsync(TimeSpan.FromSeconds(5), 160, CancellationToken.None).WaitAsync(Timeout);
        var b = await grabber.GrabAsync(TimeSpan.FromSeconds(40), 160, CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal((160, 90), (a.Width, a.Height)); // 320×180 → 16:9
        Assert.True(a.Stride >= 160 * 4);
        Assert.Equal(a.Stride * a.Height, a.Bgra.Length);
        Assert.Equal(TimeSpan.FromSeconds(40), b.Position);
        Assert.NotEqual(Hash(a), Hash(b));
    }

    /// <summary>Each decoder thread keeps frames of its own: one per core held some 700 MB on a 4K 10-bit file.</summary>
    [Fact]
    public async Task DecodesWithTwoThreads()
    {
        await using var grabber = MpvFrameGrabber.Create();

        Assert.Equal(2, grabber.Handle.GetInt64("vd-lavc-threads"));
    }

    [Fact]
    public async Task EachGrabDrawsItsOwnPosition()
    {
        // Each reference comes from a grabber that made no other grab, so no earlier event can stand in for its seek.
        async Task<string> Alone(TimeSpan at)
        {
            await using var fresh = await Opened();
            return Hash(await fresh.GrabAsync(at, 160, CancellationToken.None).WaitAsync(Timeout));
        }
        var at40 = await Alone(TimeSpan.FromSeconds(40));
        var at6 = await Alone(TimeSpan.FromSeconds(6));

        // Straight after the open, then one after the other: each must still be its own frame, not the one before.
        await using var grabber = await Opened();
        Assert.Equal(at40, Hash(await grabber.GrabAsync(TimeSpan.FromSeconds(40), 160, CancellationToken.None).WaitAsync(Timeout)));
        Assert.Equal(at6, Hash(await grabber.GrabAsync(TimeSpan.FromSeconds(6), 160, CancellationToken.None).WaitAsync(Timeout)));
    }

    [Fact]
    public async Task SameKeyframeGivesSameFrame()
    {
        await using var grabber = await Opened();

        // Keyframes every 2 s: 10.2 and 11.6 both land on the one at 10 s.
        var a = await grabber.GrabAsync(TimeSpan.FromSeconds(10.2), 160, CancellationToken.None).WaitAsync(Timeout);
        var b = await grabber.GrabAsync(TimeSpan.FromSeconds(11.6), 160, CancellationToken.None).WaitAsync(Timeout);
        var c = await grabber.GrabAsync(TimeSpan.FromSeconds(12.4), 160, CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal(Hash(a), Hash(b));
        Assert.NotEqual(Hash(a), Hash(c));
    }

    [Fact]
    public async Task OverHttpSendsHeaders()
    {
        _server.Add("/Videos/v1/stream", TestVideo.Bytes ?? throw new InvalidOperationException(TestVideo.LastError), "video/x-matroska");

        await using var grabber = await Opened(_server.Url("/Videos/v1/stream?static=true"),
            new Dictionary<string, string> { ["Authorization"] = Header });
        await grabber.GrabAsync(TimeSpan.FromSeconds(30), 160, CancellationToken.None).WaitAsync(Timeout);

        Assert.NotEmpty(_server.Requests);
        Assert.All(_server.Requests, r => Assert.Equal(Header, r.Headers["Authorization"]));
        Assert.All(_server.Requests, r => Assert.DoesNotContain("tok-abc", r.Path));
    }

    [Fact]
    public async Task GrabsAreServedInOrder()
    {
        await using var grabber = await Opened();
        var positions = new[] { 50, 3, 27, 41 }.Select(s => TimeSpan.FromSeconds(s)).ToList();

        var grabs = positions.Select(p => grabber.GrabAsync(p, 120, CancellationToken.None)).ToList();
        var frames = await Task.WhenAll(grabs).WaitAsync(Timeout);

        Assert.Equal(positions, frames.Select(f => f.Position));
    }

    [Fact]
    public async Task CancelledGrabIsSkipped()
    {
        await using var grabber = await Opened();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => grabber.GrabAsync(TimeSpan.FromSeconds(5), 120, cts.Token));
        var frame = await grabber.GrabAsync(TimeSpan.FromSeconds(6), 120, CancellationToken.None).WaitAsync(Timeout);
        Assert.Equal(TimeSpan.FromSeconds(6), frame.Position);
    }

    [Fact]
    public async Task DisposeDuringGrabCancelsAndReturnsQuickly()
    {
        var grabber = await Opened();
        var grabs = Enumerable.Range(0, 20).Select(i => grabber.GrabAsync(TimeSpan.FromSeconds(i * 2.5), 160, CancellationToken.None)).ToList();

        var sw = Stopwatch.StartNew();
        await grabber.DisposeAsync();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(6), $"dispose took {sw.Elapsed}");

        foreach (var grab in grabs)
        {
            try
            {
                await grab.WaitAsync(Timeout);
            }
            catch (Exception e)
            {
                Assert.True(e is OperationCanceledException or ObjectDisposedException, e.ToString());
            }
        }
        await Assert.ThrowsAsync<ObjectDisposedException>(() => grabber.GrabAsync(TimeSpan.Zero, 160, CancellationToken.None));
    }

    [Fact]
    public async Task UnopenableStreamThrows()
    {
        await using var grabber = MpvFrameGrabber.Create();

        await Assert.ThrowsAsync<PlayerException>(() =>
            grabber.OpenAsync(_server.Url("/missing"), new Dictionary<string, string>(), CancellationToken.None).WaitAsync(Timeout));
    }

    [Fact]
    public async Task SdrFileGetsNoToneMapping()
    {
        await using var grabber = await Opened();

        Assert.False(grabber.IsHdr);
    }

    [Fact]
    public async Task ToneMapFilterIsAcceptedAndStillDraws()
    {
        await using var grabber = await Opened();
        var plain = await grabber.GrabAsync(TimeSpan.FromSeconds(20), 160, CancellationToken.None).WaitAsync(Timeout);

        grabber.Handle.SetProperty("vf", MpvFrameGrabber.ToneMapFilter); // what an HDR file gets
        var mapped = await grabber.GrabAsync(TimeSpan.FromSeconds(20), 160, CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal((plain.Width, plain.Height), (mapped.Width, mapped.Height));
        Assert.Contains(mapped.Bgra, b => b != 0);
        Assert.NotEqual(Hash(plain), Hash(mapped)); // the filter really ran
    }

    [Fact]
    public async Task DisposeReturnsWithinTheBoundWhenDestroyHangs()
    {
        var release = new ManualResetEventSlim();
        var grabber = MpvFrameGrabber.Create(log: null, joinTimeout: TimeSpan.FromMilliseconds(200));
        grabber.BeforeDestroy = () => release.Wait(TimeSpan.FromSeconds(30));

        var watch = Stopwatch.StartNew();
        var dispose = grabber.DisposeAsync().AsTask();
        var finished = await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(10))) == dispose;
        watch.Stop();
        release.Set();

        Assert.True(finished, "dispose waited on the hung destroy");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }
}
