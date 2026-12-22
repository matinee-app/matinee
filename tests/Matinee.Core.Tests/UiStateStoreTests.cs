using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class UiStateStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "ui-state.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static readonly WindowPlacement Placement = new(-1600, 120, 1400, 900, true);

    [Fact]
    public void MissingFileIsEmpty()
    {
        Assert.Null(new UiStateStore(_dir).Load().Window);
    }

    [Fact]
    public void WindowAndFullscreenRoundTripWithoutLosingEachOther()
    {
        new UiStateStore(_dir).SaveWindow(Placement);
        Assert.Equal(new UiState(Placement, IsFullscreen: false), new UiStateStore(_dir).Load());

        new UiStateStore(_dir).SaveFullscreen(true);
        Assert.Equal(new UiState(Placement, IsFullscreen: true), new UiStateStore(_dir).Load());

        new UiStateStore(_dir).SaveWindow(Placement with { X = 0 });
        Assert.Equal(new UiState(Placement with { X = 0 }, IsFullscreen: true), new UiStateStore(_dir).Load());
    }

    [Fact]
    public void CorruptFileReadsAsEmpty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");

        Assert.Null(new UiStateStore(_dir).Load().Window);
    }

    [Fact]
    public void SavingTheWindowKeepsLegacyQueries()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{"Window":null,"Queries":{"lib-1":{"Sort":"DateAdded","Descending":true,"UnwatchedOnly":true,"FavoritesOnly":false,"Genres":["Drama"]}}}""");

        new UiStateStore(_dir).SaveWindow(Placement);

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FilePath));
        var entry = doc.RootElement.GetProperty("Queries").GetProperty("lib-1");
        Assert.Equal("DateAdded", entry.GetProperty("Sort").GetString());
        Assert.True(entry.GetProperty("Descending").GetBoolean());
        Assert.True(entry.GetProperty("UnwatchedOnly").GetBoolean());
        Assert.Equal("Drama", entry.GetProperty("Genres")[0].GetString());
        Assert.Equal(Placement, new UiStateStore(_dir).Load().Window);
    }
}
