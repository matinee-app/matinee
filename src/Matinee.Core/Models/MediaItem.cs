namespace Matinee.Core;

public enum MediaItemKind { Movie, Series, Season, Episode, Collection, Other, Playlist }

/// <summary><see cref="Poster"/> is 2:3, <see cref="Landscape"/> 16:9 (episode screenshot or thumb).
/// <see cref="SeasonId"/> and <see cref="SeasonName"/> are set for episodes only, <see cref="CanDelete"/> (the user may
/// delete it from the server) for playlists only.</summary>
public sealed record MediaItem(
    string Id,
    string Name,
    MediaItemKind Kind,
    string? SeriesId,
    string? SeriesName,
    int? SeasonNumber,
    int? EpisodeNumber,
    TimeSpan? Runtime,
    TimeSpan? ResumePosition,
    bool Played,
    ImageRef? Poster = null,
    ImageRef? Landscape = null,
    ImageRef? Backdrop = null,
    bool IsFavorite = false,
    string? SeasonId = null,
    string? SeasonName = null,
    string? Overview = null,
    SpecialPlacement? Placement = null,
    bool CanDelete = false);

/// <summary>Where a special (season 0) airs within the numbered seasons, as the server's metadata says: before episode
/// <see cref="AirsBeforeEpisode"/> of season <see cref="AirsBeforeSeason"/> (or before that whole season), or after
/// season <see cref="AirsAfterSeason"/>. See <see cref="Episodes.AiredOrder"/>.</summary>
public sealed record SpecialPlacement(int? AirsBeforeSeason, int? AirsAfterSeason, int? AirsBeforeEpisode);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount);

public enum ImageKind { Primary, Backdrop, Thumb }

/// <summary>An image the server listed for an item. <see cref="Tag"/> changes whenever the image changes,
/// so it doubles as a cache key. Only created when the server gave a tag: no ref, no request.</summary>
public sealed record ImageRef(string ItemId, ImageKind Kind, string Tag);
