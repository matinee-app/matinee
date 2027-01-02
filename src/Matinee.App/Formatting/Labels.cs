using System.Globalization;
using Matinee.Core;

namespace Matinee.App.Formatting;

/// <summary>The short text bits under cards and in meta lines. Missing data drops its part rather than showing "?".</summary>
public static class Labels
{
    /// <summary>For an episode: "S2 E5 · The Trial · 22 min left" (the card's title is the show). For anything else:
    /// "22 min left" or "1 h 31 min" (the card's title is already the name). Missing parts are dropped.</summary>
    public static string NextUp(MediaItem item)
    {
        var parts = new List<string>(3);
        if (EpisodeCode(item) is { } code) parts.Add(code);
        if (item.Kind == MediaItemKind.Episode && !string.IsNullOrWhiteSpace(item.Name)) parts.Add(item.Name);
        if (TimeLeft(item) is { Length: > 0 } time) parts.Add(time);
        return string.Join(" · ", parts);
    }

    /// <summary>"S2 E5", or null without both numbers.</summary>
    public static string? EpisodeCode(MediaItem item) =>
        item is { SeasonNumber: { } season, EpisodeNumber: { } episode } ? $"S{season} E{episode}" : null;

    /// <summary>"Show · S2 E5": which show an episode is from. Missing parts are dropped (possibly "").</summary>
    public static string SeriesAndCode(MediaItem item) =>
        string.Join(" · ", new[] { item.SeriesName, EpisodeCode(item) }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>"S2 E5 · The Trial", or the name without both numbers.</summary>
    public static string CodeAndName(MediaItem item) => EpisodeCode(item) is { } code ? $"{code} · {item.Name}" : item.Name;

    /// <summary>"S2 E5 · The Trial", with its show in front when that isn't the show <paramref name="playing"/> is from
    /// (a playlist or collection that mixes them).</summary>
    public static string UpNext(MediaItem next, MediaItem playing) =>
        string.IsNullOrEmpty(next.SeriesName) || next.SeriesName == playing.SeriesName
            ? CodeAndName(next)
            : $"{next.SeriesName} · {CodeAndName(next)}";

    /// <summary>"E5 · The Trial" (within a season), or the name without an episode number.</summary>
    public static string NumberAndName(MediaItem item) => item.EpisodeNumber is { } n ? $"E{n} · {item.Name}" : item.Name;

    /// <summary>"Special · Videl's Crisis": a special listed inside a numbered season, where its own number would mislead.</summary>
    public static string SpecialAndName(MediaItem item) => $"Special · {item.Name}";

    /// <summary>"1 episode", "12 episodes".</summary>
    public static string EpisodeCount(int count) => count == 1 ? "1 episode" : $"{count} episodes";

    /// <summary>"22 min left" when partly watched, otherwise the runtime ("44 min"), or "" with no runtime.</summary>
    public static string TimeLeft(MediaItem item)
    {
        if (item.Runtime is not { } runtime) return "";
        return item.ResumePosition is { } resume && resume > TimeSpan.Zero
            ? $"{Math.Max(1, (int)Math.Ceiling((runtime - resume).TotalMinutes))} min left"
            : Runtime(runtime);
    }

    /// <summary>What's left to watch: the runtime, less the resume point when there is one; null without a runtime.</summary>
    public static TimeSpan? Remaining(MediaItem item) => item.Runtime is not { } runtime
        ? null
        : item.ResumePosition is { } resume && resume > TimeSpan.Zero && resume < runtime ? runtime - resume : runtime;

    /// <summary>"Ends at 21:43" (the local short time, in the user's format), or "" with nothing left to watch.</summary>
    public static string EndsAt(DateTimeOffset now, TimeSpan? remaining) =>
        remaining is { } left && left > TimeSpan.Zero ? $"Ends at {(now + left).ToString("t", CultureInfo.CurrentCulture)}" : "";

    /// <summary>"★ 7.4" (out of 10, one decimal, "★ 10" for a perfect score), or "" for none.</summary>
    public static string CommunityRating(double? rating) => rating switch
    {
        null or <= 0 => "",
        >= 10 => "★ 10",
        _ => "★ " + rating.Value.ToString("0.0", CultureInfo.InvariantCulture),
    };

    /// <summary>"Critics 96%", or "" for none.</summary>
    public static string CriticRating(int? percent) => percent is { } p and >= 0 ? $"Critics {p}%" : "";

    /// <summary>"1 h 42 min", "2 h", "22 min" (at least "1 min"), or "".</summary>
    public static string Runtime(TimeSpan? runtime)
    {
        if (runtime is not { } value) return "";
        var minutes = Math.Max(1, (int)Math.Round(value.TotalMinutes));
        var (hours, rest) = (minutes / 60, minutes % 60);
        return hours == 0 ? $"{rest} min" : rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }

    /// <summary>"18:40", "0:05", "1:02:03".</summary>
    public static string Position(TimeSpan position) =>
        position.TotalHours >= 1
            ? $"{(int)position.TotalHours}:{position.Minutes:00}:{position.Seconds:00}"
            : $"{position.Minutes}:{position.Seconds:00}";

    /// <summary>"12.4 Mbps", "850 kbps", or "".</summary>
    public static string Bitrate(long? bitsPerSecond) => bitsPerSecond switch
    {
        null or <= 0 => "",
        >= 1_000_000 => (bitsPerSecond.Value / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " Mbps",
        _ => $"{bitsPerSecond.Value / 1000} kbps",
    };

    /// <summary>One version of an item for the version picker: "Remux · 4K · Dolby Vision · HEVC · 58.2 GB" (the
    /// server's name, resolution, dynamic range unless SDR, video codec, file size). Missing parts are dropped.</summary>
    public static string Version(MediaVersion version) =>
        string.Join(" · ", new[]
        {
            string.IsNullOrWhiteSpace(version.Name) ? null : version.Name.Trim(),
            Resolution(version.Width, version.Height),
            DynamicRange(version.VideoRange),
            VideoCodec(version.VideoCodec),
            FileSize(version.Size),
        }.Where(p => !string.IsNullOrEmpty(p)));

    // By width first (MediaVersions.NominalHeight), so wide (scope) frames still read as the resolution people know them by.
    private static string? Resolution(int? width, int? height) => Matinee.Core.Playback.MediaVersions.NominalHeight(width, height) switch
    {
        2160 => "4K",
        { } h => $"{h}p",
        null => null,
    };

    internal static string? DynamicRange(string? range) => range switch
    {
        null or "" or "SDR" or "Unknown" => null,
        _ when range.StartsWith("DOVI", StringComparison.OrdinalIgnoreCase) => "Dolby Vision",
        "HDR10Plus" => "HDR10+",
        _ => range,
    };

    internal static string? VideoCodec(string? codec) => codec?.ToLowerInvariant() switch
    {
        null or "" => null,
        "hevc" or "h265" => "HEVC",
        "h264" or "avc" => "H.264",
        "mpeg2video" => "MPEG-2",
        "mpeg4" => "MPEG-4",
        var other => other.ToUpperInvariant(),
    };

    /// <summary>"58.2 GB", "850 MB" (decimal units, as file managers show sizes), or null.</summary>
    private static string? FileSize(long? bytes) => bytes switch
    {
        null or <= 0 => null,
        >= 1_000_000_000 => (bytes.Value / 1_000_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB",
        _ => $"{Math.Max(1, bytes.Value / 1_000_000)} MB",
    };

    /// <summary>"Buffering · 12 s buffered · 3.4 MB/s" while playback is stalled, null otherwise. A missing part is
    /// dropped; below 1 MB/s the speed reads "850 kB/s" (decimal units).</summary>
    public static string? Buffering(bool stalled, TimeSpan? ahead, double? bytesPerSecond)
    {
        if (!stalled) return null;
        var parts = new List<string>(3) { "Buffering" };
        if (ahead is { } a) parts.Add($"{(int)Math.Round(a.TotalSeconds)} s buffered");
        if (bytesPerSecond is { } speed and > 0)
            parts.Add(speed >= 1_000_000
                ? (speed / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture) + " MB/s"
                : $"{(int)Math.Round(speed / 1000)} kB/s");
        return string.Join(" · ", parts);
    }

    /// <summary>"Off", "Forced only", "Full".</summary>
    public static string SubtitleMode(SubtitleMode mode) => mode switch
    {
        Core.SubtitleMode.ForcedOnly => "Forced only",
        Core.SubtitleMode.Full => "Full",
        _ => "Off",
    };

    /// <summary>For XAML: a subtitle mode's label.</summary>
    public static Avalonia.Data.Converters.FuncValueConverter<SubtitleMode, string> SubtitleModeLabel { get; } = new(SubtitleMode);

    /// <summary>"Off", "Intro", "Intro and credits".</summary>
    public static string AutoSkipMode(Core.Settings.AutoSkipMode mode) => mode switch
    {
        Core.Settings.AutoSkipMode.Intro => "Intro",
        Core.Settings.AutoSkipMode.IntroAndCredits => "Intro and credits",
        _ => "Off",
    };

    /// <summary>For XAML: an auto-skip mode's label.</summary>
    public static Avalonia.Data.Converters.FuncValueConverter<Core.Settings.AutoSkipMode, string> AutoSkipModeLabel { get; } = new(AutoSkipMode);

    public static string SpeakerMode(Core.Playback.SpeakerMode mode) =>
        mode == Core.Playback.SpeakerMode.Stereo ? "Stereo" : "Automatic";

    /// <summary>For XAML: a speaker mode's label.</summary>
    public static Avalonia.Data.Converters.FuncValueConverter<Core.Playback.SpeakerMode, string> SpeakerModeLabel { get; } = new(SpeakerMode);

    /// <summary>"Any", "4K", "1080p", "720p".</summary>
    public static string MaxResolution(Core.Playback.MaxResolution max) => max switch
    {
        Core.Playback.MaxResolution.Uhd => "4K",
        Core.Playback.MaxResolution.FullHd => "1080p",
        Core.Playback.MaxResolution.Hd => "720p",
        _ => "Any",
    };

    /// <summary>For XAML: a highest-resolution choice's label.</summary>
    public static Avalonia.Data.Converters.FuncValueConverter<Core.Playback.MaxResolution, string> MaxResolutionLabel { get; } = new(MaxResolution);

    /// <summary>Watched fraction for a progress bar, or null when there's no resume point or runtime.</summary>
    public static double? Progress(MediaItem item) =>
        item is { ResumePosition: { } resume, Runtime: { } runtime } && resume > TimeSpan.Zero && runtime > TimeSpan.Zero
            ? Math.Clamp(resume / runtime, 0, 1)
            : null;
}
