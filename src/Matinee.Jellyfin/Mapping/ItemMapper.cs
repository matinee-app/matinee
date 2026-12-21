using Matinee.Core;
using Matinee.Jellyfin.Dto;

namespace Matinee.Jellyfin.Mapping;

internal static class ItemMapper
{
    // Library types the v1 player doesn't support are hidden from the rail.
    private static readonly HashSet<string> UnsupportedCollections =
        new(["music", "photos", "musicvideos", "books", "livetv"], StringComparer.OrdinalIgnoreCase);

    public static MediaLibrary? ToLibrary(ItemDto dto)
    {
        var type = dto.CollectionType;
        if (type is not null && UnsupportedCollections.Contains(type)) return null;
        var kind = type?.ToLowerInvariant() switch
        {
            "movies" => LibraryKind.Movies,
            "tvshows" => LibraryKind.Shows,
            "boxsets" => LibraryKind.Collections,
            "playlists" => LibraryKind.Playlists,
            _ => LibraryKind.Other,
        };
        return new MediaLibrary(dto.Id, dto.Name ?? "", kind);
    }

    public static MediaItem ToItem(ItemDto dto)
    {
        var kind = KindOf(dto.Type);
        // A season's own number is in IndexNumber; for episodes IndexNumber is the episode number.
        var (season, episode) = kind == MediaItemKind.Season
            ? (dto.IndexNumber, (int?)null)
            : (dto.ParentIndexNumber, dto.IndexNumber);
        return new MediaItem(
            dto.Id,
            dto.Name ?? "",
            kind,
            dto.SeriesId,
            dto.SeriesName,
            season,
            episode,
            dto.RunTimeTicks is { } ticks ? TimeSpan.FromTicks(ticks) : null,
            dto.UserData is { PlaybackPositionTicks: > 0 } data ? TimeSpan.FromTicks(data.PlaybackPositionTicks) : null,
            dto.UserData?.Played ?? false,
            Poster(dto, kind),
            Landscape(dto, kind),
            Backdrop(dto),
            dto.UserData?.IsFavorite ?? false,
            kind == MediaItemKind.Episode ? dto.SeasonId : null,
            kind == MediaItemKind.Episode ? dto.SeasonName : null,
            dto.Overview,
            kind == MediaItemKind.Episode ? Placement(dto) : null,
            kind == MediaItemKind.Playlist && dto.CanDelete is true);
    }

    private static SpecialPlacement? Placement(ItemDto dto) =>
        dto.AirsBeforeSeasonNumber is null && dto.AirsAfterSeasonNumber is null
            ? null
            : new SpecialPlacement(dto.AirsBeforeSeasonNumber, dto.AirsAfterSeasonNumber, dto.AirsBeforeEpisodeNumber);

    public static IReadOnlyList<MediaItem> ToItems(IEnumerable<ItemDto>? dtos) => dtos?.Select(ToItem).ToList() ?? [];

    public static MediaItemDetails ToDetails(ItemDto dto, Uri server, string authorizationHeader)
    {
        IReadOnlyList<PlaybackSource> versions = dto.MediaSources is { Count: > 0 } ? ToPlaybackSources(dto, server, authorizationHeader) : [];
        return new MediaItemDetails(
            ToItem(dto),
            dto.Overview,
            dto.ProductionYear,
            dto.Genres ?? [],
            dto.OfficialRating,
            versions.Count > 0 ? versions[0] : null,
            versions)
        {
            Tagline = dto.Taglines?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)),
            CommunityRating = dto.CommunityRating is { } community ? Math.Round(community, 3) : null,
            CriticRating = dto.CriticRating is { } critic ? (int)Math.Round(critic) : null,
            Studios = (dto.Studios ?? []).Select(s => s.Name).OfType<string>().Where(n => n.Length > 0).ToList(),
            People = ToPeople(dto.People),
            LocalTrailerCount = dto.LocalTrailerCount ?? 0,
            RemoteTrailers = (dto.RemoteTrailers ?? []).Select(t => WebLink(t.Url)).OfType<Uri>().ToList(),
        };
    }

    /// <summary>A person from a people search: name and photo, no role.</summary>
    public static Person ToPerson(ItemDto dto) => new(dto.Id, dto.Name ?? "", PersonKind.Actor, null, Own(dto, ImageKind.Primary));

    /// <summary>Cast (actors, guest stars) in the server's order with their characters, then directors and writers with
    /// one entry per person and their jobs joined. Other crew (producers, composers…) and nameless entries are left out.</summary>
    public static IReadOnlyList<Person> ToPeople(IEnumerable<PersonDto>? dtos)
    {
        var cast = new List<Person>();
        var crew = new List<(string Id, string Name, PersonKind Kind, List<string> Jobs, ImageRef? Photo)>();
        foreach (var dto in dtos ?? [])
        {
            if (dto is not { Id: { Length: > 0 } id, Name: { Length: > 0 } name }) continue;
            var photo = dto.PrimaryImageTag is { Length: > 0 } tag ? new ImageRef(id, ImageKind.Primary, tag) : null;
            PersonKind? kind = dto.Type switch
            {
                "Actor" => PersonKind.Actor,
                "GuestStar" => PersonKind.GuestStar,
                "Director" => PersonKind.Director,
                "Writer" => PersonKind.Writer,
                _ => null,
            };
            switch (kind)
            {
                case null:
                    continue;
                case PersonKind.Actor or PersonKind.GuestStar:
                    cast.Add(new Person(id, name, kind.Value, string.IsNullOrWhiteSpace(dto.Role) ? null : dto.Role, photo));
                    break;
                default:
                    var job = kind.Value.ToString();
                    var index = crew.FindIndex(c => c.Id == id);
                    if (index < 0) crew.Add((id, name, kind.Value, [job], photo));
                    else if (!crew[index].Jobs.Contains(job)) crew[index].Jobs.Add(job);
                    break;
            }
        }
        return [.. cast, .. crew.Select(c => new Person(c.Id, c.Name, c.Kind, string.Join(", ", c.Jobs), c.Photo))];
    }

    /// <summary>An absolute http or https link, or null: the URL comes from metadata and ends up opened by the shell, so
    /// file paths and other schemes never get through.</summary>
    private static Uri? WebLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;

    // --- Image refs: a ref exists only when the server listed a tag for it. ---

    private static ImageRef? Poster(ItemDto dto, MediaItemKind kind) => kind switch
    {
        MediaItemKind.Episode => SeriesPrimary(dto),
        MediaItemKind.Season => Own(dto, ImageKind.Primary) ?? SeriesPrimary(dto),
        _ => Own(dto, ImageKind.Primary),
    };

    private static ImageRef? Landscape(ItemDto dto, MediaItemKind kind) => kind == MediaItemKind.Episode
        ? Own(dto, ImageKind.Primary) ?? ParentThumb(dto) ?? ParentBackdrop(dto)
        : Own(dto, ImageKind.Thumb) ?? OwnBackdrop(dto);

    private static ImageRef? Backdrop(ItemDto dto) => OwnBackdrop(dto) ?? ParentBackdrop(dto);

    private static ImageRef? Own(ItemDto dto, ImageKind kind) =>
        dto.ImageTags?.GetValueOrDefault(kind.ToString()) is { Length: > 0 } tag ? new ImageRef(dto.Id, kind, tag) : null;

    private static ImageRef? OwnBackdrop(ItemDto dto) =>
        dto.BackdropImageTags is [{ Length: > 0 } tag, ..] ? new ImageRef(dto.Id, ImageKind.Backdrop, tag) : null;

    private static ImageRef? SeriesPrimary(ItemDto dto) =>
        dto is { SeriesId: { Length: > 0 } id, SeriesPrimaryImageTag: { Length: > 0 } tag } ? new ImageRef(id, ImageKind.Primary, tag) : null;

    private static ImageRef? ParentThumb(ItemDto dto) =>
        dto is { ParentThumbItemId: { Length: > 0 } id, ParentThumbImageTag: { Length: > 0 } tag } ? new ImageRef(id, ImageKind.Thumb, tag) : null;

    private static ImageRef? ParentBackdrop(ItemDto dto) =>
        dto is { ParentBackdropItemId: { Length: > 0 } id, ParentBackdropImageTags: [{ Length: > 0 } tag, ..] }
            ? new ImageRef(id, ImageKind.Backdrop, tag)
            : null;

    /// <summary>Maps each of an item's media sources (versions), in the server's order, to a direct-play source. The
    /// token goes only into <paramref name="authorizationHeader"/>; no URI built here carries it.</summary>
    public static IReadOnlyList<PlaybackSource> ToPlaybackSources(ItemDto dto, Uri server, string authorizationHeader) =>
        dto.MediaSources is { Count: > 0 } sources
            ? sources.Select(s => ToPlaybackSource(dto, s, server, authorizationHeader)).ToList()
            : throw new InvalidDataException($"Item {dto.Id} has no media sources.");

    private static PlaybackSource ToPlaybackSource(ItemDto dto, MediaSourceDto source, Uri server, string authorizationHeader)
    {
        var streams = source.MediaStreams ?? [];
        var itemId = Uri.EscapeDataString(dto.Id);
        var sourceId = Uri.EscapeDataString(source.Id);

        var audio = streams
            .Where(s => s.Type == "Audio")
            .Select(s => new AudioTrack(s.Index, LanguageCodes.Normalize(s.Language), s.DisplayTitle ?? s.Title, s.IsDefault))
            .ToList();
        var subtitles = streams
            .Where(s => s.Type == "Subtitle")
            .Select(s => new SubtitleTrack(s.Index, LanguageCodes.Normalize(s.Language), s.DisplayTitle ?? s.Title,
                s.IsDefault, s.IsForced, s.IsExternal,
                s.IsExternal ? ExternalSubtitleUri(server, itemId, sourceId, s) : null, s.Title))
            .ToList();
        var chapters = (dto.Chapters ?? [])
            .Select(c => new Chapter(c.Name, TimeSpan.FromTicks(c.StartPositionTicks)))
            .ToList();

        return new PlaybackSource(
            dto.Id,
            source.Id,
            new Uri(server, $"Videos/{itemId}/stream?static=true&mediaSourceId={sourceId}"),
            new Dictionary<string, string> { ["Authorization"] = authorizationHeader },
            source.Bitrate,
            TimeSpan.FromTicks(dto.RunTimeTicks ?? source.RunTimeTicks ?? 0),
            audio,
            subtitles,
            chapters,
            Trickplay(dto, source.Id),
            Version(source, streams.FirstOrDefault(s => s.Type == "Video")));
    }

    private static MediaVersion Version(MediaSourceDto source, MediaStreamDto? video) => new(
        string.IsNullOrWhiteSpace(source.Name) ? null : source.Name,
        video?.Width,
        video?.Height,
        video?.Codec,
        video?.VideoRangeType is { Length: > 0 } type && type != "Unknown" ? type : video?.VideoRange,
        source.Size,
        source.Container);

    /// <summary>The playing source's trickplay entry with the width closest to the 320 px previews.</summary>
    private static Core.Trickplay.TrickplayManifest? Trickplay(ItemDto dto, string sourceId)
    {
        if (dto.Trickplay?.GetValueOrDefault(sourceId) is not { Count: > 0 } widths) return null;
        var info = widths.Values.MinBy(i => Math.Abs(i.Width - PreviewWidth))!;
        return new Core.Trickplay.TrickplayManifest(info.Width, info.Height, info.TileWidth, info.TileHeight, info.ThumbnailCount,
            TimeSpan.FromMilliseconds(info.Interval));
    }

    private const int PreviewWidth = 320;

    public static SkipSegment? ToSegment(MediaSegmentDto dto)
    {
        SegmentKind? kind = dto.Type switch
        {
            "Intro" => SegmentKind.Intro,
            "Outro" => SegmentKind.Outro,
            _ => null, // Recap, Preview, Commercial, Unknown
        };
        return kind is null ? null : new SkipSegment(kind.Value, TimeSpan.FromTicks(dto.StartTicks), TimeSpan.FromTicks(dto.EndTicks));
    }

    public static PlaybackReportDto ToReportDto(PlaybackReport report) => new(
        report.ItemId,
        report.MediaSourceId,
        report.Position.Ticks,
        report.IsPaused,
        report.AudioIndex,
        report.SubtitleIndex ?? -1,
        "DirectPlay",
        CanSeek: true);

    /// <summary>The server's DeliveryUrl when present (with any ApiKey/api_key query parameter removed, since the
    /// token travels in the header), otherwise the standard subtitle stream path.</summary>
    private static Uri ExternalSubtitleUri(Uri server, string itemId, string sourceId, MediaStreamDto stream)
    {
        if (!string.IsNullOrEmpty(stream.DeliveryUrl))
            return new Uri(server, StripTokenParameters(stream.DeliveryUrl).TrimStart('/'));
        var format = stream.Codec?.ToLowerInvariant() switch
        {
            null or "" or "subrip" => "srt",
            var codec => codec,
        };
        return new Uri(server, $"Videos/{itemId}/{sourceId}/Subtitles/{stream.Index}/0/Stream.{Uri.EscapeDataString(format)}");
    }

    private static string StripTokenParameters(string url)
    {
        var q = url.IndexOf('?', StringComparison.Ordinal);
        if (q < 0) return url;
        var kept = url[(q + 1)..]
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p =>
            {
                var key = p.Split('=', 2)[0];
                return !key.Equals("ApiKey", StringComparison.OrdinalIgnoreCase) && !key.Equals("api_key", StringComparison.OrdinalIgnoreCase);
            })
            .ToList();
        return kept.Count == 0 ? url[..q] : url[..q] + "?" + string.Join('&', kept);
    }

    private static MediaItemKind KindOf(string? type) => type switch
    {
        "Movie" => MediaItemKind.Movie,
        "Series" => MediaItemKind.Series,
        "Season" => MediaItemKind.Season,
        "Episode" => MediaItemKind.Episode,
        "BoxSet" => MediaItemKind.Collection,
        "Playlist" => MediaItemKind.Playlist,
        _ => MediaItemKind.Other,
    };
}
