using Avalonia.Media.Imaging;
using Matinee.Core;
using SkiaSharp;

namespace Matinee.App.Images;

/// <summary>The server to download images from, and the key (<c>ServerKeys.CacheKeyFor</c>) that keeps its cached
/// images apart from every other server's.</summary>
public sealed record ImageSource(IMediaServer Server, string CacheKey);

/// <summary>Resolves an <see cref="ImageRef"/> at a width bucket to a decoded bitmap: memory cache, then disk cache
/// (downloading if needed), then decode off the UI thread, at the bucket's width or the picture's own if that's smaller. Every bitmap handed out is counted as displayed
/// until <see cref="Release"/>, so evicted bitmaps are disposed as soon as nothing shows them.</summary>
public sealed class ImageLoader(Func<ImageSource?> source, DiskImageCache disk, DisplayTrackedCache<string, Bitmap> memory)
{
    public static string KeyFor(string cacheKey, ImageRef image, int bucket) => $"{cacheKey}_{image.ItemId}_{image.Kind}_{image.Tag}_{bucket}";

    public bool TryAcquireCached(ImageRef image, int bucket, out Bitmap bitmap)
    {
        if (source() is { } current) return memory.TryAcquire(KeyFor(current.CacheKey, image, bucket), out bitmap);
        bitmap = null!;
        return false;
    }

    /// <returns>A bitmap the caller now displays (and must <see cref="Release"/>), or null.</returns>
    public async Task<Bitmap?> AcquireAsync(ImageRef image, int bucket, CancellationToken ct)
    {
        if (source() is not { } current) return null;
        var key = KeyFor(current.CacheKey, image, bucket);
        if (memory.TryAcquire(key, out var cached)) return cached;

        var uri = current.Server.GetImageUri(image, bucket);
        var path = await disk.GetFileAsync(uri, key, ct).ConfigureAwait(false);
        if (path is null) return null;

        Bitmap? bitmap;
        try
        {
            bitmap = await Task.Run(() => Decode(path, bucket, missingThrows: true), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Evicted between the hit and the decode (another download needed the room): fetch it once more.
            path = await disk.GetFileAsync(uri, key, ct).ConfigureAwait(false);
            if (path is null) return null;
            bitmap = await Task.Run(() => Decode(path, bucket, missingThrows: false), ct).ConfigureAwait(false);
        }
        if (bitmap is null) return null;
        // Another caller may have decoded the same key meanwhile; keep the cached one and drop ours.
        if (memory.TryAcquire(key, out var raced))
        {
            bitmap.Dispose();
            return raced;
        }
        memory.AddAndAcquire(key, bitmap);
        return bitmap;
    }

    public void Release(Bitmap bitmap) => memory.Release(bitmap);

    /// <summary>The image's encoded bytes at a width bucket, through the disk cache (for Windows' media controls, which
    /// decode it themselves). Null when there's no server or the download failed.</summary>
    public async Task<byte[]?> GetBytesAsync(ImageRef image, int bucket, CancellationToken ct)
    {
        if (source() is not { } current) return null;
        var key = KeyFor(current.CacheKey, image, bucket);
        var uri = current.Server.GetImageUri(image, bucket);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var path = await disk.GetFileAsync(uri, key, ct).ConfigureAwait(false);
            if (path is null) return null;
            try
            {
                return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // Evicted between the hit and the read: fetch it once more.
            }
        }
        return null;
    }

    /// <param name="missingThrows">When true, a file that's gone throws (the caller downloads it again); otherwise it
    /// decodes as null.</param>
    private static Bitmap? Decode(string path, int width, bool missingThrows)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            // Enlarging a small picture here would only cost memory: it's stretched to its place when drawn.
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            var own = codec?.Info.Width ?? width;
            using var stream = new MemoryStream(bytes, writable: false);
            return Bitmap.DecodeToWidth(stream, Math.Clamp(own, 1, width), BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException && !missingThrows)
        {
            return null;
        }
        catch (Exception e) when (e is not (FileNotFoundException or DirectoryNotFoundException)
                                  && e is IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidOperationException or NullReferenceException)
        {
            // A truncated or non-image file: drop it so the next attempt downloads again.
            try { File.Delete(path); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }
}
