using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Matinee.App.Playback;

/// <summary>Which video a set of thumbnails belongs to. A replaced file on the server (another release) changes the
/// duration or the bitrate, so its old thumbnails are never shown for it. <paramref name="ServerKey"/> keeps two servers'
/// thumbnails apart (<c>ServerKeys.CacheKeyFor</c>).</summary>
public sealed record PreviewCacheKey(string ServerKey, string ItemId, string MediaSourceId, TimeSpan Duration, long? Bitrate)
{
    /// <summary>A hash: no ID, URL or header ends up in a folder name.</summary>
    public string FolderName { get; } = Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes($"{ServerKey}|{ItemId}|{MediaSourceId}|{Duration.Ticks}|{Bitrate}")))[..32];
}

/// <summary>One video's saved thumbnails. Used from the previews' background loop.</summary>
public interface IPreviewStore
{
    /// <summary>Every whole thumbnail saved for this video, by slot.</summary>
    IReadOnlyDictionary<int, byte[]> Load();

    /// <summary>Keeps one thumbnail. Never throws: if the disk says no, the slot just isn't kept.</summary>
    void Save(int slot, byte[] jpeg);
}

/// <summary>
/// Seek-bar thumbnails on disk: one folder per video (<c>&lt;slot&gt;.jpg</c> files, written to a <c>.tmp</c> and
/// moved over, so a crash never leaves half a thumbnail that gets shown), within a size limit. Over the limit, whole
/// videos go, least recently played first (a folder's last-write time is when it was last opened); the video being
/// played is never removed. One Matinee at a time, like the image cache.
/// </summary>
public sealed class PreviewDiskCache(string directory)
{
    /// <summary>Test hook: runs before each folder is deleted (a test makes the disk slow).</summary>
    internal Action<string>? BeforeDelete { get; set; }

    /// <summary>The trim started last (tests await it).</summary>
    internal Task Trimmed { get; private set; } = Task.CompletedTask;

    /// <summary>The store for <paramref name="key"/>, marked as just played; the others are trimmed to
    /// <paramref name="limitBytes"/> in the background.</summary>
    public IPreviewStore Open(PreviewCacheKey key, long limitBytes)
    {
        var folder = Path.Combine(directory, key.FolderName);
        try
        {
            Directory.CreateDirectory(folder);
            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        TrimAsync(limitBytes, key); // deleting other videos' files can take a while: never on the caller's thread
        return new Store(folder);
    }

    private readonly Lock _trimGate = new();

    /// <summary><see cref="Trim"/> on a background thread, one trim at a time, in call order. Never faults.</summary>
    public Task TrimAsync(long limitBytes, PreviewCacheKey? keep = null)
    {
        lock (_trimGate)
            return Trimmed = Trimmed.ContinueWith(_ => Trim(limitBytes, keep), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>Deletes whole videos, least recently played first, until the total is at most
    /// <paramref name="limitBytes"/> or only <paramref name="keep"/> is left.</summary>
    public void Trim(long limitBytes, PreviewCacheKey? keep = null)
    {
        var folders = Folders();
        var total = folders.Sum(f => f.Bytes);
        foreach (var (path, bytes, _) in folders.OrderBy(f => f.LastPlayed))
        {
            if (total <= limitBytes) return;
            if (keep is not null && Path.GetFileName(path) == keep.FolderName) continue;
            try
            {
                BeforeDelete?.Invoke(path);
                Directory.Delete(path, recursive: true);
                total -= bytes;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public long TotalBytes() => Folders().Sum(f => f.Bytes);

    private List<(string Path, long Bytes, DateTime LastPlayed)> Folders()
    {
        var result = new List<(string, long, DateTime)>();
        try
        {
            if (!Directory.Exists(directory)) return result;
            foreach (var folder in new DirectoryInfo(directory).EnumerateDirectories())
            {
                long bytes = 0;
                foreach (var file in folder.EnumerateFiles()) bytes += file.Length;
                result.Add((folder.FullName, bytes, folder.LastWriteTimeUtc));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return result;
    }

    private sealed class Store(string folder) : IPreviewStore
    {
        public IReadOnlyDictionary<int, byte[]> Load()
        {
            var slots = new Dictionary<int, byte[]>();
            try
            {
                if (!Directory.Exists(folder)) return slots;
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    var name = Path.GetFileName(file);
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(file); // a write that never finished
                        continue;
                    }
                    if (!name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                        || !int.TryParse(name[..^4], NumberStyles.None, CultureInfo.InvariantCulture, out var slot)) continue;
                    var bytes = File.ReadAllBytes(file);
                    if (PreviewJpeg.LooksComplete(bytes)) slots[slot] = bytes;
                    else TryDelete(file); // torn or empty: made again
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            return slots;
        }

        public void Save(int slot, byte[] jpeg)
        {
            var target = Path.Combine(folder, slot.ToString(CultureInfo.InvariantCulture) + ".jpg");
            var temp = target + ".tmp";
            try
            {
                File.WriteAllBytes(temp, jpeg);
                File.Move(temp, target, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TryDelete(temp);
            }
        }

        private static void TryDelete(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
