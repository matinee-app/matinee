using Matinee.Core.Account;

namespace Matinee.Core.Tests;

public sealed class ProfilePaletteTests
{
    private static Profile P(string id, string? color) => new(id, id, [], null, null, Color: color);

    [Fact]
    public void ColorsAreTheElevenInAssignmentOrder()
    {
        Assert.Equal(["blue", "terracotta", "teal", "plum", "moss", "rose", "ocean", "mauve", "sage", "indigo", "steel"],
            ProfilePalette.Colors.Select(c => c.Key));
        Assert.Equal("#B5603F", ProfilePalette.Colors[1].Hex);
    }

    [Fact]
    public void ResolveFallsBackToSteel()
    {
        Assert.Equal("#8A5A9E", ProfilePalette.Resolve("plum").Hex);
        Assert.Equal("steel", ProfilePalette.Resolve(null).Key);
        Assert.Equal("steel", ProfilePalette.Resolve("chartreuse").Key);
    }

    [Fact]
    public void DefaultIsTheFirstUnusedColor()
    {
        Assert.Equal("blue", ProfilePalette.DefaultFor([]));
        Assert.Equal("terracotta", ProfilePalette.DefaultFor(["blue", "teal"]));
        Assert.Equal("blue", ProfilePalette.DefaultFor([null, "chartreuse"]));
    }

    [Fact]
    public void DefaultWrapsToTheLeastUsedInPaletteOrder()
    {
        var used = ProfilePalette.Colors.Select(c => (string?)c.Key).Append("blue");
        Assert.Equal("terracotta", ProfilePalette.DefaultFor(used));
    }

    [Fact]
    public void FillMissingAssignsInFileOrderCountingEachAssignment()
    {
        Assert.Equal([("p1", "terracotta"), ("p3", "teal")],
            ProfilePalette.FillMissing([P("p1", null), P("p2", "blue"), P("p3", null)]));
    }

    [Fact]
    public void FillMissingLeavesUnknownKeysAlone()
    {
        Assert.Empty(ProfilePalette.FillMissing([P("p1", "chartreuse")]));
    }
}
