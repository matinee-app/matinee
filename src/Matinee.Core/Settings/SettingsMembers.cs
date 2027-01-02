namespace Matinee.Core.Settings;

/// <summary>
/// Which settings are personal (each profile keeps its own, in <c>profiles\&lt;id&gt;\settings.json</c>) and which belong
/// to the application (shared by everyone on the PC, in <c>settings.json</c>). The personal members in
/// <c>settings.json</c> are the inherited values every profile starts from.
/// </summary>
internal static class SettingsMembers
{
    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> agree on every personal member.</summary>
    public static bool SamePersonal(AppSettings a, AppSettings b) =>
        a.DefaultTracks == b.DefaultTracks
        && a.SeekStepSeconds == b.SeekStepSeconds
        && a.AutoplayNext == b.AutoplayNext
        && a.SeekBarPreviews == b.SeekBarPreviews
        && a.AutoSkip == b.AutoSkip
        && a.MaxResolution == b.MaxResolution
        && a.PreferSdr == b.PreferSdr
        && a.SubtitleScale.Equals(b.SubtitleScale)
        && a.SubtitleStyle == b.SubtitleStyle
        && a.Volume == b.Volume
        && a.NightMode == b.NightMode
        && a.FillScreen == b.FillScreen
        && a.ShowTimeLeft == b.ShowTimeLeft
        && a.RailOpen == b.RailOpen
        && a.Theme == b.Theme
        && AppSettings.SameShortcuts(a, b);

    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> agree on every application member.</summary>
    public static bool SameApplication(AppSettings a, AppSettings b) =>
        a.HardwareDecoding == b.HardwareDecoding
        && a.Speakers == b.Speakers
        && a.IntroKeywords.SequenceEqual(b.IntroKeywords)
        && a.OutroKeywords.SequenceEqual(b.OutroKeywords)
        && a.CacheMiB == b.CacheMiB
        && a.PreviewStorageMiB == b.PreviewStorageMiB
        && a.AutomaticUpdateChecks == b.AutomaticUpdateChecks
        && a.UseGamepad == b.UseGamepad;

    /// <summary>A copy of the shared file with each personal member the profile's file sets put over it. Application
    /// members in a profile's file are ignored.</summary>
    public static SettingsFile Overlay(SettingsFile? shared, SettingsFile? profile)
    {
        var s = shared ?? new SettingsFile();
        var p = profile ?? new SettingsFile();
        return new SettingsFile
        {
            DefaultTracks = p.DefaultTracks ?? s.DefaultTracks,
            SeekStepSeconds = p.SeekStepSeconds ?? s.SeekStepSeconds,
            AutoplayNext = p.AutoplayNext ?? s.AutoplayNext,
            SeekBarPreviews = p.SeekBarPreviews ?? s.SeekBarPreviews,
            AutoSkip = p.AutoSkip ?? s.AutoSkip,
            MaxResolution = p.MaxResolution ?? s.MaxResolution,
            PreferSdr = p.PreferSdr ?? s.PreferSdr,
            SubtitleScale = p.SubtitleScale ?? s.SubtitleScale,
            SubtitleStyle = p.SubtitleStyle ?? s.SubtitleStyle,
            Volume = p.Volume ?? s.Volume,
            NightMode = p.NightMode ?? s.NightMode,
            FillScreen = p.FillScreen ?? s.FillScreen,
            ShowTimeLeft = p.ShowTimeLeft ?? s.ShowTimeLeft,
            RailOpen = p.RailOpen ?? s.RailOpen,
            Theme = p.Theme ?? s.Theme,
            Shortcuts = p.Shortcuts ?? s.Shortcuts,
            HardwareDecoding = s.HardwareDecoding,
            Speakers = s.Speakers,
            IntroKeywords = s.IntroKeywords,
            OutroKeywords = s.OutroKeywords,
            CacheMiB = s.CacheMiB,
            PreviewStorageMiB = s.PreviewStorageMiB,
            AutomaticUpdateChecks = s.AutomaticUpdateChecks,
            UseGamepad = s.UseGamepad,
        };
    }

    /// <summary>The shared file with its application members taken from <paramref name="updated"/> (written sparse, as
    /// today) and its personal members left exactly as they were.</summary>
    public static SettingsFile WithApplicationFrom(SettingsFile? shared, AppSettings updated)
    {
        var s = shared ?? new SettingsFile();
        var from = SettingsFile.From(updated);
        s.HardwareDecoding = from.HardwareDecoding;
        s.Speakers = from.Speakers;
        s.IntroKeywords = from.IntroKeywords;
        s.OutroKeywords = from.OutroKeywords;
        s.CacheMiB = from.CacheMiB;
        s.PreviewStorageMiB = from.PreviewStorageMiB;
        s.AutomaticUpdateChecks = from.AutomaticUpdateChecks;
        s.UseGamepad = from.UseGamepad;
        return s;
    }

    /// <summary>A profile's file: the personal members of <paramref name="updated"/> that differ from the inherited
    /// values, each written whole (a subtitle style with every member), so it reads back the same whatever the shared
    /// file holds later.</summary>
    public static SettingsFile PersonalDiff(AppSettings updated, AppSettings inherited) => new()
    {
        DefaultTracks = updated.DefaultTracks == inherited.DefaultTracks ? null : updated.DefaultTracks,
        SeekStepSeconds = updated.SeekStepSeconds == inherited.SeekStepSeconds ? null : updated.SeekStepSeconds,
        AutoplayNext = updated.AutoplayNext == inherited.AutoplayNext ? null : updated.AutoplayNext,
        SeekBarPreviews = updated.SeekBarPreviews == inherited.SeekBarPreviews ? null : updated.SeekBarPreviews,
        AutoSkip = updated.AutoSkip == inherited.AutoSkip ? null : updated.AutoSkip,
        MaxResolution = updated.MaxResolution == inherited.MaxResolution ? null : updated.MaxResolution,
        PreferSdr = updated.PreferSdr == inherited.PreferSdr ? null : updated.PreferSdr,
        SubtitleScale = updated.SubtitleScale.Equals(inherited.SubtitleScale) ? null : updated.SubtitleScale,
        SubtitleStyle = updated.SubtitleStyle == inherited.SubtitleStyle ? null : SubtitleStyleFile.Whole(updated.SubtitleStyle),
        Volume = updated.Volume == inherited.Volume ? null : updated.Volume,
        NightMode = updated.NightMode == inherited.NightMode ? null : updated.NightMode,
        FillScreen = updated.FillScreen == inherited.FillScreen ? null : updated.FillScreen,
        ShowTimeLeft = updated.ShowTimeLeft == inherited.ShowTimeLeft ? null : updated.ShowTimeLeft,
        RailOpen = updated.RailOpen == inherited.RailOpen ? null : updated.RailOpen,
        Theme = updated.Theme == inherited.Theme ? null : updated.Theme,
        Shortcuts = AppSettings.SameShortcuts(updated, inherited) ? null : SettingsFile.WriteShortcuts(updated.Shortcuts),
    };
}
