namespace Matinee.Core.Playback;

/// <summary>What to play. <see cref="Headers"/> carry the token; <see cref="StreamUri"/> never does.</summary>
public sealed record PlayerMedia(
    Uri StreamUri,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyList<AudioTrack> Audio,
    IReadOnlyList<SubtitleTrack> Subtitles,
    TrackSelection Tracks,
    TimeSpan Start)
{
    public static PlayerMedia From(PlayRequest request) => new(
        request.Source.StreamUri,
        request.Source.RequestHeaders,
        request.Source.AudioTracks,
        request.Source.SubtitleTracks,
        request.Tracks,
        request.StartPosition);
}

/// <summary>
/// A snapshot of the player. <see cref="Duration"/> is null until known. <see cref="IsBuffering"/> means playback is
/// stalled waiting for data (mpv <c>paused-for-cache</c>). <see cref="BufferedAhead"/> is how much is cached past the
/// position, <see cref="BufferedUntil"/> the media time the cache reaches, <see cref="DownloadSpeed"/> bytes per second.
/// </summary>
public sealed record PlayerState(
    TimeSpan Position,
    TimeSpan? Duration,
    bool IsPaused,
    bool IsBuffering,
    TimeSpan? BufferedAhead,
    TimeSpan? BufferedUntil,
    double? DownloadSpeed,
    int Volume,
    bool IsMuted)
{
    public static PlayerState Initial { get; } = new(TimeSpan.Zero, null, true, false, null, null, null, 100, false);

    /// <summary>A seek waits for its data (mpv <c>seeking</c>).</summary>
    public bool IsSeeking { get; init; }

    /// <summary>mpv <c>speed</c>: 1 is normal. The player keeps it across files.</summary>
    public double Speed { get; init; } = PlaybackSpeed.Normal;
}

public static class PlayerStateExtensions
{
    /// <summary>The player's duration once it knows it, else the server's runtime when that's above zero, else null.</summary>
    public static TimeSpan? KnownDuration(this PlayerState state, PlaybackSource source) =>
        state.Duration ?? (source.Duration > TimeSpan.Zero ? source.Duration : null);
}

/// <summary>Loading or playing failed. The message never contains the token.</summary>
public sealed class PlayerException(string message) : Exception(message);

/// <summary>
/// A video player (mpv in v1). Track selection is by the server's stream index; the player maps it to its own tracks.
/// Events are raised on the thread the implementation posts to (the UI thread in the app).
/// </summary>
public interface IPlayer : IAsyncDisposable
{
    PlayerState State { get; }

    event Action<PlayerState>? StateChanged;

    /// <summary>The end of the file was reached (the player stays on the last frame).</summary>
    event Action? Ended;

    /// <summary>The stream failed after it had loaded. The state's position is where to carry on.</summary>
    event Action<string>? Failed;

    /// <summary>Completes once the file is loaded, the tracks are applied and playback runs. Throws
    /// <see cref="PlayerException"/> when the file can't be opened.</summary>
    Task LoadAsync(PlayerMedia media, CancellationToken ct);

    void SetPaused(bool paused);

    /// <summary>Absolute, exact.</summary>
    void Seek(TimeSpan position);

    /// <summary>Relative, exact.</summary>
    void SeekBy(TimeSpan delta);

    /// <summary>Clamped to 0–<see cref="PlayerVolume.Max"/>; above 100 amplifies.</summary>
    void SetVolume(int percent);

    void SetMuted(bool muted);

    /// <summary>mpv <c>speed</c>, clamped to <see cref="PlaybackSpeed.Min"/>–<see cref="PlaybackSpeed.Max"/>. Kept
    /// across files: a new player starts at normal speed.</summary>
    void SetSpeed(double speed);

    /// <summary>Night mode: a filter that levels loud and quiet passages, on or off. Kept across files: a new player
    /// starts with it off.</summary>
    void SetNightMode(bool on);

    /// <summary>What the sound is mixed for, also while playing. Kept across files: a new player starts with
    /// <see cref="SpeakerMode.Automatic"/>.</summary>
    void SetSpeakers(SpeakerMode speakers);

    /// <summary>mpv <c>video-aspect-override</c>: a ratio such as "2.35:1", or null for the file's own. Kept across files.</summary>
    void SetAspectOverride(string? ratio);

    /// <summary>mpv <c>panscan</c>: crop the picture to fill the window when their shapes differ. Kept across files.</summary>
    void SetFillScreen(bool on);

    /// <summary>mpv <c>deinterlace</c>. Kept across files.</summary>
    void SetDeinterlace(bool on);

    /// <summary>Writes the frame on screen, as decoded (no subtitles), to <paramref name="path"/> as a PNG. Throws
    /// <see cref="PlayerException"/> when there is no frame to save or the file can't be written.</summary>
    Task SaveFrameAsync(string path);

    void SelectAudio(int? serverIndex);

    /// <summary>mpv <c>sub-delay</c>: positive shows subtitles later. Reset to 0 for every new file.</summary>
    void SetSubtitleDelay(TimeSpan delay);

    /// <summary>mpv <c>sub-scale</c>: 1 is normal size; resizes text and picture-based subtitles alike. Kept across
    /// files: a new player starts at the saved size.</summary>
    void SetSubtitleScale(double scale);

    /// <summary>mpv <c>audio-delay</c>: positive plays audio later. Reset to 0 for every new file.</summary>
    void SetAudioDelay(TimeSpan delay);

    /// <summary>Null turns subtitles off.</summary>
    void SelectSubtitle(int? serverIndex);

    /// <summary>Codecs, decoder and frame counts now, for the playback info overlay. Callable from any thread; may
    /// block briefly on the player, so not from the UI thread.</summary>
    PlaybackStats ReadStats() => PlaybackStats.Empty;
}
