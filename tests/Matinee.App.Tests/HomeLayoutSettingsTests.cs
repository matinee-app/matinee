using Matinee.App.Features.Settings;
using Matinee.Core;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

public sealed class HomeLayoutSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly HomeLayoutStore _store;
    private static readonly MediaLibrary Movies = new("m", "Movies", LibraryKind.Movies);
    private IReadOnlyList<MediaLibrary> _libraries = [Movies];
    private Exception? _librariesFail;

    public HomeLayoutSettingsTests() => _store = new HomeLayoutStore(_dir.Path);

    public void Dispose()
    {
        _store.Flush(TimeSpan.FromSeconds(5));
        _dir.Dispose();
    }

    private async Task<HomeLayoutSettings> Loaded(string? userName = "alex")
    {
        var page = new HomeLayoutSettings(_store,
            _ => _librariesFail is { } e ? Task.FromException<IReadOnlyList<MediaLibrary>>(e) : Task.FromResult(_libraries),
            "Pi", userName);
        await page.LoadCommand.ExecuteAsync(null);
        return page;
    }

    private static string[] Ids(HomeLayoutSettings page) => [.. page.Rows.Select(r => r.Id)];

    [Fact]
    public async Task ListsRowsInLayoutOrder()
    {
        _store.Save([new("latest:m", true)]);

        var page = await Loaded();

        Assert.Equal(["latest:m", "next-up", "continue-watching", "favorites:m"], Ids(page));
        Assert.Equal(["Recently added in Movies", "Next Up", "Continue Watching", "Favorites in Movies"], page.Rows.Select(r => r.Title));
        Assert.Equal([true, true, true, false], page.Rows.Select(r => r.Visible));
        Assert.Null(page.ErrorMessage);
    }

    [Fact]
    public async Task ToggleSavesAtOnce()
    {
        var page = await Loaded();

        page.Rows.Single(r => r.Id == "favorites:m").Visible = true;

        Assert.True(_store.Load().Single(c => c.Id == "favorites:m").Visible);
        Assert.Equal(Ids(page), _store.Load().Select(c => c.Id));
    }

    [Fact]
    public async Task MoveByStepsAndSaves()
    {
        var page = await Loaded();

        Assert.True(page.MoveBy(page.Rows.Single(r => r.Id == "latest:m"), -1));

        Assert.Equal(["next-up", "latest:m", "continue-watching", "favorites:m"], Ids(page));
        Assert.Equal(Ids(page), _store.Load().Select(c => c.Id));
    }

    [Fact]
    public async Task MoveByPastTheEndDoesNothing()
    {
        var page = await Loaded();

        Assert.False(page.MoveBy(page.Rows[0], -1));
        Assert.False(page.MoveBy(page.Rows[^1], 1));

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], Ids(page));
        Assert.Equal(0, _store.Version);
    }

    [Fact]
    public async Task MoveToInsertionPlacesTheRowInTheGap()
    {
        var page = await Loaded(); // next-up, continue-watching, latest:m, favorites:m

        page.MoveToInsertion(page.Rows[0], 3); // the gap before favorites:m

        Assert.Equal(["continue-watching", "latest:m", "next-up", "favorites:m"], Ids(page));
        Assert.Equal(Ids(page), _store.Load().Select(c => c.Id));

        page.MoveToInsertion(page.Rows[^1], 0);
        Assert.Equal(["favorites:m", "continue-watching", "latest:m", "next-up"], Ids(page));

        page.MoveToInsertion(page.Rows[1], 4); // after the last row
        Assert.Equal(["favorites:m", "latest:m", "next-up", "continue-watching"], Ids(page));
    }

    [Fact]
    public async Task DroppingARowOnItsOwnPlaceSavesNothing()
    {
        var page = await Loaded();

        page.MoveToInsertion(page.Rows[1], 1);
        page.MoveToInsertion(page.Rows[1], 2);

        Assert.Equal(0, _store.Version);
    }

    [Fact]
    public async Task ShowDropAtMarksOneGap()
    {
        var page = await Loaded();

        page.ShowDropAt(0);
        Assert.Equal([true, false, false, false], page.Rows.Select(r => r.DropAbove));
        Assert.All(page.Rows, r => Assert.False(r.DropBelow));

        page.ShowDropAt(4);
        Assert.All(page.Rows, r => Assert.False(r.DropAbove));
        Assert.Equal([false, false, false, true], page.Rows.Select(r => r.DropBelow));

        page.ShowDropAt(null);
        Assert.All(page.Rows, r => Assert.False(r.DropAbove || r.DropBelow));
    }

    [Fact]
    public async Task ResetRestoresDefaultKeepsUnavailable()
    {
        _store.Save([new("latest:gone", false), new("next-up", false), new("latest:m", true)]);
        var page = await Loaded();

        page.ResetCommand.Execute(null);

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], Ids(page));
        Assert.Equal([true, true, true, false], page.Rows.Select(r => r.Visible));
        Assert.Equal(new HomeRowChoice("latest:gone", false), _store.Load()[^1]);
    }

    [Fact]
    public async Task OwnerNamesTheAccount()
    {
        Assert.Equal("Rows on Home for Pi · alex", (await Loaded()).Owner);
        Assert.Equal("Rows on Home for Pi", (await Loaded(userName: null)).Owner);
    }

    [Fact]
    public async Task LibraryFailureShowsErrorAndSavesNothing()
    {
        _librariesFail = new HttpRequestException("down");

        var page = await Loaded();

        Assert.Equal("Can't reach Pi.", page.ErrorMessage);
        Assert.Empty(page.Rows);
        Assert.Equal(0, _store.Version);
        page.ResetCommand.Execute(null);
        Assert.Equal(0, _store.Version);
    }

    [Fact]
    public async Task RetryAfterFailureLists()
    {
        _librariesFail = new HttpRequestException("down");
        var page = await Loaded();

        _librariesFail = null;
        await page.LoadCommand.ExecuteAsync(null);

        Assert.Null(page.ErrorMessage);
        Assert.Equal(4, page.Rows.Count);
    }
}
