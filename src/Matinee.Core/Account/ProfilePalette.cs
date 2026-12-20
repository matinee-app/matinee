namespace Matinee.Core.Account;

/// <summary>One avatar colour: its stored key and its colour.</summary>
public sealed record ProfileColor(string Key, string Hex);

/// <summary>
/// The avatar colours a profile can have. Mid-tone and muted for the dark theme, with no amber or yellow (the accent).
/// A profile stores its colour by key; a new one gets the first colour no profile uses, else the least used one, so the
/// defaults wrap around evenly.
/// </summary>
public static class ProfilePalette
{
    public const string FallbackKey = "steel";

    /// <summary>In assignment order: warm and cool alternate, so the first few profiles look clearly different.</summary>
    public static IReadOnlyList<ProfileColor> Colors { get; } =
    [
        new("blue", "#4F6FA8"),
        new("terracotta", "#B5603F"),
        new("teal", "#2F8A84"),
        new("plum", "#8A5A9E"),
        new("moss", "#6E7F3A"),
        new("rose", "#B0566F"),
        new("ocean", "#2E7FA8"),
        new("mauve", "#9A6A8A"),
        new("sage", "#5E8A5A"),
        new("indigo", "#5B5FB8"),
        new("steel", "#5F6B7A"),
    ];

    /// <summary>The colour for <paramref name="key"/>; <see cref="FallbackKey"/>'s for none or a key this build doesn't
    /// know (a newer build's).</summary>
    public static ProfileColor Resolve(string? key) =>
        Colors.FirstOrDefault(c => c.Key == key) ?? Colors.First(c => c.Key == FallbackKey);

    /// <summary>The least used colour among <paramref name="usedKeys"/> (unknown keys and nulls don't count), the first
    /// in palette order on a tie: the first unused one while there is one.</summary>
    public static string DefaultFor(IEnumerable<string?> usedKeys)
    {
        var counts = Colors.ToDictionary(c => c.Key, _ => 0);
        foreach (var key in usedKeys)
            if (key is not null && counts.TryGetValue(key, out var count)) counts[key] = count + 1;
        var least = counts.Values.Min();
        return Colors.First(c => counts[c.Key] == least).Key;
    }

    /// <summary>Colours for the profiles that have none, in file order; each one assigned counts as used for the next.
    /// A profile with a key this build doesn't know keeps it.</summary>
    public static IReadOnlyList<(string ProfileId, string Color)> FillMissing(IReadOnlyList<Profile> profiles)
    {
        var used = profiles.Select(p => p.Color).ToList();
        var assigned = new List<(string, string)>();
        foreach (var profile in profiles)
        {
            if (profile.Color is not null) continue;
            var color = DefaultFor(used);
            used.Add(color);
            assigned.Add((profile.Id, color));
        }
        return assigned;
    }
}
