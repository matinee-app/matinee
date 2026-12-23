using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Threading;

namespace Matinee.App.Features.Search;

/// <summary>One group of results: title cards (<see cref="Items"/>) or, for People, person cards (<see cref="People"/>).</summary>
public sealed record SearchGroup(string Title, CardShape Shape, IReadOnlyList<MediaCardViewModel> Items)
{
    public IReadOnlyList<PersonCardViewModel> People { get; private init; } = [];
    public bool IsPeople { get; private init; }
    public bool IsPoster => Shape == CardShape.Poster && !IsPeople;
    public bool IsLandscape => Shape == CardShape.Landscape && !IsPeople;

    public static SearchGroup ForPeople(string title, IReadOnlyList<PersonCardViewModel> people) =>
        new(title, CardShape.Poster, []) { People = people, IsPeople = true };
}

/// <summary>Search as you type: 300 ms after the last keystroke, at least 2 characters, a new keystroke cancels the
/// search in flight. Each kind is its own request with its own cap, so one kind can't crowd out the others; when some
/// kinds fail and others load, the ones that loaded show and <see cref="SomeFailed"/> says the rest didn't. Results are
/// grouped Movies, Shows, Episodes, Collections, People.</summary>
public sealed partial class SearchViewModel(ShellContext context, ShellViewModel shell) : ServerPageViewModel(context)
{
    /// <summary>The view focuses the search box (Ctrl+F while Search is already open).</summary>
    public event Action? FocusRequested;

    public void RequestFocus() => FocusRequested?.Invoke();

    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    /// <summary>The cap of each kind's request when every kind is searched.</summary>
    public const int AllLimit = 24;
    /// <summary>The cap of the one request when a single kind's chip is selected.</summary>
    public const int KindLimit = 100;
    private const int MinimumLength = 2;

    private readonly UiContext _ui = UiContext.Capture();
    private ITimer? _timer;
    private CancellationTokenSource? _search;
    private Task? _inFlight;

    public ObservableCollection<SearchGroup> Results { get; } = [];

    /// <summary>All, Movies, Shows, Episodes, People, Collections; every visit starts at All.</summary>
    public IReadOnlyList<SearchChip> Chips => field ??= CreateChips();

    [ObservableProperty]
    public partial SearchFilter Filter { get; private set; }

    /// <summary>The chips show while a search is on (2+ characters); an empty box shows recent searches instead.</summary>
    public bool ShowChips => Query.Trim().Length >= MinimumLength;

    /// <summary>The last searches a result was opened from, newest first (this account's).</summary>
    public ObservableCollection<RecentSearchViewModel> RecentSearches => field ??= ToRecent(Context.RecentSearches?.Load() ?? []);

    public bool ShowRecent => !ShowChips && RecentSearches.Count > 0;

    // The query the results on screen came from: what opening one of them saves (the box may already say more).
    private string? _shownQuery;

    private ICardActions Actions => field ??= new SavingCardActions(shell, SaveSearch);

    private void SaveSearch()
    {
        if (_shownQuery is { } query && Context.RecentSearches is { } store) SetRecent(store.Add(query));
    }

    private void OpenPerson(Person person)
    {
        SaveSearch();
        shell.OpenPerson(person);
    }

    private void RunRecent(string text)
    {
        Query = text;
        if (Cancel() is not { } query) return;
        var search = _search = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        _inFlight = RunAsync(query, Filter, search.Token);
    }

    private void RemoveRecent(string text)
    {
        if (Context.RecentSearches is { } store) SetRecent(store.Remove(text));
    }

    [RelayCommand]
    private void ClearRecent()
    {
        if (Context.RecentSearches is { } store) SetRecent(store.Clear());
    }

    private ObservableCollection<RecentSearchViewModel> ToRecent(IReadOnlyList<string> texts) =>
        [.. texts.Select(t => new RecentSearchViewModel(t, RunRecent, RemoveRecent))];

    private void SetRecent(IReadOnlyList<string> texts)
    {
        RecentSearches.Clear();
        foreach (var recent in ToRecent(texts)) RecentSearches.Add(recent);
        OnPropertyChanged(nameof(ShowRecent));
    }

    protected override IEnumerable<MediaCardViewModel> Cards => Results.SelectMany(g => g.Items);

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    public partial bool NoResults { get; private set; }

    /// <summary>Some kinds couldn't be searched (the server failed them) while others loaded.</summary>
    [ObservableProperty]
    public partial bool SomeFailed { get; private set; }

    protected override Task LoadAsync(CancellationToken ct) => Task.CompletedTask;

    private List<SearchChip> CreateChips()
    {
        var chips = new List<SearchChip>
        {
            new(SearchFilter.All, "All", f => Filter = f), new(SearchFilter.Movies, "Movies", f => Filter = f),
            new(SearchFilter.Shows, "Shows", f => Filter = f), new(SearchFilter.Episodes, "Episodes", f => Filter = f),
            new(SearchFilter.People, "People", f => Filter = f), new(SearchFilter.Collections, "Collections", f => Filter = f),
        };
        chips[0].IsSelected = true;
        return chips;
    }

    partial void OnQueryChanged(string value)
    {
        OnPropertyChanged(nameof(ShowChips));
        OnPropertyChanged(nameof(ShowRecent));
        if (Cancel() is not { } query) return;
        _search = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        var token = _search.Token; // taken now: a newer search disposes the source
        var filter = Filter;
        _timer = Context.Time.CreateTimer(_ => OnUi(() => _inFlight = RunAsync(query, filter, token)), null, Debounce,
            Timeout.InfiniteTimeSpan);
    }

    /// <summary>A chip change searches again at once, for the query in the box.</summary>
    partial void OnFilterChanged(SearchFilter value)
    {
        foreach (var chip in Chips) chip.IsSelected = chip.Filter == value;
        if (Cancel() is not { } query) return;
        var search = _search = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        _inFlight = RunAsync(query, value, search.Token);
    }

    /// <summary>Stops the pending and running search. Returns the trimmed query when it's long enough to search;
    /// otherwise clears the results and returns null.</summary>
    private string? Cancel()
    {
        _timer?.Dispose();
        _search?.Cancel();
        _search?.Dispose(); // drops its registration on the page's token
        _search = null;
        var query = Query.Trim();
        if (query.Length >= MinimumLength) return query;
        Results.Clear();
        NoResults = false;
        SomeFailed = false;
        IsSearching = false;
        ErrorMessage = null;
        return null;
    }

    /// <summary>Test hook: the search in flight, if any.</summary>
    internal Task SearchSettled() => _inFlight ?? Task.CompletedTask;

    private async Task RunAsync(string query, SearchFilter filter, CancellationToken ct)
    {
        // A debounced search is posted from the timer: the box may have changed (and cancelled it) before it runs here.
        if (ct.IsCancellationRequested) return;
        IsSearching = true;
        ErrorMessage = null;
        try
        {
            await Context.Guard.RunAsync(async () =>
            {
                var limit = filter == SearchFilter.All ? AllLimit : KindLimit;
                var kinds = filter switch
                {
                    SearchFilter.All => Enum.GetValues<SearchKind>(),
                    SearchFilter.Movies => [SearchKind.Movie],
                    SearchFilter.Shows => [SearchKind.Series],
                    SearchFilter.Episodes => [SearchKind.Episode],
                    SearchFilter.Collections => [SearchKind.Collection],
                    _ => [],
                };
                var titles = kinds.Select(kind => Server.SearchAsync(query, kind, limit, ct)).ToList();
                var people = filter is SearchFilter.All or SearchFilter.People ? Server.SearchPeopleAsync(query, limit, ct) : null;
                Task[] all = people is null ? [.. titles] : [.. titles, people];
                try
                {
                    await Task.WhenAll(all);
                }
                catch (Exception e) when (!ct.IsCancellationRequested && Array.Exists(all, t => t.IsCompletedSuccessfully)
                    && all.Where(t => t.IsFaulted).All(t => IsPartialFailure(t.Exception!.InnerException!)))
                {
                    Context.LogError?.Invoke("page", e);
                    // some kinds failed: show the ones that loaded
                }
                if (ct.IsCancellationRequested) return;
                Show(query, titles.Where(t => t.IsCompletedSuccessfully).SelectMany(t => t.Result).ToList(),
                    people is { IsCompletedSuccessfully: true } ? people.Result : [], someFailed: !Array.TrueForAll(all, t => t.IsCompletedSuccessfully));
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            Context.LogError?.Invoke("page", e);
            Results.Clear();
            NoResults = false;
            SomeFailed = false;
            ErrorMessage = DescribeError(e);
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsSearching = false;
        }
    }

    /// <summary>A kind that failed this way leaves the others standing; anything else (an expired session) fails the
    /// whole search.</summary>
    private static bool IsPartialFailure(Exception e) => ServerErrors.IsUnreachable(e) || ServerErrors.IsUnexpectedReply(e);

    private void Show(string query, IReadOnlyList<MediaItem> items, IReadOnlyList<Person> people, bool someFailed)
    {
        _shownQuery = query;
        Results.Clear();
        Add("Movies", CardShape.Poster, items.Where(i => i.Kind == MediaItemKind.Movie));
        Add("Shows", CardShape.Poster, items.Where(i => i.Kind == MediaItemKind.Series));
        Add("Episodes", CardShape.Landscape, items.Where(i => i.Kind == MediaItemKind.Episode));
        Add("Collections", CardShape.Poster, items.Where(i => i.Kind == MediaItemKind.Collection));
        if (people.Count > 0) Results.Add(SearchGroup.ForPeople("People", people.Select(p => new PersonCardViewModel(p, OpenPerson)).ToList()));
        SomeFailed = someFailed;
        NoResults = Results.Count == 0 && !someFailed;
    }

    private void Add(string title, CardShape shape, IEnumerable<MediaItem> items)
    {
        var cards = items.Select(i => i.Kind == MediaItemKind.Episode
            ? new MediaCardViewModel(i, shape, Actions, subtitle: Labels.SeriesAndCode(i), title: i.Name)
            : new MediaCardViewModel(i, shape, Actions)).ToList();
        if (cards.Count > 0) Results.Add(new SearchGroup(title, shape, cards));
    }

    private void OnUi(Action action) => _ui.Run(action);
}
