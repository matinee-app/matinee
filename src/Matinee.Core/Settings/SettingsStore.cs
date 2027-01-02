using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary><c>{dataDirectory}/settings.json</c>. A missing or corrupt file loads as <see cref="AppSettings.Default"/>;
/// a member missing from the file (an older version, a hand edit) gets its default, and every value is clamped into
/// range (<see cref="SettingsLimits"/>).
/// <para>A store from <see cref="ForProfile"/> is bound to one profile: its personal members (see
/// <c>SettingsMembers</c>) come from <c>{profileDirectory}/settings.json</c> over the values in the shared file, and each
/// change goes to the file its members belong to. The shared file's personal members are never written by a bound store:
/// they are what every profile inherits. The unbound store reads and writes the shared file whole, as before
/// profiles.</para></summary>
public sealed class SettingsStore
{
    // One writer per file at a time: concurrent saves would share the .tmp file, and a read-modify-write must not
    // interleave. The gates are shared by the root store and every store bound from it.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates;
    private readonly string _dataDirectory;
    private readonly Func<bool> _profileExists;

    public SettingsStore(string dataDirectory)
        : this(dataDirectory, null, () => true, new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase))
    {
    }

    private SettingsStore(string dataDirectory, string? profileDirectory, Func<bool> profileExists,
        ConcurrentDictionary<string, SemaphoreSlim> gates)
    {
        _dataDirectory = dataDirectory;
        ProfileDirectory = profileDirectory;
        _profileExists = profileExists;
        _gates = gates;
    }

    /// <summary>A store bound to the profile whose folder is <paramref name="profileDirectory"/>. A personal change is
    /// skipped while <paramref name="profileExists"/> answers false (the profile was removed), so its folder is never
    /// recreated.</summary>
    public SettingsStore ForProfile(string profileDirectory, Func<bool> profileExists) =>
        new(_dataDirectory, profileDirectory, profileExists, _gates);

    /// <summary>The profile's folder; null for the unbound store.</summary>
    public string? ProfileDirectory { get; }

    private string FilePath => Path.Combine(_dataDirectory, "settings.json");
    private string? ProfilePath => ProfileDirectory is null ? null : Path.Combine(ProfileDirectory, "settings.json");

    private SemaphoreSlim Gate(string path) => _gates.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));

    public AppSettings Load()
    {
        var shared = AtomicJsonFile.Read(FilePath, SettingsJsonContext.Default.SettingsFile);
        if (ProfilePath is not { } profilePath) return shared?.ToSettings() ?? AppSettings.Default;
        var profile = AtomicJsonFile.Read(profilePath, SettingsJsonContext.Default.SettingsFile);
        return SettingsMembers.Overlay(shared, profile).ToSettings();
    }

    public Task SaveAsync(AppSettings settings, CancellationToken ct) => ProfilePath is null
        ? SaveWholeAsync(settings, ct)
        : UpdateAsync(_ => settings, ct);

    private async Task SaveWholeAsync(AppSettings settings, CancellationToken ct)
    {
        var gate = Gate(FilePath);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WriteAsync(FilePath, SettingsFile.From(settings), ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Completes once every save or update started before it has finished (a page reopened at once then reads
    /// what the page it replaces saved). Never call it from inside a change passed to <see cref="UpdateAsync"/>.</summary>
    public async Task FlushAsync(CancellationToken ct)
    {
        foreach (var path in Paths())
        {
            var gate = Gate(path);
            await gate.WaitAsync(ct).ConfigureAwait(false);
            gate.Release();
        }
    }

    /// <summary>Reads the current settings, applies <paramref name="change"/> and saves, as one step: two writers (the
    /// Settings page, the player keeping its volume) never undo each other's change.</summary>
    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change, CancellationToken ct)
    {
        // Always the shared file's gate first, then the profile's: one order, so two updates never wait on each other.
        var held = new List<SemaphoreSlim>();
        try
        {
            foreach (var path in Paths())
            {
                var gate = Gate(path);
                await gate.WaitAsync(ct).ConfigureAwait(false);
                held.Add(gate);
            }
            // A file that exists but can't be read right now throws here: better to drop this change than to write
            // the defaults over every other setting.
            var shared = AtomicJsonFile.ReadStrict(FilePath, SettingsJsonContext.Default.SettingsFile);
            if (ProfilePath is not { } profilePath)
            {
                var updatedWhole = change(shared?.ToSettings() ?? AppSettings.Default);
                await WriteAsync(FilePath, SettingsFile.From(updatedWhole), ct).ConfigureAwait(false);
                return updatedWhole;
            }
            var profile = AtomicJsonFile.ReadStrict(profilePath, SettingsJsonContext.Default.SettingsFile);
            var inherited = shared?.ToSettings() ?? AppSettings.Default;
            var current = SettingsMembers.Overlay(shared, profile).ToSettings();
            var updated = change(current);
            if (!SettingsMembers.SameApplication(current, updated))
                await WriteAsync(FilePath, SettingsMembers.WithApplicationFrom(shared, updated), ct).ConfigureAwait(false);
            if (!SettingsMembers.SamePersonal(current, updated) && _profileExists())
                await WriteAsync(profilePath, SettingsMembers.PersonalDiff(updated, inherited), ct).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            foreach (var gate in held) gate.Release();
        }
    }

    private IEnumerable<string> Paths() => ProfilePath is { } profilePath ? [FilePath, profilePath] : [FilePath];

    private static Task WriteAsync(string path, SettingsFile file, CancellationToken ct) =>
        AtomicJsonFile.WriteAsync(path, file, SettingsJsonContext.Default.SettingsFile, ct);
}

/// <summary>The file's shape: every member nullable, so "absent" is told apart from a value, and null members aren't
/// written (the file is sparse; see <see cref="From"/>). The ignore is per member, not context-wide: a
/// <see cref="TrackPreference"/>'s null languages must still be written, as its constructor requires them. (The source-generated
/// serializer sets every init-only member of a record, giving absent ones <c>default</c> rather than the initializer.)</summary>
internal sealed class SettingsFile
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public TrackPreference? DefaultTracks { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? SeekStepSeconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AutoplayNext { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? HardwareDecoding { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Playback.SpeakerMode? Speakers { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? SeekBarPreviews { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? SubtitleScale { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SubtitleStyleFile? SubtitleStyle { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? CacheMiB { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? PreviewStorageMiB { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Volume { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? NightMode { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? FillScreen { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? ShowTimeLeft { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? RailOpen { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] [JsonConverter(typeof(AppThemeConverter))]
    public AppTheme? Theme { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? IntroKeywords { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? OutroKeywords { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public AutoSkipMode? AutoSkip { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Playback.MaxResolution? MaxResolution { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? PreferSdr { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AutomaticUpdateChecks { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? UseGamepad { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] [JsonConverter(typeof(ShortcutsConverter))]
    public Dictionary<string, List<string?>?>? Shortcuts { get; set; }

    internal static Dictionary<string, List<string?>?> WriteShortcuts(IReadOnlyDictionary<string, IReadOnlyList<string>> shortcuts) =>
        shortcuts.ToDictionary(s => s.Key, s => (List<string?>?)[.. s.Value]);

    private static Dictionary<string, IReadOnlyList<string>> ReadShortcuts(Dictionary<string, List<string?>?> shortcuts) =>
        shortcuts.Where(s => s.Value is not null)
            .ToDictionary(s => s.Key, s => (IReadOnlyList<string>)[.. s.Value!.OfType<string>()]);

    /// <summary>Sparse: a member equal to its default is left out (null, not written), so the file pins only what the
    /// user changed and a later change of a default reaches them.</summary>
    public static SettingsFile From(AppSettings s)
    {
        var d = AppSettings.Default;
        return new()
        {
            DefaultTracks = s.DefaultTracks == d.DefaultTracks ? null : s.DefaultTracks,
            SeekStepSeconds = s.SeekStepSeconds == d.SeekStepSeconds ? null : s.SeekStepSeconds,
            AutoplayNext = s.AutoplayNext == d.AutoplayNext ? null : s.AutoplayNext,
            Speakers = s.Speakers == d.Speakers ? null : s.Speakers,
            HardwareDecoding = s.HardwareDecoding == d.HardwareDecoding ? null : s.HardwareDecoding,
            SeekBarPreviews = s.SeekBarPreviews == d.SeekBarPreviews ? null : s.SeekBarPreviews,
            SubtitleScale = s.SubtitleScale.Equals(d.SubtitleScale) ? null : s.SubtitleScale,
            SubtitleStyle = SubtitleStyleFile.From(s.SubtitleStyle),
            CacheMiB = s.CacheMiB == d.CacheMiB ? null : s.CacheMiB,
            PreviewStorageMiB = s.PreviewStorageMiB == d.PreviewStorageMiB ? null : s.PreviewStorageMiB,
            Volume = s.Volume == d.Volume ? null : s.Volume,
            NightMode = s.NightMode == d.NightMode ? null : s.NightMode,
            FillScreen = s.FillScreen == d.FillScreen ? null : s.FillScreen,
            ShowTimeLeft = s.ShowTimeLeft == d.ShowTimeLeft ? null : s.ShowTimeLeft,
            RailOpen = s.RailOpen == d.RailOpen ? null : s.RailOpen,
            Theme = s.Theme == d.Theme ? null : s.Theme,
            IntroKeywords = s.IntroKeywords.SequenceEqual(d.IntroKeywords) ? null : [.. s.IntroKeywords],
            OutroKeywords = s.OutroKeywords.SequenceEqual(d.OutroKeywords) ? null : [.. s.OutroKeywords],
            AutoSkip = s.AutoSkip == d.AutoSkip ? null : s.AutoSkip,
            MaxResolution = s.MaxResolution == d.MaxResolution ? null : s.MaxResolution,
            PreferSdr = s.PreferSdr == d.PreferSdr ? null : s.PreferSdr,
            AutomaticUpdateChecks = s.AutomaticUpdateChecks, // its default is null (not picked yet)
            UseGamepad = s.UseGamepad == d.UseGamepad ? null : s.UseGamepad,
            Shortcuts = s.Shortcuts.Count == 0 ? null : WriteShortcuts(s.Shortcuts),
        };
    }

    public AppSettings ToSettings()
    {
        var d = AppSettings.Default;
        return new AppSettings
        {
            DefaultTracks = DefaultTracks is { } tracks
                ? Enum.IsDefined(tracks.SubtitleMode) ? tracks : tracks with { SubtitleMode = SubtitleMode.Off }
                : d.DefaultTracks,
            SeekStepSeconds = Math.Clamp(SeekStepSeconds ?? d.SeekStepSeconds, SettingsLimits.MinSeekStep, SettingsLimits.MaxSeekStep),
            AutoplayNext = AutoplayNext ?? d.AutoplayNext,
            Speakers = Speakers is { } speakers && Enum.IsDefined(speakers) ? speakers : d.Speakers,
            HardwareDecoding = HardwareDecoding ?? d.HardwareDecoding,
            SeekBarPreviews = SeekBarPreviews ?? d.SeekBarPreviews,
            SubtitleScale = Math.Clamp(SubtitleScale is { } scale && double.IsFinite(scale) ? scale : d.SubtitleScale,
                SettingsLimits.MinSubtitleScale, SettingsLimits.MaxSubtitleScale),
            SubtitleStyle = SubtitleStyle?.ToStyle() ?? d.SubtitleStyle,
            CacheMiB = Math.Clamp(CacheMiB ?? d.CacheMiB, SettingsLimits.MinCacheMiB, SettingsLimits.MaxCacheMiB),
            PreviewStorageMiB = Math.Clamp(PreviewStorageMiB ?? d.PreviewStorageMiB,
                SettingsLimits.MinPreviewStorageMiB, SettingsLimits.MaxPreviewStorageMiB),
            Volume = Math.Clamp(Volume ?? d.Volume, 0, Playback.PlayerVolume.Max),
            NightMode = NightMode ?? d.NightMode,
            FillScreen = FillScreen ?? d.FillScreen,
            ShowTimeLeft = ShowTimeLeft ?? d.ShowTimeLeft,
            RailOpen = RailOpen ?? d.RailOpen,
            Theme = Theme ?? d.Theme,
            IntroKeywords = IntroKeywords is null ? d.IntroKeywords : Segments.ChapterKeywords.Normalize(IntroKeywords),
            OutroKeywords = OutroKeywords is null ? d.OutroKeywords : Segments.ChapterKeywords.Normalize(OutroKeywords),
            AutoSkip = AutoSkip is { } skip && Enum.IsDefined(skip) ? skip : d.AutoSkip,
            MaxResolution = MaxResolution is { } max && Enum.IsDefined(max) ? max : d.MaxResolution,
            PreferSdr = PreferSdr ?? d.PreferSdr,
            AutomaticUpdateChecks = AutomaticUpdateChecks,
            UseGamepad = UseGamepad ?? d.UseGamepad,
            Shortcuts = Shortcuts is null ? d.Shortcuts : ReadShortcuts(Shortcuts),
        };
    }
}

/// <summary>The file's shape of a <see cref="Settings.SubtitleStyle"/>: sparse like <see cref="SettingsFile"/> (only the
/// members the user changed are written; the whole object is left out when none is).</summary>
internal sealed class SubtitleStyleFile
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Font { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TextColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OutlineColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? OutlineSize { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? ShadowOffset { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? BackgroundBox { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Position { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? OverrideEmbedded { get; set; }

    /// <summary>Null when the style is the default.</summary>
    public static SubtitleStyleFile? From(SubtitleStyle s)
    {
        var d = Settings.SubtitleStyle.Default;
        if (s == d) return null;
        return new()
        {
            Font = s.Font == d.Font ? null : s.Font,
            TextColor = s.TextColor == d.TextColor ? null : s.TextColor,
            OutlineColor = s.OutlineColor == d.OutlineColor ? null : s.OutlineColor,
            OutlineSize = s.OutlineSize.Equals(d.OutlineSize) ? null : s.OutlineSize,
            ShadowOffset = s.ShadowOffset.Equals(d.ShadowOffset) ? null : s.ShadowOffset,
            BackgroundBox = s.BackgroundBox == d.BackgroundBox ? null : s.BackgroundBox,
            Position = s.Position.Equals(d.Position) ? null : s.Position,
            OverrideEmbedded = s.OverrideEmbedded == d.OverrideEmbedded ? null : s.OverrideEmbedded,
        };
    }

    /// <summary>Every member written (a profile's file: it must read back the same whatever the defaults).</summary>
    public static SubtitleStyleFile Whole(SubtitleStyle s) => new()
    {
        Font = s.Font,
        TextColor = s.TextColor,
        OutlineColor = s.OutlineColor,
        OutlineSize = s.OutlineSize,
        ShadowOffset = s.ShadowOffset,
        BackgroundBox = s.BackgroundBox,
        Position = s.Position,
        OverrideEmbedded = s.OverrideEmbedded,
    };

    /// <summary>Missing members get their defaults; every value is clamped (<see cref="Settings.SubtitleStyle.Normalize"/>).</summary>
    public SubtitleStyle ToStyle()
    {
        var d = Settings.SubtitleStyle.Default;
        return new SubtitleStyle
        {
            Font = Font ?? d.Font,
            TextColor = TextColor ?? d.TextColor,
            OutlineColor = OutlineColor ?? d.OutlineColor,
            OutlineSize = OutlineSize ?? d.OutlineSize,
            ShadowOffset = ShadowOffset ?? d.ShadowOffset,
            BackgroundBox = BackgroundBox ?? d.BackgroundBox,
            Position = Position ?? d.Position,
            OverrideEmbedded = OverrideEmbedded ?? d.OverrideEmbedded,
        }.Normalize();
    }
}
