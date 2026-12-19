namespace Matinee.Jellyfin.Dto;

/// <summary>GET /System/Info/Public (anonymous).</summary>
internal sealed record PublicSystemInfoDto(string? ServerName, string? Version, string? Id);
