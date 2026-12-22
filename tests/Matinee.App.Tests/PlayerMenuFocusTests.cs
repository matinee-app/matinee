using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Focusing;
using Matinee.App.Shortcuts;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>The player's menus: episodes, tracks, speed and video.</summary>
public sealed class PlayerMenuFocusTests : IDisposable
{
    private readonly PlayerOverlayFixture _f = new();

    public void Dispose() => _f.Dispose();

    /// <summary>Opens a menu of the bottom bar as a gamepad would.</summary>
    private void Open(string menu)
    {
        _f.Act(NavAction.Down);
        _f.ActUntil(NavAction.Right, menu);
        _f.Act(NavAction.Select);
        Assert.True(_f.Vm.IsMenuOpen);
    }

    private void OpenVideo()
    {
        _f.Act(NavAction.Up);
        _f.ActUntil(NavAction.Right, "Video");
        _f.Act(NavAction.Select);
    }

    [AvaloniaFact]
    public async Task SpeedOpensOnTheCurrentOneAndChangesOnlyWhenPicked()
    {
        await _f.StartAsync();
        Open("Playback speed");
        Assert.Equal((_f.Vm.SelectedSpeed!.Label, true), (_f.Focused, _f.ShowsRing));

        _f.Act(NavAction.Down);
        var faster = _f.Focused;
        Assert.NotEqual(_f.Vm.SelectedSpeed.Label, faster);
        Assert.Equal(1, _f.Player.State.Speed);
        _f.Act(NavAction.Select);
        Assert.Equal(faster, _f.Vm.SelectedSpeed.Label);
        Assert.Equal((false, "Playback speed", true), (_f.Vm.IsMenuOpen, _f.Focused, _f.ShowsRing));

        _f.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        PlayerOverlayFixture.Pump();
        _f.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); // held a little long
        PlayerOverlayFixture.Pump();
        Assert.True(_f.Vm.IsMenuOpen);
        _f.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        _f.Act(NavAction.Select); // the one in use
        Assert.Equal((false, "Playback speed"), (_f.Vm.IsMenuOpen, _f.Focused));
    }

    [AvaloniaFact]
    public async Task EveryPartOfTheTracksMenuIsReached()
    {
        await _f.StartAsync();
        Open("Audio and subtitles");
        Assert.Equal(("Japanese", true), (_f.Focused, _f.ShowsRing));

        _f.Act(NavAction.Down);
        Assert.Equal(("English", 1), (_f.Focused, _f.Player.SelectedAudio));
        _f.Act(NavAction.Select);
        Assert.Equal((2, true), (_f.Player.SelectedAudio, _f.Vm.IsMenuOpen));

        _f.Act(NavAction.Right);
        Assert.Equal("Track 3", _f.Focused);
        _f.ActUntil(NavAction.Down, "Track 22"); // far below what shows
        Assert.Equal(3, _f.Player.SelectedSubtitle);
        _f.Act(NavAction.Down);
        _f.ActUntil(NavAction.Right, _f.Vm.SubtitleDelay.UpTip);
        _f.Act(NavAction.Select);
        Assert.Equal(TimeSpan.FromMilliseconds(100), _f.Player.SubtitleDelay);
        _f.Act(NavAction.Down, NavAction.Select);
        Assert.True(_f.Player.SubtitleScale > 1);
        _f.Act(NavAction.Left, NavAction.Left, NavAction.Left);
        _f.ActUntil(NavAction.Left, _f.Vm.AudioDelay.DownTip);
        _f.Act(NavAction.Select);
        Assert.Equal(TimeSpan.FromMilliseconds(-100), _f.Player.AudioDelay);

        _f.Act(NavAction.Back);
        Assert.Equal((false, "Audio and subtitles", true), (_f.Vm.IsMenuOpen, _f.Focused, _f.ShowsRing));
    }

    [AvaloniaFact]
    public async Task EveryPartOfTheVideoMenuIsReached()
    {
        await _f.StartAsync();
        OpenVideo();
        Assert.Equal(("Auto", true), (_f.Focused, _f.ShowsRing));
        _f.Act(NavAction.Down);
        Assert.Null(_f.Player.AspectOverride);
        _f.Act(NavAction.Select);
        Assert.Equal("16:9", _f.Player.AspectOverride);

        _f.Act(NavAction.Right);
        _f.ActUntil(NavAction.Up, "Fill screen");
        _f.Act(NavAction.Select);
        Assert.True(_f.Player.FillScreen);
        _f.Act(NavAction.Down, NavAction.Select);
        Assert.True(_f.Player.Deinterlace);
        _f.Act(NavAction.Down, NavAction.Select);
        Assert.Single(_f.Player.SavedFrames);
        Assert.Equal((false, "Video"), (_f.Vm.IsMenuOpen, _f.Focused));
    }

    [AvaloniaFact]
    public async Task EpisodesFoldAndPlay()
    {
        await _f.StartAsync();
        Open("Episodes");
        Assert.Equal(("Episode 1.2", true), (_f.Focused, _f.ShowsRing));

        _f.Act(NavAction.Up, NavAction.Up);
        Assert.Equal("Season 1", _f.Focused);
        _f.Act(NavAction.Select, NavAction.Down);
        Assert.Equal("Season 2", _f.Focused);
        _f.Act(NavAction.Select, NavAction.Down, NavAction.Down);
        Assert.Equal("Episode 2.2", _f.Focused);

        _f.Act(NavAction.Select);
        await Wait.Until(() => _f.Vm.CurrentItem.Id == "s2e2", "the episode");
        PlayerOverlayFixture.Pump();
        Assert.Equal((false, null), (_f.Vm.IsMenuOpen, _f.Focused));
        _f.Act(NavAction.Left);
        Assert.Single(_f.Player.SeeksBy);
    }

    [AvaloniaFact]
    public async Task EpisodesOpenOnTheSeasonWhenItIsFolded()
    {
        await _f.StartAsync();
        _f.Vm.EpisodeMenu[0].IsExpanded = false;
        Open("Episodes");
        Assert.Equal(("Season 1", true), (_f.Focused, _f.ShowsRing));
    }

    [AvaloniaFact]
    public async Task TheNextEpisodeStartingFocusesItsRow()
    {
        await _f.StartAsync();
        Open("Episodes");
        _f.Act(NavAction.Up);
        Assert.Equal("Episode 1.1", _f.Focused);

        await _f.Vm.PlayNextEpisodeCommand.ExecuteAsync(null);
        PlayerOverlayFixture.Pump();

        Assert.True(_f.Vm.IsMenuOpen);
        Assert.Equal(("Episode 1.3", true), (_f.Focused, _f.ShowsRing));
    }

    /// <summary>The server's list arrives a moment after an episode starts.</summary>
    [AvaloniaFact]
    public async Task ARefreshedListKeepsTheFocusedEpisode()
    {
        await _f.StartAsync();
        var hold = new TaskCompletionSource();
        _f.Server.BeforeCall = (member, _) => member == nameof(IMediaServer.GetEpisodesAsync) ? hold.Task : Task.CompletedTask;
        await _f.Vm.PlayEpisodeCommand.ExecuteAsync(_f.Episodes[1 + 1]);
        PlayerOverlayFixture.Pump();
        Open("Episodes");
        _f.Act(NavAction.Up, NavAction.Up);
        Assert.Equal("Episode 1.1", _f.Focused);
        var before = _f.Vm.EpisodeMenu;

        hold.SetResult();
        await Wait.Until(() =>
        {
            PlayerOverlayFixture.Pump();
            return !ReferenceEquals(before, _f.Vm.EpisodeMenu);
        }, "the refreshed list");
        PlayerOverlayFixture.Pump();

        Assert.Equal(("Episode 1.1", true), (_f.Focused, _f.ShowsRing));
    }

    [AvaloniaFact]
    public async Task WithTheMouseKeysMoveInTheMenuAndEscGoesBackToWatching()
    {
        await _f.StartAsync();
        _f.Click(_f.Find("Playback speed"));
        Assert.True(_f.Vm.IsMenuOpen);
        Assert.False(_f.ShowsRing);

        _f.Press(PhysicalKey.ArrowDown);
        Assert.True(_f.ShowsRing);
        Assert.Equal((100, 1), (_f.Player.State.Volume, _f.Player.State.Speed));
        _f.Press(PhysicalKey.Escape);
        Assert.Equal((false, null, null), (_f.Vm.IsMenuOpen, _f.Focused, _f.Vm.PendingClose));

        _f.Press(PhysicalKey.ArrowUp);
        Assert.Equal(105, _f.Player.State.Volume);
    }

    /// <summary>The shortcuts panel opens under the menu.</summary>
    [AvaloniaFact]
    public async Task AMenuKeepsTheKeysOverTheShortcutsPanel()
    {
        await _f.StartAsync();
        Open("Playback speed");
        _f.Vm.ToggleKeyHelpCommand.Execute(null);
        _f.Act(NavAction.Back);
        Assert.Equal((false, true), (_f.Vm.IsMenuOpen, _f.Vm.IsKeyHelpOpen));
    }

    [AvaloniaFact]
    public async Task ShortcutsWorkInAnOpenMenuOncePerPress()
    {
        _f.Shortcuts.Use(_f.Shortcuts.Set.With(ShortcutCatalog.Of(PlayerCommand.ToggleMute), [new KeyChord(PhysicalKey.U)]));
        await _f.StartAsync();
        OpenVideo();

        _f.Press(PhysicalKey.Space);
        Assert.True(_f.Vm.IsPaused);
        _f.Press(PhysicalKey.U);
        Assert.True(_f.Player.State.IsMuted);
        Assert.Equal((true, "Auto"), (_f.Vm.IsMenuOpen, _f.Focused));
    }
}
