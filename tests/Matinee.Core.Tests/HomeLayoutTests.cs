using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class HomeLayoutTests
{
    private static readonly MediaLibrary Movies = new("m", "Movies", LibraryKind.Movies);
    private static readonly MediaLibrary Shows = new("s", "Shows", LibraryKind.Shows);
    private static readonly MediaLibrary Box = new("c", "Box", LibraryKind.Collections);

    private static string[] Ids(IEnumerable<HomeLayoutRow> rows) => [.. rows.Select(r => r.Row.Id)];

    private static bool VisibleOf(IEnumerable<HomeLayoutRow> rows, string id) => rows.Single(r => r.Row.Id == id).Visible;

    [Fact]
    public void AvailableIsDefaultOrder()
    {
        var available = HomeLayout.Available([Movies, Box, Shows]);

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m", "latest:s", "favorites:s"],
            available.Select(r => r.Id));
        Assert.All(available, r => Assert.Equal(!r.Id.StartsWith("favorites:", StringComparison.Ordinal), r.VisibleByDefault));
        Assert.Equal("Next Up", available[0].Title);
        Assert.Equal("Continue Watching", available[1].Title);
        Assert.Equal("Recently added in Movies", available[2].Title);
        Assert.Equal("Favorites in Shows", available[5].Title);
        Assert.Equal(Shows, available[5].Library);
        Assert.Equal(HomeRowKind.Favorites, available[5].Kind);
    }

    [Fact]
    public void PlaylistsGetNoRows()
    {
        var available = HomeLayout.Available([new("p", "Playlists", LibraryKind.Playlists), Movies]);

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], available.Select(r => r.Id));
    }

    [Fact]
    public void NoSavedChoicesGivesDefault()
    {
        var available = HomeLayout.Available([Movies]);

        var rows = HomeLayout.Resolve(available, []);

        Assert.Equal(available.Select(r => r.Id), Ids(rows));
        Assert.All(rows, r => Assert.Equal(r.Row.VisibleByDefault, r.Visible));
        Assert.Equal(rows, HomeLayout.Default(available));
    }

    [Fact]
    public void SavedOrderAndVisibilityWin()
    {
        var rows = HomeLayout.Resolve(HomeLayout.Available([Movies]), [new("latest:m", true), new("next-up", false)]);

        Assert.Equal(["latest:m", "next-up", "continue-watching", "favorites:m"], Ids(rows));
        Assert.False(VisibleOf(rows, "next-up"));
        Assert.True(VisibleOf(rows, "continue-watching"));
    }

    [Fact]
    public void NewLibraryGoesToTheEnd()
    {
        HomeRowChoice[] saved =
            [new("favorites:m", true), new("latest:m", true), new("continue-watching", true), new("next-up", true)];

        var rows = HomeLayout.Resolve(HomeLayout.Available([Movies, Shows]), saved);

        Assert.Equal(["favorites:m", "latest:m", "continue-watching", "next-up", "latest:s", "favorites:s"], Ids(rows));
        Assert.True(VisibleOf(rows, "latest:s"));
        Assert.False(VisibleOf(rows, "favorites:s"));
    }

    [Fact]
    public void GoneLibraryKeepsItsChoice()
    {
        var gone = new MediaLibrary("x", "Old", LibraryKind.Movies);
        HomeRowChoice[] saved = [new("latest:x", false), new("next-up", true)];

        var without = HomeLayout.Resolve(HomeLayout.Available([Movies]), saved);
        Assert.DoesNotContain("latest:x", Ids(without));

        var merged = HomeLayout.Merge(without, saved);
        Assert.Equal(new HomeRowChoice("latest:x", false), merged[^1]);
        Assert.Equal(without.Count + 1, merged.Count);

        var back = HomeLayout.Resolve(HomeLayout.Available([Movies, gone]), merged);
        Assert.False(VisibleOf(back, "latest:x"));
    }

    [Fact]
    public void UnknownIdsAreKept()
    {
        HomeRowChoice[] saved = [new("playlists:1", true)];
        var rows = HomeLayout.Resolve(HomeLayout.Available([Movies]), saved);

        Assert.Contains(new HomeRowChoice("playlists:1", true), HomeLayout.Merge(rows, saved));
    }

    [Fact]
    public void DuplicateSavedIdFirstWins()
    {
        var rows = HomeLayout.Resolve(HomeLayout.Available([Movies]), [new("next-up", false), new("next-up", true)]);

        Assert.Single(rows, r => r.Row.Id == "next-up");
        Assert.False(VisibleOf(rows, "next-up"));
    }

    [Fact]
    public void MergeWritesShownRowsInOrder()
    {
        var rows = HomeLayout.Default(HomeLayout.Available([Movies]));

        var merged = HomeLayout.Merge(rows, []);

        Assert.Equal(rows.Select(r => new HomeRowChoice(r.Row.Id, r.Visible)), merged);
    }

    [Fact]
    public void SameNamedLibrariesStayApart()
    {
        var available = HomeLayout.Available([new("a", "Movies", LibraryKind.Movies), new("b", "Movies", LibraryKind.Movies)]);

        Assert.Equal(6, available.Select(r => r.Id).Distinct().Count());
    }
}
