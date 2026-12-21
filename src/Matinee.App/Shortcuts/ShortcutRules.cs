using Avalonia.Input;

namespace Matinee.App.Shortcuts;

/// <summary>Which keys a shortcut can't have.</summary>
public static class ShortcutRules
{
    /// <summary>A key that only modifies others: no shortcut on its own.</summary>
    public static bool IsModifier(PhysicalKey key) => key is PhysicalKey.ControlLeft or PhysicalKey.ControlRight
        or PhysicalKey.AltLeft or PhysicalKey.AltRight or PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight
        or PhysicalKey.MetaLeft or PhysicalKey.MetaRight;

    /// <summary>Why <paramref name="chord"/> can't be a shortcut in <paramref name="group"/>, for the user; null when it can.</summary>
    public static string? Refusal(KeyChord chord, ShortcutGroup group)
    {
        if (chord.IsMedia || chord.Key is PhysicalKey.None or PhysicalKey.Escape or PhysicalKey.Enter or PhysicalKey.NumPadEnter
                or PhysicalKey.Tab || IsModifier(chord.Key))
            return "This key can't be changed.";
        if (chord.Modifiers.HasFlag(KeyModifiers.Meta)) return "Shortcuts can't use the Windows key.";
        if (chord is { Key: PhysicalKey.F4, Modifiers: KeyModifiers.Alt }) return "Alt+F4 closes the window.";
        if (group == ShortcutGroup.Player) return null; // nobody types there

        if (chord is { Key: PhysicalKey.ArrowUp or PhysicalKey.ArrowDown, Modifiers: KeyModifiers.Alt }) return "Alt+↑/↓ moves rows.";
        if (chord.IsFunctionKey) return null;
        const KeyModifiers altGr = KeyModifiers.Control | KeyModifiers.Alt;
        if (chord.Modifiers.HasFlag(altGr)) return "Ctrl+Alt types characters on many keyboards.";
        return (chord.Modifiers & altGr) == 0 ? "Add Ctrl or Alt, so it doesn't get in the way of typing." : null;
    }
}
