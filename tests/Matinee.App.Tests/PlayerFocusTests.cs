using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Matinee.App.Features.Player;
using Matinee.App.Focusing;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>The focus in the player's bars and cards. Actions go in where a gamepad's would.</summary>
public sealed class PlayerFocusTests : IDisposable
{
    private readonly PlayerOverlayFixture _f = new();

    public void Dispose() => _f.Dispose();

    private void LetTheControlsHide()
    {
        _f.Time.Advance(TimeSpan.FromSeconds(4));
        PlayerOverlayFixture.Pump();
        Assert.False(_f.Vm.ControlsVisible);
    }

    [AvaloniaTheory]
    [InlineData(null, "Play/pause")]
    [InlineData(NavAction.Down, "Play/pause")]
    [InlineData(NavAction.Up, "Keyboard shortcuts")]
    public async Task EntersFromHiddenControls(NavAction? action, string start)
    {
        await _f.StartAsync();
        LetTheControlsHide();

        if (action is { } a) _f.Act(a);
        else _f.Press(PhysicalKey.Tab);

        Assert.Equal((start, true, true), (_f.Focused, _f.ShowsRing, _f.Vm.ControlsVisible));
    }

    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(720)] // no room for the volume slider
    public async Task TheArrowsReachEveryControl(double width)
    {
        await _f.StartAsync(width);
        var reached = new HashSet<Control>();
        void Along(NavAction way)
        {
            for (Control? at = null; at != _f.FocusedControl; _f.Act(way)) reached.Add(at = _f.FocusedControl!);
        }

        _f.Act(NavAction.Down);
        Along(NavAction.Right);
        _f.Act(NavAction.Up); // off the bar's right end
        reached.Add(_f.FocusedControl!);
        _f.Act(NavAction.Up);
        Along(NavAction.Left);
        Along(NavAction.Right);

        var all = _f.View.GetVisualDescendants().OfType<Control>()
            .Where(c => c is Button or Slider or SeekBar && c.TemplatedParent is null && c.IsEffectivelyVisible).ToList();
        Assert.Equal(width > 1000, all.Contains(_f.View.VolumeSlider));
        Assert.Empty(all.Except(reached).Select(c => c.Name ?? AutomationProperties.GetName(c)));
    }

    [AvaloniaFact]
    public async Task SeekBarAndVolumeTakeTheUsualSteps()
    {
        await _f.StartAsync();
        _f.Act(NavAction.Down, NavAction.Up, NavAction.Left, NavAction.Right, NavAction.Right);
        Assert.Equal("SeekBarControl", _f.Focused);
        Assert.Equal([-10, 10, 10], _f.Player.SeeksBy.Select(s => (int)s.TotalSeconds));
        _f.Act(NavAction.Select);
        Assert.True(_f.Vm.IsPaused);

        _f.Act(NavAction.Down);
        _f.ActUntil(NavAction.Right, "Mute");
        _f.Act(NavAction.Right, NavAction.Up, NavAction.Up, NavAction.Down);
        Assert.Equal(("Volume", 105), (_f.Focused, _f.Player.State.Volume));
        _f.Act(NavAction.Right);
        Assert.Equal(("Fullscreen", 105), (_f.Focused, _f.Player.State.Volume));
    }

    [AvaloniaFact]
    public async Task BackLeavesTheControlsFirst()
    {
        await _f.StartAsync();
        _f.Act(NavAction.Down, NavAction.Back);
        Assert.Null(_f.Focused);
        Assert.Null(_f.Vm.PendingClose);

        _f.Act(NavAction.Left);
        Assert.Single(_f.Player.SeeksBy);
        _f.Act(NavAction.Back);
        Assert.NotNull(_f.Vm.PendingClose);
    }

    [AvaloniaFact]
    public async Task HidingTheControlsLeavesThem()
    {
        await _f.StartAsync();
        _f.Act(NavAction.Down, NavAction.Select); // paused: they stay
        _f.Time.Advance(TimeSpan.FromSeconds(4));
        PlayerOverlayFixture.Pump();
        Assert.Equal("Play/pause", _f.Focused);

        _f.Act(NavAction.Select);
        _f.Time.Advance(TimeSpan.FromSeconds(2));
        _f.Act(NavAction.Right); // counts from here again
        _f.Time.Advance(TimeSpan.FromSeconds(2));
        PlayerOverlayFixture.Pump();
        Assert.NotNull(_f.Focused);
        LetTheControlsHide();
        Assert.Null(_f.Focused);
        _f.Press(PhysicalKey.ArrowUp);
        Assert.Equal(105, _f.Player.State.Volume);
    }

    [AvaloniaFact]
    public async Task TheNeighbourTakesOverFromAButtonThatGoesAway()
    {
        await _f.StartAsync();
        _f.Act(NavAction.Up, NavAction.Right);
        Assert.Equal("Keep on top", _f.Focused);

        _f.Press(PhysicalKey.F);

        Assert.True(_f.Vm.IsFullscreen);
        Assert.Equal(("Playback info", true), (_f.Focused, _f.ShowsRing));

        _f.Act(NavAction.Back, NavAction.Down);
        _f.ActUntil(NavAction.Right, "Next chapter");
        _f.Window.Width = 720;
        PlayerOverlayFixture.Pump();
        Assert.Equal(("Next episode", true), (_f.Focused, _f.ShowsRing));
    }

    /// <summary>The button is off while the next episode loads.</summary>
    [AvaloniaFact]
    public async Task NextKeepsTheFocusForAnotherPress()
    {
        await _f.StartAsync();
        _f.Act(NavAction.Down);
        _f.ActUntil(NavAction.Right, "Next episode");
        var loaded = new TaskCompletionSource();
        _f.Player.LoadBehaviour = _ => loaded.Task;

        _f.Act(NavAction.Select);
        loaded.SetResult();
        await _f.Vm.PlayNextEpisodeCommand.ExecutionTask!;
        PlayerOverlayFixture.Pump();

        Assert.Equal(("s1e3", "Next episode"), (_f.Vm.CurrentItem.Id, _f.Focused));
    }

    [AvaloniaFact]
    public async Task NextIntoTheLastEpisodeLeavesTheFocusBesideTheButton()
    {
        await _f.StartAsync(episode: "s2e1");
        _f.Act(NavAction.Down);
        _f.ActUntil(NavAction.Right, "Next episode");

        _f.Act(NavAction.Select);
        await _f.Vm.PlayNextEpisodeCommand.ExecutionTask!;
        PlayerOverlayFixture.Pump();

        Assert.Equal("s2e2", _f.Vm.CurrentItem.Id);
        Assert.Equal((_f.View.ClockButton, true), (_f.FocusedControl, _f.ShowsRing));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AClickLeavesTheArrowsAndSpaceToWatching(bool fromTheControls)
    {
        await _f.StartAsync();
        if (fromTheControls) _f.Act(NavAction.Down);

        _f.Click(_f.Find("Mute"));
        Assert.True(_f.Player.State.IsMuted);
        Assert.Null(_f.Focused);
        _f.Press(PhysicalKey.Space);
        Assert.True(_f.Vm.IsPaused);
        Assert.True(_f.Player.State.IsMuted);
        _f.Press(PhysicalKey.ArrowRight);
        Assert.Single(_f.Player.SeeksBy);
    }

    // ---- The skip button and the cards ----

    private async Task UpNextAsync()
    {
        await _f.StartAsync();
        _f.At(TimeSpan.FromMinutes(24));
        _f.Player.RaiseEnded();
        await Wait.Until(() => _f.Vm.UpNextTitle is not null, "the end screen");
        PlayerOverlayFixture.Pump();
    }

    [AvaloniaTheory]
    [InlineData(NavAction.Up)]
    [InlineData(NavAction.Down)]
    [InlineData(NavAction.NextGroup)]
    public async Task ACardIsEnteredOnItsMainButton(NavAction action)
    {
        await UpNextAsync();
        Assert.Null(_f.Focused); // not by itself

        _f.Act(action);
        Assert.Equal(("Play now", true), (_f.Focused, _f.ShowsRing));
    }

    [AvaloniaFact]
    public async Task CancelKeepsTheFocusHoweverLongItTakes()
    {
        await UpNextAsync();
        _f.Act(NavAction.Down, NavAction.Right);
        Assert.Equal("Cancel", _f.Focused);
        LetTheControlsHide();
        Assert.Equal("Cancel", _f.Focused);

        _f.Act(NavAction.Select);

        _f.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("s1e2", _f.Vm.CurrentItem.Id);
        Assert.False(_f.Vm.HasCountdown);
    }

    [AvaloniaFact]
    public async Task ThroughALostConnection()
    {
        await _f.StartAsync();
        _f.Server.Throws[nameof(IMediaServer.GetPlaybackSourcesAsync)] = new HttpRequestException("down");
        _f.Player.RaiseFailed("The stream stopped before the end.");
        PlayerOverlayFixture.Pump();
        Assert.Null(_f.Focused);
        _f.Act(NavAction.Down);
        Assert.Equal("Close", _f.Focused);

        await Wait.Until(() =>
        {
            _f.Time.Advance(TimeSpan.FromSeconds(1));
            return _f.Vm.ConnectionError is not null;
        }, "the session to give up");
        PlayerOverlayFixture.Pump();
        Assert.Equal(("Try again", true), (_f.Focused, _f.ShowsRing));

        _f.Server.Throws.Clear();
        _f.Act(NavAction.Select);
        await Wait.Until(() => _f.Vm is { ConnectionError: null, IsReconnecting: false }, "the video");
        PlayerOverlayFixture.Pump();
        Assert.Null(_f.Focused);
    }

    [AvaloniaFact]
    public async Task TheSkipButtonIsReachedAndGivesWayToWatching()
    {
        _f.Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(6))];
        await _f.StartAsync();
        await Wait.Until(() => _f.Vm.SkipLabel is not null, "the skip button");
        PlayerOverlayFixture.Pump();
        _f.Act(NavAction.Down, NavAction.Up, NavAction.Up);
        Assert.Equal("Skip intro", _f.Focused);
        LetTheControlsHide();
        Assert.Equal("Skip intro", _f.Focused);

        _f.Act(NavAction.Select);
        _f.At(TimeSpan.FromMinutes(6));
        PlayerOverlayFixture.Pump();

        Assert.Equal([TimeSpan.FromMinutes(6)], _f.Player.Seeks);
        Assert.Null(_f.Focused);
        _f.Act(NavAction.Down); // and in again
        Assert.Equal("Play/pause", _f.Focused);
    }

    /// <summary>Whatever opened it, and also with the focus nowhere.</summary>
    [AvaloniaFact]
    public async Task TheShortcutsPanelHasTheKeysWhileWatchingToo()
    {
        await _f.StartAsync(720, 480);
        _f.Vm.ToggleKeyHelpCommand.Execute(null);
        PlayerOverlayFixture.Pump();

        _f.Press(PhysicalKey.ArrowDown);
        Assert.True(_f.View.KeyHelpCard.Scroller.Offset.Y > 0);
        Assert.Equal(100, _f.Player.State.Volume);
        _f.Act(NavAction.Select);
        Assert.Equal((false, false, null), (_f.Vm.IsKeyHelpOpen, _f.Vm.IsPaused, _f.Focused));
    }

    [AvaloniaFact]
    public async Task TheShortcutsPanelScrollsAndCloses()
    {
        await _f.StartAsync(720, 480);
        _f.Act(NavAction.Up, NavAction.Select);
        Assert.True(_f.Vm.IsKeyHelpOpen);
        var scroller = _f.View.KeyHelpCard.Scroller;

        _f.Act(NavAction.Down, NavAction.Down);
        Assert.True(scroller.Offset.Y > 0);
        _f.Act(NavAction.Up, NavAction.Up);
        Assert.Equal(0, scroller.Offset.Y);
        _f.Act(NavAction.Select);
        Assert.False(_f.Vm.IsKeyHelpOpen);
        _f.Act(NavAction.Select, NavAction.Back);
        Assert.False(_f.Vm.IsKeyHelpOpen);
        Assert.Equal("Keyboard shortcuts", _f.Focused);
    }
}
