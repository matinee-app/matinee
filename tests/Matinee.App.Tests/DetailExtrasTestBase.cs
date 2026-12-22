using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>The cast and crew, "More like this" and trailer that the movie and series pages share: these tests run on
/// both pages, each of which wires the parts up itself.</summary>
public abstract class DetailExtrasTestBase : IDisposable
{
    protected static readonly Person Emily = new("p-emily", "Emily Blunt", PersonKind.Actor, "Evelyn Abbott", new ImageRef("p-emily", ImageKind.Primary, "pe"));
    protected static readonly Person John = new("p-john", "John Krasinski", PersonKind.Director, "Director, Writer", null);
    private static readonly Uri WebTrailer = new("https://www.youtube.com/watch?v=x");

    protected readonly ShellFixture _f = new();
    protected readonly List<Uri> _opened = [];
    private bool _openWorks = true;

    /// <summary>What a loaded page shows of its extras.</summary>
    protected sealed record Extras(
        ServerPageViewModel Page, ShellViewModel Shell, MediaItemDetails? Details,
        IReadOnlyList<PersonCardViewModel> People, bool HasPeople,
        IReadOnlyList<MediaCardViewModel> Similar, bool HasSimilar,
        bool HasTrailer, IAsyncRelayCommand PlayTrailer);

    /// <summary>The page's title, with <see cref="Emily"/> and <see cref="John"/> and no trailer.</summary>
    protected abstract MediaItemDetails Title { get; }

    /// <summary>The page loaded with <paramref name="details"/>, its similar titles included.</summary>
    protected abstract Task<Extras> Open(MediaItemDetails details);

    public void Dispose()
    {
        _f.Dispose();
        GC.SuppressFinalize(this);
    }

    protected virtual ShellContext Context => _f.Context with
    {
        OpenUrl = uri =>
        {
            _opened.Add(uri);
            return _openWorks;
        },
    };

    [Fact]
    public async Task PeopleBecomeCardsWithRoleAndPhoto()
    {
        var page = await Open(Title);

        Assert.True(page.HasPeople);
        Assert.Equal(["Emily Blunt", "John Krasinski"], page.People.Select(p => p.Name));
        Assert.Equal(["Evelyn Abbott", "Director, Writer"], page.People.Select(p => p.Role));
        Assert.Equal([Emily.Photo, null], page.People.Select(p => p.Photo));
    }

    [Fact]
    public async Task OpeningAPersonShowsTheirTitlesInTheLibrary()
    {
        _f.Server.PersonPage = (_, _, _, _) => new([ShellFixture.Item("other-1")], 1);
        var page = await Open(Title);

        page.People[0].OpenCommand.Execute(null);

        var grid = Assert.IsType<LibraryViewModel>(page.Shell.Pages.Current);
        Assert.Equal("Emily Blunt", grid.Title);
        await grid.CurrentLoad!;
        Assert.Contains(_f.Server.Calls, c => c.StartsWith("GetPersonItemsAsync(p-emily,", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoPeopleSimilarTitlesOrTrailerHidesThem()
    {
        var page = await Open(Title with { People = [] });

        Assert.False(page.HasPeople);
        Assert.False(page.HasSimilar);
        Assert.False(page.HasTrailer);
        Assert.False(page.PlayTrailer.CanExecute(null));
    }

    [Fact]
    public async Task SimilarTitlesAreFetchedAfterLoading()
    {
        _f.Server.Similar = _ => [ShellFixture.Item("other-1"), ShellFixture.Item("other-2")];

        var page = await Open(Title);

        Assert.True(page.HasSimilar);
        Assert.Equal(["other-1", "other-2"], page.Similar.Select(c => c.Item.Id));
        Assert.Contains($"GetSimilarAsync({Title.Item.Id}, 12)", _f.Server.Calls);
    }

    [Fact]
    public async Task SimilarFailureJustHidesTheRow()
    {
        _f.Server.Throws["GetSimilarAsync"] = new HttpRequestException("down");

        var page = await Open(Title);

        Assert.False(page.HasSimilar);
        Assert.Null(page.Page.ErrorMessage);
        Assert.Equal("Overview.", page.Details?.Overview);
    }

    [Fact]
    public async Task SimilarCardsFollowWatchedChanges()
    {
        _f.Server.Similar = _ => [ShellFixture.Item("other-1")];
        var page = await Open(Title);

        await _f.Context.UserData.SetPlayedAsync(page.Similar[0].Item, true);

        Assert.True(page.Similar[0].Played);
    }

    [Fact]
    public async Task LocalTrailerIsFetchedOnClickAndPlaysFromTheStart()
    {
        _f.Server.LocalTrailers = _ =>
            [new MediaItem("tr-1", "Trailer", MediaItemKind.Other, null, null, null, null, TimeSpan.FromMinutes(2), null, false)];
        _f.Server.Sources = ShellFixture.Source;
        var page = await Open(Title with { LocalTrailerCount = 1, RemoteTrailers = [WebTrailer] });
        Assert.True(page.HasTrailer);
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetLocalTrailersAsync", StringComparison.Ordinal));

        await page.PlayTrailer.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(("tr-1", TimeSpan.Zero), (request.Source.ItemId, request.StartPosition));
        Assert.Contains($"GetLocalTrailersAsync({Title.Item.Id})", _f.Server.Calls);
        Assert.Empty(_opened);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)] // counted on the title, but no longer on the server
    public async Task WithoutALocalTrailerTheWebOneOpensInTheBrowser(int localCount)
    {
        var page = await Open(Title with { LocalTrailerCount = localCount, RemoteTrailers = [WebTrailer] });
        Assert.True(page.HasTrailer);

        await page.PlayTrailer.ExecuteAsync(null);

        Assert.Equal([WebTrailer], _opened);
        Assert.Empty(_f.Launcher.Requests);
    }

    [Fact]
    public async Task UnreachableServerOnTrailerNotifies()
    {
        _f.Server.Throws["GetLocalTrailersAsync"] = new HttpRequestException("down");
        var page = await Open(Title with { LocalTrailerCount = 1 });

        await page.PlayTrailer.ExecuteAsync(null);

        Assert.Equal(["Can't reach Pi."], _f.Notices);
        Assert.Null(page.Page.ErrorMessage);
    }

    [Fact]
    public async Task BrowserThatWontOpenNotifies()
    {
        _openWorks = false;
        var page = await Open(Title with { RemoteTrailers = [WebTrailer] });

        await page.PlayTrailer.ExecuteAsync(null);

        Assert.Equal(["Couldn't open the trailer in your browser."], _f.Notices);
    }
}
