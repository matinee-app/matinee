using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Matinee.App.Gamepads;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>A gamepad's presses while a video is open. The bars, menus and cards are really there, over a main window that has
/// the presses.</summary>
public sealed class GamepadPlayerTests : IDisposable
{
    private readonly NavWindow _nav = new();
    private readonly PlayerOverlayFixture _f = new();

    public GamepadPlayerTests() => _nav.Server.Resume = NavWindow.Movies(0, 12);

    public void Dispose()
    {
        _f.Dispose();
        _nav.Dispose();
    }

    private async Task StartAsync()
    {
        await _nav.StartAsync();
        await _f.StartAsync();
        _nav.Fixture.Root.ShowPlayer(_f.Vm);
        PlayerOverlayFixture.Pump();
    }

    private void Press(params PadButton[] buttons)
    {
        foreach (var button in buttons)
        {
            _nav.Window.OnPad(button, isRepeat: false);
            _nav.Window.OnPadReleased(button);
            PlayerOverlayFixture.Pump();
        }
    }

    [AvaloniaFact]
    public async Task WhileWatching()
    {
        await StartAsync();
        Press(PadButton.Left);
        _nav.Window.OnPad(PadButton.Right, isRepeat: false);
        _nav.Window.OnPad(PadButton.Right, isRepeat: true);
        Assert.Equal([-10, 10, 10], _f.Player.SeeksBy.Select(s => (int)s.TotalSeconds));
        Press(PadButton.A);
        Assert.True(_f.Vm.IsPaused);
        Press(PadButton.RT);
        Assert.Equal([TimeSpan.FromMinutes(10)], _f.Player.Seeks);
        _nav.Press(Key.Up);
        Assert.Equal((105, null), (_f.Player.State.Volume, _f.Focused)); // the keyboard's own meaning

        Press(PadButton.Up);
        Assert.Equal(("Keyboard shortcuts", true), (_f.Focused, _f.ShowsRing));
        Press(PadButton.B, PadButton.Down);
        Assert.Equal("Play/pause", _f.Focused);
        Assert.Equal(105, _f.Player.State.Volume);
        Press(PadButton.B);
        Assert.Null(_f.Focused);
        Assert.Null(_f.Vm.PendingClose);
        Press(PadButton.B);
        Assert.NotNull(_f.Vm.PendingClose);
    }

    [AvaloniaTheory]
    [InlineData("watching", true)]
    [InlineData("bars", true)]
    [InlineData("menu", false)]
    [InlineData("help", false)]
    [InlineData("card", false)]
    [InlineData("card, entered", false)]
    public async Task VolumeAndFullscreenWorkAnywhereAndTheTriggersWhereAVideoPlays(string state, bool changesChapter)
    {
        await StartAsync();
        if (state.StartsWith("card", StringComparison.Ordinal))
        {
            _f.At(TimeSpan.FromMinutes(24));
            _f.Player.RaiseEnded();
            await Wait.Until(() => _f.Vm.UpNextTitle is not null, "the end screen");
            PlayerOverlayFixture.Pump();
        }
        if (state is "bars" or "menu" or "card, entered") Press(PadButton.Down);
        if (state == "menu")
        {
            for (var i = 0; i < 20 && _f.Focused != "Audio and subtitles"; i++) Press(PadButton.Right);
            Press(PadButton.A);
            Assert.True(_f.Vm.IsMenuOpen);
        }
        if (state == "help") Press(PadButton.Up, PadButton.A);
        var focused = _f.Focused;

        Press(PadButton.VolumeUp, PadButton.VolumeUp, PadButton.VolumeDown);
        Assert.Equal(105, _f.Player.State.Volume);
        Press(PadButton.LT, PadButton.RT);
        Assert.Equal(changesChapter ? 2 : 0, _f.Player.Seeks.Count);
        if (state != "menu") Assert.Equal(focused, _f.Focused);
        Press(PadButton.Y);
        Assert.True(_f.Vm.IsFullscreen);
    }

    /// <summary>There is nothing to seek in then, and the card's buttons are side by side.</summary>
    [AvaloniaTheory]
    [InlineData(true, PadButton.Right, "Play now")]
    [InlineData(true, PadButton.Left, "Play now")]
    [InlineData(false, PadButton.Right, "Close")]
    public async Task SidewaysGoesToACardThatIsUp(bool ended, PadButton button, string first)
    {
        await StartAsync();
        if (ended)
        {
            _f.At(TimeSpan.FromMinutes(24));
            _f.Player.RaiseEnded();
            await Wait.Until(() => _f.Vm.UpNextTitle is not null, "the end screen");
        }
        else
        {
            _f.Server.Throws[nameof(IMediaServer.GetPlaybackSourcesAsync)] = new HttpRequestException("down");
            _f.Player.RaiseFailed("The stream stopped before the end.");
        }
        PlayerOverlayFixture.Pump();

        Press(button);
        Assert.Equal((first, true), (_f.Focused, _f.ShowsRing));
        Assert.Empty(_f.Player.SeeksBy);
        if (!ended) return;
        Press(PadButton.Right);
        Assert.Equal("Cancel", _f.Focused);
    }

    /// <summary>The end of a video, and leaving it: what was held is over with it.</summary>
    [AvaloniaTheory]
    [InlineData(PadButton.B)]
    [InlineData(PadButton.Right)]
    public async Task WhatIsHeldWhileThePlayerClosesDoesNothingOnThePage(PadButton held)
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        var pads = new FakeGamepads();
        _nav.Window.UseGamepads(pads);
        pads.Down(PadButton.A, pad: 2); // held on while a video opens
        await _nav.SettleAsync();
        await _nav.Fixture.PlayAsync();
        await _nav.SettleAsync();
        var player = _nav.Fixture.Root.Player!;
        Assert.DoesNotContain(Key.Enter, player.Input.HeldKeys);

        pads.Down(held);
        await player.CloseAsync();
        await _nav.SettleAsync();
        var (page, focused) = (_nav.Page, _nav.Focused);
        Assert.Contains(":focus-visible", focused!.Classes);
        pads.Down(held, pad: 3); // a second controller is a press of its own
        pads.Up(held, pad: 3);
        await _nav.SettleAsync();

        Assert.NotEqual((page, focused), (_nav.Page, _nav.Focused));
        (page, focused) = (_nav.Page, _nav.Focused);
        pads.Up(held);
        await _nav.SettleAsync();
        Assert.Equal((page, focused), (_nav.Page, _nav.Focused));
    }
}
