using Avalonia.Input;
using Matinee.App.Focusing;
using Matinee.App.Shortcuts;

namespace Matinee.App.Features.Player;

/// <summary>The player's controls, cards and menus as something the focus can be in.</summary>
public interface IPlayerControls
{
    /// <summary>The focus is in them, or a menu is open: actions are theirs.</summary>
    bool IsActive { get; }

    /// <summary>Shows them and puts the focus where <paramref name="action"/> goes from the video.</summary>
    bool Enter(NavAction action);

    bool Handle(NavAction action, bool isRepeat);
}

/// <summary>
/// Everything pressed while a video is open, from the main window, the controls' window and their menus. Two states: while
/// watching, keys are shortcuts, the arrows too; in the controls, the arrows, Tab, Enter and Esc move and press. Something
/// that isn't a keyboard (a gamepad) sends actions to <see cref="Handle"/>, which mean the same in the controls and have a
/// meaning of their own while watching.
/// </summary>
public sealed class PlayerInput(PlayerViewModel player)
{
    private readonly HashSet<Key> _held = [];
    private bool _pressing;

    /// <summary>Set by the view that shows them.</summary>
    public IPlayerControls? Controls { get; set; }

    /// <summary>Whether the user last found their way with keys or actions, or with the mouse; null when nothing here told.
    /// Volume, pausing and seeking with a key don't.</summary>
    public bool? UsedKeyboard { get; private set; }

    /// <summary>The mouse was pressed in one of the player's windows.</summary>
    public void PointerPressed() => UsedKeyboard = false;

    /// <summary>The keys that are down. One pressed here may be let go on the page, once the player has closed.</summary>
    public IReadOnlyCollection<Key> HeldKeys => _held;

    /// <summary>Keys that were down already when the player opened.</summary>
    public void AreHeld(IEnumerable<Key> keys) => _held.UnionWith(keys);

    /// <returns>True when the action is done with.</returns>
    /// <param name="isRepeat">What sent it is being held down.</param>
    public bool Handle(NavAction action, bool isRepeat = false)
    {
        UsedKeyboard = true;
        // Held, it would undo or repeat what its first press did.
        if (isRepeat && action is NavAction.Select or NavAction.Back) return true;
        if (Controls is { IsActive: true } controls)
        {
            player.ShowControls();
            return controls.Handle(action, isRepeat);
        }
        switch (action)
        {
            case NavAction.Up or NavAction.Down or NavAction.NextGroup or NavAction.PreviousGroup:
                return Controls?.Enter(action) == true;
            // A card over a video that has ended or stopped: there is nothing to seek in, and its buttons are side by side.
            case NavAction.Left or NavAction.Right when player.UpNextTitle is not null || player.IsConnectionLost:
                return Controls?.Enter(action) == true;
            case NavAction.Left:
                player.Execute(PlayerCommand.SeekBack);
                return true;
            case NavAction.Right:
                player.Execute(PlayerCommand.SeekForward);
                return true;
            case NavAction.PageUp or NavAction.PageDown:
                ChangeChapter(action);
                return true;
            case NavAction.Select:
                player.Execute(player.CanSkip ? PlayerCommand.Skip : PlayerCommand.TogglePause);
                return true;
            case NavAction.Back:
                player.Execute(PlayerCommand.Escape);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Not under the end screen: the video is over there.</summary>
    internal void ChangeChapter(NavAction action)
    {
        if (player.UpNextTitle is null) player.Execute(action == NavAction.PageUp ? PlayerCommand.PreviousChapter : PlayerCommand.NextChapter);
    }

    /// <summary>A key pressed in any of the player's windows.</summary>
    /// <returns>True when nothing else may have it.</returns>
    public bool HandleKey(Key key, KeyModifiers modifiers, PhysicalKey physical = PhysicalKey.None)
    {
        if (_pressing) return false;
        if (key == Key.Escape || player.Shortcuts.Set.Find(ShortcutGroup.Player, KeyChord.From(key, modifiers, physical))?.Player == PlayerCommand.Back)
            UsedKeyboard = true; // on the way out
        var isRepeat = !_held.Add(key);
        var action = NavKeys.ActionOf(key, modifiers);
        if (Controls is not { IsActive: true })
        {
            if (action is NavAction.NextGroup or NavAction.PreviousGroup) return Handle(action.Value, isRepeat);
            // Held since it opened the video, or left the controls.
            return (isRepeat && key is Key.Enter or Key.Escape) || player.HandleKey(key, modifiers, physical);
        }
        // Not Space and Page Up and Down: they stay play/pause and the chapters.
        if (action is NavAction.Up or NavAction.Down or NavAction.Left or NavAction.Right or NavAction.NextGroup
                or NavAction.PreviousGroup or NavAction.Back || (action == NavAction.Select && key == Key.Enter))
        {
            Handle(action.Value, isRepeat);
            return true;
        }
        player.ShowControls();
        return player.HandleKey(key, modifiers, physical) || ActsOnControls(key, modifiers);
    }

    /// <summary>Without a shortcut it does nothing, instead of pressing, scrolling or picking what has the focus.</summary>
    private static bool ActsOnControls(Key key, KeyModifiers modifiers) => !modifiers.HasFlag(KeyModifiers.Alt)
        && key is Key.Space or Key.Enter or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown;

    /// <summary>A key was let go, in any of the player's windows.</summary>
    public void HandleKeyUp(Key key, PhysicalKey physical = PhysicalKey.None)
    {
        _held.Remove(key);
        player.HandleKeyUp(key, physical);
    }

    /// <summary>Another app has the keyboard: a held key's release may never come here.</summary>
    public void ForgetHeldKeys()
    {
        _held.Clear();
        player.ForgetHeldKey();
    }

    /// <summary>Presses a control as Enter does, whatever asked for it.</summary>
    internal void Press(InputElement control)
    {
        _pressing = true; // the key passes the player's windows on its way
        try
        {
            control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = control, Key = Key.Enter, PhysicalKey = PhysicalKey.Enter });
        }
        finally
        {
            _pressing = false;
        }
    }
}
