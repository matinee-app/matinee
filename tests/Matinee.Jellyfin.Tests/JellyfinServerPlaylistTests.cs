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
              {"Id":"e2","PlaylistItemId":"entry2","Type":"Episode","Name":"Two"},
              {"Id":"a1","Type":"Audio","Name":"Song"},
              {"Id":"m1","Type":"Movie","Name":"Film"},
              {"Id":"v1","Type":"Video","Name":"Clip"},
              {"Id":"b1","Type":"Book","Name":"Novel"}
            ],"TotalRecordCount":5}
            """);

        var items = await server.GetPlaylistItemsAsync("p 1", CancellationToken.None);

        Assert.Equal(["e2", "m1", "v1"], items.Select(i => i.Item.Id));
        Assert.Equal("entry2", items[0].Id);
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
        stub.EnqueueOk("""{"Items":[{"Id":"p1","Type":"Playlist","Name":"Marathon","CanDelete":true}],"TotalRecordCount":1}""");

        var playlists = await server.GetPlaylistsAsync(CancellationToken.None);

        var playlist = Assert.Single(playlists);
        Assert.Equal(("p1", "Marathon", MediaItemKind.Playlist), (playlist.Id, playlist.Name, playlist.Kind));
        Assert.True(playlist.CanDelete);
        var request = Assert.Single(stub.Requests);
        Assert.Contains("fields=CanDelete", request.Query);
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

    [Fact]
    public async Task RemoveSendsTheEntryId()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.NoContent);

        await server.RemoveFromPlaylistAsync("p1", "entry1", CancellationToken.None);

        var request = Assert.Single(stub.Requests);
        Assert.Equal((HttpMethod.Delete, "/jellyfin/Playlists/p1/Items", "?entryIds=entry1"),
            (request.Message.Method, request.Path, request.Query));
    }

    [Fact]
    public async Task RenameSendsOnlyTheName()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.NoContent);

        await server.RenamePlaylistAsync("p1", "Weekend", CancellationToken.None);

        var request = Assert.Single(stub.Requests);
        Assert.Equal((HttpMethod.Post, "/jellyfin/Playlists/p1"), (request.Message.Method, request.Path));
        Assert.Equal("""{"Name":"Weekend"}""", request.Body); // an "Ids" or "Users", even empty, would clear them
    }

    [Fact]
    public async Task DeleteDeletesTheItem()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.NoContent);

        await server.DeletePlaylistAsync("p1", CancellationToken.None);

        var request = Assert.Single(stub.Requests);
        Assert.Equal((HttpMethod.Delete, "/jellyfin/Items/p1"), (request.Message.Method, request.Path));
    }

    [Fact]
    public async Task ARefusedDeleteIsNotAnExpiredSession()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.Unauthorized).EnqueueOk("""{"Items":[]}""");

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => server.DeletePlaylistAsync("p1", CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
    }

    [Fact]
    public async Task ADeleteWithAnExpiredSessionSaysSo()
    {
        var (server, stub) = Create();
        stub.Enqueue(HttpStatusCode.Unauthorized).Enqueue(HttpStatusCode.Unauthorized);

        await Assert.ThrowsAsync<AuthExpiredException>(() => server.DeletePlaylistAsync("p1", CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"UserId":"user-1","CanEdit":true}""", true)]
    [InlineData(HttpStatusCode.OK, """{"UserId":"user-1","CanEdit":false}""", false)]
    [InlineData(HttpStatusCode.NotFound, "", false)]
    [InlineData(HttpStatusCode.Forbidden, "", false)]
    public async Task CanEditAsksForTheUsersOwnPermission(HttpStatusCode status, string body, bool expected)
    {
        var (server, stub) = Create();
        if (status == HttpStatusCode.OK) stub.EnqueueOk(body);
        else stub.Enqueue(status);

        Assert.Equal(expected, await server.CanEditPlaylistAsync("p1", CancellationToken.None));

        Assert.Equal("/jellyfin/Playlists/p1/Users/user-1", Assert.Single(stub.Requests).Path);
    }

    // ---- Moving ----

    /// <summary>A playlist as Jellyfin keeps and moves it (PlaylistManager.MoveItemAsync), by version.</summary>
    private sealed class PlaylistServer(string version, IEnumerable<string> entries) : HttpMessageHandler
    {
        public List<string> Entries { get; private set; } = [.. entries];
        public int Moves { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var parts = request.RequestUri!.AbsolutePath.Split('/');
            if (request.Method == HttpMethod.Post)
            {
                Move(parts[^3], int.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }
            var items = Entries.Select(e => new { Id = "item-" + e, PlaylistItemId = e, Type = e[0] == 'a' ? "Audio" : "Movie", Name = e });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { Items = items, TotalRecordCount = Entries.Count })),
            });
        }

        private void Move(string entry, int index)
        {
            Moves++;
            var old = Entries.IndexOf(entry);
            if (old == index) return;
            int at;
            if (version == "10.10.0") at = index;
            else if (version == "10.10.7") at = Entries.IndexOf(Entries[index > old ? index : Math.Max(index - 1, 0)]) + 1;
            else at = index == 0 ? 0 : index - 1 + 1;
            var list = Entries.ToList();
            list.Remove(entry);
            if (index >= list.Count) list.Add(entry);
            else list.Insert(at, entry);
            Entries = list;
        }
    }

    [Theory]
    [InlineData("10.10.0")]
    [InlineData("10.10.7")]
    [InlineData("10.11.0")]
    public async Task EveryMoveEndsUpWhereItWasAskedOnEveryVersion(string version)
    {
        for (var count = 1; count <= 6; count++)
        for (var from = 0; from < count; from++)
        for (var to = 0; to < count; to++)
        {
            var entries = Enumerable.Range(0, count).Select(i => $"e{i}").ToList();
            var handler = new PlaylistServer(version, entries);
            var server = new JellyfinServer(new HttpClient(handler), Session, Client);
            var wanted = entries.ToList();
            wanted.RemoveAt(from);
            wanted.Insert(to, $"e{from}");

            await server.MoveInPlaylistAsync("p1", $"e{from}", to == 0 ? null : wanted[to - 1], CancellationToken.None);

            Assert.Equal(wanted, handler.Entries);
            if (version != "10.10.7") Assert.Equal(from == to ? 0 : 1, handler.Moves);
        }
    }

    [Fact]
    public async Task AMoveCountsTheEntriesMatineeDoesntShow()
    {
        var handler = new PlaylistServer("10.11.0", ["a1", "m1", "a2", "a3", "m2", "m3"]);
        var server = new JellyfinServer(new HttpClient(handler), Session, Client);

        await server.MoveInPlaylistAsync("p1", "m3", "m1", CancellationToken.None);

        Assert.Equal(["a1", "m1", "m3", "a2", "a3", "m2"], handler.Entries);
    }

    [Theory]
    [InlineData("gone", "m1")]
    [InlineData("m1", "gone")]
    public async Task MovingWithAnEntryThatsGoneThrows(string entry, string after)
    {
        var handler = new PlaylistServer("10.11.0", ["m1", "m2"]);
        var server = new JellyfinServer(new HttpClient(handler), Session, Client);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => server.MoveInPlaylistAsync("p1", entry, after, CancellationToken.None));

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Equal(["m1", "m2"], handler.Entries);
    }
}
