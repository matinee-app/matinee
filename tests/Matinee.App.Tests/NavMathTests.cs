using Avalonia;
using Avalonia.Input;
using Matinee.App.Focusing;

namespace Matinee.App.Tests;

/// <summary>Where a key takes the focus, without any controls.</summary>
public sealed class NavMathTests
{
    // Grid: 23 titles in 6 columns (the last of 4 lines holds 5), 2 lines on a page. Null: out of the group.
    [Theory]
    [InlineData(NavAction.Down, 2, 8)]
    [InlineData(NavAction.Up, 8, 2)]
    [InlineData(NavAction.Down, 17, 22)] // no title under it: the last one
    [InlineData(NavAction.Down, 20, null)]
    [InlineData(NavAction.Up, 3, null)]
    [InlineData(NavAction.Left, 7, 6)]
    [InlineData(NavAction.Left, 6, null)] // not to the end of the line above
    [InlineData(NavAction.Right, 5, null)]
    [InlineData(NavAction.Right, 22, null)]
    [InlineData(NavAction.PageDown, 2, 14)]
    [InlineData(NavAction.PageDown, 14, 20)]
    [InlineData(NavAction.PageDown, 20, 20)]
    [InlineData(NavAction.PageUp, 14, 2)]
    [InlineData(NavAction.PageUp, 8, 2)]
    [InlineData(NavAction.First, 14, 0)]
    [InlineData(NavAction.Last, 2, 22)]
    public void AGridKeepsTheColumnAndStopsAtItsEnds(NavAction action, int from, int? expected) =>
        Assert.Equal(expected, NavMath.Next(action, from, count: 23, columns: 6, linesPerPage: 2));

    [Theory]
    [InlineData(NavAction.Right, 3, 4)]
    [InlineData(NavAction.Right, 11, null)]
    [InlineData(NavAction.Down, 3, null)]
    [InlineData(NavAction.PageDown, 3, null)] // a row is one line: Page Down goes on down the page
    public void ARowIsOneLine(NavAction action, int from, int? expected) =>
        Assert.Equal(expected, NavMath.Next(action, from, count: 12, columns: 12, linesPerPage: 1));

    [Fact]
    public void TheNearestIsTheOneStraightAheadEvenWhenADiagonalOneIsCloser()
    {
        var from = new Rect(100, 100, 50, 20);
        Rect[] others = [new(160, 125, 50, 20), new(110, 200, 50, 20), new(100, 0, 50, 20)];

        Assert.Equal(1, NavMath.Nearest(from, others, NavAction.Down));
        Assert.Equal(2, NavMath.Nearest(from, others, NavAction.Up));
        Assert.Null(NavMath.Nearest(from, others, NavAction.Left));
    }

    [Theory]
    [InlineData(Key.Tab, KeyModifiers.Shift, NavAction.PreviousGroup)]
    [InlineData(Key.F10, KeyModifiers.Shift, NavAction.Menu)]
    [InlineData(Key.Down, KeyModifiers.Alt, null)] // moves a row in a list
    [InlineData(Key.Right, KeyModifiers.Shift, null)]
    [InlineData(Key.Tab, KeyModifiers.Control, null)]
    public void OnlyShiftWithTabAndF10Navigates(Key key, KeyModifiers modifiers, NavAction? expected) =>
        Assert.Equal(expected, NavKeys.ActionOf(key, modifiers));
}
