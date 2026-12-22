using Avalonia.Input;
using Matinee.App.Focusing;

namespace Matinee.App.Gamepads;

/// <summary>A key press that a gamepad stands behind. The user's own shortcuts are for keys, and
/// don't hear of it.</summary>
public sealed class PadKeyEventArgs : KeyEventArgs;

/// <summary>Which key does outside the player what a gamepad's button does there: the only place that knows.</summary>
public static class PadKeys
{
    /// <param name="moves">X is held: Up and Down take the row along.</param>
    public static (Key Key, KeyModifiers Modifiers)? KeyOf(PadButton button, bool moves) => button switch
    {
        PadButton.Up => (Key.Up, moves ? KeyModifiers.Alt : KeyModifiers.None),
        PadButton.Down => (Key.Down, moves ? KeyModifiers.Alt : KeyModifiers.None),
        PadButton.Left => (Key.Left, KeyModifiers.None),
        PadButton.Right => (Key.Right, KeyModifiers.None),
        PadButton.A => (Key.Enter, KeyModifiers.None),
        PadButton.B => (Key.Escape, KeyModifiers.None),
        PadButton.X => (Key.Delete, KeyModifiers.None),
        PadButton.LB => (Key.Tab, KeyModifiers.Shift),
        PadButton.RB => (Key.Tab, KeyModifiers.None),
        PadButton.LT => (Key.PageUp, KeyModifiers.None),
        PadButton.RT => (Key.PageDown, KeyModifiers.None),
        PadButton.Menu => (Key.F10, KeyModifiers.Shift),
        _ => null,
    };

    /// <summary>What it means in the player, where a press isn't a key's.</summary>
    public static NavAction? ActionOf(PadButton button) =>
        button is PadButton.Menu or PadButton.X || KeyOf(button, moves: false) is not { } key ? null : NavKeys.ActionOf(key.Key, key.Modifiers);
}
