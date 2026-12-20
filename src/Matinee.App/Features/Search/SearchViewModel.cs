using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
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
/// search in flight. Each kind is its own request with its own cap, so one kind can't crowd out the others. Results are
/// grouped Movies, Shows, Episodes, Collections, People.</summary>
public sealed partial class SearchViewModel(ShellContext context, ShellViewModel shell) : ServerPageViewModel(context)
{
    /// <summary>The view focuses the search box (Ctrl+F while Search is already open).</summary>
    public event Action? FocusRequested;

    public void RequestFocus() => FocusRequested?.Invoke();

    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    /// <summary>The cap of each kind's request when every kind is searched.</summary>
    public const int AllLimit = 24;
    private const int MinimumLength = 2;

    private readonly UiContext _ui = UiContext.Capture();
    private ITimer? _timer;
    private CancellationTokenSource? _search;
    private Task? _inFlight;

    public ObservableCollection<SearchGroup> Results { get; } = [];

    protected override IEnumerable<MediaCardViewModel> Cards => Results.SelectMany(g => g.Items);

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    public partial bool NoResults { get; private set; }

    protected override Task LoadAsync(CancellationToken ct) => Task.CompletedTask;

    partial void OnQueryChanged(string value)
    {
        _timer?.Dispose();
        _search?.Cancel();
        _search = null;
        var query = value.Trim();
        if (query.Length < MinimumLength)
        {
            Results.Clear();
            NoResults = false;
            IsSearching = false;
            ErrorMessage = null;
            return;
        }

        var search = _search = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        _timer = Context.Time.CreateTimer(_ => OnUi(() => _inFlight = RunAsync(query, search.Token)), null, Debounce, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Test hook: the search in flight, if any.</summary>
    internal Task SearchSettled() => _inFlight ?? Task.CompletedTask;

    private async Task RunAsync(string query, CancellationToken ct)
    {
        IsSearching = true;
        ErrorMessage = null;
        try
        {
            await Context.Guard.RunAsync(async () =>
            {
                var titles = Enum.GetValues<SearchKind>().Select(kind => Server.SearchAsync(query, kind, AllLimit, ct)).ToList();
                var people = Server.SearchPeopleAsync(query, AllLimit, ct);
                await Task.WhenAll([.. titles, people]);
                if (ct.IsCancellationRequested) return;
                Show(titles.SelectMany(t => t.Result).ToList(), people.Result);
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            Results.Clear();
            NoResults = false;
            ErrorMessage = DescribeError(e);
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsSearching = false;
        }
    }

    private void Show(IReadOnlyList<MediaItem> items, IReadOnlyList<Person> people)
    {
        Results.Clear();
        Add("Movies", CardShape.Poster, items.Where(i => i.Kind == MediaItemKind.Movie));
        Add("Shows", CardShape.Poster, items.Where(i => i.Kind == MediaItemKind.Series));
        Add("Episodes", CardShape.Landscape, items.Where(i => i.Kind == MediaItemKind.Episode));
        Add("Collections", CardShape.Poster, items.Where(i => i.Kind == MediaItemKind.Collection));
        if (people.Count > 0) Results.Add(SearchGroup.ForPeople("People", people.Select(p => new PersonCardViewModel(p, shell.OpenPerson)).ToList()));
        NoResults = Results.Count == 0;
    }

    private void Add(string title, CardShape shape, IEnumerable<MediaItem> items)
    {
        var cards = items.Select(i => i.Kind == MediaItemKind.Episode
            ? new MediaCardViewModel(i, shape, shell, subtitle: Labels.SeriesAndCode(i), title: i.Name)
            : new MediaCardViewModel(i, shape, shell)).ToList();
        if (cards.Count > 0) Results.Add(new SearchGroup(title, shape, cards));
    }

    private void OnUi(Action action) => _ui.Run(action);
}
