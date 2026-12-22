using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Matinee.App.Features.Details;
using Matinee.App.Features.Home;
using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Between the side rail and the page with the keyboard.</summary>
public sealed class RailFocusTests : IDisposable
{
    private readonly NavWindow _nav = new();

    public RailFocusTests()
    {
        _nav.Server.Libraries = [new("a", "Movies", LibraryKind.Movies), new("b", "Shows", LibraryKind.Shows), new("c", "Anime", LibraryKind.Shows)];
        _nav.Server.Resume = NavWindow.Movies(0, 12);
        _nav.Server.LibraryPage = (_, _, start, count) => new(NavWindow.Movies(start, Math.Min(count, 200 - start)), 200);
    }

    public void Dispose() => _nav.Dispose();

    /// <summary>The name of the focused rail entry.</summary>
    private string? Entry => _nav.Focused is Button { DataContext: RailItem item } ? item.Label : (_nav.Focused as Control)?.Name;

    [AvaloniaFact]
    public async Task OnlyANewPressOfLeftLeavesThePage()
    {
        await _nav.StartAsync();
        _nav.Focus("m2");
        for (var i = 0; i < 6; i++) _nav.Down(Key.Left); // held
        Assert.Equal("m0", _nav.FocusedId);
        _nav.Press(Key.Left); // the release, then a press of its own
        Assert.Equal("m0", _nav.FocusedId);

        _nav.Press(Key.Left);
        Assert.Equal("Home", Entry);
        _nav.Press(Key.Right);
        Assert.Equal("m0", _nav.FocusedId);
    }

    /// <summary>The release of a key held while the window loses the focus never arrives.</summary>
    [AvaloniaFact]
    public async Task AKeyHeldWhileLeavingTheWindowIsANewPressAfterwards()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Down(Key.Right);
        _nav.Down(Key.Left);
        _nav.Window.Hide(); // the headless platform deactivates a window only when it hides
        await _nav.SettleAsync();
        _nav.Window.Show();
        await _nav.SettleAsync();
        _nav.Focus("m0");

        _nav.Down(Key.Left);

        Assert.Equal("Home", Entry);
    }

    [AvaloniaFact]
    public async Task DownGoesThroughEveryEntryAsShown()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Press(Key.Left);
        _nav.Press(Key.Home);
        List<string?> seen = [Entry];
        while (seen.Count < 20)
        {
            _nav.Press(Key.Down);
            if (Entry == seen[^1]) break;
            seen.Add(Entry);
        }

        Assert.Equal(["RailToggle", "Home", "Search", "Movies", "Shows", "Anime", "RefreshButton", "Settings"], seen);
    }

    [AvaloniaFact]
    public async Task EnterGoesOnIntoThePage()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Press(Key.Left);
        for (var i = 0; i < 2; i++) _nav.Press(Key.Down);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.IsType<LibraryViewModel>(_nav.Page);
        Assert.Equal("m0", _nav.FocusedId);

        // On the entry that is open already: back to where you were.
        _nav.Press(Key.Down);
        var title = _nav.FocusedId;
        Assert.NotEqual("m0", title);
        _nav.Press(Key.Left);
        Assert.Equal("Movies", Entry);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.Equal(title, _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task EscGoesBackThenToTheRailAndReturns()
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.IsType<DetailsViewModel>(_nav.Page);

        _nav.Press(Key.Escape);
        await _nav.SettleAsync();
        Assert.IsType<HomeViewModel>(_nav.Page);
        Assert.Equal("m1", _nav.FocusedId);
        _nav.Press(Key.Escape);
        Assert.Equal("Home", Entry);
        _nav.Press(Key.Escape);
        Assert.Equal("m1", _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task ARefreshThatReordersTheRailKeepsTheEntry()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Press(Key.Left);
        for (var i = 0; i < 4; i++) _nav.Press(Key.Down);
        Assert.Equal("Anime", Entry);
        _nav.Server.Libraries = [.. _nav.Server.Libraries.Reverse()];

        _nav.Press(Key.F5);
        await _nav.SettleAsync();

        Assert.Equal("Anime", Entry);
    }

    /// <summary>A closed rail shows icons only: the names are in the tooltips, which else need the mouse.</summary>
    [AvaloniaFact]
    public async Task AClosedRailNamesTheFocusedEntry()
    {
        await _nav.StartAsync(width: 800);
        _nav.Press(Key.Down);
        _nav.Press(Key.Left);
        var home = _nav.Focused!;
        Assert.True(ToolTip.GetIsOpen(home));

        _nav.Press(Key.Down);
        Assert.False(ToolTip.GetIsOpen(home));
        Assert.True(ToolTip.GetIsOpen(_nav.Focused!));
    }
}
