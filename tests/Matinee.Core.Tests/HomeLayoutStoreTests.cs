using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class HomeLayoutStoreTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "home-layout.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private HomeLayoutStore Reopen(HomeLayoutStore store)
    {
        Assert.True(store.Flush(Wait));
        return new HomeLayoutStore(_dir);
    }

    [Fact]
    public void MissingFileLoadsEmpty() => Assert.Empty(new HomeLayoutStore(_dir).Load());

    [Fact]
    public void CorruptFileLoadsEmpty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{not json");

        Assert.Empty(new HomeLayoutStore(_dir).Load());
    }

    [Fact]
    public void SaveRoundTripsThroughANewStore()
    {
        var store = new HomeLayoutStore(_dir);
        HomeRowChoice[] rows = [new("latest:m", true), new("next-up", false)];

        store.Save(rows);

        Assert.Equal(rows, store.Load());
        Assert.Equal(rows, Reopen(store).Load());
    }

    [Fact]
    public void SaveBumpsVersion()
    {
        var store = new HomeLayoutStore(_dir);
        Assert.Equal(0, store.Version);

        store.Save([new("next-up", true)]);
        var first = store.Version;
        store.Save([new("next-up", false)]);

        Assert.NotEqual(0, first);
        Assert.NotEqual(first, store.Version);
        Reopen(store);
    }

    [Fact]
    public void FileUsesCamelCaseNames()
    {
        var store = new HomeLayoutStore(_dir);
        store.Save([new("next-up", true)]);
        Assert.True(store.Flush(Wait));

        var text = File.ReadAllText(FilePath);
        Assert.Contains("\"rows\"", text);
        Assert.Contains("\"id\"", text);
        Assert.Contains("\"visible\"", text);
    }

    [Fact]
    public void BlankIdsAreDropped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "rows": [ { "id": " ", "visible": true }, { "visible": true }, { "id": "next-up", "visible": false } ] }""");

        Assert.Equal([new HomeRowChoice("next-up", false)], new HomeLayoutStore(_dir).Load());
    }

    [Fact]
    public void MissingRowsMemberLoadsEmpty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{}");

        Assert.Empty(new HomeLayoutStore(_dir).Load());
    }

    [Fact]
    public void FileLockedAtTheFirstReadIsReadOnceItCanBe()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "rows": [ { "id": "next-up", "visible": false } ] }""");
        var store = new HomeLayoutStore(_dir);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Empty(store.Load());

        Assert.Equal([new HomeRowChoice("next-up", false)], store.Load());
    }
}
