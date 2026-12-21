namespace Matinee.Core;

/// <summary>One place in a playlist. <paramref name="Id"/> is the entry's own id: moving and removing take that, not the
/// item's. (In an old Jellyfin playlist with a title twice, both entries can share one.)</summary>
public sealed record PlaylistEntry(string Id, MediaItem Item);
