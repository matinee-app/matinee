using Matinee.App.Controls;

namespace Matinee.App.Tests;

/// <summary>Where a dragged row lands and which rows make way, with no window.</summary>
public sealed class ReorderSlotsTests
{
    private static ReorderSlots Rows(int from, double height, int first, params double[] heights)
    {
        var top = first * 40.0;
        var rows = new List<ReorderSlot>();
        foreach (var h in heights)
        {
            rows.Add(new ReorderSlot(first + rows.Count, top, h));
            top += h;
        }
        return new ReorderSlots(rows, from, height);
    }

    private static ReorderSlots Four(int from) => Rows(from, 40, 0, 40, 40, 40, 40);

    [Theory]
    [InlineData(0, 0, 0)] // at rest
    [InlineData(0, 19, 0)] // not yet past the next row's middle
    [InlineData(0, 21, 1)]
    [InlineData(0, 500, 3)]
    [InlineData(2, 61, 2)]
    [InlineData(2, 59, 1)]
    [InlineData(2, -50, 0)]
    public void ARowLandsPastTheMiddlesItHasPassed(int from, double top, int to) => Assert.Equal(to, Four(from).Landing(top));

    [Fact]
    public void RowsOfDifferentHeightsKeepTheirOrder()
    {
        var rows = Rows(0, 40, 0, 40, 100, 20);

        Assert.Equal(0, rows.Landing(49));
        Assert.Equal(1, rows.Landing(51));
        Assert.Equal(100, rows.TopAt(1));
        Assert.Equal(120, rows.TopAt(2));
        Assert.Equal(-40, rows.Shift(1, 2));
    }

    [Theory]
    [InlineData(0, 2, "0 -40 -40 0")]
    [InlineData(3, 1, "0 40 40 0")]
    [InlineData(1, 1, "0 0 0 0")]
    public void OnlyTheRowsBetweenSlide(int from, int to, string shifts)
    {
        var rows = Four(from);
        Assert.Equal(shifts, string.Join(' ', Enumerable.Range(0, 4).Select(i => rows.Shift(i, to))));
        Assert.Equal(to * 40, rows.TopAt(to));
    }

    [Fact]
    public void ADraggedRowThatIsNoLongerRealizedStillLands()
    {
        double[] ten = [.. Enumerable.Repeat(40.0, 10)]; // rows 50 to 59
        var fromAbove = Rows(0, 40, 50, ten);
        Assert.Equal(53, fromAbove.Landing(2101));
        Assert.Equal(2120, fromAbove.TopAt(53));
        Assert.Equal(49, fromAbove.Landing(1900));
        Assert.Equal(1960, fromAbove.TopAt(49));

        var fromBelow = Rows(100, 40, 50, ten);
        Assert.Equal(53, fromBelow.Landing(2100));
        Assert.Equal(2120, fromBelow.TopAt(53));
        Assert.Equal(60, fromBelow.Landing(2500));
        Assert.Equal(2400, fromBelow.TopAt(60));
    }

    [Fact]
    public void TheOnlyRowStaysWhereItIs()
    {
        var rows = Rows(0, 40, 0, 40);
        Assert.Equal(0, rows.Landing(300));
        Assert.Equal(0, rows.TopAt(0));
        Assert.Equal(0, new ReorderSlots([], 0, 40).TopAt(0));
    }
}
