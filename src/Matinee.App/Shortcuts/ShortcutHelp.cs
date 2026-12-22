namespace Matinee.App.Shortcuts;

/// <summary>One row of the key help: the keys ("Space / K") and what they do.</summary>
public sealed record PlayerKeyHelp(string Keys, string Action);

/// <summary>A heading of the key help and the rows under it.</summary>
public sealed record PlayerKeyGroup(string Title, IReadOnlyList<PlayerKeyHelp> Rows);

/// <summary>The key help over the video: every player action that has a key, fixed keys included.</summary>
public static class ShortcutHelp
{
    /// <summary>What goes together, in columns of about the same length.</summary>
    private static readonly ShortcutSection[][] Layout =
    [
        [ShortcutSection.Playback, ShortcutSection.Jump],
        [ShortcutSection.SoundAndSubtitles],
        [ShortcutSection.Picture, ShortcutSection.Window],
    ];

    /// <summary>The groups with any key at all.</summary>
    public static IReadOnlyList<IReadOnlyList<PlayerKeyGroup>> Columns(ShortcutService shortcuts) =>
        [.. Layout.Select(sections => (IReadOnlyList<PlayerKeyGroup>)
            [.. sections.Select(s => new PlayerKeyGroup(ShortcutCatalog.Title(s), Rows(shortcuts, s))).Where(g => g.Rows.Count > 0)])];

    private static List<PlayerKeyHelp> Rows(ShortcutService shortcuts, ShortcutSection section)
    {
        var rows = new List<PlayerKeyHelp>();
        var jumps = ShortcutCatalog.All.Where(a => a.Section == ShortcutSection.Jump).ToList();
        var jumpsShareARow = jumps.All(a => shortcuts.Set.KeysOf(a).SequenceEqual(a.Defaults));
        foreach (var action in ShortcutCatalog.All.Where(a => a.Section == section))
        {
            if (jumpsShareARow && action.Section == ShortcutSection.Jump)
            {
                if (action == jumps[0]) rows.Add(new(JumpKeys(jumps, shortcuts), "Jump to 0–90 %"));
                continue;
            }
            var keys = shortcuts.Set.AllKeysOf(action);
            if (keys.Count > 0) rows.Add(new(string.Join(" / ", keys.Select(shortcuts.Name)), action.Label));
        }
        return rows;
    }

    /// <summary>The ten number keys as short as the layout allows: "0–9", or "Ö, 1–9" where another key is in 0's place.</summary>
    private static string JumpKeys(List<ShortcutAction> jumps, ShortcutService shortcuts)
    {
        var names = jumps.Select(a => shortcuts.Name(a.Defaults[0])).ToList();
        var digits = Enumerable.Range(0, 10).Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        if (names.SequenceEqual(digits)) return "0–9";
        var row = names.Skip(1).SequenceEqual(digits.Skip(1)) ? names[0] + ", 1–9" : string.Join(" / ", names);
        return row + " / Num 0–9";
    }
}
