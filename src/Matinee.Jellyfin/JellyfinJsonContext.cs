using System.Text.Json.Serialization;
using Matinee.Jellyfin.Dto;

namespace Matinee.Jellyfin;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AuthenticateByNameRequest))]
[JsonSerializable(typeof(QuickConnectAuthenticateRequest))]
[JsonSerializable(typeof(AuthenticationResultDto))]
[JsonSerializable(typeof(QuickConnectResultDto))]
[JsonSerializable(typeof(PublicSystemInfoDto))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(ItemsResultDto))]
[JsonSerializable(typeof(List<ItemDto>))]
[JsonSerializable(typeof(ItemDto))]
[JsonSerializable(typeof(MediaSegmentsResultDto))]
[JsonSerializable(typeof(PlaybackReportDto))]
[JsonSerializable(typeof(TrickplayInfoDto))]
[JsonSerializable(typeof(QueryFiltersDto))]
[JsonSerializable(typeof(CreatePlaylistRequest))]
[JsonSerializable(typeof(CreatePlaylistResultDto))]
[JsonSerializable(typeof(RenamePlaylistRequest))]
[JsonSerializable(typeof(PlaylistPermissionsDto))]
internal sealed partial class JellyfinJsonContext : JsonSerializerContext;
