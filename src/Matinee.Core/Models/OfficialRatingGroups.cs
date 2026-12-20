namespace Matinee.Core;

/// <summary>One entry of the rating filter: <see cref="Label"/> as shown, and every raw server value it stands for
/// (<see cref="Label"/> first).</summary>
public sealed record OfficialRatingGroup(string Label, IReadOnlyList<string> Values);

/// <summary>Servers list a rating as the metadata had it, so one library can have both "PG-13" and "US-PG-13". A
/// value with a country prefix ("US-", "de-") joins the bare rating when that's listed too; one without a bare twin
/// stays as it is, since "DE-12" alone says more than "12". Only known country codes count as a prefix, so "TV-MA"
/// and "NC-17" are never split.</summary>
public static class OfficialRatingGroups
{
    // Jellyfin's own rating tables, and a few more countries whose ratings show up in metadata.
    private static readonly HashSet<string> Countries = new(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "AU", "BE", "BR", "CA", "CH", "CO", "DE", "DK", "ES", "FI", "FR", "GB", "IE", "IN", "IT", "JP", "KR", "KZ",
        "MX", "NL", "NO", "NZ", "PL", "PT", "RO", "RU", "SE", "SK", "UK", "US",
    };

    /// <summary>The entries for <paramref name="ratings"/>, each where its first value is, duplicates dropped.</summary>
    public static IReadOnlyList<OfficialRatingGroup> Group(IEnumerable<string> ratings)
    {
        var distinct = ratings.Distinct(StringComparer.Ordinal).ToList();
        var listed = distinct.ToHashSet(StringComparer.Ordinal);
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal); // insertion order = first appearance
        foreach (var rating in distinct)
        {
            var label = Bare(rating) is { } bare && listed.Contains(bare) ? bare : rating;
            if (!groups.TryGetValue(label, out var values)) groups[label] = values = [];
            if (rating == label) values.Insert(0, rating);
            else values.Add(rating);
        }
        return [.. groups.Select(g => new OfficialRatingGroup(g.Key, g.Value))];
    }

    /// <summary>"US-PG-13" → "PG-13"; null without a country prefix.</summary>
    private static string? Bare(string rating) =>
        rating.Length > 3 && rating[2] == '-' && Countries.Contains(rating[..2]) ? rating[3..] : null;
}
