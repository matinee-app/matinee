using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Shortcuts;

namespace Matinee.App.Tests;

public class PlayerKeysTests
{
    [Theory]
    [InlineData(Key.Space, PlayerCommand.TogglePause)]
    [InlineData(Key.K, PlayerCommand.TogglePause)]
    [InlineData(Key.MediaPlayPause, PlayerCommand.TogglePause)]
    [InlineData(Key.Left, PlayerCommand.SeekBack)]
    [InlineData(Key.Right, PlayerCommand.SeekForward)]
    [InlineData(Key.Up, PlayerCommand.VolumeUp)]
    [InlineData(Key.Down, PlayerCommand.VolumeDown)]
    [InlineData(Key.M, PlayerCommand.ToggleMute)]
    [InlineData(Key.F, PlayerCommand.ToggleFullscreen)]
    [InlineData(Key.F11, PlayerCommand.ToggleFullscreen)]
    [InlineData(Key.Escape, PlayerCommand.Escape)]
    [InlineData(Key.MediaNextTrack, PlayerCommand.NextEpisode)]
    [InlineData(Key.MediaStop, PlayerCommand.Stop)]
    [InlineData(Key.MediaPreviousTrack, PlayerCommand.Restart)]
    [InlineData(Key.I, PlayerCommand.ToggleInfo)]
    public void KeysMapToCommands(Key key, PlayerCommand expected) => Assert.Equal(expected, PlayerKeys.Map(key, KeyModifiers.None));

    [Fact]
    public void ShiftNIsNextEpisodeAndPlainNIsNightMode()
    {
        Assert.Equal(PlayerCommand.NextEpisode, PlayerKeys.Map(Key.N, KeyModifiers.Shift));
        Assert.Equal(PlayerCommand.ToggleNightMode, PlayerKeys.Map(Key.N, KeyModifiers.None));
        Assert.Contains(new PlayerKeyHelp("N", "Night mode"), PlayerKeys.Help());
    }

    [Fact]
    public void AltLeftIsBack() => Assert.Equal(PlayerCommand.Back, PlayerKeys.Map(Key.Left, KeyModifiers.Alt));

    [Fact]
    public void UnmappedKeyIsNull()
    {
        Assert.Null(PlayerKeys.Map(Key.Q, KeyModifiers.None));
        Assert.Null(PlayerKeys.Map(Key.J, KeyModifiers.None));
        Assert.Null(PlayerKeys.Map(Key.F, KeyModifiers.Control));
        Assert.Null(PlayerKeys.Map(Key.Right, KeyModifiers.Alt));
    }

    [Theory]
    [InlineData(Key.Z, KeyModifiers.None, PlayerCommand.SubtitleDelayDown)]
    [InlineData(Key.X, KeyModifiers.None, PlayerCommand.SubtitleDelayUp)]
    [InlineData(Key.Z, KeyModifiers.Control, PlayerCommand.AudioDelayDown)]
    [InlineData(Key.X, KeyModifiers.Control, PlayerCommand.AudioDelayUp)]
    public void DelayKeysMap(Key key, KeyModifiers modifiers, PlayerCommand expected) =>
        Assert.Equal(expected, PlayerKeys.Map(key, modifiers));

    [Fact]
    public void OtherModifiersOnDelayKeysAreUnmapped()
    {
        Assert.Null(PlayerKeys.Map(Key.Z, KeyModifiers.Shift));
        Assert.Null(PlayerKeys.Map(Key.X, KeyModifiers.Alt));
        Assert.Null(PlayerKeys.Map(Key.X, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Null(PlayerKeys.Map(Key.M, KeyModifiers.Control));
    }

    [Theory]
    [InlineData(Key.MediaPlayPause, true)]
    [InlineData(Key.MediaNextTrack, true)]
    [InlineData(Key.MediaPreviousTrack, true)]
    [InlineData(Key.MediaStop, true)]
    [InlineData(Key.Space, false)]
    [InlineData(Key.N, false)]
    public void MediaKeysAreKnown(Key key, bool expected) => Assert.Equal(expected, PlayerKeys.IsMediaKey(key));

    [Theory]
    [InlineData(Key.PageUp, PlayerCommand.PreviousChapter)]
    [InlineData(Key.PageDown, PlayerCommand.NextChapter)]
    [InlineData(Key.S, PlayerCommand.CycleSubtitles)]
    [InlineData(Key.A, PlayerCommand.CycleAudio)]
    public void NewKeysMap(Key key, PlayerCommand expected) => Assert.Equal(expected, PlayerKeys.Map(key, KeyModifiers.None));

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(9)]
    public void NumberKeysJumpToTensOfPercent(int digit)
    {
        var expected = PlayerCommand.SeekPercent0 + digit;
        Assert.Equal(expected, PlayerKeys.Map(Key.D0 + digit, KeyModifiers.None));
        Assert.Equal(expected, PlayerKeys.Map(Key.NumPad0 + digit, KeyModifiers.None));
        Assert.Equal(digit * 10, PlayerKeys.PercentOf(expected));
        Assert.Null(PlayerKeys.Map(Key.D0 + digit, KeyModifiers.Shift));
    }

    [Fact]
    public void PercentOfIsNullForOtherCommands() => Assert.Null(PlayerKeys.PercentOf(PlayerCommand.SeekForward));

    [Fact]
    public void QuestionMarkShowsKeyHelp()
    {
        Assert.Equal(PlayerCommand.ShowKeyHelp, PlayerKeys.Map(Key.OemQuestion, KeyModifiers.Shift));
        // Other layouts type "?" with another key (Shift+comma on Hungarian): the typed symbol counts too.
        Assert.Equal(PlayerCommand.ShowKeyHelp, PlayerKeys.Map(Key.OemComma, KeyModifiers.Shift, "?"));
        Assert.Null(PlayerKeys.Map(Key.OemComma, KeyModifiers.Shift, ";"));
    }

    [Fact]
    public void BackspaceIsNormalSpeed() => Assert.Equal(PlayerCommand.SpeedReset, PlayerKeys.Map(Key.Back, KeyModifiers.None));

    [Fact]
    public void SpeedKeysOnAUsLayout()
    {
        Assert.Equal(PlayerCommand.SpeedDown, PlayerKeys.Map(Key.OemOpenBrackets, KeyModifiers.None, "["));
        Assert.Equal(PlayerCommand.SpeedUp, PlayerKeys.Map(Key.OemCloseBrackets, KeyModifiers.None, "]"));
    }

    [Theory]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.None, "ő")]
    [InlineData(Key.OemCloseBrackets, KeyModifiers.None, "ú")]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.Shift, "Ő")]
    [InlineData(Key.OemCloseBrackets, KeyModifiers.Shift, "Ú")]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.Shift, "{")]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.None, null)]
    public void TheUsBracketKeysDoNothingWhenTheyTypeSomethingElse(Key key, KeyModifiers modifiers, string? symbol) =>
        // On Hungarian, ő and ú sit where a US keyboard has [ and ]: speed follows the typed character, not the key.
        Assert.Null(PlayerKeys.Map(key, modifiers, symbol));

    [Fact]
    public void SpeedKeysMatchTheTypedBracket()
    {
        // Layouts that type brackets with AltGr (Hungarian AltGr+F / AltGr+G, German AltGr+8 / AltGr+9) report Ctrl+Alt.
        const KeyModifiers altGr = KeyModifiers.Control | KeyModifiers.Alt;
        Assert.Equal(PlayerCommand.SpeedDown, PlayerKeys.Map(Key.D8, altGr, "["));
        Assert.Equal(PlayerCommand.SpeedUp, PlayerKeys.Map(Key.D9, altGr, "]"));
    }

    [Fact]
    public void SpeedKeysInTheHelp()
    {
        var help = PlayerKeys.Help();
        Assert.Contains(new PlayerKeyHelp("[", "Slower"), help);
        Assert.Contains(new PlayerKeyHelp("]", "Faster"), help);
        Assert.Contains(new PlayerKeyHelp("Backspace", "Normal speed"), help);
    }

    [Fact]
    public void MapAgreesWithTheTable()
    {
        foreach (var b in PlayerKeys.Bindings) Assert.Equal(b.Command, PlayerKeys.Map(b.Key, b.Modifiers, b.Symbol));
        Assert.Equal(PlayerKeys.Bindings.Count, PlayerKeys.Bindings.Select(b => (b.Key, b.Modifiers, b.Symbol)).Distinct().Count());
    }

    [Fact]
    public void HelpListsEveryBoundCommandOnce()
    {
        var help = PlayerKeys.Help();
        foreach (var command in PlayerKeys.Bindings.Select(b => b.Command).Distinct())
            Assert.Single(help, h => h.Action == PlayerKeys.Describe(command));
    }

    [Fact]
    public void HelpJoinsKeysOfOneAction()
    {
        var help = PlayerKeys.Help();
        Assert.Contains(new PlayerKeyHelp("Space / K / Media play/pause", "Play / pause"), help);
        Assert.Contains(new PlayerKeyHelp("0–9", "Jump to 0–90 %"), help);
        Assert.Contains(new PlayerKeyHelp("Ctrl+Z", "Audio delay −100 ms"), help);
        Assert.Contains(new PlayerKeyHelp("?", "Show these keys"), help);
    }

    [Fact]
    public void UndescribedCommandFallsBackToItsName()
    {
        Assert.Equal("Toggle info", PlayerKeys.Humanize("ToggleInfo"));
        Assert.Equal("Seek percent 30", PlayerKeys.Humanize(nameof(PlayerCommand.SeekPercent30)));
    }
}
