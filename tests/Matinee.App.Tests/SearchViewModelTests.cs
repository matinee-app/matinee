using Matinee.App.Features.Search;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class SearchViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly FakeTimeProvider _time = new();

    public void Dispose() => _f.Dispose();

    private ShellViewModel? _shell;

    private SearchViewModel Create() => new(_f.Context with { Time = _time }, _shell = new ShellViewModel(_f.Context));

    private int Searches => _f.Server.Calls.Count(c => c.StartsWith("Search", StringComparison.Ordinal));

    private static Person Person(string name) => new("p-" + name, name, PersonKind.Actor, null, null);

    private static string[] AllKinds(string query) =>
    [
        $"SearchAsync({query}, Movie, 24)", $"SearchAsync({query}, Series, 24)", $"SearchAsync({query}, Episode, 24)",
        $"SearchAsync({query}, Collection, 24)", $"SearchPeopleAsync({query}, 24)",
    ];

    private async Task Settle(SearchViewModel vm)
    {
        _time.Advance(SearchViewModel.Debounce);
        await vm.SearchSettled();
    }

    [Fact]
    public async Task SearchWaits300msAfterLastKeystroke()
    {
        _f.Server.Search = _ => [ShellFixture.Item("movie-1")];
        var vm = Create();

        vm.Query = "bl";
        vm.Query = "bla";
        vm.Query = "blade";
        _time.Advance(TimeSpan.FromMilliseconds(299));
        await vm.SearchSettled();
        Assert.Equal(0, Searches);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await vm.SearchSettled();
        Assert.Equal(AllKinds("blade").Order(), _f.Server.Calls.Order());
        Assert.False(vm.IsSearching);
    }

    /// <summary>A search's token is linked to the page's: undisposed, each one stays registered until the page closes.</summary>
    [Fact]
    public async Task AReplacedSearchLetsGoOfItsToken()
    {
        CancellationToken first = default;
        _f.Server.BeforeCall = (_, ct) =>
        {
            if (first == default) first = ct;
            return Task.CompletedTask;
        };
        var vm = Create();
        vm.Query = "first";
        await Settle(vm);

        vm.Query = "second";
        await Settle(vm);

        Assert.True(first.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => first.WaitHandle);
    }

    [Fact]
    public async Task NewKeystrokeCancelsPendingSearch()
    {
        var gate = new TaskCompletionSource();
        _f.Server.Search = q => [ShellFixture.Item(q)];
        _f.Server.BeforeCall = async (_, ct) => await gate.Task.WaitAsync(ct);
        var vm = Create();

        vm.Query = "first";
        _time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.True(vm.IsSearching);
        vm.Query = "second";
        _time.Advance(TimeSpan.FromMilliseconds(300));
        gate.SetResult();
        await vm.SearchSettled();

        var group = Assert.Single(vm.Results);
        Assert.Equal(["second"], group.Items.Select(c => c.Item.Id));
    }

    [Fact]
    public async Task NewKeystrokeCancelsAllKindsInFlight()
    {
        var gate = new TaskCompletionSource();
        _f.Server.Search = q => [ShellFixture.Item(q + "-movie"), ShellFixture.Item(q + "-show", MediaItemKind.Series)];
        _f.Server.SearchPeople = q => [Person(q + "-person")];
        _f.Server.BeforeCall = async (_, ct) => await gate.Task.WaitAsync(ct);
        var vm = Create();

        vm.Query = "first";
        _time.Advance(SearchViewModel.Debounce);
        vm.Query = "second";
        _time.Advance(SearchViewModel.Debounce);
        gate.SetResult();
        await vm.SearchSettled();

        Assert.Equal(["Movies", "Shows", "People"], vm.Results.Select(g => g.Title));
        Assert.All(vm.Results.SelectMany(g => g.Items), c => Assert.StartsWith("second", c.Item.Id));
        Assert.Equal(["second-person"], vm.Results[2].People.Select(p => p.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("  a  ")]
    public async Task ShortQueryDoesNotSearch(string query)
    {
        var vm = Create();

        vm.Query = query;
        _time.Advance(TimeSpan.FromSeconds(1));
        await vm.SearchSettled();

        Assert.Equal(0, Searches);
        Assert.False(vm.NoResults);
    }

    [Fact]
    public async Task ResultsGroupedByKind()
    {
        _f.Server.Search = _ =>
        [
            ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s"),
            ShellFixture.Item("movie-1"),
            new MediaItem("series-1", "Show", MediaItemKind.Series, null, null, null, null, null, null, false),
            ShellFixture.Item("movie-2"),
            ShellFixture.Item("set-1", MediaItemKind.Collection),
        ];
        _f.Server.SearchPeople = _ => [Person("Lights Person")];
        var vm = Create();

        vm.Query = "lights";
        _time.Advance(TimeSpan.FromMilliseconds(300));
        await vm.SearchSettled();

        Assert.Equal(["Movies", "Shows", "Episodes", "Collections", "People"], vm.Results.Select(g => g.Title));
        Assert.Equal(["set-1"], vm.Results[3].Items.Select(c => c.Item.Id));
        Assert.True(vm.Results[3].IsPoster);
        Assert.True(vm.Results[4].IsPeople);
        Assert.False(vm.Results[0].IsPeople);
        Assert.Equal(["Lights Person"], vm.Results[4].People.Select(p => p.Name));
        Assert.Equal(["movie-1", "movie-2"], vm.Results[0].Items.Select(c => c.Item.Id));
        Assert.True(vm.Results[0].IsPoster);
        Assert.False(vm.Results[2].IsPoster);
    }

    [Fact]
    public async Task EpisodeResultsShowEpisodeNameAndWhereItIs()
    {
        _f.Server.Search = _ =>
        [
            new MediaItem("ep-1", "The Lighthouse", MediaItemKind.Episode, "s", "Northern Lights", 2, 5, TimeSpan.FromMinutes(44), null, false),
            new MediaItem("ep-2", "Untitled", MediaItemKind.Episode, "s", "Northern Lights", null, null, null, null, false),
        ];
        var vm = Create();

        vm.Query = "lighthouse";
        _time.Advance(TimeSpan.FromMilliseconds(300));
        await vm.SearchSettled();

        var episodes = Assert.Single(vm.Results).Items;
        Assert.Equal(("The Lighthouse", "Northern Lights · S2 E5"), (episodes[0].Title, episodes[0].Subtitle));
        Assert.Equal(("Untitled", "Northern Lights"), (episodes[1].Title, episodes[1].Subtitle));
    }

    [Fact]
    public async Task EmptyKindsHaveNoGroup()
    {
        _f.Server.Search = _ => [ShellFixture.Item("movie-1")];
        var vm = Create();

        vm.Query = "dune";
        await Settle(vm);

        Assert.Equal(["Movies"], vm.Results.Select(g => g.Title));
    }

    [Fact]
    public async Task PersonCardOpensPersonPage()
    {
        _f.Server.SearchPeople = _ => [Person("Tom Hanks")];
        var vm = Create();
        vm.Query = "tom";
        await Settle(vm);

        Assert.Single(vm.Results).People[0].OpenCommand.Execute(null);

        Assert.IsType<Features.Library.LibraryViewModel>(_shell!.Pages.Current);
    }

    [Fact]
    public async Task NoResultsFlag()
    {
        var vm = Create();

        vm.Query = "zzz";
        _time.Advance(TimeSpan.FromMilliseconds(300));
        await vm.SearchSettled();

        Assert.True(vm.NoResults);
        Assert.Empty(vm.Results);
    }

    [Fact]
    public async Task UnreachableShowsMessage()
    {
        _f.Server.Throws["SearchAsync"] = new HttpRequestException("down");
        var vm = Create();
        await Pick(vm, SearchFilter.Movies);

        vm.Query = "blade";
        _time.Advance(TimeSpan.FromMilliseconds(300));
        await vm.SearchSettled();

        Assert.Equal("Can't reach Pi.", vm.ErrorMessage);
        Assert.False(vm.NoResults);
    }

    [Fact]
    public async Task OneFailedKindKeepsTheOthers()
    {
        _f.Server.Search = _ => [ShellFixture.Item("movie-1")];
        _f.Server.Throws["SearchPeopleAsync"] = new HttpRequestException("down");
        var vm = Create();

        vm.Query = "dune";
        await Settle(vm);

        Assert.Equal(["Movies"], vm.Results.Select(g => g.Title));
        Assert.True(vm.SomeFailed);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsSearching);
    }

    [Fact]
    public async Task OneFailedKindAndNothingElseIsNotNothingFound()
    {
        _f.Server.Throws["SearchPeopleAsync"] = new HttpRequestException("down");
        var vm = Create();

        vm.Query = "dune";
        await Settle(vm);

        Assert.Empty(vm.Results);
        Assert.True(vm.SomeFailed);
        Assert.False(vm.NoResults);
    }

    [Fact]
    public async Task NextSearchClearsSomeFailed()
    {
        _f.Server.Throws["SearchPeopleAsync"] = new HttpRequestException("down");
        var vm = Create();
        vm.Query = "dune";
        await Settle(vm);

        _f.Server.Throws.Clear();
        vm.Query = "alien";
        await Settle(vm);

        Assert.False(vm.SomeFailed);
    }

    [Fact]
    public async Task ClearingTheBoxClearsSomeFailed()
    {
        _f.Server.Throws["SearchPeopleAsync"] = new HttpRequestException("down");
        var vm = Create();
        vm.Query = "dune";
        await Settle(vm);

        vm.Query = "";

        Assert.False(vm.SomeFailed);
    }

    [Fact]
    public async Task EveryKindFailedShowsTheMessage()
    {
        _f.Server.Throws["SearchAsync"] = new HttpRequestException("down");
        _f.Server.Throws["SearchPeopleAsync"] = new HttpRequestException("down");
        var vm = Create();

        vm.Query = "dune";
        await Settle(vm);

        Assert.Equal("Can't reach Pi.", vm.ErrorMessage);
        Assert.False(vm.SomeFailed);
    }

    private sealed class QueueContext : SynchronizationContext
    {
        private readonly Queue<Action> _queued = [];
        public override void Post(SendOrPostCallback d, object? state) { lock (_queued) _queued.Enqueue(() => d(state)); }

        public void RunAll()
        {
            while (true)
            {
                Action next;
                lock (_queued) { if (!_queued.TryDequeue(out next!)) return; }
                next();
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("dunes")]
    public void ChangingTheBoxAsTheDebouncedSearchStartsEndsSearching(string next)
    {
        var previous = SynchronizationContext.Current;
        var ui = new QueueContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            var gate = new TaskCompletionSource();
            _f.Server.BeforeCall = async (_, ct) => await gate.Task.WaitAsync(ct);
            var vm = Create();
            vm.Query = "dune";
            var tick = new Thread(() => _time.Advance(SearchViewModel.Debounce)); // the tick fires off the UI thread: its search is posted
            tick.Start();
            tick.Join();

            vm.Query = next; // before the posted search runs
            ui.RunAll();

            Assert.False(vm.IsSearching);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static SearchChip Chip(SearchViewModel vm, SearchFilter filter) => vm.Chips.Single(c => c.Filter == filter);

    private static async Task Pick(SearchViewModel vm, SearchFilter filter)
    {
        Chip(vm, filter).SelectCommand.Execute(null);
        await vm.SearchSettled();
    }

    [Fact]
    public void StartsAtAll()
    {
        var vm = Create();

        Assert.Equal(SearchFilter.All, vm.Filter);
        Assert.Equal(["All", "Movies", "Shows", "Episodes", "People", "Collections"], vm.Chips.Select(c => c.Label));
        Assert.Equal([SearchFilter.All], vm.Chips.Where(c => c.IsSelected).Select(c => c.Filter));
    }

    [Theory]
    [InlineData(SearchFilter.Movies, "SearchAsync(dune, Movie, 100)", "Movies")]
    [InlineData(SearchFilter.Shows, "SearchAsync(dune, Series, 100)", "Shows")]
    [InlineData(SearchFilter.Episodes, "SearchAsync(dune, Episode, 100)", "Episodes")]
    [InlineData(SearchFilter.Collections, "SearchAsync(dune, Collection, 100)", "Collections")]
    [InlineData(SearchFilter.People, "SearchPeopleAsync(dune, 100)", "People")]
    public async Task SingleChipAsksForOneKindWithBigCap(SearchFilter filter, string call, string group)
    {
        _f.Server.Search = _ =>
        [
            ShellFixture.Item("m"), ShellFixture.Item("s", MediaItemKind.Series), ShellFixture.Item("e", MediaItemKind.Episode, seriesId: "s"),
            ShellFixture.Item("c", MediaItemKind.Collection),
        ];
        _f.Server.SearchPeople = _ => [Person("Dune Person")];
        var vm = Create();
        vm.Query = "dune";
        await Settle(vm);
        var before = _f.Server.Calls.Count;

        await Pick(vm, filter);

        Assert.Equal([call], _f.Server.Calls.Skip(before));
        Assert.Equal([group], vm.Results.Select(g => g.Title));
        Assert.Equal([filter], vm.Chips.Where(c => c.IsSelected).Select(c => c.Filter));
    }

    [Fact]
    public async Task BackToAllSearchesEveryKind()
    {
        var vm = Create();
        vm.Query = "dune";
        await Settle(vm);
        await Pick(vm, SearchFilter.Movies);
        var before = _f.Server.Calls.Count;

        await Pick(vm, SearchFilter.All);

        Assert.Equal(AllKinds("dune").Order(), _f.Server.Calls.Skip(before).Order());
    }

    [Fact]
    public async Task ChipChangeDuringDebounceSearchesOnce()
    {
        var vm = Create();
        vm.Query = "dune";
        _time.Advance(TimeSpan.FromMilliseconds(100));

        await Pick(vm, SearchFilter.Shows);
        _time.Advance(TimeSpan.FromSeconds(1));
        await vm.SearchSettled();

        Assert.Equal(["SearchAsync(dune, Series, 100)"], _f.Server.Calls);
    }

    [Fact]
    public async Task TypingWithAChipSearchesThatKind()
    {
        var vm = Create();
        await Pick(vm, SearchFilter.Movies);

        vm.Query = "dune";
        await Settle(vm);

        Assert.Equal(["SearchAsync(dune, Movie, 100)"], _f.Server.Calls);
    }

    [Fact]
    public async Task ChipWithShortQueryDoesNotSearch()
    {
        var vm = Create();

        await Pick(vm, SearchFilter.Movies);

        Assert.Equal(0, Searches);
        Assert.Equal(SearchFilter.Movies, vm.Filter);
    }

    [Fact]
    public async Task NothingFoundForChip()
    {
        _f.Server.Search = _ => [ShellFixture.Item("s", MediaItemKind.Series)];
        var vm = Create();
        vm.Query = "dune";
        await Settle(vm);

        await Pick(vm, SearchFilter.Movies);

        Assert.True(vm.NoResults);
        Assert.Empty(vm.Results);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("a", false)]
    [InlineData(" a ", false)]
    [InlineData("ab", true)]
    public void ShowChipsFollowsQueryLength(string query, bool shown)
    {
        var vm = Create();

        vm.Query = query;

        Assert.Equal(shown, vm.ShowChips);
    }

    private RecentSearchStore Recent => _f.Context.RecentSearches!;

    [Fact]
    public void RecentSearchesShownWhenBoxEmpty()
    {
        Recent.Add("dune");
        Recent.Add("alien");
        var vm = Create();

        Assert.Equal(["alien", "dune"], vm.RecentSearches.Select(r => r.Text));
        Assert.True(vm.ShowRecent);
        vm.Query = "ab";
        Assert.False(vm.ShowRecent);
        vm.Query = "a";
        Assert.True(vm.ShowRecent);
    }

    [Fact]
    public void NoRecentSearchesNothingShown()
    {
        var vm = Create();

        Assert.Empty(vm.RecentSearches);
        Assert.False(vm.ShowRecent);
    }

    [Fact]
    public async Task OpeningACardSavesTheQuery()
    {
        _f.Server.Search = _ => [ShellFixture.Item("movie-1")];
        var vm = Create();
        vm.Query = "  Dune ";
        await Settle(vm);

        vm.Results[0].Items[0].OpenCommand.Execute(null);

        Assert.Equal(["Dune"], Recent.Load());
        Assert.Equal(["Dune"], vm.RecentSearches.Select(r => r.Text));
        Assert.IsType<Features.Details.DetailsViewModel>(_shell!.Pages.Current);
    }

    [Fact]
    public async Task OpeningAPersonSavesTheQuery()
    {
        _f.Server.SearchPeople = _ => [Person("Tom Hanks")];
        var vm = Create();
        vm.Query = "tom";
        await Settle(vm);

        vm.Results[0].People[0].OpenCommand.Execute(null);

        Assert.Equal(["tom"], Recent.Load());
    }

    [Fact]
    public async Task OpenSavesTheQueryTheResultsCameFrom()
    {
        _f.Server.Search = _ => [ShellFixture.Item("movie-1")];
        var vm = Create();
        vm.Query = "dune";
        await Settle(vm);
        vm.Query = "dunk"; // its search is still waiting for the debounce

        vm.Results[0].Items[0].OpenCommand.Execute(null);

        Assert.Equal(["dune"], Recent.Load());
    }

    [Fact]
    public async Task RunRecentSearchesAtOnce()
    {
        Recent.Add("alien");
        var vm = Create();

        vm.RecentSearches[0].RunCommand.Execute(null);
        await vm.SearchSettled();

        Assert.Equal("alien", vm.Query);
        Assert.Equal(AllKinds("alien").Order(), _f.Server.Calls.Order());
        _time.Advance(TimeSpan.FromSeconds(1));
        await vm.SearchSettled();
        Assert.Equal(5, Searches); // not again when the debounce would have run
    }

    [Fact]
    public void RemoveAndClear()
    {
        Recent.Add("dune");
        Recent.Add("alien");
        Recent.Add("heat");
        var vm = Create();

        vm.RecentSearches[1].RemoveCommand.Execute(null);
        Assert.Equal(["heat", "dune"], vm.RecentSearches.Select(r => r.Text));
        Assert.Equal(["heat", "dune"], Recent.Load());

        vm.ClearRecentCommand.Execute(null);
        Assert.Empty(vm.RecentSearches);
        Assert.Empty(Recent.Load());
        Assert.False(vm.ShowRecent);
    }

    [Fact]
    public async Task NoStoreNoRecents()
    {
        _f.Server.Search = _ => [ShellFixture.Item("movie-1")];
        var shell = new ShellViewModel(_f.Context);
        var vm = new SearchViewModel(_f.Context with { Time = _time, RecentSearches = null }, shell);
        vm.Query = "dune";
        await Settle(vm);

        vm.Results[0].Items[0].OpenCommand.Execute(null);

        Assert.Empty(vm.RecentSearches);
        Assert.IsType<Features.Details.DetailsViewModel>(shell.Pages.Current);
    }
}
