using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class GridStateStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "grid-state.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static readonly LibraryQuery Query = new(LibrarySort.DateAdded, true, true, false);

    [Fact]
    public void MissingFileGivesTheDefault()
    {
        var store = new GridStateStore(_dir);

                Assert.Equal(LibraryQuery.Default, store.QueryFor("lib-1"));
    }

    [Fact]
    public async Task QueryRoundTripsPerKey()
    {
        await new GridStateStore(_dir).SaveQuery("lib-1", Query);

        var store = new GridStateStore(_dir);
        Assert.Equal(Query, store.QueryFor("lib-1"));
        Assert.Equal(LibraryQuery.Default, store.QueryFor("lib-2"));
    }

    [Fact]
    public async Task FiltersRoundTripButNotTheJumpCount()
    {
        var query = Query with
        {
            Genres = ["Drama", "Sci-Fi & Fantasy"], OfficialRatings = ["PG-13"], Years = YearRange.Decade(1990), NameLessThan = "m",
        };
        await new GridStateStore(_dir).SaveQuery("lib-1", query);

        Assert.Equal(query with { NameLessThan = null }, new GridStateStore(_dir).QueryFor("lib-1"));
    }

    [Fact]
    public void FileWithoutFiltersReadsAsNoFilters()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{"y":{"Sort":"Rating","Descending":true,"UnwatchedOnly":true,"FavoritesOnly":false}}""");

        Assert.Equal(new LibraryQuery(LibrarySort.Rating, true, true, false), new GridStateStore(_dir).QueryFor("y"));
    }

    [Fact]
    public void HalfAYearRangeIsDropped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{"y":{"Sort":"Name","Descending":false,"UnwatchedOnly":false,"FavoritesOnly":false,"YearFrom":1990,"Genres":["Drama",null]}}""");

        Assert.Equal(LibraryQuery.Default with { Genres = ["Drama"] }, new GridStateStore(_dir).QueryFor("y"));
    }

    [Fact]
    public void NullQueryEntryIsSkipped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{"x":null,"y":{"Sort":"Rating","Descending":true,"UnwatchedOnly":false,"FavoritesOnly":false}}""");
        var store = new GridStateStore(_dir);

        Assert.Equal(LibraryQuery.Default, store.QueryFor("x"));
        Assert.Equal(LibrarySort.Rating, store.QueryFor("y").Sort);
    }

    [Fact]
    public void CorruptFileGivesTheDefault()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");

        Assert.Equal(LibraryQuery.Default, new GridStateStore(_dir).QueryFor("lib-1"));
    }

    [Fact]
    public void UnknownSortValueFallsBackToDefault()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{"lib-1":{"Sort":"Banana","Descending":true,"UnwatchedOnly":true,"FavoritesOnly":false}}""");

        Assert.Equal(LibraryQuery.Default with { Descending = true, UnwatchedOnly = true }, new GridStateStore(_dir).QueryFor("lib-1"));
    }

    [Fact]
    public async Task QueuedSaveIsVisibleAtOnceAndOnDisk()
    {
        var store = new GridStateStore(_dir);
        var saved = store.SaveQuery("lib-1", Query);

        Assert.Equal(Query, store.QueryFor("lib-1"));
        await saved;
        Assert.Equal(Query, new GridStateStore(_dir).QueryFor("lib-1"));
    }

    [Fact]
    public async Task LastOfManyQueuedSavesWins()
    {
        var store = new GridStateStore(_dir);
        Task last = Task.CompletedTask;
        foreach (var sort in Enum.GetValues<LibrarySort>()) last = store.SaveQuery("lib-1", Query with { Sort = sort });
        await last;

        Assert.Equal(Enum.GetValues<LibrarySort>()[^1], new GridStateStore(_dir).QueryFor("lib-1").Sort);
        Assert.Equal(Enum.GetValues<LibrarySort>()[^1], store.QueryFor("lib-1").Sort);
    }

    [Fact]
    public async Task FailedWriteKeepsTheChoiceForTheSession()
    {
        Directory.CreateDirectory(FilePath); // a folder where the file should be: every write fails
        var store = new GridStateStore(_dir);

        await store.SaveQuery("lib-1", Query);

        Assert.Equal(Query, store.QueryFor("lib-1"));
    }

    [Fact]
    public async Task FastToggleNeverShowsTheMiddleChoice()
    {
        var store = new GridStateStore(_dir);
        var writes = 0;
        using var third = new ManualResetEventSlim();
        store.BeforeQueryWrite = () =>
        {
            if (Interlocked.Increment(ref writes) == 3) third.Wait(TimeSpan.FromSeconds(10));
        };
        var on = Query with { UnwatchedOnly = true };
        var off = Query with { UnwatchedOnly = false };

        _ = store.SaveQuery("lib-1", on);
        var second = store.SaveQuery("lib-1", off);
        var last = store.SaveQuery("lib-1", on);
        await second; // "off" is on disk; the last "on" is still waiting to be written

        Assert.Equal(on, store.QueryFor("lib-1"));
        third.Set();
        await last;
        Assert.Equal(on, store.QueryFor("lib-1"));
    }

    [Fact]
    public async Task MemberKeyStartsFromItsFamilysEntry()
    {
        await new GridStateStore(_dir).SaveQuery("person", Query); // the one entry every person's page used to share

        var store = new GridStateStore(_dir);
        Assert.Equal(Query, store.QueryFor("person:p-1"));
        Assert.Equal(LibraryQuery.Default, store.QueryFor("genre:p-1"));
    }

    [Fact]
    public async Task MemberKeysAreSavedApart()
    {
        var store = new GridStateStore(_dir);
        await store.SaveQuery("person", Query);
        await store.SaveQuery("person:p-1", Query with { Sort = LibrarySort.Runtime });

        var reread = new GridStateStore(_dir);
        Assert.Equal(LibrarySort.Runtime, reread.QueryFor("person:p-1").Sort);
        Assert.Equal(Query, reread.QueryFor("person:p-2"));
        Assert.Equal(Query, reread.QueryFor("person"));
    }

    [Fact]
    public async Task OnlyTheLatestSavedMembersOfAFamilyAreKept()
    {
        var store = new GridStateStore(_dir) { MembersKept = 2 };
        await store.SaveQuery("lib-1", Query);
        await store.SaveQuery("person:a", Query with { Sort = LibrarySort.Runtime });
        await store.SaveQuery("person:b", Query with { Sort = LibrarySort.Runtime });
        await store.SaveQuery("person:a", Query with { Sort = LibrarySort.Rating }); // a is the latest again
        await store.SaveQuery("person:c", Query with { Sort = LibrarySort.Runtime });

        var reread = new GridStateStore(_dir);
        Assert.Equal(LibrarySort.Rating, reread.QueryFor("person:a").Sort);
        Assert.Equal(LibrarySort.Runtime, reread.QueryFor("person:c").Sort);
        Assert.Equal(LibraryQuery.Default, reread.QueryFor("person:b")); // dropped: back to the family's (none saved)
        Assert.Equal(Query, reread.QueryFor("lib-1"));
    }
}
