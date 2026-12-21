using System.Net;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Matinee.App.Images;
using Matinee.Core;
using Matinee.Tests.Fakes;

namespace Matinee.App.Tests;

public sealed class ImageLoaderTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // A 1x1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private sealed class PngServer : HttpMessageHandler
    {
        private int _requests;
        public int Requests => _requests;

        /// <summary>Called with the request's number (1-based) before it's answered.</summary>
        public Action<int>? OnRequest { get; init; }

        public byte[] Body { get; init; } = Png;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _requests);
            OnRequest?.Invoke(n);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Body) });
        }
    }

    [Fact]
    public async Task GetBytesReturnsTheCachedFile()
    {
        var http = new PngServer();
        var disk = new DiskImageCache(_dir.Path, new HttpClient(http));
        var loader = new ImageLoader(() => new ImageSource(new FakeMediaServer(), "k1"), disk,
            new DisplayTrackedCache<string, Bitmap>(10_000_000, b => b.PixelSize.Width * b.PixelSize.Height * 4L));
        var image = new ImageRef("i1", ImageKind.Primary, "t1");

        Assert.Equal(Png, await loader.GetBytesAsync(image, 480, CancellationToken.None));
        Assert.Equal(Png, await loader.GetBytesAsync(image, 480, CancellationToken.None));
        Assert.Equal(1, http.Requests);
    }

    [Fact]
    public async Task GetBytesWithoutAServerIsNull()
    {
        var disk = new DiskImageCache(_dir.Path, new HttpClient(new PngServer()));
        var loader = new ImageLoader(() => null, disk,
            new DisplayTrackedCache<string, Bitmap>(10_000_000, b => b.PixelSize.Width * b.PixelSize.Height * 4L));

        Assert.Null(await loader.GetBytesAsync(new ImageRef("i1", ImageKind.Primary, "t1"), 480, CancellationToken.None));
    }

    [AvaloniaFact]
    public async Task EvictedFileIsDownloadedAgain()
    {
        var http = new PngServer();
        var disk = new DiskImageCache(_dir.Path, new HttpClient(http));
        var deleted = false;
        // Evicted by another download right after it was found, before it's decoded.
        disk.AfterHit = path =>
        {
            if (deleted) return;
            deleted = true;
            File.Delete(path);
        };
        var loader = new ImageLoader(() => new ImageSource(new FakeMediaServer(), "k1"), disk,
            new DisplayTrackedCache<string, Bitmap>(10_000_000, b => b.PixelSize.Width * b.PixelSize.Height * 4L));

        var bitmap = await loader.AcquireAsync(new ImageRef("i1", ImageKind.Primary, "t1"), 160, CancellationToken.None);

        Assert.NotNull(bitmap);
        Assert.Equal(2, http.Requests);
    }

    [AvaloniaFact]
    public async Task FileDeletedWhileHeldOpenIsDownloadedAgain()
    {
        // A scanner or indexer that opened the file with delete sharing, then deleted it. On Windows 10 1809+ (POSIX
        // delete semantics) the name goes at once, so this exercises the missing-file path; older Windows kept the file
        // "delete pending" (unopenable) until the handle closed, which Matinee doesn't target.
        FileStream? held = null;
        var http = new PngServer { OnRequest = n => { if (n == 2) held?.Dispose(); } };
        var disk = new DiskImageCache(_dir.Path, new HttpClient(http));
        var pending = false;
        disk.AfterHit = path =>
        {
            if (pending) return;
            pending = true;
            held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            File.Delete(path);
        };
        var loader = new ImageLoader(() => new ImageSource(new FakeMediaServer(), "k1"), disk,
            new DisplayTrackedCache<string, Bitmap>(10_000_000, b => b.PixelSize.Width * b.PixelSize.Height * 4L));

        try
        {
            var bitmap = await loader.AcquireAsync(new ImageRef("i1", ImageKind.Primary, "t1"), 160, CancellationToken.None);

            Assert.NotNull(bitmap);
            Assert.Equal(2, http.Requests);
        }
        finally
        {
            held?.Dispose();
        }
    }

    /// <summary>The server never sends more than it has: a 100 px picture asked for at 320 comes back 100 px wide.
    /// Enlarging it while decoding only costs memory; it's stretched when drawn.</summary>
    [AvaloniaTheory]
    [InlineData(100, 100)]
    [InlineData(320, 320)]
    [InlineData(800, 320)]
    public async Task DecodesNoWiderThanThePictureIs(int width, int decoded)
    {
        using var bitmap = new SkiaSharp.SKBitmap(width, width / 2);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var loader = new ImageLoader(() => new ImageSource(new FakeMediaServer(), "k1"),
            new DiskImageCache(_dir.Path, new HttpClient(new PngServer { Body = png.ToArray() })),
            new DisplayTrackedCache<string, Bitmap>(10_000_000, b => b.PixelSize.Width * b.PixelSize.Height * 4L));

        var shown = await loader.AcquireAsync(new ImageRef("i1", ImageKind.Primary, "t1"), 320, CancellationToken.None);

        Assert.Equal(decoded, shown!.PixelSize.Width);
    }

    [Fact]
    public void ImageKeysDifferByServer()
    {
        var image = new ImageRef("i1", ImageKind.Primary, "t1");
        var one = new ImageSource(new FakeMediaServer(), "aaaaaaaaaaaaaaaa");
        var two = new ImageSource(new FakeMediaServer(), "bbbbbbbbbbbbbbbb");

        Assert.NotEqual(ImageLoader.KeyFor(one.CacheKey, image, 480), ImageLoader.KeyFor(two.CacheKey, image, 480));
        Assert.Equal("aaaaaaaaaaaaaaaa_i1_Primary_t1_480", ImageLoader.KeyFor(one.CacheKey, image, 480));
    }
}
