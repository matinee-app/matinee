using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class RailLayoutTests
{
    private static readonly MediaLibrary Box = new("c", "Collections", LibraryKind.Collections);
    private static readonly MediaLibrary Movies = new("m", "Movies", LibraryKind.Movies);
    private static readonly MediaLibrary Lists = new("p", "Playlists", LibraryKind.Playlists);
    private static readonly MediaLibrary Kids = new("k", "Kids movies", LibraryKind.Movies);
    private static readonly MediaLibrary Shows = new("s", "Shows", LibraryKind.Shows);

    /// <summary>The ids in order; a hidden one starts with "-".</summary>
    private static string[] Show(IEnumerable<RailEntry> entries) =>
        [.. entries.Select(e => e.Visible ? e.Library.Id : "-" + e.Library.Id)];

    [Fact]
    public void WithoutChoicesTheServersOrderHoldsWithinEachGroup() =>
        Assert.Equal(["m", "k", "s", "c", "p"], Show(RailLayout.Resolve([Box, Movies, Lists, Kids, Shows], [])));

    [Fact]
    public void SavedChoicesApplyWithinTheirGroupAndNewLibrariesComeLastInTheirs()
    {
        LayoutChoice[] saved = [new("p", true), new("k", false), new("c", true), new("m", true)];

        Assert.Equal(["-k", "m", "s", "p", "c"], Show(RailLayout.Resolve([Shows, Box, Movies, Lists, Kids], saved)));
    }

    [Fact]
    public void AMissingLibraryKeepsItsChoice()
    {
        LayoutChoice[] saved = [new("gone", false), new("m", true)];

        var merged = RailLayout.Merge(RailLayout.Resolve([Movies], saved), saved);

        Assert.Equal([new LayoutChoice("m", true), new LayoutChoice("gone", false)], merged);
    }

    [Fact]
    public void ALibraryListedTwiceGetsOneEntry() =>
        Assert.Equal(["m"], Show(RailLayout.Resolve([Movies, Movies], [])));
}
