namespace Matinee.Core;

/// <summary>A media server (Jellyfin in v1; Emby/Plex later). Direct play only: no member ever asks for a transcode.</summary>
public interface IMediaServer
{
    Task<IReadOnlyList<MediaLibrary>> GetLibrariesAsync(CancellationToken ct);
    Task<IReadOnlyList<MediaItem>> GetNextUpAsync(int limit, CancellationToken ct);
    Task<IReadOnlyList<MediaItem>> GetResumeAsync(int limit, CancellationToken ct);
    Task<IReadOnlyList<MediaItem>> GetLatestAsync(string libraryId, int limit, CancellationToken ct);
    Task<PagedResult<MediaItem>> GetLibraryItemsAsync(MediaLibrary library, LibraryQuery query, int startIndex, int limit, CancellationToken ct);
    Task<PagedResult<MediaItem>> GetCollectionItemsAsync(string collectionId, LibraryQuery query, int startIndex, int limit, CancellationToken ct);
    /// <summary>Movies and shows from every library, sorted and filtered by <paramref name="query"/> (a genre's grid).</summary>
    Task<PagedResult<MediaItem>> GetItemsAsync(LibraryQuery query, int startIndex, int limit, CancellationToken ct);
    /// <summary>The genres, ratings and years under <paramref name="parentId"/> (a library with its
    /// <paramref name="kind"/>, or a collection with none), or across every library when both are null.</summary>
    Task<LibraryFilterOptions> GetFilterOptionsAsync(string? parentId, LibraryKind? kind, CancellationToken ct);
    Task<IReadOnlyList<MediaItem>> GetEpisodesAsync(string seriesId, CancellationToken ct);
    Task<IReadOnlyList<MediaItem>> GetSeasonsAsync(string seriesId, CancellationToken ct);
    /// <summary>Everything a details page shows, people and trailer links included.</summary>
    Task<MediaItemDetails> GetItemDetailsAsync(string itemId, CancellationToken ct);
    /// <summary>A person's movies and shows in the library, a page at a time.</summary>
    Task<PagedResult<MediaItem>> GetPersonItemsAsync(string personId, LibraryQuery query, int startIndex, int limit, CancellationToken ct);
    /// <summary>Titles like this one, best match first.</summary>
    Task<IReadOnlyList<MediaItem>> GetSimilarAsync(string itemId, int limit, CancellationToken ct);
    /// <summary>The trailer files that sit next to an item, each playable like any item.</summary>
    Task<IReadOnlyList<MediaItem>> GetLocalTrailersAsync(string itemId, CancellationToken ct);
    /// <summary>Titles of one <paramref name="kind"/> matching <paramref name="query"/>, best match first.</summary>
    Task<IReadOnlyList<MediaItem>> SearchAsync(string query, SearchKind kind, int limit, CancellationToken ct);
    /// <summary>People matching <paramref name="query"/>, each with their photo; no role (<see cref="Person.Role"/> is
    /// null).</summary>
    Task<IReadOnlyList<Person>> SearchPeopleAsync(string query, int limit, CancellationToken ct);
    /// <summary>Every version (media source) of an item, in the server's order, the default first. Throws
    /// <see cref="InvalidDataException"/> when there's none.</summary>
    Task<IReadOnlyList<PlaybackSource>> GetPlaybackSourcesAsync(string itemId, CancellationToken ct);
    Task<IReadOnlyList<SkipSegment>> GetSegmentsAsync(string itemId, CancellationToken ct);
    Task<byte[]> GetTrickplayTileAsync(string itemId, string mediaSourceId, int width, int tileIndex, CancellationToken ct);
    /// <summary>A playlist's movies, episodes and videos in the playlist's own order (audio and other items left out).</summary>
    Task<IReadOnlyList<PlaylistEntry>> GetPlaylistItemsAsync(string playlistId, CancellationToken ct);
    /// <summary>The user's video playlists by name.</summary>
    Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync(CancellationToken ct);
    /// <summary>Creates a video playlist holding <paramref name="itemIds"/>; returns its id.</summary>
    Task<string> CreatePlaylistAsync(string name, IReadOnlyList<string> itemIds, CancellationToken ct);
    /// <summary>Adds <paramref name="itemIds"/> to the end of a playlist. A show, season or collection is sent as is:
    /// the server decides what it stores.</summary>
    Task AddToPlaylistAsync(string playlistId, IReadOnlyList<string> itemIds, CancellationToken ct);
    /// <summary>Takes an entry (<see cref="PlaylistEntry.Id"/>) out of a playlist; the item itself stays.</summary>
    Task RemoveFromPlaylistAsync(string playlistId, string entryId, CancellationToken ct);
    /// <summary>Puts an entry right after <paramref name="afterEntryId"/>, or first when that is null. Relative, because
    /// a playlist can hold entries <see cref="GetPlaylistItemsAsync"/> leaves out, so places in its list aren't the
    /// server's. Throws when either entry is no longer there.</summary>
    Task MoveInPlaylistAsync(string playlistId, string entryId, string? afterEntryId, CancellationToken ct);
    Task RenamePlaylistAsync(string playlistId, string name, CancellationToken ct);
    /// <summary>Deletes a playlist, not what's in it. A refusal is an <see cref="HttpRequestException"/> with 403.</summary>
    Task DeletePlaylistAsync(string playlistId, CancellationToken ct);
    /// <summary>Whether the user may add to, remove from, reorder and rename a playlist (someone else's shared one may be
    /// read-only).</summary>
    Task<bool> CanEditPlaylistAsync(string playlistId, CancellationToken ct);
    Task SetPlayedAsync(string itemId, bool played, CancellationToken ct);
    Task SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct);
    Task ReportPlaybackStartAsync(PlaybackReport report, CancellationToken ct);
    Task ReportPlaybackProgressAsync(PlaybackReport report, CancellationToken ct);
    Task ReportPlaybackStoppedAsync(PlaybackReport report, CancellationToken ct);
    Uri GetImageUri(ImageRef image, int maxWidth);
}
