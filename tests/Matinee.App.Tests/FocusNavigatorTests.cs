using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
}
