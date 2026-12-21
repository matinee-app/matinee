using System.Net;
using System.Text.Json.Serialization.Metadata;
using Matinee.Core;
using Matinee.Jellyfin.Dto;
using Matinee.Jellyfin.Mapping;

namespace Matinee.Jellyfin;

/// <summary><see cref="IMediaServer"/> over the Jellyfin 10.10+ REST API. Every request carries the token header.</summary>
public sealed class JellyfinServer(HttpClient http, JellyfinSession session, JellyfinClientInfo client) : IMediaServer
{
    private string UserId => Uri.EscapeDataString(session.UserId);

    public async Task<IReadOnlyList<MediaLibrary>> GetLibrariesAsync(CancellationToken ct)
    {
        var result = await GetAsync($"UserViews?userId={UserId}", JellyfinJsonContext.Default.ItemsResultDto, ct).ConfigureAwait(false);
        return (result.Items ?? []).Select(ItemMapper.ToLibrary).OfType<MediaLibrary>().ToList();
    }

    public async Task<IReadOnlyList<MediaItem>> GetNextUpAsync(int limit, CancellationToken ct) =>
        await GetItemsAsync($"Shows/NextUp?userId={UserId}&limit={limit}&fields=UserData", ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<MediaItem>> GetResumeAsync(int limit, CancellationToken ct) =>
        await GetItemsAsync($"UserItems/Resume?userId={UserId}&limit={limit}&mediaTypes=Video", ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<MediaItem>> GetLatestAsync(string libraryId, int limit, CancellationToken ct)
    {
        var items = await GetAsync($"Items/Latest?userId={UserId}&parentId={Esc(libraryId)}&limit={limit}{ImageParams}",
            JellyfinJsonContext.Default.ListItemDto, ct).ConfigureAwait(false);
        return ItemMapper.ToItems(items);
    }

    public Task<PagedResult<MediaItem>> GetLibraryItemsAsync(MediaLibrary library, LibraryQuery query, int startIndex, int limit,
        CancellationToken ct)
    {
        return GetPageAsync(
            $"Items?userId={UserId}&parentId={Esc(library.Id)}&recursive=true&includeItemTypes={LibraryTypes(library.Kind)}" +
            LibraryQueryParams.Build(library.Kind, query), startIndex, limit, ct,
            library.Kind == LibraryKind.Playlists ? "UserData,CanDelete" : "UserData");
    }

    /// <summary>Video: home-video ("Other") libraries. A collections library lists the collections themselves, the
    /// playlists view its video playlists (audio ones are left out).</summary>
    private static string LibraryTypes(LibraryKind kind) => kind switch
    {
        LibraryKind.Collections => "BoxSet",
        LibraryKind.Playlists => "Playlist&mediaTypes=Video",
        _ => "Movie,Series,Video",
    };

    /// <summary>Movies and shows from every library (a genre's grid).</summary>
    public Task<PagedResult<MediaItem>> GetItemsAsync(LibraryQuery query, int startIndex, int limit, CancellationToken ct) =>
        GetPageAsync($"Items?userId={UserId}&recursive=true&includeItemTypes=Movie,Series" + LibraryQueryParams.Build(null, query),
            startIndex, limit, ct);

    /// <summary>The legacy <c>Items/Filters</c> endpoint: one small reply with names, ratings and years (the newer
    /// <c>Filters2</c> adds ids Matinee doesn't use).</summary>
    public async Task<LibraryFilterOptions> GetFilterOptionsAsync(string? parentId, LibraryKind? kind, CancellationToken ct)
    {
        var relative = $"Items/Filters?userId={UserId}";
        if (parentId is not null) relative += $"&parentId={Esc(parentId)}";
        if (kind is { } k) relative += $"&includeItemTypes={LibraryTypes(k)}";
        else if (parentId is null) relative += "&includeItemTypes=Movie,Series";
        var result = await GetAsync(relative, JellyfinJsonContext.Default.QueryFiltersDto, ct).ConfigureAwait(false);
        return new LibraryFilterOptions(
            (result.Genres ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).ToList(),
            (result.OfficialRatings ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).ToList(),
            (result.Years ?? []).Where(y => y > 0).Distinct().OrderDescending().ToList());
    }

    /// <summary>A collection's direct members, whatever their type (movies and shows mixed).</summary>
    public Task<PagedResult<MediaItem>> GetCollectionItemsAsync(string collectionId, LibraryQuery query, int startIndex, int limit,
        CancellationToken ct) =>
        GetPageAsync($"Items?userId={UserId}&parentId={Esc(collectionId)}" + LibraryQueryParams.Build(null, query), startIndex, limit, ct);

    private async Task<PagedResult<MediaItem>> GetPageAsync(string relative, int startIndex, int limit, CancellationToken ct,
        string fields = "UserData")
    {
        var result = await GetAsync($"{relative}&fields={fields}&startIndex={startIndex}&limit={limit}{ImageParams}",
            JellyfinJsonContext.Default.ItemsResultDto, ct).ConfigureAwait(false);
        return new PagedResult<MediaItem>(ItemMapper.ToItems(result.Items), result.TotalRecordCount);
    }

    public async Task<IReadOnlyList<MediaItem>> GetEpisodesAsync(string seriesId, CancellationToken ct) =>
        await GetItemsAsync($"Shows/{Esc(seriesId)}/Episodes?userId={UserId}&fields=UserData,Overview,SpecialEpisodeNumbers&isMissing=false", ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<MediaItem>> GetSeasonsAsync(string seriesId, CancellationToken ct) =>
        await GetItemsAsync($"Shows/{Esc(seriesId)}/Seasons?userId={UserId}&fields=UserData", ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<MediaItem>> SearchAsync(string query, SearchKind kind, int limit, CancellationToken ct) =>
        await GetItemsAsync(
            $"Items?userId={UserId}&searchTerm={Esc(query)}&includeItemTypes={ItemType(kind)}&recursive=true&limit={limit}", ct)
            .ConfigureAwait(false);

    private static string ItemType(SearchKind kind) => kind switch
    {
        SearchKind.Movie => "Movie",
        SearchKind.Series => "Series",
        SearchKind.Episode => "Episode",
        SearchKind.Collection => "BoxSet",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The people endpoint, asking only for each person's photo.</summary>
    public async Task<IReadOnlyList<Person>> SearchPeopleAsync(string query, int limit, CancellationToken ct)
    {
        var result = await GetAsync($"Persons?userId={UserId}&searchTerm={Esc(query)}&limit={limit}&enableImageTypes=Primary&imageTypeLimit=1",
            JellyfinJsonContext.Default.ItemsResultDto, ct).ConfigureAwait(false);
        return result.Items?.Select(ItemMapper.ToPerson).ToList() ?? [];
    }

    /// <summary>The playback fields plus what only the details page shows (people, studios, taglines, trailers).</summary>
    public async Task<MediaItemDetails> GetItemDetailsAsync(string itemId, CancellationToken ct) =>
        ItemMapper.ToDetails(
            await GetFullItemAsync(itemId, ct, ",People,Studios,Taglines,RemoteTrailers,LocalTrailerCount").ConfigureAwait(false),
            session.ServerUri, AuthorizationHeader);

    /// <summary>Movies and shows the person is in (cast or crew), with the library toolbar's sort and filters.</summary>
    public Task<PagedResult<MediaItem>> GetPersonItemsAsync(string personId, LibraryQuery query, int startIndex, int limit,
        CancellationToken ct) =>
        GetPageAsync($"Items?userId={UserId}&personIds={Esc(personId)}&recursive=true&includeItemTypes=Movie,Series" +
            LibraryQueryParams.Build(null, query), startIndex, limit, ct);

    public async Task<IReadOnlyList<MediaItem>> GetSimilarAsync(string itemId, int limit, CancellationToken ct) =>
        await GetItemsAsync($"Items/{Esc(itemId)}/Similar?userId={UserId}&limit={limit}&fields=UserData", ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<MediaItem>> GetLocalTrailersAsync(string itemId, CancellationToken ct) =>
        ItemMapper.ToItems(await GetAsync($"Items/{Esc(itemId)}/LocalTrailers?userId={UserId}", JellyfinJsonContext.Default.ListItemDto, ct)
            .ConfigureAwait(false));

    /// <summary>Images need no token, so the URI is safe to hand to an image loader or cache. The tag makes
    /// the URL change whenever the image does.</summary>
    public Uri GetImageUri(ImageRef image, int maxWidth)
    {
        var path = image.Kind == ImageKind.Backdrop ? "Backdrop/0" : image.Kind.ToString();
        return new Uri(session.ServerUri,
            $"Items/{Esc(image.ItemId)}/Images/{path}?tag={Esc(image.Tag)}&maxWidth={maxWidth}&quality=90");
    }

    /// <summary>Always the original file via the static stream URL: never a transcode.</summary>
    public async Task<IReadOnlyList<PlaybackSource>> GetPlaybackSourcesAsync(string itemId, CancellationToken ct) =>
        ItemMapper.ToPlaybackSources(await GetFullItemAsync(itemId, ct).ConfigureAwait(false), session.ServerUri, AuthorizationHeader);

    private Task<ItemDto> GetFullItemAsync(string itemId, CancellationToken ct, string extraFields = "") =>
        GetAsync($"Items/{Esc(itemId)}?userId={UserId}&fields=MediaSources,MediaStreams,Chapters,Overview,Genres,Trickplay{extraFields}",
            JellyfinJsonContext.Default.ItemDto, ct);

    private string AuthorizationHeader => JellyfinHttp.AuthorizationHeader(client, session.AccessToken);

    /// <summary>List endpoints ask for one tag per image type, which is what the image refs are built from.</summary>
    private const string ImageParams = "&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1";

    private async Task<IReadOnlyList<MediaItem>> GetItemsAsync(string relative, CancellationToken ct)
    {
        var result = await GetAsync(relative + ImageParams, JellyfinJsonContext.Default.ItemsResultDto, ct).ConfigureAwait(false);
        return ItemMapper.ToItems(result.Items);
    }

    /// <summary>Intro/outro media segments (Jellyfin 10.10+). Servers without segment support (404) give none.</summary>
    public async Task<IReadOnlyList<SkipSegment>> GetSegmentsAsync(string itemId, CancellationToken ct)
    {
        try
        {
            var result = await GetAsync($"MediaSegments/{Esc(itemId)}", JellyfinJsonContext.Default.MediaSegmentsResultDto, ct)
                .ConfigureAwait(false);
            return (result.Items ?? []).Select(ItemMapper.ToSegment).OfType<SkipSegment>().ToList();
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }
    }

    public Task ReportPlaybackStartAsync(PlaybackReport report, CancellationToken ct) => ReportAsync("Sessions/Playing", report, ct);

    public Task ReportPlaybackProgressAsync(PlaybackReport report, CancellationToken ct) => ReportAsync("Sessions/Playing/Progress", report, ct);

    public Task ReportPlaybackStoppedAsync(PlaybackReport report, CancellationToken ct) => ReportAsync("Sessions/Playing/Stopped", report, ct);

    /// <summary>One of the server's trickplay tile sheets (a JPEG). Unlike other images it needs the token.</summary>
    public async Task<byte[]> GetTrickplayTileAsync(string itemId, string mediaSourceId, int width, int tileIndex, CancellationToken ct)
    {
        using var request = JellyfinHttp.Request(HttpMethod.Get, session.ServerUri,
            $"Videos/{Esc(itemId)}/Trickplay/{width}/{tileIndex}.jpg?mediaSourceId={Esc(mediaSourceId)}", client, session.AccessToken);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        JellyfinHttp.EnsureSuccess(response, request);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    private static readonly HashSet<string> PlaylistVideoTypes = new(["Movie", "Episode", "Video"], StringComparer.Ordinal);

    /// <summary>The playlist endpoint lists the entries in the playlist's order (the Items endpoint with the playlist as
    /// parent would sort them).</summary>
    public async Task<IReadOnlyList<PlaylistEntry>> GetPlaylistItemsAsync(string playlistId, CancellationToken ct)
    {
        var result = await GetAsync($"Playlists/{Esc(playlistId)}/Items?userId={UserId}&fields=UserData{ImageParams}",
            JellyfinJsonContext.Default.ItemsResultDto, ct).ConfigureAwait(false);
        return result.Items?.Where(i => i.Type is { } type && PlaylistVideoTypes.Contains(type))
            .Select(i => new PlaylistEntry(EntryId(i), ItemMapper.ToItem(i))).ToList() ?? [];
    }

    public async Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync(CancellationToken ct) =>
        await GetItemsAsync($"Items?userId={UserId}&includeItemTypes=Playlist&recursive=true&mediaTypes=Video&sortBy=SortName&fields=CanDelete", ct)
            .ConfigureAwait(false);

    public async Task<string> CreatePlaylistAsync(string name, IReadOnlyList<string> itemIds, CancellationToken ct)
    {
        var body = JellyfinHttp.Json(new CreatePlaylistRequest(name, itemIds, session.UserId, "Video"),
            JellyfinJsonContext.Default.CreatePlaylistRequest);
        using var request = JellyfinHttp.Request(HttpMethod.Post, session.ServerUri, "Playlists", client, session.AccessToken, body);
        var result = await JellyfinHttp.SendAsync(http, request, JellyfinJsonContext.Default.CreatePlaylistResultDto, ct).ConfigureAwait(false);
        return result.Id;
    }

    public async Task AddToPlaylistAsync(string playlistId, IReadOnlyList<string> itemIds, CancellationToken ct)
    {
        var ids = string.Join(',', itemIds.Select(Esc));
        using var request = JellyfinHttp.Request(HttpMethod.Post, session.ServerUri,
            $"Playlists/{Esc(playlistId)}/Items?ids={ids}&userId={UserId}", client, session.AccessToken);
        await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
    }

    private static string EntryId(ItemDto item) => item.PlaylistItemId ?? item.Id;

    public async Task RemoveFromPlaylistAsync(string playlistId, string entryId, CancellationToken ct)
    {
        using var request = JellyfinHttp.Request(HttpMethod.Delete, session.ServerUri,
            $"Playlists/{Esc(playlistId)}/Items?entryIds={Esc(entryId)}", client, session.AccessToken);
        await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
    }

    /// <summary>How many times a move is corrected before giving up; Jellyfin 10.10's worst case takes two.</summary>
    private const int MaxMoveCorrections = 4;

    /// <summary>Jellyfin moves an entry to an index among every entry the user may see, music included, so the index comes
    /// from its list as it is now. 10.10.3–10.10.7 then miss: an entry moved down lands one place too low, and one moved
    /// to the top lands second. So the order is read back, and put right by moving the first entry that's out of
    /// place.</summary>
    public async Task MoveInPlaylistAsync(string playlistId, string entryId, string? afterEntryId, CancellationToken ct)
    {
        var order = await PlaylistOrderAsync(playlistId, ct).ConfigureAwait(false);
        var wanted = order.ToList();
        if (!wanted.Remove(entryId)) throw EntryGone();
        var at = afterEntryId is null ? 0 : wanted.IndexOf(afterEntryId) + 1;
        if (at == 0 && afterEntryId is not null) throw EntryGone();
        wanted.Insert(at, entryId);
        if (order.SequenceEqual(wanted)) return;

        await MoveAsync(entryId, at).ConfigureAwait(false);
        for (var correction = 0; ; correction++)
        {
            order = await PlaylistOrderAsync(playlistId, ct).ConfigureAwait(false);
            if (order.SequenceEqual(wanted)) return;
            // Still wrong, or changed by someone else meanwhile: the caller reloads and shows what is there.
            if (correction == MaxMoveCorrections || !order.Order().SequenceEqual(wanted.Order()))
                throw new InvalidDataException("The playlist isn't in the order asked for.");
            var off = Enumerable.Range(0, order.Count).First(i => order[i] != wanted[i]);
            // Up to any place but the first is right on every version; the first place is reached by moving its holder down.
            if (off == 0 && order[1] == wanted[0]) await MoveAsync(order[0], 1).ConfigureAwait(false);
            else await MoveAsync(wanted[off], off).ConfigureAwait(false);
        }

        async Task MoveAsync(string entry, int index)
        {
            using var request = JellyfinHttp.Request(HttpMethod.Post, session.ServerUri,
                $"Playlists/{Esc(playlistId)}/Items/{Esc(entry)}/Move/{index}", client, session.AccessToken);
            await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
        }

        static HttpRequestException EntryGone() => new("The playlist entry is no longer there.", null, HttpStatusCode.NotFound);
    }

    /// <summary>Every entry the user may see, whatever its type, as Jellyfin counts them for a move.</summary>
    private async Task<IReadOnlyList<string>> PlaylistOrderAsync(string playlistId, CancellationToken ct)
    {
        var result = await GetAsync($"Playlists/{Esc(playlistId)}/Items?userId={UserId}&enableImages=false&enableUserData=false",
            JellyfinJsonContext.Default.ItemsResultDto, ct).ConfigureAwait(false);
        return result.Items?.Select(EntryId).ToList() ?? [];
    }

    public async Task RenamePlaylistAsync(string playlistId, string name, CancellationToken ct)
    {
        var body = JellyfinHttp.Json(new RenamePlaylistRequest(name), JellyfinJsonContext.Default.RenamePlaylistRequest);
        using var request = JellyfinHttp.Request(HttpMethod.Post, session.ServerUri, $"Playlists/{Esc(playlistId)}", client,
            session.AccessToken, body);
        await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
    }

    /// <summary>Jellyfin answers 401 both to a user who may not delete the item and to an expired session. Only the second
    /// may send the user to login, so on a 401 the session is tried with another call.</summary>
    public async Task DeletePlaylistAsync(string playlistId, CancellationToken ct)
    {
        using var request = JellyfinHttp.Request(HttpMethod.Delete, session.ServerUri, $"Items/{Esc(playlistId)}", client,
            session.AccessToken);
        try
        {
            await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
        }
        catch (AuthExpiredException)
        {
            await GetLibrariesAsync(ct).ConfigureAwait(false); // throws AuthExpiredException again when it has expired
            throw new HttpRequestException("Jellyfin refused to delete the playlist.", null, HttpStatusCode.Forbidden);
        }
    }

    /// <summary>Jellyfin says yes to the owner, answers with the share for someone it's shared with, and 403 or 404 for
    /// anyone else (a public playlist).</summary>
    public async Task<bool> CanEditPlaylistAsync(string playlistId, CancellationToken ct)
    {
        try
        {
            return (await GetAsync($"Playlists/{Esc(playlistId)}/Users/{UserId}", JellyfinJsonContext.Default.PlaylistPermissionsDto, ct)
                .ConfigureAwait(false)).CanEdit;
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>For a series or season Jellyfin marks every episode in it.</summary>
    public Task SetPlayedAsync(string itemId, bool played, CancellationToken ct) =>
        SendUserDataAsync(played, $"UserPlayedItems/{Esc(itemId)}?userId={UserId}", ct);

    public Task SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct) =>
        SendUserDataAsync(favorite, $"UserFavoriteItems/{Esc(itemId)}?userId={UserId}", ct);

    /// <summary>POST sets the flag, DELETE clears it.</summary>
    private async Task SendUserDataAsync(bool on, string relative, CancellationToken ct)
    {
        using var request = JellyfinHttp.Request(on ? HttpMethod.Post : HttpMethod.Delete, session.ServerUri, relative, client,
            session.AccessToken);
        await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
    }

    private async Task ReportAsync(string relative, PlaybackReport report, CancellationToken ct)
    {
        var body = JellyfinHttp.Json(ItemMapper.ToReportDto(report), JellyfinJsonContext.Default.PlaybackReportDto);
        using var request = JellyfinHttp.Request(HttpMethod.Post, session.ServerUri, relative, client, session.AccessToken, body);
        await JellyfinHttp.SendAsync(http, request, ct).ConfigureAwait(false);
    }

    private async Task<T> GetAsync<T>(string relative, JsonTypeInfo<T> type, CancellationToken ct)
    {
        using var request = JellyfinHttp.Request(HttpMethod.Get, session.ServerUri, relative, client, session.AccessToken);
        return await JellyfinHttp.SendAsync(http, request, type, ct).ConfigureAwait(false);
    }

    private static string Esc(string value) => Uri.EscapeDataString(value);
}
