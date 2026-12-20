namespace Matinee.Core.Playback;

/// <summary>The tallest version to prefer, by the resolution people know it by (4K, 1080p, 720p).</summary>
public enum MaxResolution { Any, Uhd, FullHd, Hd }

/// <summary>Which version of a multi-version item to play when nothing else decides: at most
/// <paramref name="MaxResolution"/>, and SDR ahead of HDR with <paramref name="PreferSdr"/>. A preference, not a filter:
/// when nothing fits, the nearest version still plays.</summary>
public sealed record VersionPreference(MaxResolution MaxResolution, bool PreferSdr)
{
    /// <summary>No preference: the server's first version.</summary>
    public static VersionPreference None { get; } = new(MaxResolution.Any, false);
}
