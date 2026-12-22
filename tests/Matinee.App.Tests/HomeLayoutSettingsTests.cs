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
    public async Task MoveToMovesAndSaves()
    {
        var page = await Loaded();

        Assert.True(page.MoveTo(page.Rows.Single(r => r.Id == "latest:m"), 1));

        Assert.Equal(["next-up", "latest:m", "continue-watching", "favorites:m"], Ids(page));
        Assert.Equal(Ids(page), _store.Load().Select(c => c.Id));
    }

    [Fact]
    public async Task MoveToPastTheEndsOrToItsOwnPlaceSavesNothing()
    {
        var page = await Loaded();

        Assert.False(page.MoveTo(page.Rows[0], -1));
        Assert.False(page.MoveTo(page.Rows[^1], 4));
        Assert.False(page.MoveTo(page.Rows[1], 1));

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], Ids(page));
        Assert.Equal(0, _store.Version);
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

    [Fact]
    public async Task LockedLayoutFileShowsErrorAndSavesNothingUntilRetryReadsIt()
    {
        var path = Path.Combine(_dir.Path, "home-layout.json");
        await File.WriteAllTextAsync(path, """{ "rows": [ { "id": "latest:m", "visible": true }, { "id": "next-up", "visible": false } ] }""");
        HomeLayoutSettings page;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) page = await Loaded();

        Assert.Equal("Couldn't read your Home layout.", page.ErrorMessage);
        Assert.Empty(page.Rows);
        page.ResetCommand.Execute(null);
        Assert.Equal(0, _store.Version);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.Null(page.ErrorMessage);
        Assert.Equal(["latest:m", "next-up", "continue-watching", "favorites:m"], Ids(page));
        Assert.False(page.Rows.Single(r => r.Id == "next-up").Visible);
    }
}
