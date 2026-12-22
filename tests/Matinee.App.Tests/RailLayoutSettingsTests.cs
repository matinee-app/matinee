using Matinee.App.Features.Settings;
using Matinee.Core;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

public sealed class RailLayoutSettingsTests : IDisposable
{
    private static readonly MediaLibrary Movies = new("m", "Movies", LibraryKind.Movies);
    private static readonly MediaLibrary Shows = new("s", "Shows", LibraryKind.Shows);
    private static readonly MediaLibrary Box = new("c", "Collections", LibraryKind.Collections);
    private static readonly MediaLibrary Lists = new("p", "Playlists", LibraryKind.Playlists);

    private readonly TempDir _dir = new();
    private readonly RailLayoutStore _store;
    private Exception? _librariesFail;

    public RailLayoutSettingsTests() => _store = new RailLayoutStore(_dir.Path);

    public void Dispose()
    {
        Assert.True(_store.Flush(Wait.DefaultTimeout));
        _dir.Dispose();
    }

    private async Task<RailLayoutSettings> Loaded()
    {
        IReadOnlyList<MediaLibrary> libraries = [Movies, Shows, Box, Lists];
        var page = new RailLayoutSettings(_store,
            _ => _librariesFail is { } e ? Task.FromException<IReadOnlyList<MediaLibrary>>(e) : Task.FromResult(libraries),
            "Pi", "alex");
        await page.LoadCommand.ExecuteAsync(null);
        return page;
    }

    /// <summary>The titles in order; a hidden one starts with "-".</summary>
    private static string[] Show(RailLayoutList list) => [.. list.Rows.Select(r => r.Visible ? r.Title : "-" + r.Title)];

    private string[] Saved() => [.. _store.Load().Select(c => c.Visible ? c.Id : "-" + c.Id)];

    [Fact]
    public async Task EachChangeIsSavedAtOnceAndLeavesTheOtherListAlone()
    {
        _store.Save([new("p", true), new("c", true)]);
        var page = await Loaded();

        Assert.True(page.Libraries.MoveTo(page.Libraries.Rows[1], 0));
        page.Libraries.Rows[1].Visible = false;

        Assert.Equal(["Shows", "-Movies"], Show(page.Libraries));
        Assert.Equal(["Playlists", "Collections"], Show(page.Collections));
        Assert.Equal(["s", "-m", "p", "c"], Saved());
    }

    [Fact]
    public async Task ResetRestoresTheServersOrderAndKeepsMissingLibraries()
    {
        _store.Save([new("gone", false), new("s", false), new("m", true)]);
        var page = await Loaded();

        page.ResetCommand.Execute(null);

        Assert.Equal(["Movies", "Shows"], Show(page.Libraries));
        Assert.Equal(["m", "s", "c", "p", "-gone"], Saved());
    }

    [Fact]
    public async Task AFailedLibraryLoadShowsTheErrorAndSavesNothing()
    {
        _librariesFail = new HttpRequestException("down");

        var page = await Loaded();
        page.ResetCommand.Execute(null);

        Assert.Equal("Can't reach Pi.", page.ErrorMessage);
        Assert.Equal(0, _store.Version);
    }

    [Fact]
    public async Task ALockedLayoutFileShowsTheErrorAndSavesNothingUntilRetryReadsIt()
    {
        var path = Path.Combine(_dir.Path, "rail-layout.json");
        await File.WriteAllTextAsync(path, """{ "rows": [ { "id": "s" }, { "id": "m", "visible": false } ] }""");
        RailLayoutSettings page;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) page = await Loaded();

        Assert.Equal("Couldn't read your side rail layout.", page.ErrorMessage);
        page.ResetCommand.Execute(null);
        Assert.Equal(0, _store.Version);

        await page.LoadCommand.ExecuteAsync(null);

        Assert.Null(page.ErrorMessage);
        Assert.Equal(["Shows", "-Movies"], Show(page.Libraries));
    }

    /// <summary>A library hidden from the rail while this page is open: a later change here must not bring it back.</summary>
    [Fact]
    public async Task AChangeMadeElsewhereShowsAndSurvivesTheNextChangeHere()
    {
        var page = await Loaded();

        _store.Save([new("m", false), new("s", true)]);
        Assert.Equal(["-Movies", "Shows"], Show(page.Libraries));

        page.Collections.MoveTo(page.Collections.Rows[1], 0);
        Assert.Equal(["-m", "s", "p", "c"], Saved());
    }

    /// <summary>Rebuilding the lists on the page's own saves would drop the focus from the row being moved.</summary>
    [Fact]
    public async Task ThePagesOwnChangesKeepItsRows()
    {
        var page = await Loaded();
        var movies = page.Libraries.Rows[0];

        page.Libraries.MoveTo(movies, 1);
        movies.Visible = false;

        Assert.Same(movies, page.Libraries.Rows[1]);
    }
}
