using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.App.Diagnostics;
using Matinee.Core.Threading;

namespace Matinee.App.Features.Library;

/// <summary>One grid slot: a card once its page has loaded, a placeholder until then.</summary>
public sealed partial class SlotViewModel(int index) : ObservableObject
{
    public int Index { get; } = index;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded))]
    public partial MediaCardViewModel? Card { get; set; }

    public bool IsLoaded => Card is not null;
}

/// <summary>A row of the grid. Its slots are created when the row is first realized on screen.</summary>
public sealed class GridRowViewModel(GridRow row, LibraryViewModel owner)
{
    private IReadOnlyList<SlotViewModel>? _slots;

    public GridRow Row { get; } = row;

    public IReadOnlyList<SlotViewModel> Slots => _slots ??= Enumerable.Range(Row.Start, Row.Count).Select(owner.SlotFor).ToList();
}

/// <summary>One entry of the sort dropdown.</summary>
public sealed record SortOption(LibrarySort Sort, string Label);

/// <summary>A genre or rating checkbox in the filter flyout. <see cref="Values"/> are the raw server values it
/// stands for: a genre is just itself, a rating also its country variants ("PG-13" and "US-PG-13").</summary>
public sealed partial class FilterChoice(string label, IReadOnlyList<string> values, bool isChecked, Action<FilterChoice> toggled)
    : ObservableObject
{
    private bool _syncing;

    public string Label { get; } = label;

    public IReadOnlyList<string> Values { get; } = values;

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = isChecked;

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_syncing) toggled(this);
    }

    /// <summary>Sets the box without counting as a click (Clear filters).</summary>
    internal void Set(bool value)
    {
        _syncing = true;
        IsChecked = value;
        _syncing = false;
    }
}

/// <summary>An entry of the year list: any year, a decade, or one year (indented under its decade).</summary>
public sealed record YearChoice(string Label, YearRange? Range)
{
    public bool IsYear => Range is { IsDecade: false };
}

/// <summary>A library's or a collection's items as a virtualized poster grid, paged from the server, sorted and
/// filtered by the server as the toolbar says. Each grid remembers its own choice.</summary>
public sealed partial class LibraryViewModel : ServerPageViewModel
{
    public const double CardWidth = 150, Gap = 16;
    private const double DefaultWidth = 1100;

    private readonly ShellViewModel _shell;
    private readonly string _stateKey;
    private readonly Func<LibraryQuery, int, int, CancellationToken, Task<PagedResult<MediaItem>>> _fetch;
    private readonly Dictionary<int, SlotViewModel> _slots = [];
    private readonly UiContext _ui = UiContext.Capture();
    private CancellationTokenSource? _queryLifetime;
    private bool _restoring;
    private int _columns;
    private double _width = DefaultWidth; // last width the view reported; it reports before the data arrives

    public LibraryViewModel(MediaLibrary library, ShellContext context, ShellViewModel shell)
        : this(library.Name, library.Id,
            (query, start, count, ct) => context.Server.GetLibraryItemsAsync(library, query, start, count, ct), context, shell,
            library.Kind == LibraryKind.Playlists ? null : ct => context.Server.GetFilterOptionsAsync(library.Id, library.Kind, ct),
            playlists: library.Kind == LibraryKind.Playlists)
    {
    }

    /// <param name="filterOptions">Where the flyout's genres, ratings and years come from; none without it.</param>
    /// <param name="initial">Replaces the remembered query's filters for this opening (a genre's grid).</param>
    /// <param name="playlists">The playlists view: sorted by name or date added only, never filtered.</param>
    public LibraryViewModel(string title, string stateKey,
        Func<LibraryQuery, int, int, CancellationToken, Task<PagedResult<MediaItem>>> fetch, ShellContext context, ShellViewModel shell,
        Func<CancellationToken, Task<LibraryFilterOptions>>? filterOptions = null, Func<LibraryQuery, LibraryQuery>? initial = null,
        bool playlists = false)
        : base(context)
    {
        _playlists = playlists;
        Title = title;
        _stateKey = stateKey;
        _fetch = fetch;
        _shell = shell;
        if (playlists) shell.Playlists.Changed += OnPlaylistChanged;
        _filterOptions = filterOptions;
        var saved = context.Grids.QueryFor(stateKey);
        if (initial is not null) saved = initial(saved);
        if (playlists) saved = PlaylistQuery(saved);
        _restoring = true;
        Sort = saved.Sort;
        Descending = saved.Descending;
        UnwatchedOnly = saved.UnwatchedOnly;
        FavoritesOnly = saved.FavoritesOnly;
        _genres = [.. saved.Genres];
        _ratings = [.. saved.OfficialRatings];
        _years = saved.Years;
        _restoring = false;
        BuildChoices(LibraryFilterOptions.Empty);
        Items = NewSource();
    }

    /// <summary>A collection's members, mixed movies and shows.</summary>
    public static LibraryViewModel ForCollection(MediaItem collection, ShellContext context, ShellViewModel shell) =>
        new(collection.Name, collection.Id,
            (query, start, count, ct) => context.Server.GetCollectionItemsAsync(collection.Id, query, start, count, ct), context, shell,
            ct => context.Server.GetFilterOptionsAsync(collection.Id, null, ct))
        {
            Collection = collection,
            UserState = new ItemUserState(context, collection),
        };

    /// <summary>Movies and shows of one genre from every library. Genre grids share one remembered sort and set of
    /// filters; the genre itself is always the one asked for.</summary>
    public static LibraryViewModel ForGenre(string genre, ShellContext context, ShellViewModel shell) =>
        new(genre, GenreStateKey,
            (query, start, count, ct) => context.Server.GetItemsAsync(query, start, count, ct), context, shell,
            ct => context.Server.GetFilterOptionsAsync(null, null, ct),
            saved => saved with { Genres = [genre] });

    public const string GenreStateKey = "genre";

    private readonly bool _playlists;

    // Built on first use: SortOptions is declared further down, so a static initializer here would see it null.
    private static IReadOnlyList<SortOption> PlaylistSortOptions =>
        field ??= [.. SortOptions.Where(o => o.Sort is LibrarySort.Name or LibrarySort.DateAdded)];

    /// <summary>A remembered query for the playlists view, less what it doesn't offer: no filters, and a sort it doesn't
    /// list falls back to name.</summary>
    private static LibraryQuery PlaylistQuery(LibraryQuery saved) =>
        PlaylistSortOptions.Any(o => o.Sort == saved.Sort)
            ? new LibraryQuery(saved.Sort, saved.Descending, false, false)
            : new LibraryQuery(LibrarySort.Name, LibraryQuery.DefaultDescending(LibrarySort.Name), false, false);

    /// <summary>The unwatched, favorites and genre/year/rating filters; a playlists view has none.</summary>
    public bool ShowsFilters => !_playlists;

    /// <summary>The sort dropdown's entries.</summary>
    public IReadOnlyList<SortOption> SortChoices => _playlists ? PlaylistSortOptions : SortOptions;

    public string Title { get; }

    /// <summary>The collection this page shows, or null for a library.</summary>
    public MediaItem? Collection { get; private init; }

    /// <summary>A collection's heart (it has no watched button); null for a library.</summary>
    public ItemUserState? UserState { get; private init; }

    /// <summary>Changes since the current query's pages were fetched, by item: a card made later (a slot realized while
    /// scrolling) is built from the page cache, which still has the old state.</summary>
    private readonly Dictionary<string, Core.UserData.UserDataChange> _changes = [];

    protected override void OnUserDataChanged(Core.UserData.UserDataChange change)
    {
        UserState?.Apply(change);
        _changes[change.ItemId] = _changes.TryGetValue(change.ItemId, out var earlier)
            ? new Core.UserData.UserDataChange(change.ItemId, change.Played ?? earlier.Played, change.IsFavorite ?? earlier.IsFavorite)
            : change;
    }

    public static IReadOnlyList<SortOption> SortOptions { get; } =
    [
        new(LibrarySort.Name, "Name"),
        new(LibrarySort.DateAdded, "Date added"),
        new(LibrarySort.ReleaseDate, "Release date"),
        new(LibrarySort.Rating, "Rating"),
        new(LibrarySort.Runtime, "Runtime"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSortOption))]
    public partial LibrarySort Sort { get; set; }

    /// <summary>The dropdown's entry for <see cref="Sort"/> (bound as the selected item, so no reflection binding is
    /// needed to pick a value out of it).</summary>
    public SortOption SelectedSortOption
    {
        get => SortOptions.First(o => o.Sort == Sort);
        set
        {
            if (value is not null) Sort = value.Sort;
        }
    }

    [ObservableProperty]
    public partial bool Descending { get; set; }

    [ObservableProperty]
    public partial bool UnwatchedOnly { get; set; }

    [ObservableProperty]
    public partial bool FavoritesOnly { get; set; }

    public LibraryQuery Query => new(Sort, Descending, UnwatchedOnly, FavoritesOnly)
    {
        Genres = [.. _genres], OfficialRatings = [.. _ratings], Years = _years,
    };

    partial void OnSortChanged(LibrarySort value)
    {
        OnPropertyChanged(nameof(ShowsJumpBar));
        if (_restoring) return;
        _restoring = true;
        Descending = LibraryQuery.DefaultDescending(value);
        _restoring = false;
        QueryChanged();
    }

    // ---- Filters: genre, rating, year ----

    private readonly Func<CancellationToken, Task<LibraryFilterOptions>>? _filterOptions;
    private readonly List<string> _genres;
    private readonly List<string> _ratings;
    private YearRange? _years;
    private bool _filterOptionsLoaded;

    public ObservableCollection<FilterChoice> GenreChoices { get; } = [];
    public ObservableCollection<FilterChoice> RatingChoices { get; } = [];
    public ObservableCollection<YearChoice> YearChoices { get; } = [];

    /// <summary>The year list's selection; setting it filters by that year or decade ("Any year" clears it).</summary>
    public YearChoice? SelectedYearChoice
    {
        get;
        set
        {
            if (value is null || value == field) return;
            field = value;
            OnPropertyChanged();
            if (_restoring || value.Range == _years) return;
            _years = value.Range;
            QueryChanged();
        }
    }

    public bool HasGenreChoices => GenreChoices.Count > 0;
    public bool HasRatingChoices => RatingChoices.Count > 0;
    public bool HasYearChoices => YearChoices.Count > 1;

    /// <summary>How many genres, ratings and years are chosen (the Filter button's badge).</summary>
    public int FilterCount => Query.FilterCount;

    public bool HasFilters => FilterCount > 0;

    /// <summary>The last fetch of the flyout's choices (tests await it).</summary>
    internal Task? PendingFilterOptions { get; private set; }

    /// <summary>Fetches the choices unless they're already here. A failure leaves the lists as they are (the chosen
    /// values stay, so they can still be cleared); the next opening of the flyout asks again.</summary>
    public Task LoadFilterOptionsAsync()
    {
        if (_filterOptionsLoaded || _filterOptions is null) return Task.CompletedTask;
        if (PendingFilterOptions is { IsCompleted: false } running) return running;
        return PendingFilterOptions = FetchFilterOptionsAsync(_filterOptions);
    }

    private async Task FetchFilterOptionsAsync(Func<CancellationToken, Task<LibraryFilterOptions>> fetch)
    {
        LibraryFilterOptions options;
        try
        {
            options = await fetch(Lifetime);
        }
        catch (Exception e)
        {
            Context.LogError?.Invoke("page", e);
            return; // a convenience: the grid itself shows any outage, and an expired login reaches the guard there
        }
        if (Lifetime.IsCancellationRequested) return;
        _filterOptionsLoaded = true;
        BuildChoices(options);
    }

    /// <summary>The server's values, with any chosen value it no longer lists first, so it can still be unchecked.
    /// Ratings are grouped with their country variants; a saved filter that has only some of a group's values (saved
    /// before ratings were grouped) is widened to the whole group, and the grid reloads with it.</summary>
    private void BuildChoices(LibraryFilterOptions options)
    {
        Fill(GenreChoices, [.. Offered(options.Genres, _genres).Select(g => new OfficialRatingGroup(g, [g]))], _genres);
        var widened = Fill(RatingChoices, OfficialRatingGroups.Group(Offered(options.OfficialRatings, _ratings)), _ratings);

        var choices = new List<YearChoice> { new("Any year", null) };
        foreach (var decade in options.Years.GroupBy(y => YearRange.Decade(y)).OrderByDescending(g => g.Key.From))
        {
            choices.Add(new(decade.Key.Label, decade.Key));
            choices.AddRange(decade.OrderDescending().Select(y => new YearChoice(y.ToString(System.Globalization.CultureInfo.InvariantCulture), YearRange.Single(y))));
        }
        if (_years is { } chosen && choices.All(c => c.Range != chosen)) choices.Insert(1, new(chosen.Label, chosen));
        YearChoices.Clear();
        foreach (var choice in choices) YearChoices.Add(choice);
        _restoring = true;
        SelectedYearChoice = YearChoices.First(c => c.Range == _years);
        _restoring = false;
        OnPropertyChanged(nameof(HasGenreChoices));
        OnPropertyChanged(nameof(HasRatingChoices));
        OnPropertyChanged(nameof(HasYearChoices));
        if (widened) QueryChanged();
    }

    private static IEnumerable<string> Offered(IReadOnlyList<string> offered, List<string> chosen) =>
        chosen.Where(v => !offered.Contains(v)).Concat(offered);

    /// <summary>True when a partly chosen entry's other values were added to <paramref name="chosen"/>.</summary>
    private bool Fill(ObservableCollection<FilterChoice> choices, IReadOnlyList<OfficialRatingGroup> entries, List<string> chosen)
    {
        var widened = false;
        choices.Clear();
        foreach (var entry in entries)
        {
            var isChecked = entry.Values.Any(chosen.Contains);
            if (isChecked) widened |= Add(chosen, entry.Values);
            choices.Add(new FilterChoice(entry.Label, entry.Values, isChecked, choice => Toggle(chosen, choice)));
        }
        return widened;
    }

    private void Toggle(List<string> chosen, FilterChoice choice)
    {
        var changed = choice.IsChecked ? Add(chosen, choice.Values) : chosen.RemoveAll(choice.Values.Contains) > 0;
        if (changed) QueryChanged();
    }

    private static bool Add(List<string> chosen, IReadOnlyList<string> values)
    {
        var missing = values.Where(v => !chosen.Contains(v)).ToList();
        chosen.AddRange(missing);
        return missing.Count > 0;
    }

    /// <summary>Drops every genre, rating and year in one reload; sort and the toolbar toggles stay.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ClearFilters()
    {
        if (!HasFilters) return;
        _genres.Clear();
        _ratings.Clear();
        _years = null;
        foreach (var choice in GenreChoices.Concat(RatingChoices)) choice.Set(false);
        _restoring = true;
        SelectedYearChoice = YearChoices.FirstOrDefault(c => c.Range is null);
        _restoring = false;
        QueryChanged();
    }

    // ---- Play all / Shuffle (collections) ----

    private const int QueuePageSize = 100;

    /// <summary>A collection's page plays its members; a library has too much in it for one queue.</summary>
    public bool CanPlayAll => Collection is not null;

    /// <summary>The grid's list as it's sorted and filtered now, each show expanded into its episodes in aired order.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task PlayAllAsync() => _shell.PlayQueueAsync(async ct => Core.Playback.PlayQueue.Of(await QueueItemsAsync(ct), shuffle: false));

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task ShuffleAsync() => _shell.PlayQueueAsync(async ct => Core.Playback.PlayQueue.Of(await QueueItemsAsync(ct), shuffle: true));

    private async Task<List<MediaItem>> QueueItemsAsync(CancellationToken ct)
    {
        var query = Query;
        var members = new List<MediaItem>();
        for (var start = 0; ; start += QueuePageSize)
        {
            var page = await _fetch(query, start, QueuePageSize, ct);
            members.AddRange(page.Items);
            if (page.Items.Count == 0 || members.Count >= page.TotalCount) break;
        }
        var items = new List<MediaItem>();
        foreach (var member in members)
        {
            switch (member.Kind)
            {
                case MediaItemKind.Series:
                    items.AddRange(Core.Playback.PlayQueue.Series(await Server.GetEpisodesAsync(member.Id, ct), shuffle: false).Items);
                    break;
                case MediaItemKind.Movie or MediaItemKind.Episode or MediaItemKind.Other:
                    items.Add(member);
                    break;
                // Seasons and nested collections are skipped: rare in a collection, and their pages have their own buttons.
            }
        }
        return items;
    }

    // ---- Random pick ----

    /// <summary>A random index below the argument (tests replace it).</summary>
    internal Func<int, int> NextIndex { get; init; } = Random.Shared.Next;

    /// <summary>The position the last pick used; -1 for none yet. A reload of the same list (after Back) keeps it; a new
    /// sort or filter starts over.</summary>
    private int _lastPick = -1;

    /// <summary>The grid has titles to pick from (it has loaded and isn't empty).</summary>
    [ObservableProperty]
    public partial bool CanRandomPick { get; private set; }

    /// <summary>Opens the page of one title from the list as it's filtered now, never the position picked just before.
    /// A loaded title costs nothing; otherwise the server is asked for that one position. If the list has shrunk
    /// since it loaded, the pick is made again within the server's new count. A failure does nothing.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private async Task RandomPickAsync()
    {
        var source = Items;
        if (source.Count == 0) return;
        try
        {
            var index = Draw(source.Count);
            var item = source.Cached(index);
            if (item is null)
            {
                var page = await _fetch(Query, index, 1, Lifetime);
                if (page.Items.Count == 0 && page.TotalCount > 0)
                {
                    index = Draw(page.TotalCount);
                    page = await _fetch(Query, index, 1, Lifetime);
                }
                item = page.Items.Count > 0 ? page.Items[0] : null;
            }
            if (item is null || source != Items || Lifetime.IsCancellationRequested) return; // gone, or the list changed
            _lastPick = index;
            _shell.Open(item);
        }
        catch (Jellyfin.AuthExpiredException e)
        {
            await Context.Guard.RunAsync(() => Task.FromException(e));
        }
        catch (Exception e)
        {
            // Nothing to show: the grid is still there to pick from by hand.
            Context.LogError?.Invoke("page", e);
        }
    }

    private int Draw(int count)
    {
        if (count == 1) return 0;
        if (_lastPick < 0 || _lastPick >= count) return NextIndex(count);
        var index = NextIndex(count - 1);
        return index >= _lastPick ? index + 1 : index;
    }

    // ---- A–Z ----

    /// <summary>The jump bar: "#" (digits and symbols) and A–Z.</summary>
    public static IReadOnlyList<string> Letters { get; } = ["#", .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString())];

    public bool ShowsJumpBar => Sort == LibrarySort.Name;

    /// <summary>Asks the grid to scroll so the item at this index is in the top row.</summary>
    public event Action<int>? ScrollToIndex;

    /// <summary>Scrolls to the first item at or after <paramref name="letter"/> in the current order. The server
    /// counts the items sorting before it (same filters); a failure does nothing, it's only a shortcut, unless the
    /// session has expired: that goes to login.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private async Task JumpToAsync(string letter)
    {
        var source = Items;
        // Jellyfin's sort names are lowercase; "#" covers what sorts before "a".
        var first = letter == "#" ? null : letter.ToLowerInvariant();
        var after = letter == "#" ? "a" : ((char)(first![0] + 1)).ToString();
        try
        {
            await Context.Guard.RunAsync(async () =>
            {
                int index;
                if (!Descending) index = first is null ? 0 : await CountBeforeAsync(first);
                else index = source.Count - await CountBeforeAsync(after);
                if (source != Items || Lifetime.IsCancellationRequested) return; // the list changed meanwhile
                ScrollToIndex?.Invoke(Math.Clamp(index, 0, Math.Max(0, source.Count - 1)));
            });
        }
        catch (Exception e)
        {
            // Nothing to show: the grid is still there to scroll by hand.
            Context.LogError?.Invoke("page", e);
        }
    }

    private async Task<int> CountBeforeAsync(string name) =>
        (await _fetch(Query with { NameLessThan = name }, 0, 1, Lifetime)).TotalCount;

    partial void OnDescendingChanged(bool value) => QueryChanged();
    partial void OnUnwatchedOnlyChanged(bool value) => QueryChanged();
    partial void OnFavoritesOnlyChanged(bool value) => QueryChanged();

    private void QueryChanged()
    {
        if (_restoring) return;
        Context.Grids.SaveQuery(_stateKey, Query);
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(FilterCount));
        OnPropertyChanged(nameof(HasFilters));
        _fromTop = true; // a different list: its old scroll position means nothing
        Replaced?.Invoke();
        _lastPick = -1; // and its positions are new
        ReloadAsync().Forget();
    }

    public string EmptyMessage => HasFilters ? "Nothing matches these filters." : (UnwatchedOnly, FavoritesOnly) switch
    {
        (true, true) => "No unwatched favorites here.",
        (true, false) => "Nothing unwatched here.",
        (false, true) => "No favorites here.",
        _ => _playlists ? "No playlists yet." : Collection is null ? "This library is empty." : "This collection is empty.",
    };

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>A 401 goes to login (once, via the guard). Anything else: after the retry delay, ask again for the
    /// page's slots that are on screen, so a blip heals itself instead of leaving grey placeholders.</summary>
    private void OnPageFailed(PagedItemSource source, int page, Exception error, bool isFirst)
    {
        if (error is Jellyfin.AuthExpiredException)
        {
            Context.Guard.RunAsync(() => Task.FromException(error)).Forget();
            return;
        }
        if (isFirst) Context.LogError?.Invoke("page", error);
        ITimer? timer = null;
        timer = Context.Time.CreateTimer(_ =>
        {
            timer?.Dispose();
            OnUi(() => Refill(source, page));
        }, null, RetryDelay, Timeout.InfiniteTimeSpan);
    }

    private void Refill(PagedItemSource source, int page)
    {
        if (Lifetime.IsCancellationRequested || source != Items) return;
        foreach (var slot in _slots.Values.Where(s => s.Card is null && s.Index / Items.PageSize == page).ToList())
            if (Items.Get(slot.Index) is { } item) slot.Card = Card(item);
    }

    /// <summary>The current query's items. A new query gets a new source; pages of an older one are ignored.</summary>
    public PagedItemSource Items { get; private set; }

    public ObservableCollection<GridRowViewModel> Rows { get; } = [];

    protected override IEnumerable<MediaCardViewModel> Cards => _slots.Values.Select(s => s.Card).OfType<MediaCardViewModel>();

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>The grid's vertical scroll position, as the view last reported it.</summary>
    public double ScrollOffset { get; set; }

    /// <summary>Raised after a reload of the same list (Retry, Refresh, the reload after playback) with the position to
    /// scroll back to, so a refresh doesn't send the user back to the top.</summary>
    public event Action<double>? RestoreScroll;

    /// <summary>Another list (its order or filters changed): the places in the old one mean nothing.</summary>
    public event Action? Replaced;

    private bool _fromTop;

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var restoreTo = _fromTop ? 0 : ScrollOffset;
        _fromTop = false;
        LoadFilterOptionsAsync().Forget(); // alongside the first page; never faults
        if (_queryLifetime is { } previous)
        {
            previous.Cancel();
            previous.Dispose(); // drops its registration on the page token
        }
        _queryLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var source = Items = NewSource();
        _changes.Clear(); // the new source fetches fresh state
        _slots.Clear();
        Rows.Clear();
        _columns = 0;
        IsEmpty = false;
        CanRandomPick = false;
        try
        {
            await source.InitializeAsync(_queryLifetime.Token);
        }
        catch (Exception) when (source != Items)
        {
            return; // superseded: its cancellation or late failure must not show over the newer grid
        }
        if (source != Items) return; // a newer query took over while this one loaded
        IsEmpty = source.Count == 0;
        CanRandomPick = !IsEmpty;
        Reflow();
        if (restoreTo > 0 && !IsEmpty) RestoreScroll?.Invoke(restoreTo);
    }

    private PagedItemSource NewSource()
    {
        var query = Query;
        PagedItemSource? source = null;
        source = new PagedItemSource((start, count, c) => _fetch(query, start, count, c), time: Context.Time);
        var failing = false; // pages ask again every few seconds: only the first failure of an outage is logged
        source.RangeLoaded += (start, count) => OnUi(() =>
        {
            failing = false;
            if (source == Items) Fill(start, count);
        });
        source.PageFailed += (page, error) =>
        {
            var isFirst = !failing;
            failing = true;
            OnPageFailed(source, page, error, isFirst);
        };
        return source;
    }

    /// <summary>Re-flows rows when the number of columns changes.</summary>
    public void OnViewportWidthChanged(double width)
    {
        _width = width;
        Reflow();
    }

    private void Reflow()
    {
        if (Items.Count == 0) return;
        var columns = GridRows.Columns(_width, CardWidth, Gap);
        if (columns == _columns) return;
        _columns = columns;
        Rows.Clear();
        foreach (var row in GridRows.Build(Items.Count, columns)) Rows.Add(new GridRowViewModel(row, this));
    }

    internal SlotViewModel SlotFor(int index)
    {
        if (!_slots.TryGetValue(index, out var slot))
        {
            slot = new SlotViewModel(index);
            _slots[index] = slot;
        }
        if (slot.Card is null && Items.Get(index) is { } item) slot.Card = Card(item);
        return slot;
    }

    /// <summary>Where a title whose card has been made is; -1: not (or no longer) here.</summary>
    internal int IndexOfLoaded(string id) => _slots.Values.FirstOrDefault(s => s.Card?.Item.Id == id)?.Index ?? -1;

    private void Fill(int start, int count)
    {
        for (var i = start; i < start + count; i++)
            if (_slots.TryGetValue(i, out var slot) && slot.Card is null && Items.Get(i) is { } item)
                slot.Card = Card(item);
    }

    private MediaCardViewModel Card(MediaItem item)
    {
        var card = new MediaCardViewModel(item, CardShape.Poster, _shell);
        if (_changes.TryGetValue(item.Id, out var change)) card.Apply(change);
        return card;
    }

    private void OnUi(Action action) => _ui.Run(action);

    /// <summary>A playlist was made, renamed or deleted here. Under another page the grid reloads when it shows again.</summary>
    private void OnPlaylistChanged(Playlists.PlaylistChange change)
    {
        if (change.Kind == Playlists.PlaylistChangeKind.Contents) return;
        if (_shell.Pages.Current == this) ReloadAsync().Forget();
        else _stale = true;
    }

    private bool _stale;

    protected internal override void OnRevealed()
    {
        if (!_stale) return;
        _stale = false;
        ReloadAsync().Forget();
    }

    protected override void OnPageClosed()
    {
        _shell.Playlists.Changed -= OnPlaylistChanged;
        _queryLifetime?.Dispose();
        _queryLifetime = null;
    }
}
