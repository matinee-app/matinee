namespace Matinee.Jellyfin.Dto;

/// <summary>A Jellyfin BaseItemDto, trimmed to what Matinee reads. List responses fill the browsing fields;
/// the single-item endpoint also fills the detail fields (overview, media sources, chapters).</summary>
internal sealed class ItemDto
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public string? Type { get; init; }
    public string? PlaylistItemId { get; init; }
    public bool? CanDelete { get; init; }
    public string? CollectionType { get; init; }
    public string? SeriesId { get; init; }
    public string? SeriesName { get; init; }
    public string? SeasonId { get; init; }
    public string? SeasonName { get; init; }
    public int? ParentIndexNumber { get; init; }
    public int? IndexNumber { get; init; }
    // Specials only, with fields=SpecialEpisodeNumbers: where the special airs among the numbered seasons.
    public int? AirsBeforeSeasonNumber { get; init; }
    public int? AirsAfterSeasonNumber { get; init; }
    public int? AirsBeforeEpisodeNumber { get; init; }
    public long? RunTimeTicks { get; init; }
    public UserItemDataDto? UserData { get; init; }

    // Images
    public Dictionary<string, string>? ImageTags { get; init; }
    public List<string>? BackdropImageTags { get; init; }
    public string? SeriesPrimaryImageTag { get; init; }
    public string? ParentThumbItemId { get; init; }
    public string? ParentThumbImageTag { get; init; }
    public string? ParentBackdropItemId { get; init; }
    public List<string>? ParentBackdropImageTags { get; init; }

    // Details
    public string? Overview { get; init; }
    public int? ProductionYear { get; init; }
    public List<string>? Genres { get; init; }
    public string? OfficialRating { get; init; }
    public List<MediaSourceDto>? MediaSources { get; init; }
    public List<ChapterDto>? Chapters { get; init; }
    public float? CommunityRating { get; init; }
    public float? CriticRating { get; init; }
    public List<string>? Taglines { get; init; }
    public List<NamedDto>? Studios { get; init; }
    public List<PersonDto>? People { get; init; }
    public int? LocalTrailerCount { get; init; }
    public List<MediaUrlDto>? RemoteTrailers { get; init; }

    /// <summary>Media source id → width (as text) → the trickplay info for that width.</summary>
    public Dictionary<string, Dictionary<string, TrickplayInfoDto>>? Trickplay { get; init; }
}

internal sealed record TrickplayInfoDto(int Width, int Height, int TileWidth, int TileHeight, int ThumbnailCount, int Interval);

internal sealed record UserItemDataDto(long PlaybackPositionTicks, bool Played, bool IsFavorite = false);

internal sealed record ItemsResultDto(IReadOnlyList<ItemDto>? Items, int TotalRecordCount);

/// <summary>The legacy <c>Items/Filters</c> reply: the values a parent's items have.</summary>
internal sealed record QueryFiltersDto(IReadOnlyList<string>? Genres, IReadOnlyList<string>? OfficialRatings, IReadOnlyList<int>? Years);
