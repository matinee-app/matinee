using Matinee.App.Playback;
using Matinee.Core.Trickplay;
using Matinee.Tests.Fakes;

namespace Matinee.App.Tests;

public sealed class ServerTileFrameSourceTests
{
    // 10 s per thumbnail, 2×2 thumbnails of 4×2 px per sheet: a sheet covers 40 s.
    private static readonly TrickplayManifest Manifest = new(4, 2, 2, 2, 12, TimeSpan.FromSeconds(10));
    private readonly FakeMediaServer _server = new();
    private readonly List<FakeSheet> _decoded = [];

    public ServerTileFrameSourceTests() => _server.TrickplayTile = (_, index) => [(byte)index];

    /// <summary>A decoded sheet whose pixel (x, y) is the byte pattern [sheet, x, y, 255].</summary>
    private sealed class FakeSheet(int index, int width, int height) : ITileSheet
    {
        public int Index { get; } = index;
        public bool Disposed { get; private set; }
        public int Width => width;
        public int Height => height;

        public byte[] Crop(int x, int y, int w, int h)
        {
            var pixels = new byte[w * h * 4];
            for (var row = 0; row < h; row++)
            for (var col = 0; col < w; col++)
            {
                var i = (row * w + col) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)Index, (byte)(x + col), (byte)(y + row), 255);
            }
            return pixels;
        }

        public void Dispose() => Disposed = true;
    }

    private ServerTileFrameSource Create(int sheetWidth = 8, int sheetHeight = 4) =>
        new(_server, "ep-1", "ms-1", Manifest, bytes =>
        {
            var sheet = new FakeSheet(bytes[0], sheetWidth, sheetHeight);
            _decoded.Add(sheet);
            return sheet;
        });

    [Fact]
    public async Task CropsTheRightCell()
    {
        await using var source = Create();

        var frame = await source.GetAsync(TimeSpan.FromSeconds(35), CancellationToken.None); // n = 3: sheet 0, cell (1, 1)

        Assert.Equal((4, 2, 16), (frame.Width, frame.Height, frame.Stride));
        Assert.Equal(new byte[] { 0, 4, 2, 255 }, frame.Bgra[..4]); // the cell starts at pixel (4, 2)
        Assert.Equal(TimeSpan.FromSeconds(35), frame.Position);
    }

    [Fact]
    public async Task KeepsOneDecodedSheet()
    {
        await using var source = Create();

        await source.GetAsync(TimeSpan.FromSeconds(5), CancellationToken.None);  // sheet 0
        await source.GetAsync(TimeSpan.FromSeconds(15), CancellationToken.None); // sheet 0 again: no decode
        await source.GetAsync(TimeSpan.FromSeconds(45), CancellationToken.None); // sheet 1
        await source.GetAsync(TimeSpan.FromSeconds(5), CancellationToken.None);  // sheet 0: decoded again, not fetched

        Assert.Equal([0, 1, 0], _decoded.Select(d => d.Index));
        Assert.Equal([true, true, false], _decoded.Select(d => d.Disposed));
        Assert.Equal(2, _server.Calls.Count(c => c.StartsWith("GetTrickplayTileAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ShortLastSheetIsClipped()
    {
        await using var source = Create(sheetWidth: 6, sheetHeight: 2); // the cell at x 4 has only 2 px left; row 1 is missing

        var frame = await source.GetAsync(TimeSpan.FromSeconds(15), CancellationToken.None); // cell (1, 0)

        Assert.Equal((2, 2), (frame.Width, frame.Height));
    }

    [Fact]
    public async Task DisposeCancelsAFetchAndFreesTheSheet()
    {
        var source = Create();
        await source.GetAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        _server.BeforeCall = (_, ct) => Task.Delay(Timeout.Infinite, ct); // the next sheet never arrives
        var pending = source.GetAsync(TimeSpan.FromSeconds(45), CancellationToken.None);

        await source.DisposeAsync().AsTask().WaitAsync(Wait.DefaultTimeout);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Wait.DefaultTimeout));
        Assert.True(_decoded[0].Disposed);
    }

    [Fact]
    public async Task ServerTilesOpenAtOnce()
    {
        await using var source = Create();

        await source.OpenAsync(CancellationToken.None);

        Assert.Empty(_server.Calls);
    }
}
