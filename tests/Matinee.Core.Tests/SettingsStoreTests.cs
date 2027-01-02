using System.Reflection;
using System.Text.Json;
using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void SettingsDefaultWhenMissing()
    {
        var settings = new SettingsStore(_dir).Load();

        Assert.Equal(AppSettings.Default, settings);
        Assert.Equal(new TrackPreference(null, SubtitleMode.Off, null), settings.DefaultTracks);
    }

    /// <summary>Every setting, each changed from its default.</summary>
    internal static readonly AppSettings AllChanged = new()
    {
        DefaultTracks = new TrackPreference("hun", SubtitleMode.ForcedOnly, "eng"),
        SeekStepSeconds = 30, AutoplayNext = false, HardwareDecoding = false, SeekBarPreviews = false,
        Speakers = Playback.SpeakerMode.Stereo,
        SubtitleScale = 1.25, SubtitleStyle = SubtitleStyle.Default with { Position = 90 },
        CacheMiB = 500, PreviewStorageMiB = 500, Volume = 140, NightMode = true, FillScreen = true, ShowTimeLeft = true, RailOpen = false,
        IntroKeywords = ["op"], OutroKeywords = ["ed"], AutoSkip = AutoSkipMode.IntroAndCredits,
        MaxResolution = Playback.MaxResolution.FullHd, PreferSdr = true, AutomaticUpdateChecks = false, UseGamepad = false, Theme = AppTheme.Light,
        Shortcuts = new Dictionary<string, IReadOnlyList<string>> { ["ToggleMute"] = ["U"] },
    };

    internal static IEnumerable<PropertyInfo> SettingProperties =>
        typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite);

    [Fact]
    public async Task EverySettingRoundTrips()
    {
        await new SettingsStore(_dir).SaveAsync(AllChanged, CancellationToken.None);

        var loaded = new SettingsStore(_dir).Load();
        Assert.All(SettingProperties, p => Assert.Equal(p.GetValue(AllChanged), p.GetValue(loaded)));
        Assert.Contains("\"IntroAndCredits\"", await File.ReadAllTextAsync(Path.Combine(_dir, "settings.json"))); // enums by name
    }

    /// <summary>Also fails for a new setting that <see cref="AllChanged"/> leaves at its default.</summary>
    [Fact]
    public void ChangingAnyOneSettingMakesTheSettingsDiffer() => Assert.All(SettingProperties, p =>
    {
        var changed = AppSettings.Default with { };
        p.SetValue(changed, p.GetValue(AllChanged));
        Assert.True(changed != AppSettings.Default, $"{p.Name} isn't compared, or isn't changed in AllChanged");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutomaticUpdateChecksRoundTripEitherWay(bool on)
    {
        // Both values are written: the default is "not picked" (null), so a pick of either way must stick.
        var custom = AppSettings.Default with { AutomaticUpdateChecks = on };
        await new SettingsStore(_dir).SaveAsync(custom, CancellationToken.None);

        Assert.Equal(on, new SettingsStore(_dir).Load().AutomaticUpdateChecks);
        Assert.Null(AppSettings.Default.AutomaticUpdateChecks);
    }

    [Fact]
    public async Task CorruptSettingsFallBackToDefault()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), "{not json");

        Assert.Equal(AppSettings.Default, new SettingsStore(_dir).Load());
    }

    [Fact]
    public async Task OldSettingsFileGetsDefaultsForTheSettingsItLacks()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"),
            """{ "DefaultTracks": { "AudioLanguage": "hun", "SubtitleMode": "Off", "SubtitleLanguage": null } }""");

        var settings = new SettingsStore(_dir).Load();

        Assert.Equal(AppSettings.Default with { DefaultTracks = new TrackPreference("hun", SubtitleMode.Off, null) }, settings);
        Assert.Equal(10, settings.SeekStepSeconds);
        Assert.True(settings.AutoplayNext);
        Assert.True(settings.HardwareDecoding);
        Assert.True(settings.SeekBarPreviews);
        Assert.Equal(1.0, settings.SubtitleScale);
        Assert.Equal(300, settings.CacheMiB);
        Assert.Equal(200, settings.PreviewStorageMiB);
        Assert.Equal(100, settings.Volume);
        Assert.False(settings.NightMode);
        Assert.False(settings.FillScreen);
        Assert.Equal(AutoSkipMode.Off, settings.AutoSkip);
    }

    [Fact]
    public async Task OutOfRangeValuesAreClamped()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"),
            """{ "SeekStepSeconds": 0, "CacheMiB": -1, "SubtitleScale": 40, "Volume": 300 }""");

        var settings = new SettingsStore(_dir).Load();

        Assert.Equal(1, settings.SeekStepSeconds);
        Assert.Equal(32, settings.CacheMiB);
        Assert.Equal(2.0, settings.SubtitleScale);
        Assert.Equal(150, settings.Volume);
    }

    [Fact]
    public async Task KeywordsRoundTripAndNullMeansDefault()
    {
        var store = new SettingsStore(_dir);
        await store.SaveAsync(AppSettings.Default with { IntroKeywords = ["op"], OutroKeywords = [] }, CancellationToken.None);

        var loaded = store.Load();
        Assert.Equal(["op"], loaded.IntroKeywords);
        Assert.Empty(loaded.OutroKeywords);

        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), """{ "IntroKeywords": null, "OutroKeywords": [" ED ", ""] }""");
        loaded = store.Load();
        Assert.Equal(Segments.ChapterKeywords.Default.Intro, loaded.IntroKeywords);
        Assert.Equal(["ed"], loaded.OutroKeywords);
    }

    [Fact]
    public async Task ConcurrentUpdatesKeepBothChanges()
    {
        var store = new SettingsStore(_dir);
        await Task.WhenAll(Enumerable.Range(1, 20).Select(i => i % 2 == 0
            ? store.UpdateAsync(s => s with { Volume = s.Volume - 1 }, CancellationToken.None)
            : store.UpdateAsync(s => s with { AutoplayNext = !s.AutoplayNext }, CancellationToken.None)));

        var settings = store.Load();
        Assert.Equal(90, settings.Volume); // ten decrements from 100: none lost
        Assert.True(settings.AutoplayNext); // toggled 10 times from true
    }

    [WindowsFact]
    public async Task UpdateAbandonsWhenTheFileCantBeRead()
    {
        var store = new SettingsStore(_dir);
        await store.SaveAsync(AppSettings.Default with { SeekStepSeconds = 30, AutoplayNext = false }, CancellationToken.None);
        var path = Path.Combine(_dir, "settings.json");

        // Another process holds the file: reads fail (sharing violation), a replace would still work.
        await using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => store.UpdateAsync(s => s with { Volume = 40 }, CancellationToken.None));
        }

        var settings = store.Load();
        Assert.Equal(30, settings.SeekStepSeconds);
        Assert.False(settings.AutoplayNext);
        Assert.Equal(100, settings.Volume);
    }

    [Fact]
    public async Task UpdateOnAMissingOrCorruptFileStartsFromDefaults()
    {
        var store = new SettingsStore(_dir);
        await store.UpdateAsync(s => s with { Volume = 40 }, CancellationToken.None);
        Assert.Equal(40, store.Load().Volume);

        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), "{not json");
        await store.UpdateAsync(s => s with { Volume = 30 }, CancellationToken.None);
        Assert.Equal(30, store.Load().Volume);
    }

    [Fact]
    public async Task FileHoldsOnlyChangedSettings()
    {
        var store = new SettingsStore(_dir);
        await store.SaveAsync(AppSettings.Default with { Volume = 40 }, CancellationToken.None);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_dir, "settings.json")));
        Assert.Equal(["Volume"], json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(AppSettings.Default with { Volume = 40 }, store.Load());
    }

    [Fact]
    public async Task UnknownSubtitleModeLoadsAsOff()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"),
            """{"DefaultTracks":{"AudioLanguage":null,"SubtitleMode":7,"SubtitleLanguage":null}}""");

        Assert.Equal(SubtitleMode.Off, new SettingsStore(_dir).Load().DefaultTracks.SubtitleMode);
    }

    [Fact]
    public async Task FailedSaveLeavesNoTmpFile()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "settings.json")); // the move onto it fails

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new SettingsStore(_dir).SaveAsync(AppSettings.Default with { Volume = 40 }, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public async Task FlushWaitsForAnUpdateInFlight()
    {
        var store = new SettingsStore(_dir);
        using var gate = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var update = Task.Run(() => store.UpdateAsync(s =>
        {
            entered.TrySetResult();
            gate.Wait();
            return s with { SeekStepSeconds = 30 };
        }, CancellationToken.None));
        await entered.Task.WaitAsync(Wait.DefaultTimeout);

        var flush = store.FlushAsync(CancellationToken.None);
        Assert.False(flush.IsCompleted); // held until the update lets go of the file

        gate.Set();
        await flush.WaitAsync(Wait.DefaultTimeout);
        await update;
        Assert.Equal(30, store.Load().SeekStepSeconds);
    }

    [Fact]
    public void PreviewStorageIsClamped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "settings.json"), """{ "PreviewStorageMiB": 1 }""");
        Assert.Equal(SettingsLimits.MinPreviewStorageMiB, new SettingsStore(_dir).Load().PreviewStorageMiB);
    }

    [Fact]
    public async Task UnknownAutoSkipLoadsAsOff()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), """{ "AutoSkip": 7 }""");

        Assert.Equal(AutoSkipMode.Off, new SettingsStore(_dir).Load().AutoSkip);
    }

    [Fact]
    public async Task VersionPreferenceDefaultsRoundTripsAndFallsBackWhenUnknown()
    {
        var store = new SettingsStore(_dir);
        Assert.Equal(Playback.VersionPreference.None, store.Load().Versions);

        await store.SaveAsync(AppSettings.Default with { SeekStepSeconds = 30 }, CancellationToken.None);
        var written = await File.ReadAllTextAsync(Path.Combine(_dir, "settings.json"));
        Assert.DoesNotContain("MaxResolution", written);
        Assert.DoesNotContain("PreferSdr", written);

        await store.SaveAsync(AppSettings.Default with { MaxResolution = Playback.MaxResolution.FullHd, PreferSdr = true }, CancellationToken.None);
        Assert.Equal(new Playback.VersionPreference(Playback.MaxResolution.FullHd, true), new SettingsStore(_dir).Load().Versions);
        Assert.NotEqual(AppSettings.Default, new SettingsStore(_dir).Load());

        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), """{ "MaxResolution": 9 }""");
        Assert.Equal(Playback.MaxResolution.Any, new SettingsStore(_dir).Load().MaxResolution);
    }

    private static AppSettings WithShortcuts(params (string Action, string[] Keys)[] changes) =>
        AppSettings.Default with { Shortcuts = changes.ToDictionary(c => c.Action, c => (IReadOnlyList<string>)c.Keys) };

    [Fact]
    public async Task ShortcutsRoundTrip()
    {
        var settings = WithShortcuts(("ToggleMute", ["U"]), ("SaveFrame", []));
        await new SettingsStore(_dir).SaveAsync(settings, CancellationToken.None);

        var loaded = new SettingsStore(_dir).Load();

        Assert.Equal(settings, loaded);
        Assert.Equal(["U"], loaded.Shortcuts["ToggleMute"]);
        Assert.Empty(loaded.Shortcuts["SaveFrame"]);
        Assert.Equal(WithShortcuts(("SaveFrame", []), ("ToggleMute", ["U"])), loaded); // the order of the actions says nothing
        Assert.NotEqual(WithShortcuts(("SaveFrame", []), ("ToggleMute", ["J"])), loaded);
        Assert.NotEqual(AppSettings.Default, loaded);
    }

    [Fact]
    public async Task NoShortcutsWritesNoMember()
    {
        await new SettingsStore(_dir).SaveAsync(AppSettings.Default with { SeekStepSeconds = 30 }, CancellationToken.None);
        Assert.DoesNotContain("Shortcuts", await File.ReadAllTextAsync(Path.Combine(_dir, "settings.json")));
    }

    [Fact]
    public async Task ANullShortcutListIsSkipped()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"),
            """{ "SeekStepSeconds": 30, "Shortcuts": { "ToggleMute": null, "SaveFrame": ["J", null] } }""");

        var loaded = new SettingsStore(_dir).Load();

        Assert.Equal(30, loaded.SeekStepSeconds);
        Assert.Equal(["J"], Assert.Single(loaded.Shortcuts).Value);
    }

    /// <summary>Only an empty list means "no key"; a list with nothing usable in it is damage, so the defaults apply.</summary>
    [Theory]
    [InlineData("""{ "ToggleMute": "U", "SaveFrame": ["J"] }""")]
    [InlineData("""{ "ToggleMute": { "Key": ["U"] }, "SaveFrame": ["J", 7, ["K"]] }""")]
    [InlineData("""{ "ToggleMute": [null], "SaveFrame": ["J"] }""")]
    [InlineData("""{ "ToggleMute": [7], "SaveFrame": ["J"] }""")]
    public async Task ADamagedShortcutLosesOnlyItself(string shortcuts)
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), $$"""{ "Shortcuts": {{shortcuts}}, "SeekStepSeconds": 30 }""");

        var loaded = new SettingsStore(_dir).Load();

        Assert.Equal(30, loaded.SeekStepSeconds);
        var (action, keys) = Assert.Single(loaded.Shortcuts);
        Assert.Equal("SaveFrame", action);
        Assert.Equal(["J"], keys);
    }

    [Theory]
    [InlineData("\"U\"")]
    [InlineData("[\"U\"]")]
    [InlineData("null")]
    public async Task DamagedShortcutsLoseNoOtherSetting(string shortcuts)
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), $$"""{ "Shortcuts": {{shortcuts}}, "SeekStepSeconds": 30 }""");

        var loaded = new SettingsStore(_dir).Load();

        Assert.Equal(30, loaded.SeekStepSeconds);
        Assert.Empty(loaded.Shortcuts);
    }
}
