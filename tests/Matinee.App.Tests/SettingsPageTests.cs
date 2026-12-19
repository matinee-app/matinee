using Matinee.App.Features.Settings;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Segments;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

public sealed class SettingsPageTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private string SettingsFile => Path.Combine(_f.DataDirectory, "settings.json");

    private async Task<SettingsViewModel> Loaded()
    {
        var page = new SettingsViewModel(_f.Context);
        await page.OnNavigatedToAsync(CancellationToken.None);
        return page;
    }

    private async Task<AppSettings> Saved(SettingsViewModel page)
    {
        await page.PendingSave!;
        return _f.Settings.Load();
    }

    [Fact]
    public async Task LoadsCurrentSettingsWithoutSaving()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { SeekStepSeconds = 30, AutoplayNext = false }, CancellationToken.None);
        var written = File.GetLastWriteTimeUtc(SettingsFile);

        var page = await Loaded();

        Assert.Equal(30, page.SeekStepSeconds);
        Assert.False(page.AutoplayNext);
        Assert.Null(page.PendingSave);
        Assert.Equal(written, File.GetLastWriteTimeUtc(SettingsFile));
    }

    [Fact]
    public async Task ChangingAToggleSavesOnlyThatSetting()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { SeekStepSeconds = 30 }, CancellationToken.None);
        var page = await Loaded();

        page.HardwareDecoding = false;

        var saved = await Saved(page);
        Assert.False(saved.HardwareDecoding);
        Assert.Equal(30, saved.SeekStepSeconds);
    }

    [Fact]
    public async Task PageSaveDoesNotRevertTheVolume()
    {
        var page = await Loaded();
        await _f.Settings.UpdateAsync(s => s with { Volume = 40 }, CancellationToken.None); // the player, meanwhile

        page.AutoplayNext = false;

        var saved = await Saved(page);
        Assert.Equal(40, saved.Volume);
        Assert.False(saved.AutoplayNext);
    }

    [Fact]
    public async Task LanguagesSaveIntoDefaultTracks()
    {
        var page = await Loaded();

        page.AudioLanguage = page.AudioLanguages.Single(l => l.Code == "eng");
        page.SubtitleMode = SubtitleMode.Full;
        page.SubtitleLanguage = page.SubtitleLanguages.Single(l => l.Code == "hun");

        var saved = await Saved(page);
        Assert.Equal(new TrackPreference("eng", SubtitleMode.Full, "hun"), saved.DefaultTracks);
    }

    [Fact]
    public async Task FileDefaultAudioSavesNull()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { DefaultTracks = new("jpn", SubtitleMode.Off, null) }, CancellationToken.None);
        var page = await Loaded();

        page.AudioLanguage = page.AudioLanguages[0];

        Assert.Null(page.AudioLanguages[0].Code);
        Assert.Null((await Saved(page)).DefaultTracks.AudioLanguage);
    }

    [Fact]
    public async Task UnknownStoredLanguageIsKeptAndShown()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { DefaultTracks = new("qaa", SubtitleMode.Off, null) }, CancellationToken.None);

        var page = await Loaded();

        Assert.Equal(new LanguageOption("qaa", "qaa"), page.AudioLanguage);
        Assert.Contains(page.AudioLanguage, page.AudioLanguages);
        Assert.Null(page.PendingSave);
    }

    [Fact]
    public async Task StoredSeekStepOutsideChoicesIsOffered()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { SeekStepSeconds = 20 }, CancellationToken.None);

        var page = await Loaded();

        Assert.Contains(20, page.SeekStepChoices);
        Assert.Equal(20, page.SeekStepSeconds);
        Assert.Equal([5, 10, 15, 20, 30, 60], page.SeekStepChoices);
    }

    [Fact]
    public async Task SubtitleSizeMapsToScale()
    {
        var page = await Loaded();
        Assert.Equal(100, page.SubtitleSizePercent);

        page.SubtitleSizePercent = 150;

        Assert.Equal(1.5, (await Saved(page)).SubtitleScale);
    }

    [Fact]
    public async Task CacheChoiceSaves()
    {
        var page = await Loaded();
        Assert.Equal([150, 300, 500, 1000], page.CacheChoices);

        page.CacheMiB = 1000;

        Assert.Equal(1000, (await Saved(page)).CacheMiB);
    }

    [Fact]
    public async Task KeywordsAreTrimmedLowercasedAndDeduplicated()
    {
        var page = await Loaded();

        page.IntroKeywordsText = " OP, ,Opening ,op ";
        page.CommitKeywords();
        Assert.Equal(["op", "opening"], (await Saved(page)).IntroKeywords);
        Assert.Equal("op, opening", page.IntroKeywordsText);

        page.OutroKeywordsText = "";
        page.CommitKeywords();
        Assert.Empty((await Saved(page)).OutroKeywords);

        page.ResetKeywordsCommand.Execute(null);
        var saved = await Saved(page);
        Assert.Equal(ChapterKeywords.Default.Intro, saved.IntroKeywords);
        Assert.Equal(ChapterKeywords.Default.Outro, saved.OutroKeywords);
    }

    [Fact]
    public async Task VersionLabelNamesTheApp()
    {
        var page = await Loaded();
        Assert.StartsWith("Matinee ", page.VersionLabel);
    }

    [Fact]
    public void LanguageNamesFoldTerminologyCodes()
    {
        Assert.Contains(LanguageNames.All, l => l is { Code: "ger", Label: "German" });
        Assert.DoesNotContain(LanguageNames.All, l => l.Code == "deu");
        Assert.DoesNotContain(LanguageNames.All, l => l.Code == "und");
        Assert.Equal(new LanguageOption("xx", "xx"), LanguageNames.For("xx"));
        Assert.Equal(new LanguageOption("hun", "Hungarian"), LanguageNames.For("hu"));
        Assert.Equal(LanguageNames.All.OrderBy(l => l.Label, StringComparer.CurrentCulture).ToList(), LanguageNames.All);
    }

    [Fact]
    public async Task LeavingThePageCommitsTypedKeywords()
    {
        var page = await Loaded();
        page.Open();

        page.IntroKeywordsText = "prologue"; // typed, never committed (no focus loss, no Enter)
        page.Close();                        // Ctrl+F, a rail switch, or closing the window

        Assert.Equal(["prologue"], (await Saved(page)).IntroKeywords);
    }

    [Fact]
    public async Task CommittingUnchangedKeywordsDoesNotWrite()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { SeekStepSeconds = 30 }, CancellationToken.None);
        var written = File.GetLastWriteTimeUtc(SettingsFile);
        var page = await Loaded();

        page.CommitKeywords();

        Assert.Null(page.PendingSave);
        Assert.Equal(written, File.GetLastWriteTimeUtc(SettingsFile));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task OpeningAndLeavingThePageWritesNothing()
    {
        // The view's controls (ComboBoxes, the slider) must not write back coerced or stale values on attach or detach.
        await _f.Settings.SaveAsync(AppSettings.Default with
        {
            SeekStepSeconds = 20,
            CacheMiB = 32,
            SubtitleScale = 2.5,
            DefaultTracks = new TrackPreference("qaa", SubtitleMode.Full, "hun"),
        }, CancellationToken.None);
        var before = await File.ReadAllBytesAsync(SettingsFile);
        var page = await Loaded();

        var window = new Avalonia.Controls.Window { Width = 800, Height = 1400, Content = new SettingsView { DataContext = page } };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.Content = null;
        window.Close();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (page.PendingSave is { } save) await save;

        Assert.Equal(before, await File.ReadAllBytesAsync(SettingsFile));
        Assert.Equal(20, page.SeekStepSeconds);
        Assert.Equal(32, page.CacheMiB);
        Assert.Equal("qaa", page.AudioLanguage?.Code);
        Assert.Equal("hun", page.SubtitleLanguage?.Code);
    }

    [Fact]
    public async Task SeekBarPreviewsToggleSaves()
    {
        var page = await Loaded();
        Assert.True(page.SeekBarPreviews);

        page.SeekBarPreviews = false;

        Assert.False((await Saved(page)).SeekBarPreviews);
    }

    [Fact]
    public async Task PreviewStorageChoicesAndDefault()
    {
        var page = await Loaded();

        Assert.Equal([50, 100, 200, 500, 1000, 2000], page.PreviewStorageChoices);
        Assert.Equal(200, page.PreviewStorageMiB);
        Assert.Null(page.PreviewStorageAdvisory);
    }

    [Fact]
    public async Task PreviewStorageBelow100ShowsAnAdvisory()
    {
        var page = await Loaded();

        page.PreviewStorageMiB = 50;
        Assert.NotNull(page.PreviewStorageAdvisory);
        Assert.Equal(50, (await Saved(page)).PreviewStorageMiB);

        page.PreviewStorageMiB = 100;
        Assert.Null(page.PreviewStorageAdvisory);
    }

    [Fact]
    public async Task LoweringPreviewStorageTrimsAtOnce()
    {
        const long MiB = 1024 * 1024;
        var cache = new Playback.PreviewDiskCache(Path.Combine(_f.DataDirectory, "trickplay"));
        foreach (var (item, minutesAgo) in new[] { ("a", 3), ("b", 2), ("c", 1) })
        {
            var key = new Playback.PreviewCacheKey("srv", item, "ms", TimeSpan.FromMinutes(24), null);
            var bytes = new byte[20 * MiB];
            (bytes[0], bytes[1], bytes[^2], bytes[^1]) = ((byte)0xFF, (byte)0xD8, (byte)0xFF, (byte)0xD9);
            cache.Open(key, 1000 * MiB).Save(0, bytes);
            Directory.SetLastWriteTimeUtc(Path.Combine(_f.DataDirectory, "trickplay", key.FolderName),
                DateTime.UtcNow - TimeSpan.FromMinutes(minutesAgo));
        }
        var page = new SettingsViewModel(_f.Context with { Previews = cache });
        await page.OnNavigatedToAsync(CancellationToken.None);

        page.PreviewStorageMiB = 50;
        await cache.Trimmed;

        Assert.True(cache.TotalBytes() <= 50 * MiB, $"{cache.TotalBytes()} bytes left");
        Assert.False(Directory.Exists(Path.Combine(_f.DataDirectory, "trickplay",
            new Playback.PreviewCacheKey("srv", "a", "ms", TimeSpan.FromMinutes(24), null).FolderName)));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task SettingsPageShowsTheStorageChoice()
    {
        var page = await Loaded();
        var view = new SettingsView { DataContext = page };
        var window = new Avalonia.Controls.Window { Width = 800, Height = 1400, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var combo = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<Avalonia.Controls.ComboBox>().Single(c => c.Name == "PreviewStorage");
        var advisory = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<Avalonia.Controls.TextBlock>().Single(t => t.Name == "PreviewStorageAdvisory");
        Assert.Equal(200, combo.SelectedItem);
        Assert.False(advisory.IsVisible);

        page.PreviewStorageMiB = 50;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(advisory.IsVisible);
        window.Close();
    }

    [Fact]
    public async Task LoweringTheStorageDoesNotWaitForTheDeletes()
    {
        var cache = new Playback.PreviewDiskCache(Path.Combine(_f.DataDirectory, "trickplay"));
        var bytes = new byte[2 * 1024 * 1024];
        (bytes[0], bytes[1], bytes[^2], bytes[^1]) = ((byte)0xFF, (byte)0xD8, (byte)0xFF, (byte)0xD9);
        for (var i = 0; i < 30; i++) cache.Open(new Playback.PreviewCacheKey("srv", $"v{i}", "ms", TimeSpan.FromMinutes(24), null), long.MaxValue).Save(0, bytes);
        await cache.Trimmed;
        using var release = new ManualResetEventSlim();
        cache.BeforeDelete = _ => release.Wait(TimeSpan.FromSeconds(10));
        var page = new SettingsViewModel(_f.Context with { Previews = cache });
        await page.OnNavigatedToAsync(CancellationToken.None);

        var set = Task.Run(() => page.PreviewStorageMiB = 50);
        var returned = await Task.WhenAny(set, Task.Delay(TimeSpan.FromSeconds(2))) == set;
        release.Set();
        await cache.Trimmed;

        Assert.True(returned, "the setting waited for the deletes");
        Assert.True(cache.TotalBytes() <= 50L * 1024 * 1024);
    }

    [Fact]
    public async Task AutoSkipLoadsAndSaves()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { AutoSkip = AutoSkipMode.Intro }, CancellationToken.None);
        var page = await Loaded();
        Assert.Equal(AutoSkipMode.Intro, page.AutoSkip);
        Assert.Equal([AutoSkipMode.Off, AutoSkipMode.Intro, AutoSkipMode.IntroAndCredits], page.AutoSkipModes);

        page.AutoSkip = AutoSkipMode.IntroAndCredits;

        Assert.Equal(AutoSkipMode.IntroAndCredits, (await Saved(page)).AutoSkip);
        Assert.Equal("Intro and credits", Labels.AutoSkipMode(AutoSkipMode.IntroAndCredits));
        Assert.Equal("Off", Labels.AutoSkipMode(AutoSkipMode.Off));
    }
}
