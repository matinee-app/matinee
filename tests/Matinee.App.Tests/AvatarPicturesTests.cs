using System.Buffers.Binary;
using Matinee.App.Features.Profiles;
using SkiaSharp;

namespace Matinee.App.Tests;

public sealed class AvatarPicturesTests
{
    /// <summary>A PNG in three vertical (or horizontal) bands: red, green (the middle half), blue.</summary>
    private static byte[] Bands(int width, int height, bool vertical)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            var length = vertical ? width : height;
            void Band(SKColor color, int from, int to)
            {
                using var paint = new SKPaint { Color = color };
                canvas.DrawRect(vertical ? new SKRect(from, 0, to, height) : new SKRect(0, from, width, to), paint);
            }
            Band(SKColors.Red, 0, length / 4);
            Band(SKColors.Lime, length / 4, length * 3 / 4);
            Band(SKColors.Blue, length * 3 / 4, length);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKBitmap DecodeResult(byte[] png) => SKBitmap.Decode(png);

    private static bool IsGreen(SKColor c) => c.Green > 200 && c.Red < 60 && c.Blue < 60;

    [Fact]
    public void WideImageIsCroppedToItsMiddleSquareThenScaled()
    {
        using var result = DecodeResult(AvatarPictures.Prepare(new MemoryStream(Bands(400, 200, vertical: true))));

        Assert.Equal((256, 256), (result.Width, result.Height));
        Assert.True(IsGreen(result.GetPixel(5, 128)), $"left edge was {result.GetPixel(5, 128)}");
        Assert.True(IsGreen(result.GetPixel(250, 128)), $"right edge was {result.GetPixel(250, 128)}");
    }

    [Fact]
    public void TallImageIsCroppedToItsMiddleSquare()
    {
        using var result = DecodeResult(AvatarPictures.Prepare(new MemoryStream(Bands(200, 400, vertical: false))));

        Assert.Equal((256, 256), (result.Width, result.Height));
        Assert.True(IsGreen(result.GetPixel(128, 5)));
        Assert.True(IsGreen(result.GetPixel(128, 250)));
    }

    [Fact]
    public void SquareImageKeepsItsWholeContent()
    {
        using var result = DecodeResult(AvatarPictures.Prepare(new MemoryStream(Bands(512, 512, vertical: true))));

        Assert.Equal(SKColors.Red, result.GetPixel(10, 128));
        Assert.Equal(SKColors.Blue, result.GetPixel(246, 128));
    }

    [Fact]
    public void SmallImageIsScaledUp()
    {
        using var result = DecodeResult(AvatarPictures.Prepare(new MemoryStream(Bands(64, 64, vertical: true))));
        Assert.Equal((256, 256), (result.Width, result.Height));
    }

    [Fact]
    public void LargeJpegIsPrepared()
    {
        using var bitmap = new SKBitmap(4000, 3000);
        bitmap.Erase(SKColors.Lime);
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 80);

        using var result = DecodeResult(AvatarPictures.Prepare(new MemoryStream(jpeg.ToArray())));

        Assert.Equal((256, 256), (result.Width, result.Height));
        Assert.True(IsGreen(result.GetPixel(128, 128)));
    }

    [Fact]
    public void GarbageThrowsTheUnreadableMessage()
    {
        var bytes = new byte[4096];
        new Random(7).NextBytes(bytes);

        var error = Assert.Throws<AvatarPictureException>(() => AvatarPictures.Prepare(new MemoryStream(bytes)));
        Assert.Equal("Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file.", error.Message);
    }

    [Fact]
    public void OversizedStreamIsRefusedBeforeReading()
    {
        var stream = new LongStream(AvatarPictures.MaxBytes + 1);

        Assert.Throws<AvatarPictureException>(() => AvatarPictures.Prepare(stream));
        Assert.Equal(0, stream.BytesRead);
    }

    [Fact]
    public void OversizedUnseekableStreamStopsAtTheLimit()
    {
        var stream = new LongStream(AvatarPictures.MaxBytes + 1, seekable: false);

        Assert.Throws<AvatarPictureException>(() => AvatarPictures.Prepare(stream));
        Assert.True(stream.BytesRead <= AvatarPictures.MaxBytes + 81920);
    }

    [Fact]
    public void HugePngIsRefusedFromItsHeaderWithoutDecoding()
    {
        var error = Assert.Throws<AvatarPictureException>(() => AvatarPictures.Prepare(new MemoryStream(PngHeaderOnly(20000, 20000))));
        Assert.Equal(AvatarPictures.UnreadableMessage, error.Message);
    }

    /// <summary>A PNG whose header says <paramref name="width"/> × <paramref name="height"/>, with no real pixel data:
    /// decoding it would fail, so a refusal must come from the header.</summary>
    private static byte[] PngHeaderOnly(int width, int height)
    {
        var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        Chunk(output, "IHDR", ihdr);
        Chunk(output, "IDAT", [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]);
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        var typed = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        output.Write(typed);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        output.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    /// <summary>A stream of zeros of a given length that never allocates it, counting what was read.</summary>
    private sealed class LongStream(long length, bool seekable = true) : Stream
    {
        private long _position;
        public long BytesRead => _position;
        public override bool CanRead => true;
        public override bool CanSeek => seekable;
        public override bool CanWrite => false;
        public override long Length => seekable ? length : throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _position);
            Array.Clear(buffer, offset, n);
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
