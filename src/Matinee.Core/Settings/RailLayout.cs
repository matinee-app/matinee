namespace Matinee.Core.Settings;

/// <summary>The two parts of the side rail the user can arrange, in the order they show.</summary>
public enum RailGroup { Libraries, Collections }

/// <summary>A library's place in the side rail, and whether it's shown there.</summary>
public sealed record RailEntry(MediaLibrary Library, bool Visible)
{
    public RailGroup Group => Library.Kind is LibraryKind.Collections or LibraryKind.Playlists
        ? RailGroup.Collections
        : RailGroup.Libraries;
}

/// <summary>Turns the server's libraries and the saved choices into the side rail's entries, in order.</summary>
public static class RailLayout
{
    /// <summary>The libraries, then collections and playlists. Within each group the saved choices come first, in saved
    /// order, then every other library in server order, shown. A library listed twice gets one entry.</summary>
    public static IReadOnlyList<RailEntry> Resolve(IReadOnlyList<MediaLibrary> libraries, IReadOnlyList<LayoutChoice> saved) =>
    [
        .. LayoutChoices.Resolve([.. libraries.DistinctBy(l => l.Id)], saved, l => l.Id, _ => true,
            (library, visible) => new RailEntry(library, visible)).OrderBy(e => e.Group), // a stable sort: the order within a group stays
    ];

    /// <summary>What to save: <paramref name="shown"/> in order, then the saved choices for libraries not among them,
    /// kept for when they come back.</summary>
    public static IReadOnlyList<LayoutChoice> Merge(IReadOnlyList<RailEntry> shown, IReadOnlyList<LayoutChoice> saved) =>
        LayoutChoices.Merge(shown.Select(e => new LayoutChoice(e.Library.Id, e.Visible)), saved);
}
