using Avalonia.Input;

namespace Matinee.App.Focusing;

/// <summary>What the user wants the focus to do. Keys are one way to ask for it; a gamepad would send the same.</summary>
public enum NavAction { Up, Down, Left, Right, NextGroup, PreviousGroup, PageUp, PageDown, First, Last, Select, Menu, Back }

/// <summary>Which key asks for which action: the only place that knows.</summary>
public static class NavKeys
{
    public static NavAction? ActionOf(Key key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (Key.Tab, KeyModifiers.Shift) => NavAction.PreviousGroup,
        (Key.F10, KeyModifiers.Shift) => NavAction.Menu,
        (_, not KeyModifiers.None) => null,
        (Key.Up, _) => NavAction.Up,
        (Key.Down, _) => NavAction.Down,
        (Key.Left, _) => NavAction.Left,
        (Key.Right, _) => NavAction.Right,
        (Key.Tab, _) => NavAction.NextGroup,
        (Key.PageUp, _) => NavAction.PageUp,
        (Key.PageDown, _) => NavAction.PageDown,
        (Key.Home, _) => NavAction.First,
        (Key.End, _) => NavAction.Last,
        (Key.Enter or Key.Space, _) => NavAction.Select,
        // Not the Menu key: Avalonia opens the menu itself, when it is released.
        (Key.Escape, _) => NavAction.Back,
        _ => null,
    };
}
