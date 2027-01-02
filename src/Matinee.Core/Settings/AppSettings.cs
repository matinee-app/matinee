namespace Matinee.Core.Settings;

/// <summary>User settings, immutable. <see cref="SettingsStore"/> fills members missing from the file with these defaults
/// (an older version, a hand edit). Plan 4 adds the remaining settings and their page.</summary>
public sealed record AppSettings
{
    public static AppSettings Default { get; } = new();

    /// <summary>The global fallback for track selection: no preferred audio (use the file's default), subtitles off.</summary>
    public TrackPreference DefaultTracks { get; init; } = new(null, SubtitleMode.Off, null);

    /// <summary>How far the arrow keys and the seek buttons jump.</summary>
    public int SeekStepSeconds { get; init; } = 10;

    /// <summary>At the end of an episode, play the next one after a countdown.</summary>
    public bool AutoplayNext { get; init; } = true;

    /// <summary>mpv <c>hwdec</c>: <c>auto-safe</c> when on, <c>no</c> when off.</summary>
    public bool HardwareDecoding { get; init; } = true;

    /// <summary>What the player mixes the sound for. Picked in the player (the audio and subtitle menu) or in Settings; it
    /// belongs to the PC's speakers, so everyone on the PC shares it.</summary>
    public Playback.SpeakerMode Speakers { get; init; } = Playback.SpeakerMode.Automatic;

    /// <summary>Thumbnails above the seek bar on hover (the server's trickplay images, or frames Matinee makes).</summary>
    public bool SeekBarPreviews { get; init; } = true;

    /// <summary>mpv <c>sub-scale</c>.</summary>
    public double SubtitleScale { get; init; } = 1.0;

    /// <summary>Font, colours, outline, shadow, box and position of text subtitles (mpv <c>sub-*</c>).</summary>
    public SubtitleStyle SubtitleStyle { get; init; } = SubtitleStyle.Default;

    /// <summary>mpv <c>demuxer-max-bytes</c>, in MiB: the forward network cache.</summary>
    public int CacheMiB { get; init; } = 300;

    /// <summary>How much disk the seek-bar thumbnails Matinee makes may use, in MiB, all videos together.</summary>
    public int PreviewStorageMiB { get; init; } = 200;

    /// <summary>The player's volume (0–150; above 100 is a software boost), kept from the last playback.</summary>
    public int Volume { get; init; } = 100;

    /// <summary>Night mode: mpv's <c>dynaudnorm</c> levels loud and quiet passages. Toggled in the player (N, the moon
    /// button) or in Settings, kept from the last playback like <see cref="Volume"/>.</summary>
    public bool NightMode { get; init; }

    /// <summary>The player crops the picture to fill the screen when their shapes differ (mpv <c>panscan</c>). Toggled in
    /// the player (W, the Video menu) or in Settings, kept from the last playback like <see cref="NightMode"/>.</summary>
    public bool FillScreen { get; init; }

    /// <summary>The player's clock shows the time left and when the video ends, instead of the duration. Toggled by a click
    /// on the clock or in Settings, kept from the last playback like <see cref="NightMode"/>.</summary>
    public bool ShowTimeLeft { get; init; }

    /// <summary>The side rail is open, with names beside its icons. Toggled in the rail or in Settings.</summary>
    public bool RailOpen { get; init; } = true;

    /// <summary>The app's light or dark colours; until the profile picks, the operating system's.</summary>
    public AppTheme Theme { get; init; } = AppTheme.System;

    /// <summary>Chapter names (lowercase) that mark an intro, when the server has no media segments.</summary>
    public IReadOnlyList<string> IntroKeywords { get; init; } = Segments.ChapterKeywords.Default.Intro;

    /// <summary>Chapter names (lowercase) that mark credits, when the server has no media segments.</summary>
    public IReadOnlyList<string> OutroKeywords { get; init; } = Segments.ChapterKeywords.Default.Outro;

    public Segments.ChapterKeywords ChapterKeywords => new(IntroKeywords, OutroKeywords);

    /// <summary>Which segments the player skips by itself instead of offering the skip button.</summary>
    public AutoSkipMode AutoSkip { get; init; } = AutoSkipMode.Off;

    /// <summary>The tallest version to prefer when an item has several (see <see cref="Playback.MediaVersions.Preferred"/>).</summary>
    public Playback.MaxResolution MaxResolution { get; init; } = Playback.MaxResolution.Any;

    /// <summary>Prefer an SDR version over an HDR one when an item has several.</summary>
    public bool PreferSdr { get; init; }

    public Playback.VersionPreference Versions => new(MaxResolution, PreferSdr);

    /// <summary>Check GitHub for a new version by itself (soon after start, then daily). Null until the user picks in
    /// Settings: then setup's "Check for updates automatically" box decides (on without a setup).</summary>
    public bool? AutomaticUpdateChecks { get; init; }

    /// <summary>Use the gamepads connected to this PC.</summary>
    public bool UseGamepad { get; init; } = true;

    /// <summary>The keyboard shortcuts this person changed, by action: each action's keys ("U", "Ctrl+Z"; none for an
    /// empty list). Every other action has its default keys. Core only keeps them: the app says what they mean.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Shortcuts { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    internal static bool SameShortcuts(AppSettings a, AppSettings b) =>
        a.Shortcuts.Count == b.Shortcuts.Count
        && a.Shortcuts.All(s => b.Shortcuts.TryGetValue(s.Key, out var keys) && s.Value.SequenceEqual(keys));

    // Value equality, lists included (a record would compare the lists by reference).
    public bool Equals(AppSettings? other) =>
        other is not null
        && DefaultTracks == other.DefaultTracks
        && SeekStepSeconds == other.SeekStepSeconds
        && AutoplayNext == other.AutoplayNext
        && HardwareDecoding == other.HardwareDecoding
        && Speakers == other.Speakers
        && SeekBarPreviews == other.SeekBarPreviews
        && SubtitleScale.Equals(other.SubtitleScale)
        && SubtitleStyle == other.SubtitleStyle
        && CacheMiB == other.CacheMiB
        && PreviewStorageMiB == other.PreviewStorageMiB
        && Volume == other.Volume
        && NightMode == other.NightMode
        && FillScreen == other.FillScreen
        && ShowTimeLeft == other.ShowTimeLeft
        && RailOpen == other.RailOpen
        && Theme == other.Theme
        && IntroKeywords.SequenceEqual(other.IntroKeywords)
        && OutroKeywords.SequenceEqual(other.OutroKeywords)
        && AutoSkip == other.AutoSkip
        && MaxResolution == other.MaxResolution
        && PreferSdr == other.PreferSdr
        && AutomaticUpdateChecks == other.AutomaticUpdateChecks
        && UseGamepad == other.UseGamepad
        && SameShortcuts(this, other);

    public override int GetHashCode() =>
        HashCode.Combine(HashCode.Combine(DefaultTracks, SeekStepSeconds, AutoplayNext, HardwareDecoding, SeekBarPreviews, SubtitleScale, CacheMiB, Volume), PreviewStorageMiB, AutoSkip, (AutomaticUpdateChecks, UseGamepad, Speakers), MaxResolution, PreferSdr, HashCode.Combine(NightMode, FillScreen, ShowTimeLeft, RailOpen, Theme, Shortcuts.Count));
}

/// <summary>The app's colours: the operating system's choice of light or dark, or a theme of the profile's own. Saved by
/// name.</summary>
public enum AppTheme { System, Light, Dark }

/// <summary>What the player skips by itself: nothing (the skip button only), intros, or intros and credits.</summary>
public enum AutoSkipMode { Off, Intro, IntroAndCredits }

/// <summary>The range every setting is clamped to when loaded (a hand edit or an older version can hold anything).</summary>
public static class SettingsLimits
{
    public const int MinSeekStep = 1, MaxSeekStep = 600;
    public const int MinCacheMiB = 32, MaxCacheMiB = 4096;
    public const int MinPreviewStorageMiB = 50, MaxPreviewStorageMiB = 2000;
    public const double MinSubtitleScale = 0.5, MaxSubtitleScale = 2.0; // the Settings slider's range (50–200 %)
}
