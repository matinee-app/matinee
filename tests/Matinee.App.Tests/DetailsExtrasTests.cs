using Matinee.App.Features.Details;
using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Issue #34: cast and crew, ratings, "ends at", tagline, studios, trailers and similar titles.</summary>
public sealed class DetailsExtrasTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 23, 20, 12, 0, TimeSpan.Zero));
    private readonly List<Uri> _opened = [];
    private bool _openWorks = true;

    public void Dispose() => _f.Dispose();

    private ShellContext Context => _f.Context with
    {
        Time = _time,
        OpenUrl = uri =>
        {
            _opened.Add(uri);
            return _openWorks;
        },
    };

    private static readonly Person Emily = new("p-emily", "Emily Blunt", PersonKind.Actor, "Evelyn Abbott", new ImageRef("p-emily", ImageKind.Primary, "pe"));
    private static readonly Person John = new("p-john", "John Krasinski", PersonKind.Director, "Director, Writer", null);

    private static MediaItem Movie(TimeSpan? resume = null) =>
        new("movie-1", "A Quiet Place", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(91), resume, false);

    private static MediaItem Episode() =>
        new("ep-1", "The Trial", MediaItemKind.Episode, "series-1", "Show", 2, 5, TimeSpan.FromMinutes(44), null, false);

    private static MediaItemDetails Rich(MediaItem item, bool playable = true) =>
        new(item, "Overview.", 2018, ["Horror", "Drama"], "PG-13", playable ? ShellFixture.Source(item.Id) : null)
        {
            Tagline = "Silence is survival.",
            CommunityRating = 7.354,
            CriticRating = 96,
            Studios = ["Platinum Dunes", "Paramount"],
            People = [Emily, John],
        };

    private async Task<(DetailsViewModel Page, ShellViewModel Shell)> Load(MediaItem item, MediaItemDetails? details = null)
    {
        _f.Server.Details = _ => details ?? Rich(item);
        var context = Context;
        var shell = new ShellViewModel(context);
        var page = new DetailsViewModel(item, context, shell, shell);
        await page.OnNavigatedToAsync(CancellationToken.None);
        if (page.PendingSimilar is { } similar) await similar;
        return (page, shell);
    }

    [Fact]
    public async Task PeopleBecomeCardsWithRoleAndPhoto()
    {
        var (page, _) = await Load(Movie());

        Assert.True(page.HasPeople);
        Assert.Equal(["Emily Blunt", "John Krasinski"], page.People.Select(p => p.Name));
        Assert.Equal(["Evelyn Abbott", "Director, Writer"], page.People.Select(p => p.Role));
        Assert.Equal(Emily.Photo, page.People[0].Photo);
        Assert.Null(page.People[1].Photo);
    }

    [Fact]
    public async Task NoPeopleHidesTheRow()
    {
        var (page, _) = await Load(Movie(), Rich(Movie()) with { People = [] });

        Assert.False(page.HasPeople);
    }

    [Fact]
    public async Task OpeningAPersonShowsTheirTitlesInTheLibrary()
    {
        _f.Server.PersonPage = (_, _, _, _) => new([ShellFixture.Item("movie-2")], 1);
        var (page, shell) = await Load(Movie());

        page.People[0].OpenCommand.Execute(null);

        var grid = Assert.IsType<LibraryViewModel>(shell.Pages.Current);
        Assert.Equal("Emily Blunt", grid.Title);
        await grid.CurrentLoad!;
        Assert.Contains(_f.Server.Calls, c => c.StartsWith("GetPersonItemsAsync(p-emily,", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EachPersonsPageRemembersItsOwnSort()
    {
        _f.Server.PersonPage = (_, _, _, _) => new([ShellFixture.Item("movie-2")], 1);
        await _f.Context.Grids.SaveQuery("person", LibraryQuery.Default with { UnwatchedOnly = true }); // the old shared choice
        var shell = new ShellViewModel(Context);

        shell.OpenPerson(Emily);
        var emily = Assert.IsType<LibraryViewModel>(shell.Pages.Current);
        Assert.True(emily.UnwatchedOnly); // a person without a choice of their own starts from the shared one
        emily.Sort = LibrarySort.Runtime;
        shell.OpenPerson(John);
        var john = Assert.IsType<LibraryViewModel>(shell.Pages.Current);
        shell.OpenPerson(Emily);
        var again = Assert.IsType<LibraryViewModel>(shell.Pages.Current);

        Assert.Equal((LibrarySort.Name, true), (john.Sort, john.UnwatchedOnly));
        Assert.Equal(LibrarySort.Runtime, again.Sort);
        Assert.Equal(LibrarySort.Runtime, _f.Context.Grids.QueryFor("person:p-emily").Sort);
    }

    [Fact]
    public async Task TaglineAndFactsAreShown()
    {
        var (page, _) = await Load(Movie());

        Assert.Equal("Silence is survival.", page.Tagline);
        Assert.Equal(["Horror", "Drama"], page.Genres);
        Assert.Equal("Genres", page.GenresLabel);
        Assert.Equal([new DetailFact("Studios", "Platinum Dunes, Paramount")], page.Facts);
    }

    [Fact]
    public async Task OneStudioAndOneGenreAreSingular()
    {
        var (page, _) = await Load(Movie(), Rich(Movie()) with { Genres = ["Horror"], Studios = ["A24"] });

        Assert.Equal("Genre", page.GenresLabel);
        Assert.Equal([new DetailFact("Studio", "A24")], page.Facts);
    }

    [Fact]
    public async Task NoGenresHidesTheGenreLine()
    {
        var (page, _) = await Load(Movie(), Rich(Movie()) with { Genres = [] });

        Assert.False(page.HasGenres);
    }

    [Fact]
    public async Task GenreOpensThatGenresGrid()
    {
        var (page, shell) = await Load(Movie());

        page.OpenGenreCommand.Execute("Drama");

        var grid = Assert.IsType<LibraryViewModel>(shell.Pages.Current);
        Assert.Equal("Drama", grid.Title);
    }

    [Fact]
    public async Task InfoLineHasRatingsAndEndsAt()
    {
        var (page, _) = await Load(Movie());

        Assert.Equal($"★ 7.4 · Critics 96% · Ends at {At(21, 43)}", page.InfoLine);
    }

    [Fact]
    public async Task EndsAtCountsFromTheResumePoint()
    {
        var (page, _) = await Load(Movie(resume: TimeSpan.FromMinutes(31)));

        Assert.EndsWith($"Ends at {At(21, 12)}", page.InfoLine);
    }

    [Fact]
    public async Task EndsAtMovesWithTheClock()
    {
        var (page, _) = await Load(Movie());

        _time.Advance(TimeSpan.FromMinutes(2));

        Assert.EndsWith($"Ends at {At(21, 45)}", page.InfoLine);
    }

    [Fact]
    public async Task ClosedPageStopsTheClock()
    {
        var (page, shell) = await Load(Movie());
        shell.Pages.Reset(page);
        var before = page.InfoLine;

        shell.Pages.Clear();
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(before, page.InfoLine);
    }

    [Fact]
    public async Task UnplayableItemHasNoEndsAt()
    {
        var (page, _) = await Load(Movie(), Rich(Movie(), playable: false));

        Assert.Equal("★ 7.4 · Critics 96%", page.InfoLine);
    }

    private static string At(int hour, int minute) =>
        new DateTimeOffset(2026, 11, 23, hour, minute, 0, TimeSpan.Zero).ToString("t", System.Globalization.CultureInfo.CurrentCulture);

    // --- More like this ---

    [Fact]
    public async Task MovieGetsASimilarRowAfterLoading()
    {
        _f.Server.Similar = _ => [ShellFixture.Item("movie-2"), ShellFixture.Item("movie-3")];

        var (page, _) = await Load(Movie());

        Assert.True(page.HasSimilar);
        Assert.Equal(["movie-2", "movie-3"], page.Similar.Select(c => c.Item.Id));
        Assert.Contains("GetSimilarAsync(movie-1, 12)", _f.Server.Calls);
    }

    [Fact]
    public async Task EpisodeHasNoSimilarRow()
    {
        var (page, _) = await Load(Episode());

        Assert.False(page.HasSimilar);
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetSimilarAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SimilarFailureJustHidesTheRow()
    {
        _f.Server.Throws["GetSimilarAsync"] = new HttpRequestException("down");

        var (page, _) = await Load(Movie());

        Assert.False(page.HasSimilar);
        Assert.Null(page.ErrorMessage);
        Assert.True(page.CanPlay);
    }

    [Fact]
    public async Task SimilarCardsFollowWatchedChanges()
    {
        _f.Server.Similar = _ => [ShellFixture.Item("movie-2")];
        var (page, _) = await Load(Movie());

        await _f.Context.UserData.SetPlayedAsync(page.Similar[0].Item, true);

        Assert.True(page.Similar[0].Played);
    }

    // --- Trailers ---

    [Fact]
    public async Task NoTrailerHidesTheButton()
    {
        var (page, _) = await Load(Movie());

        Assert.False(page.HasTrailer);
    }

    [Fact]
    public async Task LocalTrailerPlaysFromTheStart()
    {
        var trailer = new MediaItem("tr-1", "Trailer", MediaItemKind.Other, null, null, null, null, TimeSpan.FromMinutes(2), null, false);
        _f.Server.LocalTrailers = _ => [trailer];
        _f.Server.Sources = ShellFixture.Source;
        var (page, _) = await Load(Movie(resume: TimeSpan.FromMinutes(30)), Rich(Movie()) with
        {
            LocalTrailerCount = 1,
            RemoteTrailers = [new Uri("https://www.youtube.com/watch?v=x")],
        });

        Assert.True(page.HasTrailer);
        await page.PlayTrailerCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(("tr-1", TimeSpan.Zero), (request.Source.ItemId, request.StartPosition));
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task TrailersAreOnlyFetchedOnClick()
    {
        var (page, _) = await Load(Movie(), Rich(Movie()) with { LocalTrailerCount = 1 });

        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetLocalTrailersAsync", StringComparison.Ordinal));
        Assert.True(page.HasTrailer);
    }

    [Fact]
    public async Task RemoteTrailerOpensInTheBrowser()
    {
        var link = new Uri("https://www.youtube.com/watch?v=x");
        var (page, _) = await Load(Movie(), Rich(Movie()) with { RemoteTrailers = [link] });

        Assert.True(page.HasTrailer);
        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal([link], _opened);
        Assert.Empty(_f.Launcher.Requests);
    }

    [Fact]
    public async Task MissingLocalTrailerFallsBackToTheWebOne()
    {
        var link = new Uri("https://www.youtube.com/watch?v=x");
        var (page, _) = await Load(Movie(), Rich(Movie()) with { LocalTrailerCount = 1, RemoteTrailers = [link] });

        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal([link], _opened);
    }

    [Fact]
    public async Task UnreachableServerOnTrailerNotifies()
    {
        _f.Server.Throws["GetLocalTrailersAsync"] = new HttpRequestException("down");
        var (page, _) = await Load(Movie(), Rich(Movie()) with { LocalTrailerCount = 1 });

        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal(["Can't reach Pi."], _f.Notices);
        Assert.Null(page.ErrorMessage);
    }

    [Fact]
    public async Task BrowserThatWontOpenNotifies()
    {
        _openWorks = false;
        var (page, _) = await Load(Movie(), Rich(Movie()) with { RemoteTrailers = [new Uri("https://www.youtube.com/watch?v=x")] });

        await page.PlayTrailerCommand.ExecuteAsync(null);

        Assert.Equal(["Couldn't open the trailer in your browser."], _f.Notices);
    }
}
