using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Shortcuts;

namespace Matinee.App.Features.Settings;

/// <summary>Settings › Shortcuts: every action's keys, which can be replaced, removed, added and reset. A change applies
/// and is saved at once. Choosing a key means pressing it: one row at a time waits for that (<see cref="Recording"/>), and
/// no shortcut acts meanwhile.</summary>
public sealed partial class ShortcutSettings : ObservableObject
{
    private readonly ShortcutService _shortcuts;
    private readonly Func<string, string, string, Task<bool>> _confirm;
    private readonly Action<ShortcutSet> _save;
    private int _replacing = -1; // the place of the key being replaced; -1 adds one

    /// <param name="confirm">Asks a yes/no question: title, message, the yes button's label.</param>
    public ShortcutSettings(ShortcutService shortcuts, Func<string, string, string, Task<bool>> confirm, Action<ShortcutSet> save)
    {
        _shortcuts = shortcuts;
        _confirm = confirm;
        _save = save;
        Sections = [.. ShortcutCatalog.All.Where(a => a.IsEditable).GroupBy(a => a.Section)
            .Select(g => new ShortcutSectionRows(Title(g.Key), [.. g.Select(a => new ShortcutRow(a, this))]))];
        shortcuts.Changed += Refresh;
        Refresh();
    }

    private static string Title(ShortcutSection section) => section switch
    {
        ShortcutSection.Playback => "Playback",
        ShortcutSection.SoundAndSubtitles => "Sound and subtitles",
        ShortcutSection.Picture => "Picture",
        ShortcutSection.Window => "Window",
        ShortcutSection.Jump => "Jump to a point",
        ShortcutSection.App => "Outside the player",
        _ => throw new ArgumentOutOfRangeException(nameof(section)),
    };

    public IReadOnlyList<ShortcutSectionRows> Sections { get; }

    /// <summary>The row waiting for a key; null when none is.</summary>
    [ObservableProperty] public partial ShortcutRow? Recording { get; private set; }

    partial void OnRecordingChanged(ShortcutRow? oldValue, ShortcutRow? newValue)
    {
        oldValue?.Stop();
        newValue?.Start();
        UpdateIsRecording();
    }

    /// <summary>The key that ended a recording, for as long as it's held down: its repeats aren't shortcuts either.</summary>
    internal PhysicalKey? HeldKey
    {
        get;
        set
        {
            field = value;
            UpdateIsRecording();
        }
    }

    private void UpdateIsRecording() => _shortcuts.IsRecording = Recording is not null || HeldKey is not null;

    /// <summary>The user is done with a row (changed it, or backed out), so its button can have the focus again.</summary>
    internal event Action<ShortcutRow>? Finished;

    internal void Record(ShortcutRow row, int replacing = -1)
    {
        Recording = null; // the same row again: a fresh start
        _replacing = replacing;
        Recording = row;
    }

    /// <summary>Stops waiting for a key.</summary>
    public void Cancel() => Recording = null;

    /// <summary><see cref="Cancel"/> by key: the focus goes back to the row.</summary>
    internal void CancelByKey()
    {
        if (Recording is not { } row) return;
        Cancel();
        Finished?.Invoke(row);
    }

    /// <summary>A key pressed while recording. One that can't be used says why, and the row goes on waiting.</summary>
    public async Task RecordAsync(KeyChord chord)
    {
        if (Recording is not { } row || ShortcutRules.IsModifier(chord.Key)) return;
        if (ShortcutRules.Refusal(chord, row.Action.Group) is { } refusal)
        {
            row.Refusal = refusal;
            return;
        }
        var replacing = _replacing;
        Recording = null;
        var keys = _shortcuts.Set.KeysOf(row.Action).ToList();
        if (!keys.Contains(chord))
        {
            if (replacing >= 0 && replacing < keys.Count) keys[replacing] = chord;
            else keys.Add(chord);
            var clash = _shortcuts.Set.Clashes(row.Action, [chord]);
            if (clash.Count == 0 || await _confirm($"{_shortcuts.Name(chord)} is already used by {clash[0].Action.Label}",
                    $"Use it for {row.Label} instead?", "Use it"))
                Apply(_shortcuts.Set.With(row.Action, keys));
        }
        Finished?.Invoke(row);
    }

    internal void Remove(ShortcutRow row, KeyChord key)
    {
        Apply(_shortcuts.Set.With(row.Action, [.. _shortcuts.Set.KeysOf(row.Action).Where(k => k != key)]));
        Finished?.Invoke(row);
    }

    internal async Task ResetAsync(ShortcutRow row)
    {
        var clashes = _shortcuts.Set.Clashes(row.Action, row.Action.Defaults);
        if (clashes.Count > 0)
        {
            var taken = string.Join(" and ", clashes.Select(c => $"{_shortcuts.Name(c.Key)} from {c.Action.Label}"));
            if (!await _confirm($"Reset {row.Label}?", $"This takes {taken}.", "Reset")) return;
        }
        Apply(_shortcuts.Set.With(row.Action, row.Action.Defaults));
        Finished?.Invoke(row);
    }

    [RelayCommand(CanExecute = nameof(HasChanges))]
    private async Task ResetAllAsync()
    {
        if (!await _confirm("Reset all shortcuts?", "Every shortcut goes back to its default.", "Reset")) return;
        Apply(ShortcutSet.Default);
        Finished?.Invoke(Sections[^1].Rows[^1]); // the button is disabled now: on to the row above it
    }

    private bool HasChanges => _shortcuts.Set.HasChanges;

    private void Apply(ShortcutSet set)
    {
        _shortcuts.Use(set);
        _save(set);
    }

    private void Refresh()
    {
        foreach (var row in Sections.SelectMany(s => s.Rows)) row.Show(_shortcuts);
        ResetAllCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The page is gone for good: stop following the shortcuts, which outlive it.</summary>
    public void Close()
    {
        HeldKey = null;
        Cancel();
        _shortcuts.Changed -= Refresh;
    }
}

/// <summary>One card: a section's title and its actions.</summary>
public sealed record ShortcutSectionRows(string Title, IReadOnlyList<ShortcutRow> Rows);

/// <summary>One action with its keys.</summary>
public sealed partial class ShortcutRow(ShortcutAction action, ShortcutSettings page) : ObservableObject
{
    public ShortcutAction Action { get; } = action;
    public string Label => Action.Label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnset))]
    public partial IReadOnlyList<ShortcutKey> Keys { get; private set; } = [];

    public bool IsUnset => Keys.Count == 0;

    /// <summary>Waiting for a key to be pressed.</summary>
    [ObservableProperty] public partial bool IsRecording { get; private set; }

    /// <summary>Why the key just pressed can't be used; null when nothing was refused.</summary>
    [ObservableProperty] public partial string? Refusal { get; internal set; }

    /// <summary>Its keys aren't the defaults, so it can be reset.</summary>
    [ObservableProperty] public partial bool IsChanged { get; private set; }

    public string AddLabel => $"Add a key for {Label}";
    public string ResetLabel => $"Reset {Label}";

    [RelayCommand] private void Add() => page.Record(this);
    [RelayCommand] private Task ResetAsync() => page.ResetAsync(this);

    internal void Replace(KeyChord key) => page.Record(this, Keys.ToList().FindIndex(k => k.Chord == key));
    internal void Remove(KeyChord key) => page.Remove(this, key);

    internal void Start() => IsRecording = true;

    internal void Stop()
    {
        IsRecording = false;
        Refusal = null;
    }

    /// <summary>Takes up the action's keys and names. Unchanged ones stay as they are, so a focused button keeps the focus.</summary>
    internal void Show(ShortcutService shortcuts)
    {
        IsChanged = shortcuts.Set.IsChanged(Action);
        var keys = shortcuts.Set.KeysOf(Action).Select(k => (Chord: k, Name: shortcuts.Name(k))).ToList();
        if (!keys.SequenceEqual(Keys.Select(k => (k.Chord, k.Name)))) Keys = [.. keys.Select(k => new ShortcutKey(k.Chord, k.Name, this))];
    }
}

/// <summary>One of an action's keys, by its name on the keyboard in use.</summary>
public sealed partial class ShortcutKey(KeyChord chord, string name, ShortcutRow row)
{
    public KeyChord Chord { get; } = chord;
    public string Name { get; } = name;

    public string ChangeLabel => $"Change {Name} for {row.Label}";
    public string RemoveLabel => $"Remove {Name} from {row.Label}";

    [RelayCommand] private void Replace() => row.Replace(Chord);
    [RelayCommand] private void Remove() => row.Remove(Chord);
}
