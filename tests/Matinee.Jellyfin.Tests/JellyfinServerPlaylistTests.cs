using System.Net;
using System.Text.Json;
using Matinee.Core;
using static Matinee.Jellyfin.Tests.JellyfinServerBrowsingTests;

namespace Matinee.Jellyfin.Tests;

public class JellyfinServerPlaylistTests
{
    [Fact]
    public async Task PlaylistItemsComeInPlaylistOrderVideoOnly()
    {
        var (server, stub) = Create();
        stub.EnqueueOk("""
            {"Items":[
              {"Id":"e2","Type":"Episode","Name":"Two"},
              {"Id":"a1","Type":"Audio","Name":"Song"},
              {"Id":"m1","Type":"Movie","Name":"Film"},
              {"Id":"v1","Type":"Video","Name":"Clip"},
              {"Id":"b1","Type":"Book","Name":"Novel"}
            ],"TotalRecordCount":5}
            """);

        var items = await server.GetPlaylistItemsAsync("p 1", CancellationToken.None);

        Assert.Equal(["e2", "m1", "v1"], items.Select(i => i.Id));
        var request = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Get, request.Message.Method);
        Assert.Equal("/jellyfin/Playlists/p%201/Items", request.Path);
        Assert.Contains("userId=user-1", request.Query);
        Assert.Contains("fields=UserData", request.Query);
    }

    [Fact]
    public async Task PlaylistsListsVideoPlaylistsByName()
    {
        var (server, stub) = Create();
        stub.EnqueueOk("""{"Items":[{"Id":"p1","Type":"Playlist","Name":"Marathon"}],"TotalRecordCount":1}""");

        var playlists = await server.GetPlaylistsAsync(CancellationToken.None);

        var playlist = Assert.Single(playlists);
        Assert.Equal(("p1", "Marathon", MediaItemKind.Playlist), (playlist.Id, playlist.Name, playlist.Kind));
        var request = Assert.Single(stub.Requests);
        Assert.Equal("/jellyfin/Items", request.Path);
        Assert.Contains("userId=user-1", request.Query);
        Assert.Contains("includeItemTypes=Playlist", request.Query);
        Assert.Contains("recursive=true", request.Query);
        Assert.Contains("mediaTypes=Video", request.Query);
        Assert.Contains("sortBy=SortName", request.Query);
    }

    [Fact]
    public async Task CreatePlaylistPostsNameItemsAndVideo()
    {
        var (server, stub) = Create();
        stub.EnqueueOk("""{"Id":"p9"}""");

        var id = await server.CreatePlaylistAsync("Marathon", ["m1"], CancellationToken.None);

        Assert.Equal("p9", id);
        var request = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Post, request.Message.Method);
        Assert.Equal("/jellyfin/Playlists", request.Path);
        Assert.Equal(TokenHeader, request.Authorization);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("Marathon", body.RootElement.GetProperty("Name").GetString());
        Assert.Equal(["m1"], body.RootElement.GetProperty("Ids").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("user-1", body.RootElement.GetProperty("UserId").GetString());
        Assert.Equal("Video", body.RootElement.GetProperty("MediaType").GetString());
    }

    [Fact]
    public async Task AddToPlaylistPostsIds()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.NoContent);

        await server.AddToPlaylistAsync("p1", ["m1", "s1"], CancellationToken.None);

        var request = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Post, request.Message.Method);
        Assert.Equal("/jellyfin/Playlists/p1/Items", request.Path);
        Assert.Contains("ids=m1,s1", Uri.UnescapeDataString(request.Query));
        Assert.Contains("userId=user-1", request.Query);
    }

    [Fact]
    public async Task AddToMissingPlaylistThrowsHttpError()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.NotFound);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            server.AddToPlaylistAsync("gone", ["m1"], CancellationToken.None));

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
    }
}
