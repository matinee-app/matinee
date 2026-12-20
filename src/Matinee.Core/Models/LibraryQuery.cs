namespace Matinee.Core;

public enum LibrarySort { Name, DateAdded, ReleaseDate, Rating, Runtime }

/// <summary>Production years from <see cref="From"/> to <see cref="To"/>, both included: one year or a decade.</summary>
public sealed record YearRange(int From, int To)
{
    public static YearRange Single(int year) => new(year, year);

    /// <summary>The decade holding <paramref name="year"/> (1994 → 1990–1999).</summary>
    public static YearRange Decade(int year)
    {
        var start = year - (((year % 10) + 10) % 10);
        return new(start, start + 9);
    }

    public bool IsDecade => From % 10 == 0 && To == From + 9;

    public IEnumerable<int> Years => Enumerable.Range(From, Math.Max(0, To - From + 1));

    public string Label => IsDecade ? $"{From}s" : From == To ? $"{From}" : $"{From}–{To}";
}

/// <summary>How a library or collection grid is sorted and filtered. The server does both, so paging stays as it is.
/// Empty lists and a null <see cref="Years"/> mean "any". Lists compare by value.</summary>
public sealed record LibraryQuery(LibrarySort Sort, bool Descending, bool UnwatchedOnly, bool FavoritesOnly)
{
    public static LibraryQuery Default { get; } = new(LibrarySort.Name, false, false, false);

    /// <summary>Items with any of these genres.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>Items with any of these official ratings ("PG-13", "TV-MA").</summary>
    public IReadOnlyList<string> OfficialRatings { get; init; } = [];

    public YearRange? Years { get; init; }

    /// <summary>Only items whose sort name comes before this. Used to count for the A–Z jump; never remembered.</summary>
    public string? NameLessThan { get; init; }

    /// <summary>A genre, rating or year is chosen (the flyout's filters; the toolbar toggles aren't counted).</summary>
    public bool HasFilters => FilterCount > 0;

    /// <summary>How many flyout entries are chosen, for the Filter button's badge (a rating's country variants count once).</summary>
    public int FilterCount => Genres.Count + OfficialRatingGroups.Group(OfficialRatings).Count + (Years is null ? 0 : 1);

    /// <summary>The same sort and toolbar toggles, no genre, rating or year.</summary>
    public LibraryQuery WithoutFilters() => this with { Genres = [], OfficialRatings = [], Years = null };

    /// <summary>A–Z for names; newest, highest or longest first for the rest.</summary>
    public static bool DefaultDescending(LibrarySort sort) => sort != LibrarySort.Name;

    public bool Equals(LibraryQuery? other) =>
        other is not null && Sort == other.Sort && Descending == other.Descending && UnwatchedOnly == other.UnwatchedOnly
        && FavoritesOnly == other.FavoritesOnly && Genres.SequenceEqual(other.Genres)
        && OfficialRatings.SequenceEqual(other.OfficialRatings) && Years == other.Years && NameLessThan == other.NameLessThan;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Sort);
        hash.Add(Descending);
        hash.Add(UnwatchedOnly);
        hash.Add(FavoritesOnly);
        foreach (var genre in Genres) hash.Add(genre);
        foreach (var rating in OfficialRatings) hash.Add(rating);
        hash.Add(Years);
        hash.Add(NameLessThan);
        return hash.ToHashCode();
    }
}
