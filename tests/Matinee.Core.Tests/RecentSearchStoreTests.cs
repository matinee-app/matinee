using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class RecentSearchStoreTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "recent-searches.json");

    private readonly List<RecentSearchStore> _stores = [];

    /// <summary>The stores write in the background: every write ends before the folder goes.</summary>
    public void Dispose()
    {
        foreach (var store in _stores) store.Flush(Timeout.InfiniteTimeSpan);
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        if (File.Exists(_dir)) File.Delete(_dir);
    }

    private RecentSearchStore Open()
    {
        var store = new RecentSearchStore(_dir);
        _stores.Add(store);
        return store;
    }

    private RecentSearchStore Reopen(RecentSearchStore store)
    {
        Assert.True(store.Flush(Wait));
        return Open();
    }

    [Fact]
    public void AddPutsNewestFirst()
    {
        var store = Open();
        store.Add("a1");

        Assert.Equal(["b2", "a1"], store.Add("b2"));
        Assert.Equal(["b2", "a1"], Reopen(store).Load());
    }

    [Fact]
    public void AddTrimsAndMovesDuplicateToTop()
    {
        var store = Open();
        store.Add("Dune");
        store.Add("Alien");

        Assert.Equal(["dune", "Alien"], store.Add(" dune "));
    }

    [Fact]
    public void KeepsFive()
    {
        var store = Open();
        for (var i = 1; i <= 6; i++) store.Add($"q{i}");

        Assert.Equal(["q6", "q5", "q4", "q3", "q2"], store.Load());
        Assert.Equal(["q6", "q5", "q4", "q3", "q2"], Reopen(store).Load());
    }

    [Fact]
    public void RemoveIsCaseInsensitive()
    {
        var store = Open();
        store.Add("Dune");
        store.Add("Alien");

        Assert.Equal(["Alien"], store.Remove("DUNE"));
        Assert.Equal(["Alien"], Reopen(store).Load());
    }

    [Fact]
    public void ClearEmptiesAndPersists()
    {
        var store = Open();
        store.Add("Dune");

        Assert.Empty(store.Clear());
        Assert.Empty(Reopen(store).Load());
    }

    [Fact]
    public void CorruptFileReadsEmpty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{nope");
        var store = Open();

        Assert.Empty(store.Load());
        Assert.Equal(["x"], store.Add("x"));
        Assert.Equal(["x"], Reopen(store).Load());
    }

    [Fact]
    public void BlankAndExtraEntriesDropped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """["a",null,"  ","b","c","d","e","f","g"]""");

        Assert.Equal(["a", "b", "c", "d", "e"], Open().Load());
    }

    [Fact]
    public void UnwritableFolderKeepsListInMemory()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_dir)!);
        File.WriteAllText(_dir, "a file where the folder should be");
        var store = Open();

        Assert.Equal(["x"], store.Add("x"));
        Assert.True(store.Flush(Wait));
        Assert.Equal(["x"], store.Load());
    }

    [Fact]
    public void AddIgnoresBlank()
    {
        var store = Open();

        Assert.Empty(store.Add("  "));
        Assert.True(store.Flush(Wait));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void RemoveNullChangesNothing()
    {
        var store = Open();
        store.Add("Dune");

        Assert.Equal(["Dune"], store.Remove(null));
        Assert.True(store.Flush(Wait));
    }

    [Fact]
    public void RemoveMissingWritesNothing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """["Dune"]""");
        var store = Open();
        var written = File.GetLastWriteTimeUtc(FilePath);
        File.SetLastWriteTimeUtc(FilePath, written.AddDays(-1));

        Assert.Equal(["Dune"], store.Remove("Alien"));
        Assert.True(store.Flush(Wait));
        Assert.Equal(written.AddDays(-1), File.GetLastWriteTimeUtc(FilePath));
    }

    [Fact]
    public async Task PreloadReadsTheFileAhead()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """["Dune"]""");
        var store = Open();

        await store.PreloadAsync();
        File.Delete(FilePath);

        Assert.Equal(["Dune"], store.Load());
    }

    [Fact]
    public async Task FileLockedAtTheFirstReadKeepsItsSearchesWhenANewOneIsAdded()
    {
        WriteFile("""["Dune","Alien"]""");
        var store = Open();
        using (Lock())
        {
            await store.PreloadAsync();
            Assert.Empty(store.Load());
        }

        Assert.Equal(["Heat", "Dune", "Alien"], store.Add("Heat"));
        Assert.Equal(["Heat", "Dune", "Alien"], Reopen(store).Load());
    }

    [Fact]
    public void SearchesAddedWhileTheFileIsLockedGoOnTopOfTheFilesOnceItCanBeRead()
    {
        WriteFile("""["Dune","Alien"]""");
        var store = Open();
        using (Lock())
        {
            Assert.Equal(["ALIEN"], store.Add("ALIEN"));
            Assert.True(store.Flush(Wait));
        }

        Assert.Equal(["ALIEN", "Dune"], store.Load());
        store.Add("Heat");
        Assert.Equal(["Heat", "ALIEN", "Dune"], Reopen(store).Load());
    }

    [Fact]
    public void ClearWhileTheFileIsLockedAlsoClearsTheFilesSearches()
    {
        WriteFile("""["Dune"]""");
        var store = Open();
        using (Lock())
        {
            store.Clear();
            Assert.True(store.Flush(Wait));
        }

        Assert.Empty(store.Load());
    }

    private void WriteFile(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, json);
    }

    /// <summary>Holds the file as antivirus or a sync client does: nobody else can read it.</summary>
    private FileStream Lock() => new(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
}
