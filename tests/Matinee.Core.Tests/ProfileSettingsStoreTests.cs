using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class ProfileSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _root;

    public ProfileSettingsStoreTests() => _root = new SettingsStore(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string SharedPath => Path.Combine(_dir, "settings.json");
    private string ProfileDir(string id) => Path.Combine(_dir, "profiles", id);
    private string ProfilePath(string id) => Path.Combine(ProfileDir(id), "settings.json");
    private SettingsStore Bound(string id, Func<bool>? exists = null) => _root.ForProfile(ProfileDir(id), exists ?? (() => true));

    private Task ShareAsync(Func<AppSettings, AppSettings> change) => _root.UpdateAsync(change, CancellationToken.None);

    [Fact]
    public async Task AProfileWithNoFileReadsTheInheritedValues()
    {
        await ShareAsync(s => s with { SeekStepSeconds = 30, Volume = 80 });

        var settings = Bound("a").Load();

        Assert.Equal((30, 80), (settings.SeekStepSeconds, settings.Volume));
        Assert.Equal(ProfileDir("a"), Bound("a").ProfileDirectory);
        Assert.Null(_root.ProfileDirectory);
    }

    [Fact]
    public async Task APersonalChangeGoesToTheProfileOnly()
    {
        await ShareAsync(s => s with { CacheMiB = 500 });
        var shared = File.ReadAllText(SharedPath);

        await Bound("a").UpdateAsync(s => s with { SubtitleScale = 1.5 }, CancellationToken.None);

        Assert.Equal(1.5, Bound("a").Load().SubtitleScale);
        Assert.Equal(1.0, Bound("b").Load().SubtitleScale);
        Assert.Equal(1.0, _root.Load().SubtitleScale);
        Assert.Equal(shared, File.ReadAllText(SharedPath));
    }

    [Fact]
    public async Task AnApplicationChangeGoesToTheSharedFileAndKeepsItsPersonalMembers()
    {
        await ShareAsync(s => s with { Volume = 80 });

        await Bound("a").UpdateAsync(s => s with { CacheMiB = 500 }, CancellationToken.None);

        Assert.Equal(500, Bound("b").Load().CacheMiB);
        Assert.Equal((500, 80), (_root.Load().CacheMiB, _root.Load().Volume));
        Assert.False(File.Exists(ProfilePath("a")));
    }

    [Fact]
    public async Task AnApplicationChangeNeverWritesThisProfilesValuesToTheSharedFile()
    {
        var a = Bound("a");
        await a.UpdateAsync(s => s with { Volume = 40 }, CancellationToken.None);

        await a.UpdateAsync(s => s with { HardwareDecoding = false }, CancellationToken.None);

        Assert.Equal((100, false), (_root.Load().Volume, _root.Load().HardwareDecoding));
        Assert.Equal(40, a.Load().Volume);
    }

    [Fact]
    public async Task TheProfileFileHoldsOnlyWhatDiffersFromTheInherited()
    {
        await ShareAsync(s => s with { SeekStepSeconds = 30 });
        var a = Bound("a");

        await a.UpdateAsync(s => s with { SeekStepSeconds = 15, Volume = 70 }, CancellationToken.None);
        Assert.Contains("SeekStepSeconds", File.ReadAllText(ProfilePath("a")));
        await a.UpdateAsync(s => s with { SeekStepSeconds = 30 }, CancellationToken.None);

        var text = File.ReadAllText(ProfilePath("a"));
        Assert.DoesNotContain("SeekStepSeconds", text);
        Assert.Contains("Volume", text);
        Assert.Equal(30, a.Load().SeekStepSeconds);
    }

    [Fact]
    public async Task AnInheritedChangeReachesAProfileThatNeverChangedIt()
    {
        var a = Bound("a");
        await a.UpdateAsync(s => s with { Volume = 60 }, CancellationToken.None);

        await ShareAsync(s => s with { AutoplayNext = false });

        Assert.Equal((false, 60), (a.Load().AutoplayNext, a.Load().Volume));
    }

    [Fact]
    public async Task ASubtitleStyleChangeIsKeptWhole()
    {
        await ShareAsync(s => s with { SubtitleStyle = s.SubtitleStyle with { Font = "Arial" } });
        var style = Bound("a").Load().SubtitleStyle with { TextColor = "#FFFF00" };

        await Bound("a").UpdateAsync(s => s with { SubtitleStyle = style }, CancellationToken.None);

        Assert.Equal(style, Bound("a").Load().SubtitleStyle);
        Assert.Equal("Arial", style.Font);
        Assert.Equal(SubtitleStyle.Default with { Font = "Arial" }, Bound("b").Load().SubtitleStyle);
    }

    [Fact]
    public async Task ACorruptProfileFileReadsTheInheritedValues()
    {
        await ShareAsync(s => s with { Volume = 80 });
        Directory.CreateDirectory(ProfileDir("a"));
        File.WriteAllText(ProfilePath("a"), "{ not json");

        Assert.Equal(80, Bound("a").Load().Volume);
    }

    [Fact]
    public void OutOfRangeProfileValuesAreClamped()
    {
        Directory.CreateDirectory(ProfileDir("a"));
        File.WriteAllText(ProfilePath("a"), """{ "SeekStepSeconds": 9999, "Volume": -5 }""");

        var settings = Bound("a").Load();

        Assert.Equal((SettingsLimits.MaxSeekStep, 0), (settings.SeekStepSeconds, settings.Volume));
    }

    [Fact]
    public void ApplicationMembersInAProfileFileAreIgnored()
    {
        Directory.CreateDirectory(ProfileDir("a"));
        File.WriteAllText(ProfilePath("a"), """{ "CacheMiB": 1000 }""");

        Assert.Equal(AppSettings.Default.CacheMiB, Bound("a").Load().CacheMiB);
    }

    [Fact]
    public async Task AnUpdateWithAnUnreadableProfileFileDropsTheChange()
    {
        var a = Bound("a");
        await a.UpdateAsync(s => s with { Volume = 60 }, CancellationToken.None);
        var before = File.ReadAllText(ProfilePath("a"));

        using (new FileStream(ProfilePath("a"), FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAnyAsync<IOException>(() => a.UpdateAsync(s => s with { Volume = 20 }, CancellationToken.None));

        Assert.Equal(before, File.ReadAllText(ProfilePath("a")));
    }

    [Fact]
    public async Task ConcurrentChangesToOneProfileBothLand()
    {
        var first = Bound("a");
        var second = Bound("a");

        await Task.WhenAll(
            Task.Run(() => first.UpdateAsync(s => s with { Volume = 50 }, CancellationToken.None)),
            Task.Run(() => second.UpdateAsync(s => s with { SubtitleScale = 1.2 }, CancellationToken.None)));

        var settings = Bound("a").Load();
        Assert.Equal((50, 1.2), (settings.Volume, settings.SubtitleScale));
    }

    [Fact]
    public async Task AChangeForARemovedProfileIsSkipped()
    {
        var a = Bound("a", () => false);

        var updated = await a.UpdateAsync(s => s with { Volume = 50 }, CancellationToken.None);

        Assert.Equal(50, updated.Volume);
        Assert.False(Directory.Exists(ProfileDir("a")));
    }

    [Fact]
    public async Task FlushWaitsForTheProfilesSave()
    {
        var a = Bound("a");
        var save = a.SaveAsync(a.Load() with { Volume = 30 }, CancellationToken.None);

        await a.FlushAsync(CancellationToken.None);

        Assert.True(save.IsCompleted);
        Assert.Equal(30, Bound("a").Load().Volume);
    }

    [Fact]
    public async Task AVersionPreferenceIsPersonal()
    {
        await ShareAsync(s => s with { CacheMiB = 500 });
        var shared = File.ReadAllText(SharedPath);

        await Bound("a").UpdateAsync(s => s with { MaxResolution = Playback.MaxResolution.Hd, PreferSdr = true }, CancellationToken.None);

        Assert.Equal(new Playback.VersionPreference(Playback.MaxResolution.Hd, true), Bound("a").Load().Versions);
        Assert.Equal(Playback.VersionPreference.None, Bound("b").Load().Versions);
        Assert.Equal(shared, File.ReadAllText(SharedPath));
    }

    [Fact]
    public async Task NightModeAndFillScreenArePersonal()
    {
        var a = Bound("a");
        await a.UpdateAsync(s => s with { NightMode = true, FillScreen = true }, CancellationToken.None);

        Assert.Equal((true, true), (a.Load().NightMode, a.Load().FillScreen));
        Assert.Equal((true, true), (Bound("a").Load().NightMode, Bound("a").Load().FillScreen));
        Assert.Equal((false, false), (Bound("b").Load().NightMode, Bound("b").Load().FillScreen));
        Assert.Equal((false, false), (_root.Load().NightMode, _root.Load().FillScreen));
    }

    /// <summary>Every member of the settings file is carried by the overlay, so a setting added later can't be dropped
    /// by a profile's store (night mode and fill screen once were).</summary>
    [Fact]
    public void TheOverlayCarriesEveryMember()
    {
        var shared = new SettingsFile();
        foreach (var property in typeof(SettingsFile).GetProperties())
            property.SetValue(shared, Sample(property.PropertyType));

        var overlaid = SettingsMembers.Overlay(shared, null);

        Assert.All(typeof(SettingsFile).GetProperties(), p => Assert.True(p.GetValue(overlaid) is not null, $"{p.Name} is dropped"));
    }

    private static object Sample(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t == typeof(string) ? "x"
            : t == typeof(List<string>) ? new List<string>()
            : t.IsValueType ? Activator.CreateInstance(t)!
            : System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
    }

    private static Dictionary<string, IReadOnlyList<string>> MuteOn(string key) => new() { ["ToggleMute"] = [key] };

    [Fact]
    public async Task ShortcutsArePersonal()
    {
        await Bound("a").UpdateAsync(s => s with { Shortcuts = MuteOn("U") }, CancellationToken.None);

        Assert.Equal(["U"], Bound("a").Load().Shortcuts["ToggleMute"]);
        Assert.Empty(Bound("b").Load().Shortcuts);
        Assert.False(File.Exists(SharedPath));
    }

    [Fact]
    public async Task ClearingInheritedShortcutsSticks()
    {
        await ShareAsync(s => s with { Shortcuts = MuteOn("U") });
        Assert.Equal(["U"], Bound("a").Load().Shortcuts["ToggleMute"]);

        await Bound("a").UpdateAsync(s => s with { Shortcuts = new Dictionary<string, IReadOnlyList<string>>() }, CancellationToken.None);

        Assert.Empty(Bound("a").Load().Shortcuts);
        Assert.Equal(["U"], Bound("b").Load().Shortcuts["ToggleMute"]);
    }
}
