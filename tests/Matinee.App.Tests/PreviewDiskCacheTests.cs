using Matinee.App.Playback;

namespace Matinee.App.Tests;

public sealed class PreviewDiskCacheTests : IDisposable
{
    private const long MiB = 1024 * 1024;
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static PreviewCacheKey Key(string item, long? bitrate = 8_000_000) =>
        new("srv", item, "ms-" + item, TimeSpan.FromMinutes(24), bitrate);

    /// <summary>Bytes that pass for a whole JPEG.</summary>
    private static byte[] Jpeg(int size, byte fill = 7)
    {
        var bytes = new byte[Math.Max(4, size)];
        Array.Fill(bytes, fill);
        (bytes[0], bytes[1], bytes[^2], bytes[^1]) = ((byte)0xFF, (byte)0xD8, (byte)0xFF, (byte)0xD9);
        return bytes;
    }

    private string Folder(PreviewCacheKey key) => Path.Combine(_dir.Path, key.FolderName);

    private void Age(PreviewCacheKey key, int minutesAgo) =>
        Directory.SetLastWriteTimeUtc(Folder(key), DateTime.UtcNow - TimeSpan.FromMinutes(minutesAgo));

    [Fact]
    public void PreviewFoldersDifferByServer()
    {
        var one = new PreviewCacheKey("srv1", "v", "ms", TimeSpan.FromMinutes(24), null);
        var two = new PreviewCacheKey("srv2", "v", "ms", TimeSpan.FromMinutes(24), null);

        Assert.NotEqual(one.FolderName, two.FolderName);
    }

    [Fact]
    public void SavedSlotsLoadBack()
    {
        var store = new PreviewDiskCache(_dir.Path).Open(Key("a"), 200 * MiB);
        var three = Jpeg(100, 3);
        store.Save(3, three);
        store.Save(7, Jpeg(100, 7));

        var loaded = new PreviewDiskCache(_dir.Path).Open(Key("a"), 200 * MiB).Load();

        Assert.Equal([3, 7], loaded.Keys.Order());
        Assert.Equal(three, loaded[3]);
    }

    [Fact]
    public void OtherKeysDoNotSeeEachOther()
    {
        var cache = new PreviewDiskCache(_dir.Path);
        cache.Open(Key("a", 8_000_000), 200 * MiB).Save(1, Jpeg(100));

        Assert.Empty(cache.Open(Key("a", 9_000_000), 200 * MiB).Load());
    }

    [Fact]
    public void FolderNameHoldsNoIdsOrUrls()
    {
        var name = Key("item-secret").FolderName;

        Assert.Matches("^[0-9a-f]{32}$", name);
        Assert.DoesNotContain("item-secret", name);
    }

    [Fact]
    public void TornAndEmptyFilesAreSkippedAndRemoved()
    {
        var cache = new PreviewDiskCache(_dir.Path);
        var store = cache.Open(Key("a"), 200 * MiB);
        store.Save(1, Jpeg(100));
        var folder = Folder(Key("a"));
        File.WriteAllBytes(Path.Combine(folder, "5.jpg"), Jpeg(100)[..50]);
        File.WriteAllBytes(Path.Combine(folder, "6.jpg"), []);
        File.WriteAllBytes(Path.Combine(folder, "8.jpg.tmp"), Jpeg(100));
        File.WriteAllBytes(Path.Combine(folder, "notes.jpg"), Jpeg(100));

        var loaded = cache.Open(Key("a"), 200 * MiB).Load();

        Assert.Equal([1], loaded.Keys);
        Assert.False(File.Exists(Path.Combine(folder, "5.jpg")));
        Assert.False(File.Exists(Path.Combine(folder, "6.jpg")));
        Assert.False(File.Exists(Path.Combine(folder, "8.jpg.tmp")));
    }

    [Fact]
    public void TrimDropsLeastRecentlyPlayedFirst()
    {
        var cache = new PreviewDiskCache(_dir.Path);
        foreach (var (item, age) in new[] { ("a", 3), ("b", 2), ("c", 1) })
        {
            cache.Open(Key(item), 200 * MiB).Save(0, Jpeg((int)MiB));
            Age(Key(item), age);
        }

        cache.Trim((long)(2.5 * MiB));
        Assert.False(Directory.Exists(Folder(Key("a"))));
        Assert.True(Directory.Exists(Folder(Key("b"))));

        cache.Trim((long)(1.5 * MiB));
        Assert.False(Directory.Exists(Folder(Key("b"))));
        Assert.True(Directory.Exists(Folder(Key("c"))));
        Assert.True(cache.TotalBytes() <= 1.5 * MiB);
    }

    [Fact]
    public void TrimNeverDeletesTheKeptVideo()
    {
        var cache = new PreviewDiskCache(_dir.Path);
        cache.Open(Key("a"), 200 * MiB).Save(0, Jpeg((int)(3 * MiB)));

        cache.Trim(MiB, keep: Key("a"));

        Assert.True(Directory.Exists(Folder(Key("a"))));
    }

    [Fact]
    public async Task OpenMarksTheVideoAsJustPlayedAndTrimsTheRest()
    {
        var cache = new PreviewDiskCache(_dir.Path);
        cache.Open(Key("a"), 200 * MiB).Save(0, Jpeg((int)MiB));
        Age(Key("a"), 10);
        cache.Open(Key("b"), 200 * MiB).Save(0, Jpeg((int)MiB));
        Age(Key("b"), 5);

        cache.Open(Key("a"), (long)(1.5 * MiB)); // a is now the newest: b goes
        await cache.Trimmed;

        Assert.True(Directory.Exists(Folder(Key("a"))));
        Assert.False(Directory.Exists(Folder(Key("b"))));
    }

    [Fact]
    public void SaveSwallowsIoErrors()
    {
        var store = new PreviewDiskCache(_dir.Path).Open(Key("a"), 200 * MiB);
        Directory.Delete(Folder(Key("a")));
        File.WriteAllBytes(Folder(Key("a")), [1]); // a file where the folder was

        store.Save(1, Jpeg(100));
    }

    [Fact]
    public void MissingCacheFolderIsEmpty()
    {
        var cache = new PreviewDiskCache(Path.Combine(_dir.Path, "never-made"));
        Assert.Equal(0, cache.TotalBytes());
        cache.Trim(0);
    }

    [Fact]
    public async Task OpenDoesNotWaitForTheTrim()
    {
        var cache = new PreviewDiskCache(_dir.Path);
        cache.Open(Key("old"), 200 * MiB).Save(0, Jpeg((int)MiB));
        Age(Key("old"), 10);
        await cache.Trimmed;
        using var release = new ManualResetEventSlim();
        cache.BeforeDelete = _ => release.Wait(TimeSpan.FromSeconds(10)); // a slow disk

        var open = Task.Run(() => cache.Open(Key("new"), 0)); // everything but "new" must go
        var returned = await Task.WhenAny(open, Task.Delay(TimeSpan.FromSeconds(2))) == open;
        release.Set();
        await cache.Trimmed;

        Assert.True(returned, "Open waited for the deletes");
        Assert.False(Directory.Exists(Folder(Key("old"))));
        Assert.True(Directory.Exists(Folder(Key("new"))));
    }
}
