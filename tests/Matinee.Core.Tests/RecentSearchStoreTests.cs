using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class RecentSearchStoreTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "recent-searches.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        if (File.Exists(_dir)) File.Delete(_dir);
    }

    private RecentSearchStore Reopen(RecentSearchStore store)
    {
        Assert.True(store.Flush(Wait));
        return new RecentSearchStore(_dir);
    }

    [Fact]
    public void AddPutsNewestFirst()
    {
        var store = new RecentSearchStore(_dir);
        store.Add("a1");

        Assert.Equal(["b2", "a1"], store.Add("b2"));
        Assert.Equal(["b2", "a1"], Reopen(store).Load());
    }

    [Fact]
    public void AddTrimsAndMovesDuplicateToTop()
    {
        var store = new RecentSearchStore(_dir);
        store.Add("Dune");
        store.Add("Alien");

        Assert.Equal(["dune", "Alien"], store.Add(" dune "));
    }

    [Fact]
    public void KeepsFive()
    {
        var store = new RecentSearchStore(_dir);
        for (var i = 1; i <= 6; i++) store.Add($"q{i}");

        Assert.Equal(["q6", "q5", "q4", "q3", "q2"], store.Load());
        Assert.Equal(["q6", "q5", "q4", "q3", "q2"], Reopen(store).Load());
    }

    [Fact]
    public void RemoveIsCaseInsensitive()
    {
        var store = new RecentSearchStore(_dir);
        store.Add("Dune");
        store.Add("Alien");

        Assert.Equal(["Alien"], store.Remove("DUNE"));
        Assert.Equal(["Alien"], Reopen(store).Load());
    }

    [Fact]
    public void ClearEmptiesAndPersists()
    {
        var store = new RecentSearchStore(_dir);
        store.Add("Dune");

        Assert.Empty(store.Clear());
        Assert.Empty(Reopen(store).Load());
    }

    [Fact]
    public void CorruptFileReadsEmpty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{nope");
        var store = new RecentSearchStore(_dir);

        Assert.Empty(store.Load());
        Assert.Equal(["x"], store.Add("x"));
        Assert.Equal(["x"], Reopen(store).Load());
    }

    [Fact]
    public void BlankAndExtraEntriesDropped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """["a",null,"  ","b","c","d","e","f","g"]""");

        Assert.Equal(["a", "b", "c", "d", "e"], new RecentSearchStore(_dir).Load());
    }

    [Fact]
    public void UnwritableFolderKeepsListInMemory()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_dir)!);
        File.WriteAllText(_dir, "a file where the folder should be");
        var store = new RecentSearchStore(_dir);

        Assert.Equal(["x"], store.Add("x"));
        Assert.True(store.Flush(Wait));
        Assert.Equal(["x"], store.Load());
    }

    [Fact]
    public void AddIgnoresBlank()
    {
        var store = new RecentSearchStore(_dir);

        Assert.Empty(store.Add("  "));
        Assert.True(store.Flush(Wait));
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void RemoveNullChangesNothing()
    {
        var store = new RecentSearchStore(_dir);
        store.Add("Dune");

        Assert.Equal(["Dune"], store.Remove(null));
        Assert.True(store.Flush(Wait));
    }

    [Fact]
    public void RemoveMissingWritesNothing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """["Dune"]""");
        var store = new RecentSearchStore(_dir);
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
        var store = new RecentSearchStore(_dir);

        await store.PreloadAsync();
        File.Delete(FilePath);

        Assert.Equal(["Dune"], store.Load());
    }
}
