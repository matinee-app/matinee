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
    Task SetPlayedAsync(string itemId, bool played, CancellationToken ct);
    Task SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct);
    Task ReportPlaybackStartAsync(PlaybackReport report, CancellationToken ct);
    Task ReportPlaybackProgressAsync(PlaybackReport report, CancellationToken ct);
    Task ReportPlaybackStoppedAsync(PlaybackReport report, CancellationToken ct);
    Uri GetImageUri(ImageRef image, int maxWidth);
}
