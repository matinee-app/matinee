using Matinee.Core;
using static Matinee.Jellyfin.Tests.JellyfinServerBrowsingTests;

namespace Matinee.Jellyfin.Tests;

public class JellyfinServerDetailsTests
{
    private const string ImageParams = "&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1";

    private static async Task<IReadOnlyList<MediaItem>> Episodes()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("episodes.json"));
        return await server.GetEpisodesAsync("series-1", CancellationToken.None);
    }

    [Fact]
    public async Task EpisodePosterIsSeriesPrimaryAndLandscapeIsOwnPrimary()
    {
        var ep = (await Episodes())[0];

        Assert.Equal(new ImageRef("series-1", ImageKind.Primary, "sp1"), ep.Poster);
        Assert.Equal(new ImageRef("ep-101", ImageKind.Primary, "e1"), ep.Landscape);
        Assert.Equal(new ImageRef("series-1", ImageKind.Backdrop, "sb1"), ep.Backdrop);
    }

    [Fact]
    public async Task EpisodeWithoutScreenshotFallsBackToParentThumb()
    {
        var ep = (await Episodes())[1];

        Assert.Equal(new ImageRef("series-1", ImageKind.Thumb, "st1"), ep.Landscape);
    }

    [Fact]
    public async Task ItemWithoutImageTagsHasNoImageRefs()
    {
        var special = (await Episodes())[2];
        Assert.Equal((null, null, null), (special.Poster, special.Landscape, special.Backdrop));

        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));
        var series = (await server.GetLibraryItemsAsync(JellyfinServerBrowsingTests.Movies, LibraryQuery.Default, 0, 20, CancellationToken.None)).Items[1];
        Assert.Equal((null, null, null), (series.Poster, series.Landscape, series.Backdrop));
    }

    [Fact]
    public async Task MovieLandscapePrefersThumbOverBackdrop()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        var movie = (await server.GetLibraryItemsAsync(JellyfinServerBrowsingTests.Movies, LibraryQuery.Default, 0, 20, CancellationToken.None)).Items[0];

        Assert.Equal(new ImageRef("movie-1", ImageKind.Primary, "mp1"), movie.Poster);
        Assert.Equal(new ImageRef("movie-1", ImageKind.Thumb, "mt1"), movie.Landscape);
        Assert.Equal(new ImageRef("movie-1", ImageKind.Backdrop, "mb1"), movie.Backdrop);
    }

    [Fact]
    public async Task SeasonWithoutPrimaryUsesSeriesPrimary()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("seasons.json"));

        var seasons = await server.GetSeasonsAsync("series-1", CancellationToken.None);

        Assert.Equal(new ImageRef("season-1", ImageKind.Primary, "s1p"), seasons[0].Poster);
        Assert.Equal(new ImageRef("series-1", ImageKind.Primary, "sp1"), seasons[1].Poster);
    }

    [Fact]
    public void ImageUriCarriesTagAndWidthButNoToken()
    {
        var (server, _) = Create();

        var primary = server.GetImageUri(new ImageRef("movie-1", ImageKind.Primary, "t1"), 300).ToString();
        var backdrop = server.GetImageUri(new ImageRef("movie-1", ImageKind.Backdrop, "b1"), 1280).ToString();

        Assert.Equal("https://x/jellyfin/Items/movie-1/Images/Primary?tag=t1&maxWidth=300&quality=90", primary);
        Assert.Equal("https://x/jellyfin/Items/movie-1/Images/Backdrop/0?tag=b1&maxWidth=1280&quality=90", backdrop);
        Assert.DoesNotContain("tok-abc", primary + backdrop);
        Assert.DoesNotContain("api_key", primary + backdrop, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DetailsMapOverviewYearGenresAndSource()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("details-movie.json"));

        var details = await server.GetItemDetailsAsync("movie-1", CancellationToken.None);

        Assert.Equal("movie-1", details.Item.Id);
        Assert.Equal(TimeSpan.FromTicks(11200000000), details.Item.ResumePosition);
        Assert.Equal("A family must live in silence.", details.Overview);
        Assert.Equal(2018, details.Year);
        Assert.Equal(["Horror", "Drama"], details.Genres);
        Assert.Equal("PG-13", details.OfficialRating);
        Assert.NotNull(details.Source);
        Assert.Equal(("ms-movie-1", 12_400_000L), (details.Source.MediaSourceId, details.Source.Bitrate));
        Assert.Equal("/jellyfin/Items/movie-1", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&fields=MediaSources,MediaStreams,Chapters,Overview,Genres,Trickplay,People,Studios,Taglines,RemoteTrailers,LocalTrailerCount", stub.Requests[0].Query);
    }

    [Fact]
    public async Task SeriesDetailsHaveNullSource()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("details-series.json"));

        var details = await server.GetItemDetailsAsync("series-1", CancellationToken.None);

        Assert.Null(details.Source);
        Assert.Equal(MediaItemKind.Series, details.Item.Kind);
        Assert.Null(details.OfficialRating);
    }

    [Fact]
    public async Task SeasonsRequestPathAndQuery()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("seasons.json"));

        var seasons = await server.GetSeasonsAsync("series-1", CancellationToken.None);

        Assert.Equal([1, 2], seasons.Select(s => s.SeasonNumber));
        Assert.All(seasons, s => Assert.Null(s.EpisodeNumber));
        Assert.Equal("/jellyfin/Shows/series-1/Seasons", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&fields=UserData" + ImageParams, stub.Requests[0].Query);
    }

    [Theory]
    [InlineData(SearchKind.Movie, "Movie")]
    [InlineData(SearchKind.Series, "Series")]
    [InlineData(SearchKind.Episode, "Episode")]
    [InlineData(SearchKind.Collection, "BoxSet")]
    public async Task SearchAsksForOneKind(SearchKind kind, string type)
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        var results = await server.SearchAsync("blade runner & co", kind, 24, CancellationToken.None);

        Assert.Equal(4, results.Count);
        Assert.Equal("/jellyfin/Items", stub.Requests[0].Path);
        Assert.Equal(
            $"?userId=user-1&searchTerm=blade%20runner%20%26%20co&includeItemTypes={type}&recursive=true&limit=24" + ImageParams,
            stub.Requests[0].Query);
    }

    [Fact]
    public async Task SearchPeopleMapsNameAndPhoto()
    {
        var (server, stub) = Create();
        stub.EnqueueOk("""
            {"Items":[
              {"Id":"p-1","Name":"Tom Hanks","Type":"Person","ImageTags":{"Primary":"t1"}},
              {"Id":"p-2","Name":"Tom Noonan","Type":"Person"}
            ],"TotalRecordCount":2}
            """);

        var people = await server.SearchPeopleAsync("tom", 24, CancellationToken.None);

        Assert.Equal("/jellyfin/Persons", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&searchTerm=tom&limit=24&enableImageTypes=Primary&imageTypeLimit=1", stub.Requests[0].Query);
        Assert.Equal(["Tom Hanks", "Tom Noonan"], people.Select(p => p.Name));
        Assert.Equal(new ImageRef("p-1", ImageKind.Primary, "t1"), people[0].Photo);
        Assert.Null(people[1].Photo);
        Assert.All(people, p => Assert.Null(p.Role));
    }
}
