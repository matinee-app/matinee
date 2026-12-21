namespace Matinee.App.Shortcuts;

/// <summary>Every action's keys: the list's defaults with one person's changes over them. Immutable. A changed action has
/// the keys saved for it; any other has its defaults, minus keys a changed one uses, so a default that comes with a later
/// version never takes a key the person chose.</summary>
public sealed class ShortcutSet
{
    public static ShortcutSet Default { get; } = new(new Dictionary<string, IReadOnlyList<string>>());

    private readonly Dictionary<ShortcutAction, IReadOnlyList<KeyChord>> _keys = [];
    private readonly HashSet<ShortcutAction> _changed = [];
    private readonly Dictionary<(ShortcutGroup, KeyChord), ShortcutAction> _byKey = [];

    private ShortcutSet(IReadOnlyDictionary<string, IReadOnlyList<string>> changes)
    {
        Changes = changes;
        foreach (var action in ShortcutCatalog.All)
            foreach (var key in action.Fixed)
                _byKey.Add((action.Group, key), action);
        foreach (var action in ShortcutCatalog.All)
        {
            if (!action.IsEditable || !changes.TryGetValue(action.Id, out var saved)) continue;
            var usable = saved.Where(text => KeyChord.TryParse(text, out var key) && ShortcutRules.Refusal(key, action.Group) is null)
                .Select(text => KeyChord.TryParse(text, out var key) ? key : default).ToList();
            if (usable.Count == 0 && saved.Count > 0) continue; // a damaged entry: the defaults
            _changed.Add(action);
            Give(action, usable);
        }
        foreach (var action in ShortcutCatalog.All)
            if (!_changed.Contains(action)) Give(action, action.Defaults);
    }

    /// <summary>The keys nobody has yet.</summary>
    private void Give(ShortcutAction action, IEnumerable<KeyChord> keys) =>
        _keys[action] = [.. keys.Where(key => _byKey.TryAdd((action.Group, key), action))];

    /// <param name="changes">As saved. Keys that can't be read or used are skipped, names this version doesn't know are
    /// kept for the version that does.</param>
    public static ShortcutSet From(IReadOnlyDictionary<string, IReadOnlyList<string>> changes) =>
        changes.Count == 0 ? Default : new ShortcutSet(changes);

    /// <summary>What to save: the changed actions with their keys.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Changes { get; }

    /// <summary>The keys the user can change, the first one first in tooltips.</summary>
    public IReadOnlyList<KeyChord> KeysOf(ShortcutAction action) => _keys[action];

    /// <summary><see cref="KeysOf"/>, then the action's fixed keys.</summary>
    public IReadOnlyList<KeyChord> AllKeysOf(ShortcutAction action) => [.. _keys[action], .. action.Fixed];

    public ShortcutAction? Find(ShortcutGroup group, KeyChord chord) => _byKey.GetValueOrDefault((group, chord));

    public bool IsChanged(ShortcutAction action) => _changed.Contains(action);

    public bool HasChanges => _changed.Count > 0;

    /// <summary>The keys other actions would lose if <paramref name="action"/> had <paramref name="keys"/>.</summary>
    public IReadOnlyList<(ShortcutAction Action, KeyChord Key)> Clashes(ShortcutAction action, IReadOnlyList<KeyChord> keys) =>
        [.. keys.Select(key => (Action: Find(action.Group, key), Key: key)).Where(c => c.Action is not null && c.Action != action)
            .Select(c => (c.Action!, c.Key))];

    /// <summary><paramref name="action"/> with exactly <paramref name="keys"/>, taken from whichever actions have them.</summary>
    public ShortcutSet With(ShortcutAction action, IReadOnlyList<KeyChord> keys)
    {
        var changes = new Dictionary<string, IReadOnlyList<string>>(Changes);
        foreach (var other in Clashes(action, keys).Select(c => c.Action).Distinct())
            Save(other, [.. KeysOf(other).Except(keys)]);
        Save(action, keys);
        return From(changes);

        void Save(ShortcutAction of, IReadOnlyList<KeyChord> its)
        {
            if (its.ToHashSet().SetEquals(of.Defaults)) changes.Remove(of.Id);
            else changes[of.Id] = [.. its.Select(k => k.ToString())];
        }
    }
}
