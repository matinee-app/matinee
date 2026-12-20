using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Matinee.App.Features.Profiles;

/// <summary>A picture that can't be used as a profile picture; <see cref="Exception.Message"/> is for the user.</summary>
public sealed class AvatarPictureException(string message) : Exception(message);

/// <summary>
/// Turns a picture the user picked into a profile picture: the largest square in its middle, scaled to
/// <see cref="Size"/> × <see cref="Size"/>, as PNG bytes (what the editor previews is exactly what is saved).
/// </summary>
public static class AvatarPictures
{
    public const int Size = 256;

    /// <summary>Larger files are refused before they're read in full.</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    /// <summary>The most pixels decoded at once (about 160 MB). JPEG and WebP decode scaled down, so a phone photo
    /// stays far below it; a PNG or BMP this large is refused from its header.</summary>
    public const long MaxPixels = 40_000_000;

    public const string UnreadableMessage = "Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file.";

    /// <summary>The picture in <paramref name="source"/> as a <see cref="Size"/> px square PNG. Throws
    /// <see cref="AvatarPictureException"/> (<see cref="UnreadableMessage"/>) for a file that's too large or can't be
    /// decoded.</summary>
    public static byte[] Prepare(Stream source)
    {
        var bytes = ReadLimited(source);
        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data) ?? throw new AvatarPictureException(UnreadableMessage);
            using var decoded = Decode(codec);
            using var oriented = Orient(decoded, codec.EncodedOrigin);
            return CropAndScale(oriented);
        }
        catch (Exception e) when (e is not AvatarPictureException and not OutOfMemoryException)
        {
            throw new AvatarPictureException(UnreadableMessage);
        }
    }

    /// <summary>A prepared PNG as an Avalonia image.</summary>
    public static Bitmap Decode(byte[] png) => new(new MemoryStream(png, writable: false));

    private static byte[] ReadLimited(Stream source)
    {
        if (source.CanSeek && source.Length - source.Position > MaxBytes) throw new AvatarPictureException(UnreadableMessage);
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes) throw new AvatarPictureException(UnreadableMessage);
        }
        return buffer.ToArray();
    }

    /// <summary>Decodes at the smallest size the codec supports whose short side is still at least <see cref="Size"/>
    /// (JPEG and WebP scale while decoding; other formats decode at full size).</summary>
    private static SKBitmap Decode(SKCodec codec)
    {
        var full = codec.Info.Size;
        var shortSide = Math.Min(full.Width, full.Height);
        if (shortSide <= 0) throw new AvatarPictureException(UnreadableMessage);
        var size = full;
        if (shortSide > Size)
        {
            var scaled = codec.GetScaledDimensions((float)Size / shortSide);
            if (Math.Min(scaled.Width, scaled.Height) >= Size) size = scaled;
        }
        if ((long)size.Width * size.Height > MaxPixels) throw new AvatarPictureException(UnreadableMessage);

        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new AvatarPictureException(UnreadableMessage);
        }
        return bitmap;
    }

    /// <summary>Applies the photo's stored rotation (EXIF), so a phone picture taken upright shows upright. Mirrored
    /// origins (rare) are shown as stored.</summary>
    private static SKBitmap Orient(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var degrees = origin switch
        {
            SKEncodedOrigin.BottomRight => 180,
            SKEncodedOrigin.RightTop => 90,
            SKEncodedOrigin.LeftBottom => 270,
            _ => 0,
        };
        if (degrees == 0) return bitmap.Copy();
        var swap = degrees != 180;
        var rotated = new SKBitmap(swap ? bitmap.Height : bitmap.Width, swap ? bitmap.Width : bitmap.Height);
        using var canvas = new SKCanvas(rotated);
        canvas.Translate(rotated.Width / 2f, rotated.Height / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-bitmap.Width / 2f, -bitmap.Height / 2f);
        canvas.DrawBitmap(bitmap, 0, 0);
        return rotated;
    }

    /// <summary>The largest centred square, drawn into a <see cref="Size"/> px square, encoded as PNG.</summary>
    private static byte[] CropAndScale(SKBitmap bitmap)
    {
        var side = Math.Min(bitmap.Width, bitmap.Height);
        var source = SKRect.Create((bitmap.Width - side) / 2f, (bitmap.Height - side) / 2f, side, side);
        using var image = SKImage.FromBitmap(bitmap);
        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true };
        surface.Canvas.DrawImage(image, source, SKRect.Create(0, 0, Size, Size),
            new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        using var snapshot = surface.Snapshot();
        using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
