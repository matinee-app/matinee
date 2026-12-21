using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Features.Settings;
using Matinee.App.Shortcuts;

namespace Matinee.App.Tests;

/// <summary>Settings › Shortcuts without its view: recording keys, clashes, resets and what's saved.</summary>
public class ShortcutSettingsTests
{
    private readonly FakeKeyNames _names = new();
    private readonly ShortcutService _shortcuts;
    private readonly List<ShortcutSet> _saved = [];
    private readonly List<(string Title, string Message, string Button)> _asked = [];
    private bool _answer = true;
    private readonly ShortcutSettings _page;

    public ShortcutSettingsTests()
    {
        _shortcuts = new ShortcutService(_names);
        _page = new ShortcutSettings(_shortcuts, (title, message, button) =>
        {
            _asked.Add((title, message, button));
            return Task.FromResult(_answer);
        }, _saved.Add);
    }

    private static KeyChord K(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None) => new(key, modifiers);

    private ShortcutRow Row(PlayerCommand command) => Row(ShortcutCatalog.Of(command));
    private ShortcutRow Row(AppCommand command) => Row(ShortcutCatalog.Of(command));
    private ShortcutRow Row(ShortcutAction action) => _page.Sections.SelectMany(s => s.Rows).Single(r => r.Action == action);

    private static IEnumerable<string> Names(ShortcutRow row) => row.Keys.Select(k => k.Name);

    private async Task Add(ShortcutRow row, KeyChord key)
    {
        row.AddCommand.Execute(null);
        await _page.RecordAsync(key);
    }

    [Fact]
    public void SectionsAreTheListsOwn()
    {
        Assert.Equal(["Playback", "Sound and subtitles", "Picture", "Window", "Jump to a point", "Outside the player"],
            _page.Sections.Select(s => s.Title));
        Assert.Equal(ShortcutCatalog.All.Where(a => a.IsEditable), _page.Sections.SelectMany(s => s.Rows).Select(r => r.Action));
    }

    [Fact]
    public void EscapeHasNoRow() =>
        Assert.DoesNotContain(_page.Sections.SelectMany(s => s.Rows), r => r.Action == ShortcutCatalog.Of(PlayerCommand.Escape));

    [Fact]
    public void RestartIsNotSet()
    {
        Assert.True(Row(PlayerCommand.Restart).IsUnset);
        Assert.False(Row(PlayerCommand.ToggleMute).IsUnset);
    }

    [Fact]
    public async Task AddingAFreeKeySavesIt()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        mute.AddCommand.Execute(null);
        Assert.Same(mute, _page.Recording);
        Assert.True(mute.IsRecording);
        Assert.True(_shortcuts.IsRecording);

        await _page.RecordAsync(K(PhysicalKey.J));

        Assert.Equal(["M", "J"], Names(mute));
        Assert.Equal(["M", "J"], Assert.Single(_saved).Changes["ToggleMute"]);
        Assert.Equal(PlayerCommand.ToggleMute, _shortcuts.Set.Find(ShortcutGroup.Player, K(PhysicalKey.J))?.Player);
        Assert.Empty(_asked);
        Assert.Null(_page.Recording);
        Assert.False(mute.IsRecording);
        Assert.False(_shortcuts.IsRecording);
        Assert.True(mute.IsChanged);
    }

    [Fact]
    public async Task ReplacingKeepsThePlace()
    {
        var pause = Row(PlayerCommand.TogglePause);
        pause.Keys[0].ReplaceCommand.Execute(null);
        await _page.RecordAsync(K(PhysicalKey.J));
        Assert.Equal(["J", "K"], Names(pause));
    }

    [Fact]
    public async Task ATakenKeyAsksAndTakesIt()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        _answer = false;
        await Add(mute, K(PhysicalKey.K));
        Assert.Equal(("K is already used by Play / pause", "Use it for Mute instead?", "Use it"), Assert.Single(_asked));
        Assert.Equal(["M"], Names(mute));
        Assert.Empty(_saved);
        Assert.Null(_page.Recording);

        _answer = true;
        await Add(mute, K(PhysicalKey.K));
        Assert.Equal(["M", "K"], Names(mute));
        Assert.Equal(["Space"], Names(Row(PlayerCommand.TogglePause)));
    }

    [Fact]
    public async Task ARefusedKeyKeepsRecording()
    {
        var refresh = Row(AppCommand.Refresh);
        await Add(refresh, K(PhysicalKey.R));
        Assert.Equal("Add Ctrl or Alt, so it doesn't get in the way of typing.", refresh.Refusal);
        Assert.Same(refresh, _page.Recording);

        await _page.RecordAsync(K(PhysicalKey.R, KeyModifiers.Control));

        Assert.Equal(["F5", "Ctrl+R"], Names(refresh));
        Assert.Null(refresh.Refusal);
        Assert.Null(_page.Recording);
    }

    [Fact]
    public async Task ModifiersAloneKeepRecording()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        await Add(mute, K(PhysicalKey.ShiftLeft, KeyModifiers.Shift));
        Assert.Same(mute, _page.Recording);
        Assert.Null(mute.Refusal);
    }

    [Fact]
    public async Task AKeyItAlreadyHasDoesNothing()
    {
        var pause = Row(PlayerCommand.TogglePause);
        pause.Keys[0].ReplaceCommand.Execute(null);
        await _page.RecordAsync(K(PhysicalKey.K));
        Assert.Equal(["Space", "K"], Names(pause));
        Assert.Empty(_saved);
        Assert.Null(_page.Recording);
    }

    [Fact]
    public void RemovingTheLastKeyIsUnset()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        mute.Keys[0].RemoveCommand.Execute(null);
        Assert.True(mute.IsUnset);
        Assert.Empty(Assert.Single(_saved).Changes["ToggleMute"]);
    }

    [Fact]
    public async Task ResetAsksWhenItsKeyWasTaken()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        var night = Row(PlayerCommand.ToggleNightMode);
        await Add(mute, K(PhysicalKey.N));
        _asked.Clear();

        _answer = false;
        await night.ResetCommand.ExecuteAsync(null);
        Assert.Equal(("Reset Night mode?", "This takes N from Mute.", "Reset"), Assert.Single(_asked));
        Assert.True(night.IsUnset);

        _answer = true;
        await night.ResetCommand.ExecuteAsync(null);
        Assert.Equal(["N"], Names(night));
        Assert.Equal(["M"], Names(mute));
        Assert.False(night.IsChanged);
    }

    [Fact]
    public async Task ResetWithNothingTakenDoesNotAsk()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        mute.Keys[0].RemoveCommand.Execute(null);
        await mute.ResetCommand.ExecuteAsync(null);
        Assert.Empty(_asked);
        Assert.Equal(["M"], Names(mute));
        Assert.Empty(_saved[^1].Changes);
    }

    [Fact]
    public async Task ResetAllAsksAndClears()
    {
        Assert.False(_page.ResetAllCommand.CanExecute(null));
        Row(PlayerCommand.ToggleMute).Keys[0].RemoveCommand.Execute(null);
        Assert.True(_page.ResetAllCommand.CanExecute(null));

        await _page.ResetAllCommand.ExecuteAsync(null);

        Assert.Equal(("Reset all shortcuts?", "Every shortcut goes back to its default.", "Reset"), Assert.Single(_asked));
        Assert.Empty(_shortcuts.Set.Changes);
        Assert.Empty(_saved[^1].Changes);
        Assert.False(_page.ResetAllCommand.CanExecute(null));
    }

    [Fact]
    public void RowsFollowTheLayoutUntilThePageCloses()
    {
        var slower = Row(PlayerCommand.SpeedDown);
        Assert.Equal(["["], Names(slower));
        _names.Hungarian = true;
        _shortcuts.NamesChanged();
        Assert.Equal(["Ő"], Names(slower));

        slower.AddCommand.Execute(null);
        _page.Close();
        Assert.False(_shortcuts.IsRecording);
        _names.Hungarian = false;
        _shortcuts.NamesChanged();
        Assert.Equal(["Ő"], Names(slower));
    }

    [Fact]
    public void StartingAnotherRowEndsTheFirst()
    {
        var mute = Row(PlayerCommand.ToggleMute);
        var night = Row(PlayerCommand.ToggleNightMode);
        mute.AddCommand.Execute(null);
        night.AddCommand.Execute(null);
        Assert.False(mute.IsRecording);
        Assert.Same(night, _page.Recording);
        _page.Cancel();
        Assert.False(night.IsRecording);
        Assert.False(_shortcuts.IsRecording);
        Assert.Empty(_saved);
    }
}
