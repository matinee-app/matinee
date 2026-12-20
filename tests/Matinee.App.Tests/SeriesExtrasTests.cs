using Matinee.App.Features.Library;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>The series page's cast, trailer and "More like this", as the movie page has them.</summary>
public sealed class SeriesExtrasTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly List<Uri> _opened = [];
    private bool _openWorks = true;

    public void Dispose() => _f.Dispose();

    private ShellContext Context => _f.Context with
    {
        OpenUrl = uri =>
        {
            _opened.Add(uri);
            return _openWorks;
        },
    };

    private static readonly MediaItem Show = new("series-1", "Northern Lights", MediaItemKind.Series, null, null, null, null, null, null, false);

    private static readonly Person Anna = new("p-anna", "Anna Friel", PersonKind.Actor, "Det. Hale", new ImageRef("p-anna", ImageKind.Primary, "pa"));
    private static readonly Person Ben = new("p-ben", "Ben Rook", PersonKind.Writer, "Writer", null);

    private static MediaItemDetails Rich() =>
        new(Show, "Two detectives.", 2020, ["Crime"], null, null) { People = [Anna, Ben] };

    private async Task<(SeriesViewModel Page, ShellViewModel Shell)> Load(MediaItemDetails? details = null)
    {
        _f.Server.Details = _ => details ?? Rich();
        var context = Context;
        var shell = new ShellViewModel(context);
        var page = new SeriesViewModel(Show, context, shell);
        await page.OnNavigatedToAsync(CancellationToken.None);
        if (page.PendingSimilar is { } similar) await similar;
        return (page, shell);
    }

    // --- Cast ---

    [Fact]
    public async Task PeopleBecomeCardsWithRoleAndPhoto()
    {
        var (page, _) = await Load();

        Assert.True(page.HasPeople);
        Assert.Equal(["Anna Friel", "Ben Rook"], page.People.Select(p => p.Name));
        Assert.Equal(["Det. Hale", "Writer"], page.People.Select(p => p.Role));
        Assert.Equal(Anna.Photo, page.People[0].Photo);
    }

    [Fact]
    public async Task NoPeopleHidesTheRow()
    {
        var (page, _) = await Load(Rich() with { People = [] });

        Assert.False(page.HasPeople);
        Assert.Empty(page.People);
    }

    [Fact]
    public async Task ReloadDoesNotDoubleThePeople()
    {
        var (page, _) = await Load();

        await page.RetryCommand.ExecuteAsync(null);

        Assert.Equal(2, page.People.Count);
    }

    [Fact]
    public async Task OpeningAPersonShowsTheirTitlesInTheLibrary()
    {
        _f.Server.PersonPage = (_, _, _, _) => new([ShellFixture.Item("movie-2")], 1);
        var (page, shell) = await Load();

        page.People[0].OpenCommand.Execute(null);

        var grid = Assert.IsType<LibraryViewModel>(shell.Pages.Current);
        Assert.Equal("Anna Friel", grid.Title);
        await grid.CurrentLoad!;
        Assert.Contains(_f.Server.Calls, c => c.StartsWith("GetPersonItemsAsync(p-anna,", StringComparison.Ordinal));
    }

    // --- More like this ---

    [Fact]
    public async Task SeriesGetsASimilarRowAfterLoading()
    {
        _f.Server.Similar = _ => [ShellFixture.Item("series-2"), ShellFixture.Item("series-3")];

        var (page, _) = await Load();

        Assert.True(page.HasSimilar);
        Assert.Equal(["series-2", "series-3"], page.Similar.Select(c => c.Item.Id));
        Assert.Contains("GetSimilarAsync(series-1, 12)", _f.Server.Calls);
    }

    [Fact]
    public async Task NoSimilarTitlesHidesTheRow()
    {
        var (page, _) = await Load();

        Assert.False(page.HasSimilar);
    }

    [Fact]
    public async Task SimilarFailureJustHidesTheRow()
    {
        _f.Server.Throws["GetSimilarAsync"] = new HttpRequestException("down");

        var (page, _) = await Load();

        Assert.False(page.HasSimilar);
        Assert.Null(page.ErrorMessage);
        Assert.Equal("Two detectives.", page.Details?.Overview);
    }

    [Fact]
    public async Task SimilarCardsFollowWatchedChanges()
    {
        _f.Server.Similar = _ => [ShellFixture.Item("series-2")];
        var (page, _) = await Load();

        await _f.Context.UserData.SetPlayedAsync(page.Similar[0].Item, true);

        Assert.True(page.Similar[0].Played);
    }

    [Fact]
    public async Task OpeningASimilarShowOpensItsPage()
    {
        var other = new MediaItem("series-2", "Southern Skies", MediaItemKind.Series, null, null, null, null, null, null, false);
        _f.Server.Similar = _ => [other];
        var (page, shell) = await Load();

        page.Similar[0].OpenCommand.Execute(null);

        var next = Assert.IsType<SeriesViewModel>(shell.Pages.Current);
        Assert.Equal("series-2", next.Series.Id);
    }

    // --- Trailer ---

    [Fact]
    public async Task NoTrailerHidesTheButton()
    {
        var (page, _) = await Load();

        Assert.False(page.HasTrailer);
        Assert.False(page.PlayTrailerCommand.CanExecute(null));
    }

    [Fact]
    public async Task LocalTrailerPlaysFromTheStart()
    {
        var trailer = new MediaItem("tr-1", "Trailer", MediaItemKind.Other, null, null, null, null, TimeSpan.FromMinutes(2), null, false);
        _f.Server.LocalTrailers = _ => [trailer];
        _f.Server.Sources = ShellFixture.Source;
        var (page, _) = await Load(Rich() with { LocalTrailerCount = 1, RemoteTrailers = [new Uri("https://www.youtube.com/watch?v=x")] });

        Assert.True(page.HasTrailer);
        await page.PlayTrailerCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(("tr-1", TimeSpan.Zero), (request.Source.ItemId, request.StartPosition));
        Assert.Contains("GetLocalTrailersAsync(series-1)", _f.Server.Calls);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task TrailersAreOnlyFetchedOnClick()
    {
        var (page, _) = await Load(Rich() with { LocalTrailerCount = 1 });

        Assert.True(page.HasTrailer);
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetLocalTrailersAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemoteTrailerOpensInTheBrowser()
    {
        var link = new Uri("https://www.youtube.com/watch?v=x");
        var (page, _) = await Load(Rich() with { RemoteTrailers = [link] });

        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal([link], _opened);
        Assert.Empty(_f.Launcher.Requests);
    }

    [Fact]
    public async Task UnreachableServerOnTrailerNotifies()
    {
        _f.Server.Throws["GetLocalTrailersAsync"] = new HttpRequestException("down");
        var (page, _) = await Load(Rich() with { LocalTrailerCount = 1 });

        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal(["Can't reach Pi."], _f.Notices);
        Assert.Null(page.ErrorMessage);
    }

    [Fact]
    public async Task BrowserThatWontOpenNotifies()
    {
        _openWorks = false;
        var (page, _) = await Load(Rich() with { RemoteTrailers = [new Uri("https://www.youtube.com/watch?v=x")] });

        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal(["Couldn't open the trailer in your browser."], _f.Notices);
    }
}
