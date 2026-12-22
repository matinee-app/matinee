using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Settings;

namespace Matinee.App.Features.Home;

/// <summary>One row on Home: its layout id (see <see cref="HomeLayout"/>), title, card shape and cards.</summary>
public sealed record HomeRow(string Id, string Title, CardShape Shape, IReadOnlyList<MediaCardViewModel> Items)
{
    public bool IsLandscape => Shape == CardShape.Landscape;
}

/// <summary>The rows the account's layout shows (<see cref="HomeLayoutStore"/>), in its order: by default Next Up,
/// Continue Watching, then "Recently added" per library. Only shown rows are requested, all together; empty rows are
/// hidden.</summary>
public sealed partial class HomeViewModel(ShellContext context, ShellViewModel shell) : ServerPageViewModel(context)
{
    private const int NextUpLimit = 12, ResumeLimit = 12, LatestLimit = 16, FavoritesLimit = 16;

    private static readonly LibraryQuery FavoritesQuery =
        LibraryQuery.Default with { Sort = LibrarySort.DateAdded, Descending = true, FavoritesOnly = true };

    public ObservableCollection<HomeRow> Rows { get; } = [];

    protected override IEnumerable<MediaCardViewModel> Cards => Rows.SelectMany(r => r.Items);

    /// <summary>Loaded, and the layout shows no row at all: Home says where to choose some.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>The layout the rows were built from, every row of it, shown or not.</summary>
    internal IReadOnlyList<HomeLayoutRow> Layout { get; private set; } = [];

    private long _loadedAt = -1, _layoutAt = -1;

    private HomeLayoutStore? Store => Context.HomeLayout;

    /// <summary>Next Up and Continue Watching depend on watched state, and every row on the layout: after a change to
    /// either since the last load, coming back reloads.</summary>
    protected internal override void OnRevealed()
    {
        if (Context.UserData.Version != _loadedAt || (Store?.Version ?? 0) != _layoutAt) RetryCommand.Execute(null);
    }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        _loadedAt = Context.UserData.Version; // a change while loading still counts as unseen
        var startedAt = _layoutAt = Store?.Version ?? 0;
        var saved = Store?.Load() ?? [];
        // Next Up and Continue Watching don't need the libraries: decide them now so they start at once.
        var fixedRows = HomeLayout.Resolve(HomeLayout.Available([]), saved);
        bool Shown(HomeRowKind kind) => fixedRows.Any(r => r.Row.Kind == kind && r.Visible);
        var nextUp = Shown(HomeRowKind.NextUp) ? Server.GetNextUpAsync(NextUpLimit, ct) : None();
        var resume = Shown(HomeRowKind.ContinueWatching) ? Server.GetResumeAsync(ResumeLimit, ct) : None();
        // The library rows start as soon as the libraries arrive, without waiting for Next Up or Resume.
        var libraryRows = LibraryRowsAsync(saved, ct);
        // Awaited together: when one fails, the others are still observed (an unobserved fault would surface later as a
        // stray "Something went wrong." notice).
        await Task.WhenAll(nextUp, resume, libraryRows);

        var (layout, items) = await libraryRows;
        // A row hidden while this load ran (its old rows were still on screen) stays hidden: rebuilt from what's saved
        // now. A row that was hidden then is never shown by this, so nothing is missing from what was fetched.
        if (Store is { } store && store.Version != startedAt)
        {
            layout = HomeLayout.Resolve([.. layout.Select(r => r.Row)], store.Load());
            _layoutAt = store.Version;
        }
        var nextUpItems = await nextUp;
        // Jellyfin lists a partly watched episode in both rows; Next Up already shows it (when it's shown at all).
        var inNextUp = nextUpItems.Select(i => i.Id).ToHashSet();
        items[HomeLayout.NextUpId] = nextUpItems;
        items[HomeLayout.ContinueWatchingId] = [.. (await resume).Where(i => !inNextUp.Contains(i.Id))];

        Layout = layout;
        Rows.Clear();
        foreach (var row in layout.Where(r => r.Visible))
        {
            if (!items.TryGetValue(row.Row.Id, out var found) || found.Count == 0) continue;
            var shape = row.Row.Kind is HomeRowKind.NextUp or HomeRowKind.ContinueWatching ? CardShape.Landscape : CardShape.Poster;
            HomeRow made = null!;
            var hide = new RelayCommand(() => HideRow(made));
            made = new HomeRow(row.Row.Id, row.Row.Title, shape, [.. found.Select(i => new MediaCardViewModel(i, shape, shell) { HideRowCommand = hide })]);
            Rows.Add(made);
        }
        IsEmpty = !layout.Any(r => r.Visible);
    }

    /// <summary>"Hide this row" on a row's title: saved at once with the whole layout (so Settings › Home lists it
    /// unchecked) and taken off the page without a reload.</summary>
    [RelayCommand]
    private void HideRow(HomeRow row)
    {
        if (Store is not { } store) return;
        Layout = [.. Layout.Select(r => r.Row.Id == row.Id ? r with { Visible = false } : r)];
        store.Save(HomeLayout.Merge(Layout, store.Load()));
        _layoutAt = store.Version; // the page already shows this change
        Rows.Remove(row);
        IsEmpty = !Layout.Any(r => r.Visible);
    }

    private static Task<IReadOnlyList<MediaItem>> None() => Task.FromResult<IReadOnlyList<MediaItem>>([]);

    /// <summary>The whole layout over the server's libraries, and the items of each shown library row.</summary>
    private async Task<(IReadOnlyList<HomeLayoutRow> layout, Dictionary<string, IReadOnlyList<MediaItem>> items)> LibraryRowsAsync(
        IReadOnlyList<LayoutChoice> saved, CancellationToken ct)
    {
        var libraries = await shell.GetLibrariesAsync(ct);
        var layout = HomeLayout.Resolve(HomeLayout.Available(libraries), saved);
        var fetched = await Task.WhenAll(layout
            .Where(r => r.Visible && r.Row.Library is not null)
            .Select(async r => (r.Row.Id, items: await FetchAsync(r.Row, r.Row.Library!, ct))));
        return (layout, fetched.ToDictionary(f => f.Id, f => f.items, StringComparer.Ordinal));
    }

    private async Task<IReadOnlyList<MediaItem>> FetchAsync(HomeRowSpec row, MediaLibrary library, CancellationToken ct) =>
        row.Kind == HomeRowKind.Favorites
            ? (await Server.GetLibraryItemsAsync(library, FavoritesQuery, 0, FavoritesLimit, ct)).Items
            : await Server.GetLatestAsync(library.Id, LatestLimit, ct);
}
