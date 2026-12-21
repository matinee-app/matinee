using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Matinee.Core;
using Matinee.Core.Trickplay;
using Matinee.Mpv;

namespace Matinee.App.Playback;

/// <summary>Frames Matinee makes itself, with a hidden mpv reading the same stream. The mpv is created and opened on
/// the first request, which runs on the previews' background loop, never on the UI thread.</summary>
public sealed class GrabberFrameSource(Func<MpvFrameGrabber> create, Uri stream, IReadOnlyDictionary<string, string> headers, int width)
    : IFrameSource
{
    private readonly Lock _gate = new(); // never held while mpv starts: closing takes it on the UI thread
    private MpvFrameGrabber? _grabber;
    private Task<MpvFrameGrabber>? _open;
    private bool _disposed;

    public Task OpenAsync(CancellationToken ct) => Opened().WaitAsync(ct);

    public async Task<VideoFrame> GetAsync(TimeSpan position, CancellationToken ct)
    {
        var grabber = await Opened().WaitAsync(ct).ConfigureAwait(false);
        return await grabber.GrabAsync(position, width, ct).ConfigureAwait(false);
    }

    /// <summary>The one open of the hidden mpv, started by whichever call comes first.</summary>
    private Task<MpvFrameGrabber> Opened()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _open ??= Task.Run(CreateAndOpenAsync);
        }
    }

    private async Task<MpvFrameGrabber> CreateAndOpenAsync()
    {
        var grabber = create();
        bool tooLate;
        lock (_gate)
        {
            tooLate = _disposed;
            if (!tooLate) _grabber = grabber; // from here on DisposeAsync closes it
        }
        if (tooLate)
        {
            await grabber.DisposeAsync().ConfigureAwait(false);
            throw new ObjectDisposedException(nameof(GrabberFrameSource));
        }
        await grabber.OpenAsync(stream, headers, CancellationToken.None).ConfigureAwait(false);
        return grabber;
    }

    public ValueTask DisposeAsync()
    {
        MpvFrameGrabber? grabber;
        lock (_gate)
        {
            _disposed = true;
            grabber = _grabber;
        }
        return grabber?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}

/// <summary>A decoded trickplay sheet. <see cref="Crop"/> returns BGRX rows, 4 bytes per pixel, no padding.</summary>
public interface ITileSheet : IDisposable
{
    int Width { get; }
    int Height { get; }
    byte[] Crop(int x, int y, int width, int height);
}

/// <summary>A sheet decoded with Avalonia (Skia in the app).</summary>
public sealed class AvaloniaTileSheet(Bitmap bitmap) : ITileSheet
{
    public static ITileSheet Decode(byte[] jpeg)
    {
        using var stream = new MemoryStream(jpeg);
        return new AvaloniaTileSheet(new Bitmap(stream));
    }

    public int Width => bitmap.PixelSize.Width;
    public int Height => bitmap.PixelSize.Height;

    public byte[] Crop(int x, int y, int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(x, y, width, height), handle.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            handle.Free();
        }
        if (bitmap.Format is { } format && format == PixelFormat.Rgba8888)
            for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        return pixels;
    }

    public void Dispose() => bitmap.Dispose();
}

/// <summary>
/// Cells of the server's trickplay tile sheets. Sheets are fetched with the token and kept as JPEG bytes (small); only
/// one is kept decoded at a time (a decoded 10×10 sheet of 320 px thumbnails is about 23 MB). Disposing cancels a
/// fetch in flight and frees the decoded sheet.
/// </summary>
public sealed class ServerTileFrameSource(
    IMediaServer server, string itemId, string mediaSourceId, TrickplayManifest manifest, Func<byte[], ITileSheet>? decode = null)
    : IFrameSource
{
    private readonly Func<byte[], ITileSheet> _decode = decode ?? AvaloniaTileSheet.Decode;
    private readonly Dictionary<int, Task<byte[]>> _jpegs = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _gate = new();
    private (int Index, ITileSheet Sheet)? _decoded;
    private bool _disposed;

    /// <summary>Nothing to open: sheets are fetched when a thumbnail needs one.</summary>
    public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;

    public async Task<VideoFrame> GetAsync(TimeSpan position, CancellationToken ct)
    {
        var (tileIndex, x, y) = manifest.CellFor(position);
        Task<byte[]> fetch;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_jpegs.TryGetValue(tileIndex, out fetch!) || fetch.IsFaulted || fetch.IsCanceled)
                _jpegs[tileIndex] = fetch = server.GetTrickplayTileAsync(itemId, mediaSourceId, manifest.Width, tileIndex, _lifetime.Token);
        }
        var jpeg = await fetch.WaitAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_decoded is not { } current || current.Index != tileIndex)
            {
                _decoded?.Sheet.Dispose();
                _decoded = current = (tileIndex, _decode(jpeg));
            }
            return Crop(current.Sheet, position, x, y);
        }
    }

    /// <summary>One thumbnail out of a sheet. Sheets may end early (the last one is partly empty), so the cell is
    /// clipped to the sheet.</summary>
    private VideoFrame Crop(ITileSheet sheet, TimeSpan position, int x, int y)
    {
        var w = Math.Max(1, Math.Min(manifest.Width, sheet.Width - x));
        var h = Math.Max(1, Math.Min(manifest.Height, sheet.Height - y));
        return new VideoFrame(position, w, h, w * 4, sheet.Crop(x, y, w, h));
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;
            _decoded?.Sheet.Dispose();
            _decoded = null;
        }
        _lifetime.Cancel(); // a fetch in flight ends now; nothing waits for it
        return ValueTask.CompletedTask;
    }
}
