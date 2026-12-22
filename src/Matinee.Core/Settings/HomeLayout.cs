namespace Matinee.Core.Settings;

/// <summary>What a Home row shows.</summary>
public enum HomeRowKind { NextUp, ContinueWatching, Latest, Favorites }

/// <summary>A row Home can show on this server: its id in <c>home-layout.json</c>, its kind, the library it belongs to
/// (Latest and Favorites), and whether it's shown before the user chooses.</summary>
public sealed record HomeRowSpec(string Id, HomeRowKind Kind, MediaLibrary? Library, bool VisibleByDefault)
{
    public string Title => Kind switch
    {
        HomeRowKind.NextUp => "Next Up",
        HomeRowKind.ContinueWatching => "Continue Watching",
        HomeRowKind.Latest => $"Recently added in {Library?.Name}",
        _ => $"Favorites in {Library?.Name}",
    };
}

/// <summary>A row of the resolved layout and whether it's shown.</summary>
public sealed record HomeLayoutRow(HomeRowSpec Row, bool Visible);

/// <summary>Turns the server's libraries and the saved choices into Home's rows, in order.</summary>
public static class HomeLayout
{
    public const string NextUpId = "next-up", ContinueWatchingId = "continue-watching";

    public static string LatestId(string libraryId) => "latest:" + libraryId;

    public static string FavoritesId(string libraryId) => "favorites:" + libraryId;

    /// <summary>Every row this server can show, in default order: Next Up, Continue Watching, then each library in
    /// server order with its Recently added row (shown) and its Favorites row (hidden). Collections and playlists get
    /// none.</summary>
    public static IReadOnlyList<HomeRowSpec> Available(IReadOnlyList<MediaLibrary> libraries)
    {
        List<HomeRowSpec> rows =
        [
            new(NextUpId, HomeRowKind.NextUp, null, true),
            new(ContinueWatchingId, HomeRowKind.ContinueWatching, null, true),
        ];
        // Collections and playlists get no rows: a request at every start for little use.
        foreach (var library in libraries.Where(l => l.Kind is not (LibraryKind.Collections or LibraryKind.Playlists)))
        {
            rows.Add(new(LatestId(library.Id), HomeRowKind.Latest, library, true));
            rows.Add(new(FavoritesId(library.Id), HomeRowKind.Favorites, library, false));
        }
        return rows;
    }

    /// <summary>The saved choices for available rows first, in saved order (the first of duplicates wins), then every
    /// other available row in default order with its default visibility.</summary>
    public static IReadOnlyList<HomeLayoutRow> Resolve(IReadOnlyList<HomeRowSpec> available, IReadOnlyList<LayoutChoice> saved) =>
        LayoutChoices.Resolve(available, saved, r => r.Id, r => r.VisibleByDefault, (row, visible) => new HomeLayoutRow(row, visible));

    public static IReadOnlyList<HomeLayoutRow> Default(IReadOnlyList<HomeRowSpec> available) => Resolve(available, []);

    /// <summary>What to save: <paramref name="shown"/> in order, then the saved choices for rows not among them, kept
    /// for when they come back.</summary>
    public static IReadOnlyList<LayoutChoice> Merge(IReadOnlyList<HomeLayoutRow> shown, IReadOnlyList<LayoutChoice> saved) =>
        LayoutChoices.Merge(shown.Select(r => new LayoutChoice(r.Row.Id, r.Visible)), saved);
}
