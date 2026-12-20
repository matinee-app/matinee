namespace Matinee.Core.Playback;

/// <summary>Picks among the versions of an item.</summary>
public static class MediaVersions
{
    /// <summary>The version most like <paramref name="like"/> (the one playing before, on another item): the same server
    /// name, then the same height and dynamic range, then the tallest that isn't taller. Without a hint, or with nothing
    /// to go on, the <see cref="Preferred"/> one (the server's first without a <paramref name="preference"/>).</summary>
    public static PlaybackSource Closest(IReadOnlyList<PlaybackSource> sources, PlaybackSource? like, VersionPreference? preference = null)
    {
        if (sources.Count == 0) throw new ArgumentException("No versions to choose from.", nameof(sources));
        var fallback = preference ?? VersionPreference.None;
        if (like?.Version is not { } hint) return Preferred(sources, fallback);

        if (hint.Name is { Length: > 0 } name
            && sources.FirstOrDefault(s => string.Equals(s.Version?.Name, name, StringComparison.OrdinalIgnoreCase)) is { } named)
            return named;
        if (hint.Height is not { } height) return Preferred(sources, fallback);
        if (sources.FirstOrDefault(s => s.Version?.Height == height
                && string.Equals(s.Version.VideoRange, hint.VideoRange, StringComparison.OrdinalIgnoreCase)) is { } same)
            return same;
        return sources
            .Where(s => s.Version?.Height is { } h && h <= height)
            .OrderByDescending(s => s.Version!.Height)
            .ThenBy(s => fallback.PreferSdr && IsHdr(s.Version!.VideoRange) ? 1 : 0)
            .FirstOrDefault() ?? Preferred(sources, fallback);
    }

    /// <summary>The version <paramref name="preference"/> picks: those at or under the cap first (above it, the smallest),
    /// then SDR ahead of HDR when asked, then, under a cap, the tallest. Ties keep the server's order, so with
    /// <see cref="VersionPreference.None"/> it is the server's first. An unknown size fits; an unknown range is SDR.</summary>
    public static PlaybackSource Preferred(IReadOnlyList<PlaybackSource> sources, VersionPreference preference)
    {
        if (sources.Count == 0) throw new ArgumentException("No versions to choose from.", nameof(sources));
        var cap = CapHeight(preference.MaxResolution);
        int? Nominal(PlaybackSource s) => s.Version is { } v ? NominalHeight(v.Width, v.Height) : null;
        bool Fits(PlaybackSource s) => cap is null || Nominal(s) is not { } n || n <= cap;

        return sources
            .OrderBy(s => Fits(s) ? 0 : 1)
            .ThenBy(s => Fits(s) ? 0 : Nominal(s)!.Value)
            .ThenBy(s => preference.PreferSdr && IsHdr(s.Version?.VideoRange) ? 1 : 0)
            .ThenByDescending(s => cap is null ? 0 : Nominal(s) ?? 0)
            .First();
    }

    /// <summary>The height a frame is known by: 2160 (4K), 1080 or 720 by width, so wide (scope) frames still count as
    /// their resolution, unless the frame is taller than that (1440p, 4:3), then its height. Null when neither is known.</summary>
    public static int? NominalHeight(int? width, int? height)
    {
        int? byWidth = width switch { >= 3200 => 2160, >= 1800 => 1080, >= 1200 => 720, _ => null };
        int? known = height is > 0 ? height : null;
        return (byWidth, known) switch
        {
            ({ } w, { } h) => Math.Max(w, h),
            ({ } w, null) => w,
            (null, { } h) => h,
            _ => null,
        };
    }

    /// <summary>The tallest nominal height <paramref name="max"/> allows; null for any.</summary>
    public static int? CapHeight(MaxResolution max) => max switch
    {
        MaxResolution.Uhd => 2160,
        MaxResolution.FullHd => 1080,
        MaxResolution.Hd => 720,
        _ => null,
    };

    /// <summary>Whether the server's dynamic range ("SDR", "HDR10", "DOVI", "HLG", ...) is HDR. Unknown counts as SDR.</summary>
    public static bool IsHdr(string? range) =>
        !(string.IsNullOrEmpty(range)
          || range.Equals("SDR", StringComparison.OrdinalIgnoreCase)
          || range.Equals("Unknown", StringComparison.OrdinalIgnoreCase));
}
