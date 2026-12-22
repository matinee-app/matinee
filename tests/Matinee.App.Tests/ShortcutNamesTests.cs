using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Platform.Windows;
using Matinee.App.Shortcuts;

namespace Matinee.App.Tests;

public class ShortcutNamesTests
{
    private readonly FakeKeyNames _names = new();
    private readonly ShortcutService _shortcuts;

    public ShortcutNamesTests() => _shortcuts = new ShortcutService(_names);

    private static ShortcutAction A(PlayerCommand command) => ShortcutCatalog.Of(command);

    private void Change(PlayerCommand command, params KeyChord[] keys) => _shortcuts.Use(_shortcuts.Set.With(A(command), keys));

    [Theory]
    [InlineData(PhysicalKey.BracketLeft, KeyModifiers.None, "[", "Ő")]
    [InlineData(PhysicalKey.M, KeyModifiers.None, "M", "M")]
    [InlineData(PhysicalKey.Z, KeyModifiers.None, "Z", "Y")]
    [InlineData(PhysicalKey.Z, KeyModifiers.Control, "Ctrl+Z", "Ctrl+Y")]
    [InlineData(PhysicalKey.N, KeyModifiers.Shift, "Shift+N", "Shift+N")]
    [InlineData(PhysicalKey.Slash, KeyModifiers.Shift, "?", "Shift+-")]
    [InlineData(PhysicalKey.Comma, KeyModifiers.Shift, "Shift+,", "?")]
    [InlineData(PhysicalKey.Slash, KeyModifiers.Shift | KeyModifiers.Control, "Ctrl+Shift+/", "Ctrl+Shift+-")]
    [InlineData(PhysicalKey.NumPad4, KeyModifiers.None, "Num 4", "Num 4")]
    [InlineData(PhysicalKey.NumPadAdd, KeyModifiers.None, "Num +", "Num +")]
    [InlineData(PhysicalKey.Space, KeyModifiers.None, "Space", "Space")]
    [InlineData(PhysicalKey.Backspace, KeyModifiers.None, "Backspace", "Backspace")]
    [InlineData(PhysicalKey.PageUp, KeyModifiers.None, "Page Up", "Page Up")]
    [InlineData(PhysicalKey.ArrowLeft, KeyModifiers.Alt, "Alt+Left", "Alt+Left")]
    [InlineData(PhysicalKey.Escape, KeyModifiers.None, "Esc", "Esc")]
    [InlineData(PhysicalKey.F11, KeyModifiers.None, "F11", "F11")]
    [InlineData(PhysicalKey.MediaTrackNext, KeyModifiers.None, "Media next", "Media next")]
    public void NamesOnUsAndHungarian(PhysicalKey key, KeyModifiers modifiers, string us, string hungarian)
    {
        Assert.Equal(us, _shortcuts.Name(new KeyChord(key, modifiers)));
        _names.Hungarian = true;
        Assert.Equal(hungarian, _shortcuts.Name(new KeyChord(key, modifiers)));
    }

    [Fact]
    public void TipShowsFirstKeys()
    {
        ShortcutAction[] video = [A(PlayerCommand.CycleAspect), A(PlayerCommand.ToggleFillScreen), A(PlayerCommand.ToggleDeinterlace), A(PlayerCommand.SaveFrame)];
        Assert.Equal("Mute (M)", _shortcuts.Tip("Mute", A(PlayerCommand.ToggleMute)));
        Assert.Equal("Play/pause (Space)", _shortcuts.Tip("Play/pause", A(PlayerCommand.TogglePause)));
        Assert.Equal("Playback speed ([ / ])", _shortcuts.Tip("Playback speed", A(PlayerCommand.SpeedDown), A(PlayerCommand.SpeedUp)));
        Assert.Equal("Video (C / W / D / P)", _shortcuts.Tip("Video", video));

        Change(PlayerCommand.CycleAspect);
        Change(PlayerCommand.ToggleMute);

        Assert.Equal("Video (W / D / P)", _shortcuts.Tip("Video", video));
        Assert.Equal("Mute", _shortcuts.Tip("Mute", A(PlayerCommand.ToggleMute)));
        Assert.Equal("Restart", _shortcuts.Tip("Restart", A(PlayerCommand.Restart))); // a media key alone isn't named
    }

    private string? Help(string action) => Rows().SingleOrDefault(r => r.Action == action)?.Keys;

    private IEnumerable<PlayerKeyGroup> Groups() => ShortcutHelp.Columns(_shortcuts).SelectMany(c => c);

    private IEnumerable<PlayerKeyHelp> Rows() => Groups().SelectMany(g => g.Rows);

    [Fact]
    public void HelpRows()
    {
        Assert.Equal("Space / K / Media play/pause", Help("Play / pause"));
        Assert.Equal("Media previous", Help("Restart this video"));
        Assert.Equal("Ctrl+Z", Help("Audio delay −100 ms"));
        Assert.Equal("?", Help("Show these keys"));
        Assert.Equal("Esc", Help("Close a menu, leave fullscreen, or close the player"));
        Assert.Null(Help("Refresh")); // the player's keys only

        Change(PlayerCommand.ToggleMute);
        Assert.Null(Help("Mute"));
        Change(PlayerCommand.ToggleMute, new KeyChord(PhysicalKey.U), new KeyChord(PhysicalKey.M));
        Assert.Equal("U / M", Help("Mute"));
    }

    /// <summary>The columns name their sections: one left out would lose its keys from the help.</summary>
    [Fact]
    public void EveryPlayerActionWithAKeyIsInTheHelpAndAGroupWithoutKeysIsNot()
    {
        var actions = ShortcutCatalog.All.Where(a => a.Group == ShortcutGroup.Player && a.Section != ShortcutSection.Jump).Select(a => a.Label);
        Assert.Empty(actions.Except(Rows().Select(r => r.Action)));
        Assert.Contains(Groups(), g => g.Title == "Picture");

        foreach (var action in ShortcutCatalog.All.Where(a => a.Section == ShortcutSection.Picture)) Change(action.Player!.Value);

        Assert.DoesNotContain(Groups(), g => g.Title == "Picture");
    }

    [Fact]
    public void TheJumpKeysShareARowUntilOneChanges()
    {
        Assert.Equal("0–9", Help("Jump to 0–90 %"));
        _names.Hungarian = true;
        Assert.Equal("Ö, 1–9 / Num 0–9", Help("Jump to 0–90 %"));
        _names.Hungarian = false;

        Change(PlayerCommand.ToggleMute, new KeyChord(PhysicalKey.Digit3)); // taken from Jump to 30 %

        Assert.Null(Help("Jump to 0–90 %"));
        Assert.Equal("Num 3", Help("Jump to 30 %"));
        Assert.Equal("4 / Num 4", Help("Jump to 40 %"));
        Assert.Equal(10, Rows().Count(r => r.Action.StartsWith("Jump to", StringComparison.Ordinal)));
    }

    [Fact]
    public void ChangedFiresOnUseAndOnNewNames()
    {
        var fired = 0;
        _shortcuts.Changed += () => fired++;

        Change(PlayerCommand.ToggleMute, new KeyChord(PhysicalKey.U));
        Assert.Equal(1, fired);
        _shortcuts.Use(_shortcuts.Set);
        Assert.Equal(1, fired);
        _shortcuts.NamesChanged();
        Assert.Equal(2, fired);
    }

    [Fact]
    public void WindowsNamesEveryDefault()
    {
        if (!OperatingSystem.IsWindows()) return;
        var names = new WindowsKeyNames();
        foreach (var key in ShortcutCatalog.All.SelectMany(a => a.Defaults))
        {
            var name = names.Describe(key);
            Assert.False(string.IsNullOrWhiteSpace(name), key.ToString());
            Assert.Equal(name, names.Describe(key)); // asking leaves no half-typed accent behind
        }
        Assert.False(names.Refresh()); // the layout is the one it just read
    }
}
