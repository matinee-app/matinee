using Avalonia.Input;

namespace Matinee.App.Shortcuts;

/// <summary>What the keyboard's keys type: the current layout, or a stand-in for one.</summary>
public interface IKeyNames
{
    /// <summary>The character <paramref name="key"/> types, or null when it types none.</summary>
    string? Typed(PhysicalKey key, bool shift);
}

/// <summary>A US keyboard: for tests, and for keys the current layout has no character for.</summary>
public sealed class UsKeyNames : IKeyNames
{
    public string? Typed(PhysicalKey key, bool shift) => key.ToQwertyKeySymbol(shift);
}

/// <summary>Names keys for people: "M", "Shift+N", "Page Up", "Ő".</summary>
public static class KeyNames
{
    private static readonly UsKeyNames Us = new();

    /// <summary>Keys named the same whatever the layout.</summary>
    private static string? Fixed(PhysicalKey key) => key switch
    {
        PhysicalKey.Space => "Space",
        PhysicalKey.Backspace => "Backspace",
        PhysicalKey.PageUp => "Page Up",
        PhysicalKey.PageDown => "Page Down",
        PhysicalKey.ArrowLeft => "Left",
        PhysicalKey.ArrowRight => "Right",
        PhysicalKey.ArrowUp => "Up",
        PhysicalKey.ArrowDown => "Down",
        PhysicalKey.Escape => "Esc",
        PhysicalKey.Delete => "Delete",
        PhysicalKey.Enter => "Enter",
        PhysicalKey.Tab => "Tab",
        PhysicalKey.MediaPlayPause => "Media play/pause",
        PhysicalKey.MediaTrackNext => "Media next",
        PhysicalKey.MediaTrackPrevious => "Media previous",
        PhysicalKey.MediaStop => "Media stop",
        >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9 => $"Num {key - PhysicalKey.NumPad0}",
        PhysicalKey.NumPadAdd => "Num +",
        PhysicalKey.NumPadSubtract => "Num -",
        PhysicalKey.NumPadMultiply => "Num *",
        PhysicalKey.NumPadDivide => "Num /",
        PhysicalKey.NumPadDecimal => "Num .",
        PhysicalKey.NumPadEnter => "Num Enter",
        _ => null,
    };

    public static string Describe(this IKeyNames names, KeyChord chord)
    {
        // "?" is known by its character; "Shift+/" would be right too, but nobody calls it that.
        if (chord.Modifiers == KeyModifiers.Shift && Fixed(chord.Key) is null && names.Typed(chord.Key, shift: true) == "?") return "?";
        return KeyChord.Prefix(chord.Modifiers) + (Fixed(chord.Key) ?? Character(names, chord.Key) ?? Character(Us, chord.Key) ?? chord.Key.ToString());
    }

    private static string? Character(IKeyNames names, PhysicalKey key) =>
        names.Typed(key, shift: false) is { } typed && !string.IsNullOrWhiteSpace(typed) && !typed.Any(char.IsControl)
            ? typed.ToUpperInvariant()
            : null;
}
