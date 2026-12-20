namespace Matinee.Core;

public enum LibraryKind { Movies, Shows, Collections, Other, Playlists }

public sealed record MediaLibrary(string Id, string Name, LibraryKind Kind);

/// <summary>The genres, official ratings and production years a library (or collection) has, as filter choices.
/// <see cref="Years"/> is newest first.</summary>
public sealed record LibraryFilterOptions(IReadOnlyList<string> Genres, IReadOnlyList<string> OfficialRatings, IReadOnlyList<int> Years)
{
    public static LibraryFilterOptions Empty { get; } = new([], [], []);
}
