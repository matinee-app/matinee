using Matinee.Core;

namespace Matinee.Tests.Fakes;

/// <summary>An in-memory <see cref="IMediaServer"/> for tests (shared with the App tests as a linked file).
/// Set the result delegates you need, read <see cref="Calls"/>, put an exception in <see cref="Throws"/> to make a
/// member fail, or set <see cref="BeforeCall"/> to hold calls until a test releases them.</summary>
public sealed class FakeMediaServer : IMediaServer
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];

    public IReadOnlyList<MediaLibrary> Libraries { get; set; } = [];
    public IReadOnlyList<MediaItem> NextUp { get; set; } = [];
    public IReadOnlyList<MediaItem> Resume { get; set; } = [];
    public Func<string, IReadOnlyList<MediaItem>> Latest { get; set; } = _ => [];
    public Func<MediaLibrary, LibraryQuery, int, int, PagedResult<MediaItem>> LibraryPage { get; set; } = (_, _, _, _) => new([], 0);
    public Func<string, LibraryQuery, int, int, PagedResult<MediaItem>> CollectionPage { get; set; } = (_, _, _, _) => new([], 0);
    public Func<string, IReadOnlyList<MediaItem>> Episodes { get; set; } = _ => [];
    public Func<string, IReadOnlyList<MediaItem>> Seasons { get; set; } = _ => [];
    public Func<string, MediaItemDetails> Details { get; set; } = id => throw new InvalidOperationException($"No details for {id}");
    public Func<string, PlaybackSource> Sources { get; set; } = id => throw new InvalidOperationException($"No source for {id}");

    /// <summary>Every version of an item; by default just <see cref="Sources"/>' one.</summary>
    public Func<string, IReadOnlyList<PlaybackSource>> Versions { get; set; }

    public FakeMediaServer() => Versions = id => [Sources(id)];

    public Func<string, IReadOnlyList<SkipSegment>> Segments { get; set; } = _ => [];
    public Func<string, IReadOnlyList<MediaItem>> Search { get; set; } = _ => [];
    public Func<string, IReadOnlyList<Person>> SearchPeople { get; set; } = _ => [];
    public Func<string, LibraryQuery, int, int, PagedResult<MediaItem>> PersonPage { get; set; } = (_, _, _, _) => new([], 0);
    public Func<string, IReadOnlyList<MediaItem>> Similar { get; set; } = _ => [];
    public Func<string, IReadOnlyList<MediaItem>> LocalTrailers { get; set; } = _ => [];

    /// <summary>Member name (e.g. "GetNextUpAsync") → exception that member throws.</summary>
    public Dictionary<string, Exception> Throws { get; } = [];

    /// <summary>Awaited at the start of every call, with the member name.</summary>
    public Func<string, CancellationToken, Task>? BeforeCall { get; set; }

    public List<PlaybackReport> Reports { get; } = [];

    /// <summary>"Member(arg, ...)" for every call, in order.</summary>
    public IReadOnlyList<string> Calls
    {
        get { lock (_gate) return _calls.ToList(); }
    }

    public Task<IReadOnlyList<MediaLibrary>> GetLibrariesAsync(CancellationToken ct) => Run(nameof(GetLibrariesAsync), "", () => Libraries, ct);
    public Task<IReadOnlyList<MediaItem>> GetNextUpAsync(int limit, CancellationToken ct) => Run(nameof(GetNextUpAsync), $"{limit}", () => NextUp, ct);
    public Task<IReadOnlyList<MediaItem>> GetResumeAsync(int limit, CancellationToken ct) => Run(nameof(GetResumeAsync), $"{limit}", () => Resume, ct);
    public Task<IReadOnlyList<MediaItem>> GetLatestAsync(string libraryId, int limit, CancellationToken ct) =>
        Run(nameof(GetLatestAsync), $"{libraryId}, {limit}", () => Latest(libraryId), ct);
    public Task<PagedResult<MediaItem>> GetLibraryItemsAsync(MediaLibrary library, LibraryQuery query, int startIndex, int limit, CancellationToken ct) =>
        Run(nameof(GetLibraryItemsAsync), $"{library.Id}, {startIndex}, {limit}", () => LibraryPage(library, query, startIndex, limit), ct);
    public Task<PagedResult<MediaItem>> GetCollectionItemsAsync(string collectionId, LibraryQuery query, int startIndex, int limit, CancellationToken ct) =>
        Run(nameof(GetCollectionItemsAsync), $"{collectionId}, {startIndex}, {limit}", () => CollectionPage(collectionId, query, startIndex, limit), ct);
    public Func<LibraryQuery, int, int, PagedResult<MediaItem>> ItemsPage { get; set; } = (_, _, _) => new([], 0);
    public Task<PagedResult<MediaItem>> GetItemsAsync(LibraryQuery query, int startIndex, int limit, CancellationToken ct) =>
        Run(nameof(GetItemsAsync), $"{startIndex}, {limit}", () => ItemsPage(query, startIndex, limit), ct);
    public Func<string?, LibraryFilterOptions> FilterOptions { get; set; } = _ => LibraryFilterOptions.Empty;
    public Task<LibraryFilterOptions> GetFilterOptionsAsync(string? parentId, LibraryKind? kind, CancellationToken ct) =>
        Run(nameof(GetFilterOptionsAsync), $"{parentId}, {kind}", () => FilterOptions(parentId), ct);
    public Task<IReadOnlyList<MediaItem>> GetEpisodesAsync(string seriesId, CancellationToken ct) =>
        Run(nameof(GetEpisodesAsync), seriesId, () => Episodes(seriesId), ct);
    public Task<IReadOnlyList<MediaItem>> GetSeasonsAsync(string seriesId, CancellationToken ct) =>
        Run(nameof(GetSeasonsAsync), seriesId, () => Seasons(seriesId), ct);
    public Task<MediaItemDetails> GetItemDetailsAsync(string itemId, CancellationToken ct) =>
        Run(nameof(GetItemDetailsAsync), itemId, () => Details(itemId), ct);
    public Task<PagedResult<MediaItem>> GetPersonItemsAsync(string personId, LibraryQuery query, int startIndex, int limit, CancellationToken ct) =>
        Run(nameof(GetPersonItemsAsync), $"{personId}, {startIndex}, {limit}", () => PersonPage(personId, query, startIndex, limit), ct);
    public Task<IReadOnlyList<MediaItem>> GetSimilarAsync(string itemId, int limit, CancellationToken ct) =>
        Run(nameof(GetSimilarAsync), $"{itemId}, {limit}", () => Similar(itemId), ct);
    public Task<IReadOnlyList<MediaItem>> GetLocalTrailersAsync(string itemId, CancellationToken ct) =>
        Run(nameof(GetLocalTrailersAsync), itemId, () => LocalTrailers(itemId), ct);
    /// <summary><see cref="Search"/>'s items of the one kind asked for.</summary>
    public Task<IReadOnlyList<MediaItem>> SearchAsync(string query, SearchKind kind, int limit, CancellationToken ct) =>
        Run(nameof(SearchAsync), $"{query}, {kind}, {limit}", () => (IReadOnlyList<MediaItem>)Search(query).Where(i => i.Kind == kind switch
        {
            SearchKind.Movie => MediaItemKind.Movie,
            SearchKind.Series => MediaItemKind.Series,
            SearchKind.Episode => MediaItemKind.Episode,
            _ => MediaItemKind.Collection,
        }).ToList(), ct);
    public Task<IReadOnlyList<Person>> SearchPeopleAsync(string query, int limit, CancellationToken ct) =>
        Run(nameof(SearchPeopleAsync), $"{query}, {limit}", () => SearchPeople(query), ct);
    public Task<IReadOnlyList<PlaybackSource>> GetPlaybackSourcesAsync(string itemId, CancellationToken ct) =>
        Run(nameof(GetPlaybackSourcesAsync), itemId, () => Versions(itemId), ct);
    public Task<IReadOnlyList<SkipSegment>> GetSegmentsAsync(string itemId, CancellationToken ct) =>
        Run(nameof(GetSegmentsAsync), itemId, () => Segments(itemId), ct);

    public Func<string, int, byte[]> TrickplayTile { get; set; } = (_, _) => throw new InvalidOperationException("No tile");
    public Task<byte[]> GetTrickplayTileAsync(string itemId, string mediaSourceId, int width, int tileIndex, CancellationToken ct) =>
        Run(nameof(GetTrickplayTileAsync), $"{itemId}, {width}, {tileIndex}", () => TrickplayTile(itemId, tileIndex), ct);
    /// <summary>A playlist's items; an item's entry id is "entry-" and its id.</summary>
    public Func<string, IReadOnlyList<MediaItem>> PlaylistItems { get; set; } = _ => [];
    public Func<string, bool> CanEditPlaylist { get; set; } = _ => true;
    public IReadOnlyList<MediaItem> Playlists { get; set; } = [];
    public string CreatedPlaylistId { get; set; } = "new-playlist";
    public Task<IReadOnlyList<PlaylistEntry>> GetPlaylistItemsAsync(string playlistId, CancellationToken ct) =>
        Run(nameof(GetPlaylistItemsAsync), playlistId,
            () => (IReadOnlyList<PlaylistEntry>)PlaylistItems(playlistId).Select(i => new PlaylistEntry("entry-" + i.Id, i)).ToList(), ct);
    public Task RemoveFromPlaylistAsync(string playlistId, string entryId, CancellationToken ct) =>
        Run(nameof(RemoveFromPlaylistAsync), $"{playlistId}, {entryId}", () => 0, ct);
    public Task MoveInPlaylistAsync(string playlistId, string entryId, string? afterEntryId, CancellationToken ct) =>
        Run(nameof(MoveInPlaylistAsync), $"{playlistId}, {entryId}, {afterEntryId ?? "first"}", () => 0, ct);
    public Task RenamePlaylistAsync(string playlistId, string name, CancellationToken ct) =>
        Run(nameof(RenamePlaylistAsync), $"{playlistId}, {name}", () => 0, ct);
    public Task DeletePlaylistAsync(string playlistId, CancellationToken ct) => Run(nameof(DeletePlaylistAsync), playlistId, () => 0, ct);
    public Task<bool> CanEditPlaylistAsync(string playlistId, CancellationToken ct) =>
        Run(nameof(CanEditPlaylistAsync), playlistId, () => CanEditPlaylist(playlistId), ct);
    public Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync(CancellationToken ct) => Run(nameof(GetPlaylistsAsync), "", () => Playlists, ct);
    public Task<string> CreatePlaylistAsync(string name, IReadOnlyList<string> itemIds, CancellationToken ct) =>
        Run(nameof(CreatePlaylistAsync), $"{name}, {string.Join('|', itemIds)}", () => CreatedPlaylistId, ct);
    public Task AddToPlaylistAsync(string playlistId, IReadOnlyList<string> itemIds, CancellationToken ct) =>
        Run(nameof(AddToPlaylistAsync), $"{playlistId}, {string.Join('|', itemIds)}", () => 0, ct);
    public Task SetPlayedAsync(string itemId, bool played, CancellationToken ct) => Run(nameof(SetPlayedAsync), $"{itemId}, {played}", () => 0, ct);
    public Task SetFavoriteAsync(string itemId, bool favorite, CancellationToken ct) => Run(nameof(SetFavoriteAsync), $"{itemId}, {favorite}", () => 0, ct);

    public Task ReportPlaybackStartAsync(PlaybackReport report, CancellationToken ct) => Report(nameof(ReportPlaybackStartAsync), report, ct);
    public Task ReportPlaybackProgressAsync(PlaybackReport report, CancellationToken ct) => Report(nameof(ReportPlaybackProgressAsync), report, ct);
    public Task ReportPlaybackStoppedAsync(PlaybackReport report, CancellationToken ct) => Report(nameof(ReportPlaybackStoppedAsync), report, ct);

    public Uri GetImageUri(ImageRef image, int maxWidth) =>
        new($"http://fake/Items/{image.ItemId}/Images/{image.Kind}?tag={image.Tag}&maxWidth={maxWidth}");

    private async Task<T> Run<T>(string member, string args, Func<T> result, CancellationToken ct)
    {
        lock (_gate) _calls.Add($"{member}({args})");
        if (BeforeCall is not null) await BeforeCall(member, ct);
        ct.ThrowIfCancellationRequested();
        if (Throws.TryGetValue(member, out var error)) throw error;
        return result();
    }

    private async Task Report(string member, PlaybackReport report, CancellationToken ct)
    {
        await Run(member, report.ItemId, () => 0, ct);
        lock (_gate) Reports.Add(report);
    }
}
