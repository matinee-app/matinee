using System.Net;
using Matinee.Core;

namespace Matinee.Jellyfin.Tests;

public class JellyfinServerBrowsingTests
{
    internal static readonly JellyfinClientInfo Client = new("PC", "device-1", "0.1.0");
    internal static readonly JellyfinSession Session = new(new Uri("https://x/jellyfin/"), "user-1", "tok-abc");
    internal const string TokenHeader =
        "MediaBrowser Client=\"Matinee\", Device=\"PC\", DeviceId=\"device-1\", Version=\"0.1.0\", Token=\"tok-abc\"";

    internal static readonly MediaLibrary Movies = new("lib-movies", "Movies", LibraryKind.Movies);

    internal static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    internal static (JellyfinServer, StubHttpHandler) Create()
    {
        var stub = new StubHttpHandler();
        return (new JellyfinServer(new HttpClient(stub), Session, Client), stub);
    }

    [Fact]
    public async Task LibrariesMapKindsAndHideMusic()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("userviews.json"));

        var libraries = await server.GetLibrariesAsync(CancellationToken.None);

        Assert.Equal(
            [
                new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies),
                new MediaLibrary("lib-shows", "Shows", LibraryKind.Shows),
                new MediaLibrary("lib-home", "Home Videos", LibraryKind.Other),
                new MediaLibrary("lib-boxsets", "Collections", LibraryKind.Collections),
                new MediaLibrary("lib-playlists", "Playlists", LibraryKind.Playlists),
            ],
            libraries);
        var request = Assert.Single(stub.Requests);
        Assert.Equal("/jellyfin/UserViews", request.Path);
        Assert.Equal("?userId=user-1", request.Query);
        Assert.Equal(TokenHeader, request.Authorization);
    }

    [Fact]
    public async Task NextUpMapsEpisodeFieldsAndResume()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("nextup.json"));

        var items = await server.GetNextUpAsync(12, CancellationToken.None);

        Assert.Equal(
            new MediaItem("ep-205", "The Trial", MediaItemKind.Episode, "series-1", "Northern Lights", 2, 5,
                TimeSpan.FromMinutes(22), TimeSpan.FromMinutes(10), false,
                new ImageRef("series-1", ImageKind.Primary, "sp1"), new ImageRef("ep-205", ImageKind.Primary, "t1"),
                new ImageRef("series-1", ImageKind.Backdrop, "sb1"), SeasonId: "season-2", SeasonName: "Season 2"),
            items[0]);
        Assert.Equal(("season-h1", null), (items[1].SeasonId, items[1].SeasonName));
        Assert.Equal("/jellyfin/Shows/NextUp", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&limit=12&fields=UserData&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1", stub.Requests[0].Query);
    }

    [Fact]
    public async Task ZeroResumeTicksMapsToNull()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("nextup.json"));

        var items = await server.GetNextUpAsync(12, CancellationToken.None);

        Assert.Null(items[1].ResumePosition);
    }

    [Fact]
    public async Task ResumeRequestsVideoOnly()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("nextup.json"));

        var items = await server.GetResumeAsync(8, CancellationToken.None);

        Assert.Equal(2, items.Count);
        Assert.Equal("/jellyfin/UserItems/Resume", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&limit=8&mediaTypes=Video&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1", stub.Requests[0].Query);
    }

    [Fact]
    public async Task PlaylistsGridAsksForVideoPlaylists()
    {
        var (server, stub) = Create();
        stub.EnqueueOk("""{"Items":[{"Id":"p1","Type":"Playlist","Name":"Marathon"}],"TotalRecordCount":1}""");

        var page = await server.GetLibraryItemsAsync(new MediaLibrary("pl-view", "Playlists", LibraryKind.Playlists),
            LibraryQuery.Default, 0, 50, CancellationToken.None);

        Assert.Equal(MediaItemKind.Playlist, Assert.Single(page.Items).Kind);
        var query = Assert.Single(stub.Requests).Query;
        Assert.Contains("parentId=pl-view", query);
        Assert.Contains("includeItemTypes=Playlist&", query);
        Assert.Contains("mediaTypes=Video", query);
    }

    [Fact]
    public async Task LibraryItemsArePaged()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        var page = await server.GetLibraryItemsAsync(Movies, LibraryQuery.Default, 40, 20, CancellationToken.None);

        Assert.Equal(1234, page.TotalCount);
        Assert.Equal([MediaItemKind.Movie, MediaItemKind.Series, MediaItemKind.Collection, MediaItemKind.Movie],
            page.Items.Select(i => i.Kind));
        Assert.True(page.Items[0].Played);
        Assert.All(page.Items, i => Assert.Equal((null, null), (i.SeasonId, i.SeasonName)));
        Assert.Equal("/jellyfin/Items", stub.Requests[0].Path);
        Assert.Equal(
            "?userId=user-1&parentId=lib-movies&recursive=true&includeItemTypes=Movie,Series,Video&sortBy=SortName&sortOrder=Ascending&fields=UserData&startIndex=40&limit=20&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1",
            stub.Requests[0].Query);
    }

    [Fact]
    public async Task CollectionsLibraryListsBoxSets()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        await server.GetLibraryItemsAsync(new MediaLibrary("lib-boxsets", "Collections", LibraryKind.Collections),
            LibraryQuery.Default, 0, 100, CancellationToken.None);

        Assert.Equal(
            "?userId=user-1&parentId=lib-boxsets&recursive=true&includeItemTypes=BoxSet&sortBy=SortName&sortOrder=Ascending&fields=UserData&startIndex=0&limit=100&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1",
            stub.Requests[0].Query);
    }

    [Fact]
    public async Task CollectionItemsAreDirectChildren()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        var page = await server.GetCollectionItemsAsync("bs-1",
            LibraryQuery.Default with { Sort = LibrarySort.DateAdded, Descending = true, UnwatchedOnly = true }, 0, 100,
            CancellationToken.None);

        Assert.Equal(1234, page.TotalCount);
        Assert.Equal("/jellyfin/Items", stub.Requests[0].Path);
        Assert.Equal(
            "?userId=user-1&parentId=bs-1&sortBy=DateCreated,SortName&sortOrder=Descending&filters=IsUnplayed&fields=UserData&startIndex=0&limit=100&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1",
            stub.Requests[0].Query);
    }

    [Fact]
    public async Task BoxSetItemsMapToCollectionKind()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        var page = await server.GetLibraryItemsAsync(Movies, LibraryQuery.Default, 40, 20, CancellationToken.None);

        Assert.Equal(MediaItemKind.Collection, page.Items.Single(i => i.Id == "bs-1").Kind);
    }

    [Fact]
    public async Task FavoriteComesFromUserData()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("items-page.json"));

        var page = await server.GetLibraryItemsAsync(Movies, LibraryQuery.Default, 40, 20, CancellationToken.None);

        Assert.True(page.Items.Single(i => i.Id == "bs-1").IsFavorite);
        Assert.False(page.Items.Single(i => i.Id == "series-1").IsFavorite); // UserData without IsFavorite
        Assert.False(page.Items.Single(i => i.Id == "movie-3").IsFavorite);  // no UserData at all
    }

    [Fact]
    public async Task LatestParsesBareArray()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("latest.json"));

        var items = await server.GetLatestAsync("lib-movies", 16, CancellationToken.None);

        Assert.Equal(["movie-1", "movie-2"], items.Select(i => i.Id));
        Assert.Equal(TimeSpan.FromMinutes(156), items[1].Runtime);
        Assert.Equal("/jellyfin/Items/Latest", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&parentId=lib-movies&limit=16&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1", stub.Requests[0].Query);
    }

    [Fact]
    public async Task EpisodesMapSeasonsIncludingSpecials()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("episodes.json"));

        var items = await server.GetEpisodesAsync("series-1", CancellationToken.None);

        Assert.Equal([1, 1, 0], items.Select(i => i.SeasonNumber));
        Assert.Null(items[2].Runtime);
        Assert.Equal("The lights come back over the fjord.", items[0].Overview);
        Assert.Null(items[1].Overview);
        Assert.Null(items[0].Placement);
        Assert.Equal(new SpecialPlacement(1, null, 2), items[2].Placement);
        Assert.Equal("/jellyfin/Shows/series-1/Episodes", stub.Requests[0].Path);
        Assert.Equal("?userId=user-1&fields=UserData,Overview,SpecialEpisodeNumbers&isMissing=false&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1", stub.Requests[0].Query);
    }

    [Fact]
    public async Task ExpiredTokenOnBrowseThrowsAuthExpired()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.Unauthorized);

        await Assert.ThrowsAsync<AuthExpiredException>(() => server.GetLibrariesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task IdsAreEscapedInPathsAndQueries()
    {
        var (server, stub) = Create();
        stub.EnqueueOk(Fixture("episodes.json"));

        await server.GetEpisodesAsync("a/b c", CancellationToken.None);

        Assert.Equal("/jellyfin/Shows/a%2Fb%20c/Episodes", stub.Requests[0].Message.RequestUri!.AbsolutePath);
    }
}
