using System.Text;
using Avalonia.Input;

namespace Matinee.App.Shortcuts;

/// <summary>One key of a shortcut with its modifiers. The key is a place on the keyboard (named after what a US keyboard has
/// there), so it stays the same key whatever the layout types with it.</summary>
public readonly record struct KeyChord(PhysicalKey Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    /// <summary>The place a US keyboard has each key at. A key the numpad has too is at its other place.</summary>
    private static readonly Dictionary<Key, PhysicalKey> UsPlaces = BuildUsPlaces();

    private static Dictionary<Key, PhysicalKey> BuildUsPlaces()
    {
        var places = new Dictionary<Key, PhysicalKey>();
        foreach (var place in Enum.GetValues<PhysicalKey>().OrderBy(IsNumPad))
            if (place != PhysicalKey.None && place.ToQwertyKey() is var key and not Avalonia.Input.Key.None)
                places.TryAdd(key, place);
        return places;
    }

    private static bool IsNumPad(PhysicalKey key) => key.ToString().StartsWith("NumPad", StringComparison.Ordinal);

    /// <summary>The chord a key press makes. Two presses go by the key rather than the place: one without a place (some
    /// remotes and tools send none), and a numpad digit that acts as an arrow or the like, with Num Lock off.</summary>
    public static KeyChord From(Key key, KeyModifiers modifiers, PhysicalKey physical)
    {
        var numLockOff = physical is >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9 or PhysicalKey.NumPadDecimal
            && key is not (>= Avalonia.Input.Key.NumPad0 and <= Avalonia.Input.Key.NumPad9 or Avalonia.Input.Key.Decimal);
        return new KeyChord(physical == PhysicalKey.None || numLockOff ? UsPlaces.GetValueOrDefault(key) : physical, modifiers);
    }

    /// <summary>The keyboard's media keys, which Windows' media controls may also deliver (see
    /// <see cref="Features.Player.MediaCommandGate"/>).</summary>
    public bool IsMedia => Key is PhysicalKey.MediaPlayPause or PhysicalKey.MediaTrackNext or PhysicalKey.MediaTrackPrevious
        or PhysicalKey.MediaStop;

    public bool IsFunctionKey => Key is >= PhysicalKey.F1 and <= PhysicalKey.F24;

    /// <summary>Outside the player, this shortcut also works in a text box: it has Alt or is a function key, so it neither
    /// types nor edits. Any other leaves the text box its key first (Ctrl+V still pastes).</summary>
    public bool BeatsTextEditing => IsFunctionKey || Modifiers.HasFlag(KeyModifiers.Alt);

    /// <summary>As saved: "Ctrl+Z", "BracketLeft". Not for showing: see KeyNames.</summary>
    public override string ToString() => Prefix(Modifiers) + Key;

    internal static string Prefix(KeyModifiers modifiers)
    {
        var prefix = new StringBuilder();
        if (modifiers.HasFlag(KeyModifiers.Control)) prefix.Append("Ctrl+");
        if (modifiers.HasFlag(KeyModifiers.Alt)) prefix.Append("Alt+");
        if (modifiers.HasFlag(KeyModifiers.Shift)) prefix.Append("Shift+");
        return prefix.ToString();
    }

    public static bool TryParse(string? text, out KeyChord chord)
    {
        chord = default;
        if (string.IsNullOrEmpty(text)) return false;
        var parts = text.Split('+');
        var modifiers = KeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            switch (part)
            {
                case "Ctrl": modifiers |= KeyModifiers.Control; break;
                case "Alt": modifiers |= KeyModifiers.Alt; break;
                case "Shift": modifiers |= KeyModifiers.Shift; break;
                default: return false;
            }
        }
        // Enum.TryParse takes numbers too ("7"); a key is saved by its name only.
        if (!Enum.TryParse<PhysicalKey>(parts[^1], out var key) || key == PhysicalKey.None || key.ToString() != parts[^1]) return false;
        chord = new KeyChord(key, modifiers);
        return true;
    }
}
