using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>One row of the playback info overlay: "Decoder", "Hardware (d3d11va)".</summary>
public sealed record InfoLine(string Label, string Value);

/// <summary>The video options the info overlay shows when they aren't the default: an aspect override ("2.35:1", null for
/// the file's own), fill screen, deinterlace.</summary>
public sealed record VideoOptions(string? Aspect, bool FillScreen, bool Deinterlace)
{
    public static VideoOptions Default { get; } = new(null, false, false);
}

/// <summary>The playback info overlay's rows, from the player's numbers, its state (cache) and the version playing.
/// Always the same rows in the same order (but "Audio filter", there only while night mode is on, and the video options'
/// rows, there only when set); an unknown value is
/// a dash.</summary>
public static class PlaybackInfo
{
    private const string Unknown = "—";

    public static IReadOnlyList<InfoLine> Lines(PlaybackStats stats, PlayerState state, PlaybackSource source,
        bool nightMode = false, VideoOptions? video = null)
    {
        video ??= VideoOptions.Default;
        var hasVideo = stats.Width is not null || stats.VideoCodec is not null;
        return
        [
            new("Source", source.Version is { } v && Labels.Version(v) is { Length: > 0 } version ? version : Unknown),
            new("Container", (stats.Container ?? source.Version?.Container)?.ToUpperInvariant() ?? Unknown),
            new("Video", Join(Labels.VideoCodec(stats.VideoCodec),
                stats is { Width: { } w, Height: { } h } ? $"{w}×{h}" : null,
                stats.Fps is { } fps ? fps.ToString("0.###", CultureInfo.InvariantCulture) + " fps" : null)),
            .. (video.Aspect is { } aspect ? [new InfoLine("Aspect", $"{aspect} (override)")] : Array.Empty<InfoLine>()),
            .. (video.FillScreen ? [new InfoLine("Fill screen", "On")] : Array.Empty<InfoLine>()),
            .. (video.Deinterlace ? [new InfoLine("Deinterlace", "On")] : Array.Empty<InfoLine>()),
            new("HDR", hasVideo ? Hdr(stats.Gamma, source.Version?.VideoRange) : Unknown),
            new("Decoder", !hasVideo ? Unknown
                : stats.HardwareDecoder is { Length: > 0 } hw && hw != "no" ? $"Hardware ({hw})" : "Software"),
            new("Frames", stats.DroppedFrames is null && stats.DecoderDroppedFrames is null && stats.DelayedFrames is null
                ? Unknown
                : $"{stats.DroppedFrames ?? 0} dropped · {stats.DecoderDroppedFrames ?? 0} dropped by decoder · {stats.DelayedFrames ?? 0} delayed"),
            new("Audio", Join(AudioCodec(stats.AudioCodec), stats.AudioLayout is { Length: > 0 } layout ? layout : null,
                stats.AudioChannels is { } ch and > 0 ? $"{ch} ch" : null)),
            .. (stats.AudioOutputLayout is { Length: > 0 } output
                ? [new InfoLine("Audio output", stats.AudioLayout is { Length: > 0 } from && from != output ? $"{from} → {output}" : output)]
                : Array.Empty<InfoLine>()),
            .. (nightMode ? [new InfoLine("Audio filter", "Night mode")] : Array.Empty<InfoLine>()),
            new("Bitrate", Bitrate(stats, source)),
            new("Cache", Cache(state)),
            new("Speed", PlaybackSpeed.Label(state.Speed)),
        ];
    }

    private static string Join(params string?[] parts)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));
        return text.Length == 0 ? Unknown : text;
    }

    /// <summary>The server's range when it says more than SDR (it tells Dolby Vision from HDR10, mpv can't), else what
    /// mpv sees in the stream's transfer function.</summary>
    private static string Hdr(string? gamma, string? serverRange) =>
        Labels.DynamicRange(serverRange) ?? gamma switch
        {
            "pq" => "HDR (PQ)",
            "hlg" => "HLG",
            _ => "SDR",
        };

    private static string? AudioCodec(string? codec) => codec?.ToLowerInvariant() switch
    {
        null or "" => null,
        "eac3" => "E-AC-3",
        "ac3" => "AC-3",
        "truehd" => "TrueHD",
        "opus" => "Opus",
        var c when c.StartsWith("pcm", StringComparison.Ordinal) => "PCM",
        var c => c.ToUpperInvariant(),
    };

    /// <summary>mpv's measured video and audio bitrates; before it has them, the file's average from the server.</summary>
    private static string Bitrate(PlaybackStats stats, PlaybackSource source)
    {
        var measured = Join(stats.VideoBitrate is > 0 ? "Video " + Labels.Bitrate(stats.VideoBitrate) : null,
            stats.AudioBitrate is > 0 ? "Audio " + Labels.Bitrate(stats.AudioBitrate) : null);
        if (measured != Unknown) return measured;
        return source.Bitrate is > 0 ? Labels.Bitrate(source.Bitrate) + " (file)" : Unknown;
    }

    private static string Cache(PlayerState state)
    {
        var parts = new List<string>(3);
        if (state.IsBuffering) parts.Add("Buffering");
        if (state.BufferedAhead is { } ahead) parts.Add($"{(int)Math.Round(ahead.TotalSeconds)} s ahead");
        if (state.DownloadSpeed is { } speed and > 0)
            parts.Add(speed >= 1_000_000
                ? (speed / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture) + " MB/s"
                : $"{(int)Math.Round(speed / 1000)} kB/s");
        return parts.Count == 0 ? Unknown : string.Join(" · ", parts);
    }
}

/// <summary>The playback info overlay (<c>I</c>, or the top bar's info button). While open it reads the player about
/// once a second, on the timer's thread (a read may wait on mpv), and shows the result on the UI thread; closed, it
/// reads nothing.</summary>
public sealed partial class PlaybackInfoViewModel(TimeProvider time, Action<Action> post) : ObservableObject, IDisposable
{
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(1);

    private ITimer? _timer;
    private int _reading;
    private bool _disposed;

    /// <summary>Reads the rows now (null: nothing to show yet). Called off the UI thread.</summary>
    public Func<IReadOnlyList<InfoLine>?>? Read { get; init; }

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial IReadOnlyList<InfoLine> Lines { get; private set; } = [];

    public void Toggle() => IsOpen = !IsOpen;

    partial void OnIsOpenChanged(bool value)
    {
        _timer?.Dispose();
        _timer = null;
        if (value && !_disposed) _timer = time.CreateTimer(_ => Tick(), null, TimeSpan.Zero, RefreshEvery);
    }

    private void Tick()
    {
        // A read that takes longer than the period (mpv busy) isn't stacked on by the next one.
        if (Interlocked.Exchange(ref _reading, 1) != 0) return;
        try
        {
            if (Read?.Invoke() is not { } lines) return;
            post(() =>
            {
                if (IsOpen) Lines = lines;
            });
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }
    }

    /// <summary>Stops reading for good (the player is closing).</summary>
    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
    }
}
