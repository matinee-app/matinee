using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Matinee.App.Features.Home;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Moving over Home's rows with the keyboard, in the app's own window.</summary>
public sealed class FocusNavigatorTests : IDisposable
{
    private readonly NavWindow _nav = new();

    public FocusNavigatorTests()
    {
        _nav.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _nav.Server.Resume = NavWindow.Movies(0, 30);
        _nav.Server.Latest = _ => NavWindow.Movies(100, 16);
    }

    public void Dispose() => _nav.Dispose();

    /// <summary>Only the cards on screen exist, and a row's own scrolling used to take the arrow and the focus with it.</summary>
    [AvaloniaFact]
    public async Task ArrowsReachEveryCardOfALongRow()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");

        Assert.Equal(Enumerable.Range(1, 29).Select(i => $"m{i}"), Walk(Key.Right));
        Assert.Equal(Enumerable.Range(0, 29).Reverse().Select(i => $"m{i}"), Walk(Key.Left));

        IEnumerable<string?> Walk(Key key) => Enumerable.Range(0, 29).Select(_ =>
        {
            _nav.Press(key);
            return _nav.FocusedId;
        }).ToList();
    }

    [AvaloniaFact]
    public async Task EachRowRemembersItsCard()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        for (var i = 0; i < 6; i++) _nav.Press(Key.Right);

        _nav.Press(Key.Down);
        _nav.Press(Key.Right);
        var below = _nav.FocusedId;
        _nav.Press(Key.Up);
        Assert.Equal("m6", _nav.FocusedId);
        _nav.Press(Key.Down);
        Assert.Equal(below, _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task TabGoesFromRowToRowAndAround()
    {
        await _nav.StartAsync();
        _nav.Focus("m2");

        _nav.Press(Key.Tab);
        Assert.Equal("m100", _nav.FocusedId);
        _nav.Press(Key.Tab); // the rail
        Assert.Null(_nav.FocusedId);
        _nav.Press(Key.Tab);
        Assert.Equal("m2", _nav.FocusedId);
        _nav.Press(Key.Tab, RawInputModifiers.Shift);
        _nav.Press(Key.Tab, RawInputModifiers.Shift);
        Assert.Equal("m100", _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task ShiftF10OpensTheCardsMenuAndEscReturnsToTheCard()
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        var menu = _nav.Card("m1").ContextMenu!;
        // Avalonia's own shortcut on Windows: it closes the menu again when the keys are released, unless we stop it.
        var own = Application.Current!.PlatformSettings!.HotkeyConfiguration.OpenContextMenu;
        var shiftF10 = new KeyGesture(Key.F10, KeyModifiers.Shift);
        own.Add(shiftF10);

        _nav.Press(Key.F10, RawInputModifiers.Shift);
        await _nav.SettleAsync();
        Assert.True(menu.IsOpen);
        _nav.Press(Key.Down);
        Assert.IsType<MenuItem>(_nav.Focused);

        _nav.Press(Key.Escape);
        await _nav.SettleAsync();
        Assert.False(menu.IsOpen);
        Assert.Equal("m1", _nav.FocusedId);
        Assert.Contains(":focus-visible", _nav.Focused!.Classes);

        _nav.Press(Key.F10, RawInputModifiers.Shift);
        await _nav.SettleAsync();
        _nav.Press(Key.Escape); // with nothing chosen in the menu yet
        await _nav.SettleAsync();
        Assert.False(menu.IsOpen);
        Assert.Equal("m1", _nav.FocusedId);
        own.Remove(shiftF10);
    }

    /// <summary>The menu closes on the press, and the card behind it gets the repeats.</summary>
    [AvaloniaFact]
    public async Task EnterHeldInAMenuDoesNotOpenTheCardBehindIt()
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        _nav.Press(Key.F10, RawInputModifiers.Shift);
        await _nav.SettleAsync();
        for (var i = 0; i < 12 && _nav.Focused is not MenuItem { Header: "Add to favorites" }; i++) _nav.Press(Key.Down);
        Assert.IsType<MenuItem>(_nav.Focused);

        _nav.Down(Key.Enter);
        await _nav.SettleAsync();
        Assert.Equal("m1", _nav.FocusedId);
        _nav.Down(Key.Enter);
        await _nav.SettleAsync();

        Assert.IsType<HomeViewModel>(_nav.Page);
    }

    /// <summary>The row title's menu is for the mouse: its title can't have the focus.</summary>
    [AvaloniaFact]
    public async Task ARowCanBeHiddenFromItsCardsAndTheNextRowGetsTheFocus()
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        _nav.Press(Key.F10, RawInputModifiers.Shift);
        await _nav.SettleAsync();
        for (var i = 0; i < 12 && _nav.Focused is not MenuItem { Header: "Hide this row" }; i++) _nav.Press(Key.Down);
        Assert.Equal("Hide this row", (_nav.Focused as MenuItem)?.Header);

        _nav.Press(Key.Enter);
        await _nav.SettleAsync();

        Assert.DoesNotContain(((HomeViewModel)_nav.Page).Rows, r => r.Items.Any(c => c.Item.Id == "m1"));
        Assert.Equal("m100", _nav.FocusedId);
    }
}
