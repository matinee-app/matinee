using Matinee.App.Gamepads;
using Microsoft.Extensions.Time.Testing;
using SDL;

namespace Matinee.App.Tests;

public sealed class FakeGamepads : IGamepadSource
{
    public event Action<uint, PadNames>? Found;
    public event Action<uint, PadButton, bool>? ButtonChanged;
    public event Action<uint, PadAxis, double>? AxisChanged;
    public event Action<uint>? Lost;

    public void Find(PadNames names, uint pad = 1) => Found?.Invoke(pad, names);
    public void Down(PadButton button, uint pad = 1) => ButtonChanged?.Invoke(pad, button, true);
    public void Up(PadButton button, uint pad = 1) => ButtonChanged?.Invoke(pad, button, false);
    public void Axis(PadAxis axis, double value, uint pad = 1) => AxisChanged?.Invoke(pad, axis, value);
    public void Lose(uint pad = 1) => Lost?.Invoke(pad);
    public void Dispose() { }
}

/// <summary>What a controller reports becomes presses, repeats and releases.</summary>
public sealed class GamepadInputTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly FakeGamepads _pads = new();
    private readonly Queue<Action> _ui = new();
    private readonly List<string> _log = [];
    private readonly PadNamesInUse _names = new();
    private readonly GamepadInput _input;

    public GamepadInputTests()
    {
        _input = new GamepadInput(_time, _ui.Enqueue, _names) { IsListening = true };
        _input.Attach(_pads);
        _input.Pressed += (button, isRepeat) => _log.Add(isRepeat ? $"{button} again" : $"{button}");
        _input.Released += button => _log.Add($"{button} up");
    }

    /// <summary>Time passes with a UI thread that keeps up.</summary>
    private void Pass(int milliseconds)
    {
        for (var i = 0; i < milliseconds; i += 10)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            while (_ui.TryDequeue(out var work)) work();
        }
    }

    private void Expect(params string[] log)
    {
        Assert.Equal(log, _log);
        _log.Clear();
    }

    [Theory]
    [InlineData(PadButton.Down)]
    [InlineData(PadButton.RT)]
    [InlineData(PadButton.VolumeUp)]
    public void AHeldDirectionRepeatsUntilLetGo(PadButton button)
    {
        _pads.Down(button);
        Pass(390);
        Expect($"{button}");
        Pass(210);
        Expect($"{button} again", $"{button} again", $"{button} again"); // at 400, 500 and 600
        _pads.Up(button);
        Pass(1000);
        Expect($"{button} up");
    }

    [Theory]
    [InlineData(PadButton.A)]
    [InlineData(PadButton.B)]
    [InlineData(PadButton.RB)]
    public void OtherButtonsDoNotRepeat(PadButton button)
    {
        _pads.Down(button);
        Pass(2000);
        Expect($"{button}");
    }

    [Fact]
    public void ANewPressEndsTheRepeatOfTheOneBefore()
    {
        _pads.Down(PadButton.Down);
        Pass(300);
        _pads.Down(PadButton.Right);
        Pass(450);
        Expect("Down", "Right", "Right again");
        _pads.Down(PadButton.A);
        Pass(1000);
        Expect("A");
    }

    [Fact]
    public void AStickAtItsEdgeDoesNotFlicker()
    {
        _pads.Axis(PadAxis.LeftY, 0.5);
        Expect();
        foreach (var value in new[] { 0.6, 0.5, 0.56, 0.4 }) _pads.Axis(PadAxis.LeftY, value);
        Expect("Down");
        _pads.Axis(PadAxis.LeftY, 0.3);
        Expect("Down up");
        _pads.Axis(PadAxis.LeftY, 0.5);
        Expect();
    }

    [Fact]
    public void AStickGivesOneDirectionTheStronger()
    {
        _pads.Axis(PadAxis.LeftX, -0.9);
        _pads.Axis(PadAxis.LeftY, -0.7);
        Expect("Left");
        _pads.Axis(PadAxis.LeftX, -0.68); // near the diagonal it stays
        Expect();
        _pads.Axis(PadAxis.LeftX, -0.5);
        Expect("Left up", "Up");
    }

    [Theory]
    [InlineData(PadAxis.RT, 1, PadButton.RT)]
    [InlineData(PadAxis.LT, 1, PadButton.LT)]
    [InlineData(PadAxis.RightY, -1, PadButton.VolumeUp)]
    [InlineData(PadAxis.RightY, 1, PadButton.VolumeDown)]
    public void TriggersAndTheRightStickArePressesToo(PadAxis axis, double value, PadButton button)
    {
        _pads.Axis(axis, value);
        _pads.Axis(axis, 0);
        Expect($"{button}", $"{button} up");
    }

    /// <summary>The page or the app changed under a held button.</summary>
    [Theory]
    [InlineData("LetGo")]
    [InlineData("AnotherWindow")]
    public void WhatWasHeldDoesNothingUntilPressedAgain(string change)
    {
        _pads.Down(PadButton.Left);
        _pads.Axis(PadAxis.RT, 1);
        Expect("Left", "RT");
        if (change == "LetGo")
        {
            _input.LetGo();
        }
        else
        {
            _input.IsListening = false;
            _pads.Down(PadButton.B);
            _input.IsListening = true;
        }
        Assert.Equal(["Left up", "RT up"], _log.Order());
        _log.Clear();
        Pass(1000);
        _pads.Axis(PadAxis.RT, 0.9);
        _pads.Up(PadButton.Left);
        _pads.Up(PadButton.B);
        Expect();
        _pads.Down(PadButton.Left);
        Expect("Left");
    }

    [Fact]
    public void ALostControllerLetsGo()
    {
        _pads.Down(PadButton.Right);
        _pads.Lose();
        Pass(1000);
        Expect("Right", "Right up");
        _pads.Down(PadButton.Right);
        Expect("Right");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoControllersHoldingTheSameButtonAreOnePress(bool isLost)
    {
        _pads.Down(PadButton.Down, pad: 1);
        _pads.Down(PadButton.Down, pad: 2);
        Expect("Down");
        if (isLost) _pads.Lose(1);
        else _pads.Up(PadButton.Down, pad: 1);
        Pass(400);
        Expect("Down again");
        _pads.Up(PadButton.Down, pad: 2);
        Expect("Down up");
    }

    [Fact]
    public void ButtonsAreNamedAsOnTheControllerUsedLast()
    {
        Assert.Equal(PadNames.Xbox, _names.Current);
        _pads.Find(PadNames.Switch, pad: 1);
        _pads.Find(PadNames.PlayStation5, pad: 2);
        Assert.Equal(PadNames.Switch, _names.Current); // the first, while none is used

        _pads.Axis(PadAxis.LeftX, 0.2, pad: 2); // a stick that doesn't quite rest
        Assert.Equal(PadNames.Switch, _names.Current);
        _pads.Down(PadButton.A, pad: 1);
        _pads.Down(PadButton.A, pad: 2); // held on both
        Assert.Equal(PadNames.PlayStation5, _names.Current);

        _input.IsListening = false; // pressed for a game
        _pads.Down(PadButton.B, pad: 1);
        Assert.Equal(PadNames.PlayStation5, _names.Current);

        _pads.Lose(2);
        Assert.Equal(PadNames.PlayStation5, _names.Current);
        _pads.Find(PadNames.Xbox, pad: 3);
        Assert.Equal(PadNames.Xbox, _names.Current);
    }

    /// <summary>SDL's own answer for the four, and ours for the rest.</summary>
    [Theory]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_UNKNOWN, "A B X Y LB RB LT RT ≡")]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_N64, "A B X Y LB RB LT RT ≡")] // it has no X and Y
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO, "B A Y X L R ZL ZR +")]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR, "B A Y X L R ZL ZR +")]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3, "Cross Circle Square Triangle L1 R1 L2 R2 Start")]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4, "Cross Circle Square Triangle L1 R1 L2 R2 Options")]
    [InlineData(SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5, "Cross Circle Square Triangle L1 R1 L2 R2 ≡")]
    public void EachKindOfControllerHasItsNames(SDL_GamepadType type, string expected)
    {
        var names = SdlGamepads.NamesOf(type);
        PadButton[] buttons = [PadButton.A, PadButton.B, PadButton.X, PadButton.Y, PadButton.LB, PadButton.RB, PadButton.LT, PadButton.RT, PadButton.Menu];
        Assert.Equal(expected, string.Join(' ', buttons.Select(names.Of)));
    }

    [Fact]
    public void RepeatsDoNotPileUpWhileTheAppIsBusy()
    {
        _pads.Down(PadButton.Down);
        _time.Advance(TimeSpan.FromSeconds(3)); // the UI thread runs nothing meanwhile
        while (_ui.TryDequeue(out var work)) work();
        Expect("Down", "Down again");
        _time.Advance(TimeSpan.FromMilliseconds(100));
        _pads.Up(PadButton.Down);
        while (_ui.TryDequeue(out var work)) work(); // on its way when it was let go
        Expect("Down up");
    }
}
