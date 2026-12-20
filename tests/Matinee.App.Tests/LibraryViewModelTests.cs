using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class LibraryViewModelTests : IDisposable
{
    private static readonly MediaLibrary Movies = new("lib-movies", "Movies", LibraryKind.Movies);
    private readonly ShellFixture _f = new();
    private readonly List<LibraryQuery> _queries = [];

    public LibraryViewModelTests() =>
        _f.Server.LibraryPage = (_, query, start, count) =>
        {
            lock (_queries) _queries.Add(query);
            return Page("m", 30, start, count);
        };

    public void Dispose() => _f.Dispose();

    private static PagedResult<MediaItem> Page(string prefix, int total, int start, int count) =>
        new(Enumerable.Range(start, Math.Max(0, Math.Min(count, total - start)))
            .Select(i => new MediaItem($"{prefix}{i}", $"{prefix}{i}", MediaItemKind.Movie, null, null, null, null, null, null, false))
            .ToList(), total);

    private LibraryViewModel Create() => new(Movies, _f.Context, new ShellViewModel(_f.Context));

    private static async Task<LibraryViewModel> Loaded(LibraryViewModel vm)
    {
        vm.OnViewportWidthChanged(1000);
        await vm.OnNavigatedToAsync(CancellationToken.None);
        return vm;
    }

    private static IEnumerable<string> ShownIds(LibraryViewModel vm) =>
        vm.Rows.SelectMany(r => r.Slots).Select(s => s.Card?.Item.Id).OfType<string>();

    private static readonly MediaLibrary PlaylistsView = new("lib-playlists", "Playlists", LibraryKind.Playlists);

    [Fact]
    public void MoviesLibraryShowsFiltersAndEverySort()
    {
        var vm = Create();

        Assert.True(vm.ShowsFilters);
        Assert.Equal(LibraryViewModel.SortOptions, vm.SortChoices);
    }

    [Fact]
    public async Task PlaylistsLibraryHidesFiltersAndOffersNameAndDateAdded()
    {
        // A state remembered with filters on must not narrow the playlists down to nothing.
        await _f.Context.Grids.SaveQuery("lib-playlists", new LibraryQuery(LibrarySort.Runtime, true, true, true) { Genres = ["Drama"] });

        var vm = await Loaded(new LibraryViewModel(PlaylistsView, _f.Context, new ShellViewModel(_f.Context)));

        Assert.False(vm.ShowsFilters);
        Assert.Equal([LibrarySort.Name, LibrarySort.DateAdded], vm.SortChoices.Select(o => o.Sort));
        Assert.Equal(LibrarySort.Name, vm.Sort);
        var query = _queries[0];
        Assert.Equal((LibrarySort.Name, false, false, false), (query.Sort, query.Descending, query.UnwatchedOnly, query.FavoritesOnly));
        Assert.Empty(query.Genres);
    }

    [Fact]
    public void PlaylistsLibraryHasNoPlayAllAndItsOwnEmptyMessage()
    {
        var vm = new LibraryViewModel(PlaylistsView, _f.Context, new ShellViewModel(_f.Context));

        Assert.False(vm.CanPlayAll);
        Assert.Equal("No playlists yet.", vm.EmptyMessage);
    }

    [Fact]
    public async Task RestoresSavedQuery()
    {
        var saved = new LibraryQuery(LibrarySort.DateAdded, true, true, false);
        await _f.Context.Grids.SaveQuery("lib-movies", saved);

        var vm = await Loaded(Create());

        Assert.Equal((LibrarySort.DateAdded, true, true, false), (vm.Sort, vm.Descending, vm.UnwatchedOnly, vm.FavoritesOnly));
        Assert.Equal(saved, _queries[0]);
    }

    [Fact]
    public async Task ChangingSortReloadsAndSaves()
    {
        var vm = await Loaded(Create());

        vm.Sort = LibrarySort.Rating;
        await vm.CurrentLoad!;

        var expected = new LibraryQuery(LibrarySort.Rating, true, false, false);
        Assert.Equal(expected, _queries[^1]);
        Assert.Equal(expected, _f.Context.Grids.QueryFor("lib-movies"));
        Assert.Equal(30, ShownIds(vm).Count());
    }

    [Fact]
    public async Task SortChangeResetsDirection()
    {
        var vm = await Loaded(Create());

        vm.Sort = LibrarySort.Rating;
        Assert.True(vm.Descending);
        vm.Descending = false;
        vm.Sort = LibrarySort.Name;
        Assert.False(vm.Descending);
        vm.Descending = true;
        vm.Sort = LibrarySort.DateAdded;
        await vm.CurrentLoad!;

        Assert.True(vm.Descending);
        Assert.Equal(new LibraryQuery(LibrarySort.DateAdded, true, false, false), _queries[^1]);
    }

    [Fact]
    public async Task SlowOldPageNeverLandsInNewGrid()
    {
        var oldGate = new TaskCompletionSource();
        var calls = 0;
        _f.Server.BeforeCall = (member, _) =>
            member == "GetLibraryItemsAsync" && Interlocked.Increment(ref calls) == 1 ? oldGate.Task : Task.CompletedTask;
        _f.Server.LibraryPage = (_, query, start, count) =>
        {
            lock (_queries) _queries.Add(query);
            return query.Sort == LibrarySort.Rating ? Page("new", 5, start, count) : Page("old", 30, start, count);
        };
        var vm = Create();
        vm.OnViewportWidthChanged(1000);

        var first = vm.OnNavigatedToAsync(CancellationToken.None);
        vm.Sort = LibrarySort.Rating; // while the first page is still held
        await vm.CurrentLoad!;
        oldGate.SetResult();
        await first;

        Assert.Equal(["new0", "new1", "new2", "new3", "new4"], ShownIds(vm));
        Assert.Equal(5, vm.Items.Count);
    }

    [Fact]
    public async Task FilterEmptyMessage()
    {
        _f.Server.LibraryPage = (_, query, start, count) => query.UnwatchedOnly || query.FavoritesOnly
            ? new PagedResult<MediaItem>([], 0)
            : Page("m", 30, start, count);
        var vm = await Loaded(Create());
        Assert.Equal("This library is empty.", vm.EmptyMessage);

        vm.UnwatchedOnly = true;
        await vm.CurrentLoad!;
        Assert.True(vm.IsEmpty);
        Assert.Equal("Nothing unwatched here.", vm.EmptyMessage);

        vm.FavoritesOnly = true;
        await vm.CurrentLoad!;
        Assert.Equal("No unwatched favorites here.", vm.EmptyMessage);

        vm.UnwatchedOnly = false;
        await vm.CurrentLoad!;
        Assert.Equal("No favorites here.", vm.EmptyMessage);
    }

    [Fact]
    public async Task PlayedChangeDoesNotDropItemUnderUnwatchedFilter()
    {
        await _f.Context.Grids.SaveQuery("lib-movies", LibraryQuery.Default with { UnwatchedOnly = true });
        var vm = await Loaded(Create());
        var card = vm.Rows[0].Slots[0].Card!;

        await _f.Context.UserData.SetPlayedAsync(card.Item, true);

        Assert.Same(card, vm.Rows[0].Slots[0].Card);
        Assert.True(card.Played);
    }

    [Fact]
    public async Task SpinnerStaysWhileANewerSortLoads()
    {
        var vm = await Loaded(Create());
        var holds = new Queue<TaskCompletionSource>([new(), new()]);
        var held = new List<TaskCompletionSource>();
        _f.Server.BeforeCall = (name, _) =>
        {
            if (name != nameof(IMediaServer.GetLibraryItemsAsync) || holds.Count == 0) return Task.CompletedTask;
            var hold = holds.Dequeue();
            held.Add(hold);
            return hold.Task;
        };

        vm.Sort = LibrarySort.Rating; // held
        var first = vm.CurrentLoad!;
        vm.Sort = LibrarySort.Runtime; // held, and supersedes the first
        held[0].SetResult();
        await first;

        Assert.True(vm.IsLoading);
        held[1].SetResult();
        await vm.CurrentLoad!;
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task CardMadeAfterAChangeShowsIt()
    {
        var vm = await Loaded(Create()); // no slot has been asked for yet, so no card exists
        var item = vm.Items.Get(25)!;

        await _f.Context.UserData.SetFavoriteAsync(item, true);
        await _f.Context.UserData.SetPlayedAsync(item, true);

        var card = vm.SlotFor(25).Card!;
        Assert.True(card.IsFavorite);
        Assert.True(card.Played);
    }

    [Fact]
    public async Task NewQueryForgetsOlderChanges()
    {
        var vm = await Loaded(Create());
        await _f.Context.UserData.SetFavoriteAsync(vm.Items.Get(25)!, true);

        vm.Sort = LibrarySort.Rating; // the server's answer is fresh again (the fake still says not favorite)
        await vm.CurrentLoad!;

        Assert.False(vm.SlotFor(25).Card!.IsFavorite);
    }

    [Fact]
    public async Task SelectedSortOptionFollowsSort()
    {
        var vm = await Loaded(Create());

        vm.SelectedSortOption = LibraryViewModel.SortOptions.Single(o => o.Sort == LibrarySort.Runtime);
        Assert.Equal(LibrarySort.Runtime, vm.Sort);

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Sort = LibrarySort.Name;
        Assert.Equal("Name", vm.SelectedSortOption.Label);
        Assert.Contains(nameof(LibraryViewModel.SelectedSortOption), raised);
    }

    [Fact]
    public async Task RetryRestoresTheScrollPosition()
    {
        var vm = await Loaded(Create());
        var restored = new List<double>();
        vm.RestoreScroll += restored.Add;

        vm.ScrollOffset = 1234;
        await vm.RetryCommand.ExecuteAsync(null);

        Assert.Equal([1234], restored);
    }

    private static readonly LibraryFilterOptions Options = new(["Action", "Drama"], ["PG", "R"], [2021, 2019, 1994]);

    [Fact]
    public async Task FilterChoicesComeFromTheServerForThisLibrary()
    {
        _f.Server.FilterOptions = _ => Options;

        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;

        Assert.Contains("GetFilterOptionsAsync(lib-movies, Movies)", _f.Server.Calls);
        Assert.Equal(["Action", "Drama"], vm.GenreChoices.Select(c => c.Label));
        Assert.Equal(["PG", "R"], vm.RatingChoices.Select(c => c.Label));
        Assert.Equal(["Any year", "2020s", "2021", "2010s", "2019", "1990s", "1994"], vm.YearChoices.Select(c => c.Label));
        Assert.Null(vm.SelectedYearChoice!.Range);
    }

    [Fact]
    public async Task CheckingAGenreReloadsFilteredAndSaves()
    {
        _f.Server.FilterOptions = _ => Options;
        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;

        vm.GenreChoices[1].IsChecked = true;
        await vm.CurrentLoad!;
        vm.RatingChoices[0].IsChecked = true;
        await vm.CurrentLoad!;
        vm.SelectedYearChoice = vm.YearChoices.Single(c => c.Label == "1990s");
        await vm.CurrentLoad!;

        var expected = LibraryQuery.Default with { Genres = ["Drama"], OfficialRatings = ["PG"], Years = YearRange.Decade(1990) };
        Assert.Equal(expected, _queries[^1]);
        Assert.Equal(expected, _f.Context.Grids.QueryFor("lib-movies"));
        Assert.Equal(3, vm.FilterCount);
        Assert.True(vm.HasFilters);
    }

    [Fact]
    public async Task SavedFiltersShowCheckedEvenWhenTheServerNoLongerHasThem()
    {
        _f.Server.FilterOptions = _ => Options;
        await _f.Context.Grids.SaveQuery("lib-movies", LibraryQuery.Default with { Genres = ["Drama", "Western"], Years = YearRange.Single(1994) });

        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;

        Assert.Equal(["Western", "Action", "Drama"], vm.GenreChoices.Select(c => c.Label));
        Assert.Equal([true, false, true], vm.GenreChoices.Select(c => c.IsChecked));
        Assert.Equal("1994", vm.SelectedYearChoice!.Label);
        Assert.Equal(LibraryQuery.Default with { Genres = ["Drama", "Western"], Years = YearRange.Single(1994) }, _queries[0]);
    }

    private static readonly LibraryFilterOptions CountryRatings = new([], ["PG-13", "R", "US-PG-13"], []);

    [Fact]
    public async Task CountryVariantsOfARatingAreOneChoice()
    {
        _f.Server.FilterOptions = _ => CountryRatings;
        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;
        Assert.Equal(["PG-13", "R"], vm.RatingChoices.Select(c => c.Label));

        vm.RatingChoices[0].IsChecked = true;
        await vm.CurrentLoad!;
        Assert.Equal(["PG-13", "US-PG-13"], _queries[^1].OfficialRatings);
        Assert.Equal(["PG-13", "US-PG-13"], _f.Context.Grids.QueryFor("lib-movies").OfficialRatings);
        Assert.Equal(1, vm.FilterCount);

        vm.RatingChoices[0].IsChecked = false;
        await vm.CurrentLoad!;
        Assert.Empty(_queries[^1].OfficialRatings);
    }

    [Theory]
    [InlineData("PG-13")]
    [InlineData("US-PG-13")]
    public async Task ASavedVariantChecksItsChoiceAndBringsInTheRest(string saved)
    {
        _f.Server.FilterOptions = _ => CountryRatings;
        await _f.Context.Grids.SaveQuery("lib-movies", LibraryQuery.Default with { OfficialRatings = [saved] });

        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;
        await vm.CurrentLoad!;

        Assert.Equal(["PG-13", "R"], vm.RatingChoices.Select(c => c.Label));
        Assert.Equal([true, false], vm.RatingChoices.Select(c => c.IsChecked));
        Assert.Equal(["PG-13", "US-PG-13"], _queries[^1].OfficialRatings.Order());
    }

    [Fact]
    public async Task ClearFiltersKeepsSortAndToggles()
    {
        _f.Server.FilterOptions = _ => Options;
        await _f.Context.Grids.SaveQuery("lib-movies",
            new LibraryQuery(LibrarySort.Rating, true, true, false) { Genres = ["Drama"], OfficialRatings = ["R"], Years = YearRange.Decade(2010) });
        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;

        vm.ClearFiltersCommand.Execute(null);
        await vm.CurrentLoad!;

        Assert.Equal(new LibraryQuery(LibrarySort.Rating, true, true, false), _queries[^1]);
        Assert.All(vm.GenreChoices.Concat(vm.RatingChoices), c => Assert.False(c.IsChecked));
        Assert.Null(vm.SelectedYearChoice!.Range);
        Assert.False(vm.HasFilters);
        Assert.Equal(2, _queries.Count); // one reload for the whole clear
    }

    [Fact]
    public async Task FilteredEmptyMessage()
    {
        _f.Server.LibraryPage = (_, query, start, count) => query.HasFilters ? new([], 0) : Page("m", 30, start, count);
        _f.Server.FilterOptions = _ => Options;
        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;

        vm.GenreChoices[0].IsChecked = true;
        await vm.CurrentLoad!;

        Assert.True(vm.IsEmpty);
        Assert.Equal("Nothing matches these filters.", vm.EmptyMessage);
    }

    [Fact]
    public async Task FailedFilterChoicesDontFailThePageAndRetryOnOpen()
    {
        _f.Server.Throws["GetFilterOptionsAsync"] = new HttpRequestException("down");
        var vm = await Loaded(Create());
        await vm.PendingFilterOptions!;

        Assert.Null(vm.ErrorMessage);
        Assert.Empty(vm.GenreChoices);

        _f.Server.Throws.Remove("GetFilterOptionsAsync");
        _f.Server.FilterOptions = _ => Options;
        await vm.LoadFilterOptionsAsync();

        Assert.Equal(2, vm.GenreChoices.Count);
        await vm.LoadFilterOptionsAsync(); // already loaded: no second call
        Assert.Equal(2, _f.Server.Calls.Count(c => c.StartsWith("GetFilterOptionsAsync", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task JumpBarShowsOnlyForNameSort()
    {
        var vm = await Loaded(Create());
        Assert.True(vm.ShowsJumpBar);
        Assert.Equal(27, LibraryViewModel.Letters.Count);
        Assert.Equal("#", LibraryViewModel.Letters[0]);

        vm.Sort = LibrarySort.Rating;
        await vm.CurrentLoad!;
        Assert.False(vm.ShowsJumpBar);
    }

    [Fact]
    public async Task JumpCountsItemsBeforeTheLetterWithTheSameFilters()
    {
        _f.Server.LibraryPage = (_, query, start, count) =>
        {
            lock (_queries) _queries.Add(query);
            return query.NameLessThan == "m" ? new PagedResult<MediaItem>(Page("m", 1, 0, 1).Items, 12) : Page("m", 30, start, count);
        };
        await _f.Context.Grids.SaveQuery("lib-movies", LibraryQuery.Default with { UnwatchedOnly = true });
        var vm = await Loaded(Create());
        var jumps = new List<int>();
        vm.ScrollToIndex += jumps.Add;

        await vm.JumpToCommand.ExecuteAsync("M");

        Assert.Equal([12], jumps);
        Assert.Equal(LibraryQuery.Default with { UnwatchedOnly = true, NameLessThan = "m" }, _queries[^1]);
        Assert.Equal(LibraryQuery.Default with { UnwatchedOnly = true }, _f.Context.Grids.QueryFor("lib-movies"));
    }

    [Fact]
    public async Task JumpToHashIsTheTopWithoutAsking()
    {
        var vm = await Loaded(Create());
        var jumps = new List<int>();
        vm.ScrollToIndex += jumps.Add;
        var before = _queries.Count;

        await vm.JumpToCommand.ExecuteAsync("#");

        Assert.Equal([0], jumps);
        Assert.Equal(before, _queries.Count);
    }

    [Fact]
    public async Task DescendingJumpCountsFromTheEnd()
    {
        _f.Server.LibraryPage = (_, query, start, count) => query.NameLessThan switch
        {
            "n" => new PagedResult<MediaItem>(Page("m", 1, 0, 1).Items, 20), // 20 items before "n": 10 after it come first
            "a" => new PagedResult<MediaItem>(Page("m", 1, 0, 1).Items, 3),
            _ => Page("m", 30, start, count),
        };
        await _f.Context.Grids.SaveQuery("lib-movies", LibraryQuery.Default with { Descending = true });
        var vm = await Loaded(Create());
        var jumps = new List<int>();
        vm.ScrollToIndex += jumps.Add;

        await vm.JumpToCommand.ExecuteAsync("M");
        await vm.JumpToCommand.ExecuteAsync("#");

        Assert.Equal([10, 27], jumps);
    }

    [Fact]
    public async Task FailedJumpDoesNothing()
    {
        var vm = await Loaded(Create());
        var jumps = new List<int>();
        vm.ScrollToIndex += jumps.Add;
        _f.Server.Throws["GetLibraryItemsAsync"] = new HttpRequestException("down");

        await vm.JumpToCommand.ExecuteAsync("Q");

        Assert.Empty(jumps);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task GenreGridAsksEveryLibraryForThatGenreWithTheRememberedSort()
    {
        var queries = new List<LibraryQuery>();
        _f.Server.ItemsPage = (query, start, count) =>
        {
            lock (queries) queries.Add(query);
            return Page("g", 4, start, count);
        };
        await _f.Context.Grids.SaveQuery(LibraryViewModel.GenreStateKey,
            new LibraryQuery(LibrarySort.Rating, true, false, false) { Genres = ["Comedy"], Years = YearRange.Decade(1990) });
        var shell = new ShellViewModel(_f.Context);

        shell.OpenGenre("Drama");
        var vm = Assert.IsType<LibraryViewModel>(shell.Pages.Current);
        await Loaded(vm);
        await vm.PendingFilterOptions!;

        Assert.Equal("Drama", vm.Title);
        Assert.Equal(new LibraryQuery(LibrarySort.Rating, true, false, false) { Genres = ["Drama"], Years = YearRange.Decade(1990) }, queries[0]);
        Assert.Contains("GetFilterOptionsAsync(, )", _f.Server.Calls);
        Assert.Equal(4, vm.Items.Count);
    }

    [Fact]
    public async Task NewQueryStartsAtTheTop()
    {
        var vm = await Loaded(Create());
        var restored = new List<double>();
        vm.RestoreScroll += restored.Add;

        vm.ScrollOffset = 1234;
        vm.Sort = LibrarySort.Rating;
        await vm.CurrentLoad!;

        Assert.Empty(restored);
    }
}
