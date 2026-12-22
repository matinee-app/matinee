using Matinee.Core.Tracks;

namespace Matinee.Core.Tests;

public sealed class TrackMemoryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "track-memory.json");
    private static readonly TrackPreference EngFull = new("eng", SubtitleMode.Full, "eng");
    private static readonly TrackPreference JpnForced = new("jpn", SubtitleMode.ForcedOnly, "eng");

    public TrackMemoryStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void RememberPickKeepsPreviousSubtitleLanguageWhenTurnedOff()
    {
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", EngFull);

        store.RememberPick("series-1", new AudioTrack(1, "jpn", "Japanese", true), null);

        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Off, "eng"), store.Get("series-1"));
    }

    [Fact]
    public async Task TrySaveAsyncReturnsFalseWhenDirectoryIsAFile()
    {
        var file = Path.Combine(_dir, "not-a-dir");
        await File.WriteAllTextAsync(file, "x");
        var store = new TrackMemoryStore(file);
        store.Set("series-1", EngFull);

        Assert.False(await store.TrySaveAsync());
    }

    [Fact]
    public async Task TrySaveAsyncReturnsTrueAndWrites()
    {
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", EngFull);

        Assert.True(await store.TrySaveAsync());
        Assert.Equal(EngFull, new TrackMemoryStore(_dir).Get("series-1"));
    }

    [Fact]
    public async Task LockedFileLoadsEmpty()
    {
        var first = new TrackMemoryStore(_dir);
        first.Set("series-1", EngFull);
        await first.SaveAsync(CancellationToken.None);

        using var locked = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(new TrackMemoryStore(_dir).Get("series-1"));
    }

    [Fact]
    public async Task FileLockedAtTheFirstReadKeepsItsChoicesWhenANewOneIsSaved()
    {
        await SaveToFileAsync(("series-1", EngFull), ("series-2", EngFull));
        var store = new TrackMemoryStore(_dir);
        using (Lock()) Assert.Null(store.Get("series-1"));

        store.Set("series-2", JpnForced);
        await store.SaveAsync(CancellationToken.None);

        var reloaded = new TrackMemoryStore(_dir);
        Assert.Equal(EngFull, reloaded.Get("series-1"));
        Assert.Equal(JpnForced, reloaded.Get("series-2"));
    }

    [Fact]
    public async Task SavingWhileTheFileIsStillLockedFailsAndTheNextSaveKeepsBothOldAndNewChoices()
    {
        await SaveToFileAsync(("series-1", EngFull), ("series-2", EngFull));
        var store = new TrackMemoryStore(_dir);
        using (Lock())
        {
            store.Set("series-2", JpnForced);
            Assert.False(await store.TrySaveAsync());
            Assert.Equal(JpnForced, store.Get("series-2"));
        }

        Assert.True(await store.TrySaveAsync());

        var reloaded = new TrackMemoryStore(_dir);
        Assert.Equal(EngFull, reloaded.Get("series-1"));
        Assert.Equal(JpnForced, reloaded.Get("series-2"));
    }

    [Fact]
    public async Task SubtitlesTurnedOffWhileTheFileIsLockedKeepTheLanguageInTheFile()
    {
        await SaveToFileAsync(("series-1", EngFull));
        var store = new TrackMemoryStore(_dir);
        using (Lock()) store.RememberPick("series-1", new AudioTrack(1, "jpn", "Japanese", true), null);

        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Off, "eng"), store.Get("series-1"));
    }

    private async Task SaveToFileAsync(params (string SeriesId, TrackPreference Preference)[] entries)
    {
        var store = new TrackMemoryStore(_dir);
        foreach (var (seriesId, preference) in entries) store.Set(seriesId, preference);
        await store.SaveAsync(CancellationToken.None);
    }

    /// <summary>Holds the file as antivirus or a sync client does: nobody else can read it.</summary>
    private FileStream Lock() => new(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public async Task SaveLeavesNoTmpFile()
    {
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", EngFull);
        await store.SaveAsync(CancellationToken.None);
        await store.SaveAsync(CancellationToken.None);

        Assert.Equal(["track-memory.json"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public async Task RoundTripsAcrossInstances()
    {
        var first = new TrackMemoryStore(_dir);
        first.Set("series-1", EngFull);
        first.Set("series-2", JpnForced);
        await first.SaveAsync(CancellationToken.None);

        var second = new TrackMemoryStore(_dir);
        Assert.Equal(EngFull, second.Get("series-1"));
        Assert.Equal(JpnForced, second.Get("series-2"));
    }

    [Fact]
    public async Task EnumsAreWrittenAsStrings()
    {
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", JpnForced);
        await store.SaveAsync(CancellationToken.None);
        Assert.Contains("\"ForcedOnly\"", await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public void UnknownSeriesReturnsNull()
    {
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", EngFull);
        Assert.Null(store.Get("series-2"));
    }

    [Fact]
    public void MissingFileStartsEmpty()
    {
        Assert.Null(new TrackMemoryStore(_dir).Get("series-1"));
    }

    [Fact]
    public async Task CorruptFileStartsEmptyAndIsOverwrittenOnSave()
    {
        await File.WriteAllTextAsync(FilePath, "{not json");
        var store = new TrackMemoryStore(_dir);
        Assert.Null(store.Get("series-1"));

        store.Set("series-1", EngFull);
        await store.SaveAsync(CancellationToken.None);
        Assert.Equal(EngFull, new TrackMemoryStore(_dir).Get("series-1"));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task SetOverwritesPreviousPreference()
    {
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", EngFull);
        store.Set("series-1", JpnForced);
        await store.SaveAsync(CancellationToken.None);
        Assert.Equal(JpnForced, new TrackMemoryStore(_dir).Get("series-1"));
    }

    [Fact]
    public async Task OverlappingSavesAndSetsDoNotThrow()
    {
        // Plan 3 saves on every mid-playback track change; quick audio + subtitle changes overlap.
        var store = new TrackMemoryStore(_dir);
        var saves = Enumerable.Range(0, 50).Select(i =>
        {
            store.Set($"series-{i}", EngFull);
            return Task.Run(() => store.SaveAsync(CancellationToken.None));
        }).ToArray();
        await Task.WhenAll(saves);
        await store.SaveAsync(CancellationToken.None);

        var reloaded = new TrackMemoryStore(_dir);
        Assert.All(Enumerable.Range(0, 50), i => Assert.Equal(EngFull, reloaded.Get($"series-{i}")));
    }

    [Fact]
    public async Task LockedFileStartsEmptyInsteadOfThrowing()
    {
        await File.WriteAllTextAsync(FilePath, """{"series-1":{"AudioLanguage":"eng","SubtitleMode":"Off","SubtitleLanguage":null}}""");
        using var exclusive = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Null(new TrackMemoryStore(_dir).Get("series-1"));
    }

    [Fact]
    public async Task SubtitleTitleRoundTripsAndOldFilesLoadWithoutIt()
    {
        var withTitle = new TrackPreference("eng", SubtitleMode.Full, "eng", "Basic Subtitles [iKaos]");
        var store = new TrackMemoryStore(_dir);
        store.Set("series-1", withTitle);
        await store.SaveAsync(CancellationToken.None);
        Assert.Equal(withTitle, new TrackMemoryStore(_dir).Get("series-1"));

        // A file written before titles were remembered.
        await File.WriteAllTextAsync(FilePath, """{"series-2":{"AudioLanguage":"eng","SubtitleMode":"Full","SubtitleLanguage":"eng"}}""");
        Assert.Equal(new TrackPreference("eng", SubtitleMode.Full, "eng"), new TrackMemoryStore(_dir).Get("series-2"));
    }

    [Fact]
    public async Task CreatesDataDirectoryIfMissing()
    {
        var nested = Path.Combine(_dir, "does", "not", "exist");
        var store = new TrackMemoryStore(nested);
        store.Set("series-1", EngFull);
        await store.SaveAsync(CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(nested, "track-memory.json")));
    }
}
