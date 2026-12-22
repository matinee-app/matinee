namespace Matinee.Core.Settings;

/// <summary>One saved choice in a list the user arranges: an entry's id and whether it's shown. The id may name an entry
/// this server doesn't have now (a library that's gone, a kind from a newer version): such choices are kept, not
/// shown.</summary>
public sealed record LayoutChoice(string Id, bool Visible);

/// <summary>Puts saved choices over what the server has, and back into what to save.</summary>
internal static class LayoutChoices
{
    /// <summary>The saved choices for available items first, in saved order (the first of duplicates wins), then every
    /// other available item in its own order with its default visibility.</summary>
    public static IReadOnlyList<TEntry> Resolve<TItem, TEntry>(IReadOnlyList<TItem> available, IReadOnlyList<LayoutChoice> saved,
        Func<TItem, string> idOf, Func<TItem, bool> visibleByDefault, Func<TItem, bool, TEntry> entry)
    {
        var byId = available.ToDictionary(idOf, StringComparer.Ordinal);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var entries = new List<TEntry>(available.Count);
        foreach (var choice in saved)
            if (byId.TryGetValue(choice.Id, out var item) && placed.Add(choice.Id)) entries.Add(entry(item, choice.Visible));
        foreach (var item in available)
            if (placed.Add(idOf(item))) entries.Add(entry(item, visibleByDefault(item)));
        return entries;
    }

    /// <summary><paramref name="shown"/> in order, then the saved choices for entries not among them, kept for when they
    /// come back.</summary>
    public static IReadOnlyList<LayoutChoice> Merge(IEnumerable<LayoutChoice> shown, IReadOnlyList<LayoutChoice> saved) =>
        [.. shown.Concat(saved).DistinctBy(c => c.Id, StringComparer.Ordinal)];
}
