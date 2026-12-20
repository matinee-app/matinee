namespace Matinee.Jellyfin.Dto;

/// <summary>The body of <c>POST /Playlists</c>.</summary>
internal sealed record CreatePlaylistRequest(string Name, IReadOnlyList<string> Ids, string UserId, string MediaType);

/// <summary>The reply of <c>POST /Playlists</c>: the new playlist's id.</summary>
internal sealed class CreatePlaylistResultDto
{
    public required string Id { get; init; }
}
