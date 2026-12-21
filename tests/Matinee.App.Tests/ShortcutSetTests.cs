using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Shortcuts;

namespace Matinee.App.Tests;

public class ShortcutSetTests
{
    private static readonly ShortcutAction Mute = ShortcutCatalog.Of(PlayerCommand.ToggleMute);
    private static readonly ShortcutAction Pause = ShortcutCatalog.Of(PlayerCommand.TogglePause);
    private static readonly ShortcutAction Night = ShortcutCatalog.Of(PlayerCommand.ToggleNightMode);
    private static readonly ShortcutAction Refresh = ShortcutCatalog.Of(AppCommand.Refresh);

    private static KeyChord K(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None) => new(key, modifiers);

    private static ShortcutSet From(params (string Action, string[] Keys)[] changes) =>
        ShortcutSet.From(changes.ToDictionary(c => c.Action, c => (IReadOnlyList<string>)c.Keys));

    private static PlayerCommand? Player(KeyChord chord) => ShortcutSet.Default.Find(ShortcutGroup.Player, chord)?.Player;

    // ---- The list ----

    [Theory]
    [InlineData(PhysicalKey.Space, KeyModifiers.None, PlayerCommand.TogglePause)]
    [InlineData(PhysicalKey.K, KeyModifiers.None, PlayerCommand.TogglePause)]
    [InlineData(PhysicalKey.MediaPlayPause, KeyModifiers.None, PlayerCommand.TogglePause)]
    [InlineData(PhysicalKey.ArrowLeft, KeyModifiers.None, PlayerCommand.SeekBack)]
    [InlineData(PhysicalKey.ArrowRight, KeyModifiers.None, PlayerCommand.SeekForward)]
    [InlineData(PhysicalKey.PageUp, KeyModifiers.None, PlayerCommand.PreviousChapter)]
    [InlineData(PhysicalKey.PageDown, KeyModifiers.None, PlayerCommand.NextChapter)]
    [InlineData(PhysicalKey.ArrowUp, KeyModifiers.None, PlayerCommand.VolumeUp)]
    [InlineData(PhysicalKey.ArrowDown, KeyModifiers.None, PlayerCommand.VolumeDown)]
    [InlineData(PhysicalKey.M, KeyModifiers.None, PlayerCommand.ToggleMute)]
    [InlineData(PhysicalKey.BracketLeft, KeyModifiers.None, PlayerCommand.SpeedDown)]
    [InlineData(PhysicalKey.BracketRight, KeyModifiers.None, PlayerCommand.SpeedUp)]
    [InlineData(PhysicalKey.Backspace, KeyModifiers.None, PlayerCommand.SpeedReset)]
    [InlineData(PhysicalKey.N, KeyModifiers.None, PlayerCommand.ToggleNightMode)]
    [InlineData(PhysicalKey.S, KeyModifiers.None, PlayerCommand.CycleSubtitles)]
    [InlineData(PhysicalKey.A, KeyModifiers.None, PlayerCommand.CycleAudio)]
    [InlineData(PhysicalKey.Z, KeyModifiers.None, PlayerCommand.SubtitleDelayDown)]
    [InlineData(PhysicalKey.X, KeyModifiers.None, PlayerCommand.SubtitleDelayUp)]
    [InlineData(PhysicalKey.Z, KeyModifiers.Control, PlayerCommand.AudioDelayDown)]
    [InlineData(PhysicalKey.X, KeyModifiers.Control, PlayerCommand.AudioDelayUp)]
    [InlineData(PhysicalKey.C, KeyModifiers.None, PlayerCommand.CycleAspect)]
    [InlineData(PhysicalKey.W, KeyModifiers.None, PlayerCommand.ToggleFillScreen)]
    [InlineData(PhysicalKey.D, KeyModifiers.None, PlayerCommand.ToggleDeinterlace)]
    [InlineData(PhysicalKey.P, KeyModifiers.None, PlayerCommand.SaveFrame)]
    [InlineData(PhysicalKey.F, KeyModifiers.None, PlayerCommand.ToggleFullscreen)]
    [InlineData(PhysicalKey.F11, KeyModifiers.None, PlayerCommand.ToggleFullscreen)]
    [InlineData(PhysicalKey.N, KeyModifiers.Shift, PlayerCommand.NextEpisode)]
    [InlineData(PhysicalKey.MediaTrackNext, KeyModifiers.None, PlayerCommand.NextEpisode)]
    [InlineData(PhysicalKey.MediaTrackPrevious, KeyModifiers.None, PlayerCommand.Restart)]
    [InlineData(PhysicalKey.MediaStop, KeyModifiers.None, PlayerCommand.Stop)]
    [InlineData(PhysicalKey.I, KeyModifiers.None, PlayerCommand.ToggleInfo)]
    [InlineData(PhysicalKey.Slash, KeyModifiers.Shift, PlayerCommand.ShowKeyHelp)]
    [InlineData(PhysicalKey.Escape, KeyModifiers.None, PlayerCommand.Escape)]
    [InlineData(PhysicalKey.ArrowLeft, KeyModifiers.Alt, PlayerCommand.Back)]
    public void DefaultsMatchTodaysUsKeys(PhysicalKey key, KeyModifiers modifiers, PlayerCommand expected) =>
        Assert.Equal(expected, Player(K(key, modifiers)));

    [Fact]
    public void NumberKeysJumpToTensOfPercent()
    {
        for (var digit = 0; digit <= 9; digit++)
        {
            var expected = PlayerCommand.SeekPercent0 + digit;
            Assert.Equal(expected, Player(K(PhysicalKey.Digit0 + digit)));
            Assert.Equal(expected, Player(K(PhysicalKey.NumPad0 + digit)));
            Assert.Equal(digit * 10, PlayerCommands.PercentOf(expected));
        }
        Assert.Null(PlayerCommands.PercentOf(PlayerCommand.SeekForward));
    }

    [Theory]
    [InlineData(PhysicalKey.M, KeyModifiers.Shift)]
    [InlineData(PhysicalKey.M, KeyModifiers.Control)]
    [InlineData(PhysicalKey.Q, KeyModifiers.None)]
    [InlineData(PhysicalKey.J, KeyModifiers.None)]
    [InlineData(PhysicalKey.X, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(PhysicalKey.Digit3, KeyModifiers.Shift)]
    public void OtherKeysDoNothing(PhysicalKey key, KeyModifiers modifiers) => Assert.Null(Player(K(key, modifiers)));

    [Theory]
    [InlineData(PhysicalKey.F, KeyModifiers.Control, AppCommand.Search)]
    [InlineData(PhysicalKey.L, KeyModifiers.Control, AppCommand.FocusSearchBox)]
    [InlineData(PhysicalKey.F5, KeyModifiers.None, AppCommand.Refresh)]
    [InlineData(PhysicalKey.ArrowLeft, KeyModifiers.Alt, AppCommand.Back)]
    public void DefaultsOutsideThePlayer(PhysicalKey key, KeyModifiers modifiers, AppCommand expected) =>
        Assert.Equal(expected, ShortcutSet.Default.Find(ShortcutGroup.App, K(key, modifiers))?.App);

    [Fact]
    public void TheListIsSound()
    {
        var all = ShortcutCatalog.All;
        Assert.Equal(all.Count, all.Select(a => a.Id).Distinct().Count());
        Assert.Equal(all.Count, all.Select(a => (a.Group, a.Label)).Distinct().Count());
        foreach (var group in all.GroupBy(a => a.Group))
        {
            var keys = group.SelectMany(a => a.Defaults.Concat(a.Fixed)).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
        Assert.All(all, a => Assert.All(a.Defaults, k => Assert.Null(ShortcutRules.Refusal(k, a.Group))));
        Assert.Equal(["Escape"], all.Where(a => !a.IsEditable).Select(a => a.Id));
        Assert.All(all, a => Assert.Same(a, ShortcutCatalog.ById(a.Id)));
        Assert.Throws<KeyNotFoundException>(() => ShortcutCatalog.ById("Nope"));
    }

    // ---- From a key press ----

    [Theory] // Hungarian: the keys at the US [, Z and 0 are ő, Y and ö
    [InlineData(Key.OemOpenBrackets, PhysicalKey.BracketLeft, PlayerCommand.SpeedDown)]
    [InlineData(Key.Y, PhysicalKey.Z, PlayerCommand.SubtitleDelayDown)]
    [InlineData(Key.Oem3, PhysicalKey.Digit0, PlayerCommand.SeekPercent0)]
    public void KeysMatchByPlace(Key key, PhysicalKey place, PlayerCommand expected) =>
        Assert.Equal(expected, Player(KeyChord.From(key, KeyModifiers.None, place)));

    [Theory]
    [InlineData(Key.MediaStop, PlayerCommand.Stop)]
    [InlineData(Key.MediaPlayPause, PlayerCommand.TogglePause)]
    [InlineData(Key.MediaNextTrack, PlayerCommand.NextEpisode)]
    [InlineData(Key.MediaPreviousTrack, PlayerCommand.Restart)]
    [InlineData(Key.M, PlayerCommand.ToggleMute)]
    [InlineData(Key.Left, PlayerCommand.SeekBack)]
    [InlineData(Key.NumPad4, PlayerCommand.SeekPercent40)]
    public void WithoutAPlaceTheKeysUsPlaceCounts(Key key, PlayerCommand expected) =>
        Assert.Equal(expected, Player(KeyChord.From(key, KeyModifiers.None, PhysicalKey.None)));

    [Fact]
    public void WithNumLockOffTheNumpadActsAsTheArrows()
    {
        Assert.Equal(PlayerCommand.SeekBack, Player(KeyChord.From(Key.Left, KeyModifiers.None, PhysicalKey.NumPad4)));
        Assert.Equal(PlayerCommand.PreviousChapter, Player(KeyChord.From(Key.PageUp, KeyModifiers.None, PhysicalKey.NumPad9)));
        Assert.Null(Player(KeyChord.From(Key.Clear, KeyModifiers.None, PhysicalKey.NumPad5)));
        Assert.Equal(PlayerCommand.SeekPercent40, Player(KeyChord.From(Key.NumPad4, KeyModifiers.None, PhysicalKey.NumPad4)));
    }

    [Fact]
    public void MediaKeysAreKnown()
    {
        Assert.All(new[] { PhysicalKey.MediaPlayPause, PhysicalKey.MediaTrackNext, PhysicalKey.MediaTrackPrevious, PhysicalKey.MediaStop },
            k => Assert.True(K(k).IsMedia));
        Assert.False(K(PhysicalKey.Space).IsMedia);
    }

    // ---- As text ----

    [Theory]
    [InlineData("Ctrl+Z", PhysicalKey.Z, KeyModifiers.Control)]
    [InlineData("Shift+Slash", PhysicalKey.Slash, KeyModifiers.Shift)]
    [InlineData("BracketLeft", PhysicalKey.BracketLeft, KeyModifiers.None)]
    [InlineData("Ctrl+Alt+Shift+F5", PhysicalKey.F5, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift)]
    public void ChordTextRoundTrips(string text, PhysicalKey key, KeyModifiers modifiers)
    {
        Assert.Equal(text, K(key, modifiers).ToString());
        Assert.True(KeyChord.TryParse(text, out var chord));
        Assert.Equal(K(key, modifiers), chord);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Nope")]
    [InlineData("None")]
    [InlineData("7")]
    [InlineData("Win+M")]
    public void OtherTextIsNoChord(string? text) => Assert.False(KeyChord.TryParse(text, out _));

    // ---- Changes and clashes ----

    [Fact]
    public void UsingATakenKeyTakesOnlyThatKey()
    {
        KeyChord[] keys = [K(PhysicalKey.K)];
        Assert.Equal([(Pause, K(PhysicalKey.K))], ShortcutSet.Default.Clashes(Mute, keys));

        var set = ShortcutSet.Default.With(Mute, keys);

        Assert.Equal(keys, set.KeysOf(Mute));
        Assert.Equal([K(PhysicalKey.Space)], set.KeysOf(Pause));
        Assert.Equal([K(PhysicalKey.Space), K(PhysicalKey.MediaPlayPause)], set.AllKeysOf(Pause));
        Assert.Equal(["ToggleMute", "TogglePause"], set.Changes.Keys.Order());
        Assert.Same(Mute, set.Find(ShortcutGroup.Player, K(PhysicalKey.K)));
        Assert.Null(set.Find(ShortcutGroup.Player, K(PhysicalKey.M)));
        Assert.False(ShortcutSet.Default.HasChanges);
        Assert.True(set.HasChanges);
    }

    [Fact]
    public void AnActionCanEndUpWithNoKey()
    {
        var set = ShortcutSet.Default.With(Night, [K(PhysicalKey.M)]);
        Assert.Empty(set.KeysOf(Mute));
        Assert.Empty(set.Changes["ToggleMute"]);
        Assert.True(set.IsChanged(Mute));
        Assert.Empty(ShortcutSet.From(set.Changes).KeysOf(Mute)); // and stays so once saved
    }

    [Fact]
    public void TheSameKeyInTheOtherGroupIsNoClash()
    {
        KeyChord[] keys = [K(PhysicalKey.Z, KeyModifiers.Control)];
        Assert.Empty(ShortcutSet.Default.Clashes(Refresh, keys));
        var set = ShortcutSet.Default.With(Refresh, keys);
        Assert.Equal(PlayerCommand.AudioDelayDown, set.Find(ShortcutGroup.Player, keys[0])?.Player);
        Assert.Equal(AppCommand.Refresh, set.Find(ShortcutGroup.App, keys[0])?.App);
    }

    [Fact]
    public void BackToDefaultsLeavesTheMap()
    {
        var set = ShortcutSet.Default.With(Pause, [K(PhysicalKey.K)]);
        Assert.True(set.IsChanged(Pause));
        var back = set.With(Pause, [K(PhysicalKey.K), K(PhysicalKey.Space)]); // in another order
        Assert.False(back.HasChanges);
        Assert.Empty(back.Changes);
        Assert.Equal(Pause.Defaults, back.KeysOf(Pause));
    }

    [Fact]
    public void ANewDefaultNeverTakesAChosenKey()
    {
        var set = From(("ToggleMute", ["N"]));
        Assert.Same(Mute, set.Find(ShortcutGroup.Player, K(PhysicalKey.N)));
        Assert.Empty(set.KeysOf(Night));
        Assert.False(set.IsChanged(Night));
        Assert.Equal(Night.Defaults, set.With(Mute, Mute.Defaults).KeysOf(Night));
    }

    [Fact]
    public void DamagedEntriesAreSkipped()
    {
        Assert.Equal(Mute.Defaults, From(("ToggleMute", ["Nope"])).KeysOf(Mute));
        Assert.Equal([K(PhysicalKey.U)], From(("ToggleMute", ["Escape", "U", "U"])).KeysOf(Mute));
        Assert.Equal(PlayerCommand.Escape, From(("Escape", ["U"])).Find(ShortcutGroup.Player, K(PhysicalKey.Escape))?.Player);
        Assert.Null(From(("Escape", ["U"])).Find(ShortcutGroup.Player, K(PhysicalKey.U)));

        var both = From(("SaveFrame", ["U"]), ("ToggleMute", ["U"])); // mute comes first in the list
        Assert.Same(Mute, both.Find(ShortcutGroup.Player, K(PhysicalKey.U)));
        Assert.Empty(both.KeysOf(ShortcutCatalog.Of(PlayerCommand.SaveFrame)));
    }

    [Fact]
    public void UnknownNamesAreKept()
    {
        var set = From(("Future", ["J"])).With(Mute, [K(PhysicalKey.U)]);
        Assert.Equal(["J"], set.Changes["Future"]);
        Assert.Equal(["U"], set.Changes["ToggleMute"]);
    }

    // ---- Keys that can't be chosen ----

    [Theory]
    [InlineData(PhysicalKey.Escape, KeyModifiers.None, "This key can't be changed.")]
    [InlineData(PhysicalKey.Escape, KeyModifiers.Control, "This key can't be changed.")]
    [InlineData(PhysicalKey.Enter, KeyModifiers.None, "This key can't be changed.")]
    [InlineData(PhysicalKey.NumPadEnter, KeyModifiers.None, "This key can't be changed.")]
    [InlineData(PhysicalKey.Tab, KeyModifiers.Shift, "This key can't be changed.")]
    [InlineData(PhysicalKey.MediaStop, KeyModifiers.None, "This key can't be changed.")]
    [InlineData(PhysicalKey.M, KeyModifiers.Meta, "Shortcuts can't use the Windows key.")]
    [InlineData(PhysicalKey.F4, KeyModifiers.Alt, "Alt+F4 closes the window.")]
    public void RefusedEverywhere(PhysicalKey key, KeyModifiers modifiers, string reason)
    {
        Assert.Equal(reason, ShortcutRules.Refusal(K(key, modifiers), ShortcutGroup.Player));
        Assert.Equal(reason, ShortcutRules.Refusal(K(key, modifiers), ShortcutGroup.App));
    }

    [Theory]
    [InlineData(PhysicalKey.R, KeyModifiers.None, "Add Ctrl or Alt, so it doesn't get in the way of typing.")]
    [InlineData(PhysicalKey.R, KeyModifiers.Shift, "Add Ctrl or Alt, so it doesn't get in the way of typing.")]
    [InlineData(PhysicalKey.R, KeyModifiers.Control | KeyModifiers.Alt, "Ctrl+Alt types characters on many keyboards.")]
    [InlineData(PhysicalKey.ArrowUp, KeyModifiers.Alt, "Alt+↑/↓ moves rows.")]
    [InlineData(PhysicalKey.ArrowDown, KeyModifiers.Alt, "Alt+↑/↓ moves rows.")]
    public void RefusedOutsideThePlayerOnly(PhysicalKey key, KeyModifiers modifiers, string reason)
    {
        Assert.Null(ShortcutRules.Refusal(K(key, modifiers), ShortcutGroup.Player));
        Assert.Equal(reason, ShortcutRules.Refusal(K(key, modifiers), ShortcutGroup.App));
    }

    [Theory]
    [InlineData(PhysicalKey.F6, KeyModifiers.None)]
    [InlineData(PhysicalKey.F6, KeyModifiers.Control | KeyModifiers.Alt)]
    [InlineData(PhysicalKey.R, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(PhysicalKey.R, KeyModifiers.Alt)]
    public void AllowedOutsideThePlayer(PhysicalKey key, KeyModifiers modifiers) =>
        Assert.Null(ShortcutRules.Refusal(K(key, modifiers), ShortcutGroup.App));

    [Fact]
    public void OnlyAltAndFunctionKeysWorkOverTextEditing()
    {
        Assert.True(K(PhysicalKey.ArrowLeft, KeyModifiers.Alt).BeatsTextEditing);
        Assert.True(K(PhysicalKey.F5).BeatsTextEditing);
        Assert.False(K(PhysicalKey.V, KeyModifiers.Control).BeatsTextEditing);
    }
}
