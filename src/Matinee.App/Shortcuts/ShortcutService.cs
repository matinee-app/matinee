namespace Matinee.App.Shortcuts;

/// <summary>The shortcuts in use and the current keyboard layout's names for their keys. One for the app's life: whatever
/// handles or shows keys reads it, and <see cref="Changed"/> says when to look again. Used on the UI thread.</summary>
public sealed class ShortcutService(IKeyNames? names = null)
{
    private readonly IKeyNames _names = names ?? new UsKeyNames();

    /// <summary>The profile's shortcuts; the defaults while no profile is in use.</summary>
    public ShortcutSet Set { get; private set; } = ShortcutSet.Default;

    /// <summary>A key or its name changed.</summary>
    public event Action? Changed;

    public void Use(ShortcutSet set)
    {
        if (ReferenceEquals(set, Set)) return;
        Set = set;
        Changed?.Invoke();
    }

    /// <summary>The keyboard layout changed, so keys may be called something else.</summary>
    public void NamesChanged() => Changed?.Invoke();

    /// <summary>The Settings page is waiting for a key: no shortcut may act on it.</summary>
    public bool IsRecording
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            RecordingChanged?.Invoke();
        }
    }

    public event Action? RecordingChanged;

    public string Name(KeyChord chord) => _names.Describe(chord);

    /// <summary>"Mute (M)": <paramref name="text"/> with the first key of each action that has one.</summary>
    public string Tip(string text, params ReadOnlySpan<ShortcutAction> actions)
    {
        var keys = new List<string>();
        foreach (var action in actions)
            if (Set.KeysOf(action) is [var first, ..]) keys.Add(Name(first));
        return keys.Count == 0 ? text : $"{text} ({string.Join(" / ", keys)})";
    }
}
