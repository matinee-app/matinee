namespace Matinee.Jellyfin.Dto;

/// <summary>The body of <c>POST /Playlists</c>.</summary>
internal sealed record CreatePlaylistRequest(string Name, IReadOnlyList<string> Ids, string UserId, string MediaType);

/// <summary>The reply of <c>POST /Playlists</c>: the new playlist's id.</summary>
internal sealed class CreatePlaylistResultDto
{
    public required string Id { get; init; }
}

/// <summary>The body of <c>POST /Playlists/{id}</c>. Only the name: what isn't sent (items, sharing) stays as it is.</summary>
internal sealed record RenamePlaylistRequest(string Name);

/// <summary>The reply of <c>GET /Playlists/{id}/Users/{userId}</c>.</summary>
internal sealed class PlaylistPermissionsDto
{
    public bool CanEdit { get; init; }
}
