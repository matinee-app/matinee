using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Matinee.App.Features.Settings;
using Matinee.App.Formatting;
using Matinee.App.Gamepads;
using Matinee.Core;
using Matinee.Core.Playback;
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

    /// <summary>One of the page's settings: what is stored, what the page shows for it, a pick, and what that saves.</summary>
    private sealed record PageSetting(Func<AppSettings, AppSettings> Store, Func<SettingsViewModel, object?> Shown, object? Loads,
        Action<SettingsViewModel> Pick, Func<AppSettings, object?> Saved, object? Saves);

    private static readonly Dictionary<string, PageSetting> PageSettings = new()
    {
        ["hardware decoding"] = new(s => s with { HardwareDecoding = true }, p => p.HardwareDecoding, true,
            p => p.HardwareDecoding = false, s => s.HardwareDecoding, false),
        ["speakers"] = new(s => s with { Speakers = SpeakerMode.Stereo }, p => p.Speakers, SpeakerMode.Stereo,
            p => p.Speakers = SpeakerMode.Automatic, s => s.Speakers, SpeakerMode.Automatic),
        ["seek bar previews"] = new(s => s with { SeekBarPreviews = true }, p => p.SeekBarPreviews, true,
            p => p.SeekBarPreviews = false, s => s.SeekBarPreviews, false),
        ["cache"] = new(s => s with { CacheMiB = 300 }, p => p.CacheMiB, 300,
            p => p.CacheMiB = 1000, s => s.CacheMiB, 1000),
        ["subtitle size"] = new(s => s with { SubtitleScale = 1.25 }, p => p.SubtitleSizePercent, 125,
            p => p.SubtitleSizePercent = 150, s => s.SubtitleScale, 1.5),
        ["skip automatically"] = new(s => s with { AutoSkip = AutoSkipMode.Intro }, p => p.AutoSkip, AutoSkipMode.Intro,
            p => p.AutoSkip = AutoSkipMode.IntroAndCredits, s => s.AutoSkip, AutoSkipMode.IntroAndCredits),
        ["resolution"] = new(s => s with { MaxResolution = MaxResolution.FullHd }, p => p.MaxResolution, MaxResolution.FullHd,
            p => p.MaxResolution = MaxResolution.Hd, s => s.Versions, new VersionPreference(MaxResolution.Hd, false)),
        ["prefer SDR"] = new(s => s with { PreferSdr = true }, p => p.PreferSdr, true,
            p => p.PreferSdr = false, s => s.PreferSdr, false),
        ["night mode"] = new(s => s with { NightMode = true }, p => p.NightMode, true,
            p => p.NightMode = false, s => s.NightMode, false),
        ["theme"] = new(s => s with { Theme = AppTheme.Dark }, p => p.Theme!.Theme, AppTheme.Dark,
            p => p.Theme = p.ThemeChoices.Single(t => t.Theme == AppTheme.Light), s => s.Theme, AppTheme.Light),
        ["fill screen"] = new(s => s with { FillScreen = true }, p => p.FillScreen, true,
            p => p.FillScreen = false, s => s.FillScreen, false),
        ["time left"] = new(s => s with { ShowTimeLeft = true }, p => p.ShowTimeLeft, true,
            p => p.ShowTimeLeft = false, s => s.ShowTimeLeft, false),
    };

    public static TheoryData<string> PageSettingNames => [.. PageSettings.Keys];

    [Theory]
    [MemberData(nameof(PageSettingNames))]
    public async Task ASettingLoadsAndAPickSavesOnlyIt(string name)
    {
        var setting = PageSettings[name];
        await _f.Settings.SaveAsync(setting.Store(AppSettings.Default with { SeekStepSeconds = 30 }), CancellationToken.None);
        var page = await Loaded();
        Assert.Equal(setting.Loads, setting.Shown(page));

        setting.Pick(page);

        var saved = await Saved(page);
        Assert.Equal(setting.Saves, setting.Saved(saved));
        Assert.Equal(30, saved.SeekStepSeconds);
    }

    [Fact]
    public void ChoicesAreOfferedInOrderWithTheirLabels()
    {
        var page = new SettingsViewModel(_f.Context);

        Assert.Equal([150, 300, 500, 1000], page.CacheChoices);
        Assert.Equal([AutoSkipMode.Off, AutoSkipMode.Intro, AutoSkipMode.IntroAndCredits], page.AutoSkipModes);
        Assert.Equal("Off", Labels.AutoSkipMode(AutoSkipMode.Off));
        Assert.Equal("Intro and credits", Labels.AutoSkipMode(AutoSkipMode.IntroAndCredits));
        Assert.Equal([MaxResolution.Any, MaxResolution.Uhd, MaxResolution.FullHd, MaxResolution.Hd], page.MaxResolutions);
        Assert.Equal(["Any", "4K", "1080p", "720p"], page.MaxResolutions.Select(Labels.MaxResolution));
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
        foreach (var category in Enum.GetValues<SettingsCategory>()) // each page's controls attach as it shows
        {
            page.Category = category;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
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

    [AvaloniaFact]
    public async Task TheGamepadsButtonsAreNamedAsOnTheOneInUse()
    {
        var names = new PadNamesInUse();
        _f.Context = _f.Context with { PadNames = names };
        var page = await Loaded();
        page.Category = SettingsCategory.Shortcuts;
        var window = new Window { Width = 1000, Height = 900, Content = new SettingsView { DataContext = page } };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        List<string?> Listed() => [.. window.GetVisualDescendants().OfType<PadButtonName>().Select(n => n.Text)];
        Assert.Equal(["A", "B", "X", "Y", "LB, RB", "LT, RT", "Menu (≡)"], Listed());
        names.Current = PadNames.PlayStation5;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Cross", "Circle", "Square", "Triangle", "L1, R1", "L2, R2", "Options (≡)"], Listed());
        window.Close();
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
        page.Category = SettingsCategory.NetworkAndStorage;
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
        cache.BeforeDelete = _ => release.Wait();
        var page = new SettingsViewModel(_f.Context with { Previews = cache });
        await page.OnNavigatedToAsync(CancellationToken.None);

        try
        {
            await Task.Run(() => page.PreviewStorageMiB = 50).WaitAsync(Wait.DefaultTimeout); // the deletes are still held
        }
        finally
        {
            release.Set();
        }
        await cache.Trimmed;

        Assert.True(cache.TotalBytes() <= 50L * 1024 * 1024);
    }

    [Fact]
    public void OpensOnTheFirstCategoryWithItSelected()
    {
        var page = new SettingsViewModel(_f.Context);

        Assert.Equal(SettingsCategory.Appearance, page.Category);
        Assert.Equal(Enum.GetValues<SettingsCategory>(), page.Categories.Select(c => c.Category));
        Assert.Equal([SettingsCategory.Appearance], page.Categories.Where(c => c.IsSelected).Select(c => c.Category));
    }

    [Fact]
    public async Task HomeCategoryListsTheAccountsRows()
    {
        _f.Server.Libraries = [new Core.MediaLibrary("m", "Movies", Core.LibraryKind.Movies)];
        var page = new SettingsViewModel(_f.Context);

        page.SelectCategoryCommand.Execute(page.Categories.Single(c => c.Category == SettingsCategory.Home));
        await page.HomeLayout.LoadCommand.ExecutionTask!;

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], page.HomeLayout.Rows.Select(r => r.Id));
        Assert.Equal("Rows on Home for Pi", page.HomeLayout.Owner);
    }

    [Fact]
    public void CategoriesAreGroupedPersonalThenApplication()
    {
        var page = new SettingsViewModel(_f.Context);

        Assert.Equal(["Appearance", "Playback", "Audio & subtitles", "Shortcuts", "Home", "Side rail", "Accounts", "Player", "Network & storage", "About"],
            page.Categories.Select(c => c.Label));
        Assert.Equal(["Personal settings", null, null, null, null, null, null, "Application settings", null, null], page.Categories.Select(c => c.Heading));
        Assert.Equal([true, true, true, true, true, true, true, false, false, false], page.Categories.Select(c => c.IsPersonal));
        Assert.Equal(SettingsCategory.Appearance, page.Category); // the one it opens on
    }

    [Fact]
    public async Task PickingAThemeShowsItAtOnceAndOpeningThePageChangesNothing()
    {
        await _f.Settings.SaveAsync(AppSettings.Default with { Theme = AppTheme.Dark }, CancellationToken.None);
        var shown = new Matinee.App.Theming.ThemeService();
        var page = new SettingsViewModel(_f.Context with { Theme = shown });

        await page.OnNavigatedToAsync(CancellationToken.None);
        Assert.Equal(AppTheme.System, shown.Current); // only a pick changes it
        Assert.Null(page.PendingSave);

        page.Theme = page.ThemeChoices.Single(t => t.Theme == AppTheme.Light);
        Assert.Equal(AppTheme.Light, shown.Current);
        await Saved(page);
    }

    [Fact]
    public void PageNoteNamesTheProfileOnPersonalPages()
    {
        var page = new SettingsViewModel(_f.Context with { Profiles = new FakeProfiles() });
        Assert.Equal("Mate's settings", page.PageNote);

        page.Category = SettingsCategory.Player;
        Assert.Equal("Shared by everyone on this PC", page.PageNote);

        page.Category = SettingsCategory.Accounts;
        Assert.Equal("Mate's settings", page.PageNote);
        page.Category = SettingsCategory.Shortcuts;
        Assert.Equal("Mate's settings", page.PageNote);
    }

    [Fact]
    public void PageNoteWithoutProfilesSaysYourSettings() =>
        Assert.Equal("Your settings", new SettingsViewModel(_f.Context).PageNote);

    [AvaloniaFact]
    public async Task TheSideListShowsBothHeadingsAndThePlayerPageHoldsTheApplicationPlaybackSettings()
    {
        var page = await Loaded();
        var window = new Avalonia.Controls.Window { Width = 1000, Height = 1400, Content = new SettingsView { DataContext = page } };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var view = (SettingsView)window.Content!;

        var list = view.GetVisualDescendants().OfType<Avalonia.Controls.ItemsControl>().Single(c => c.Name == "CategoryList");
        var texts = list.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Equal(["Personal settings", "Appearance", "Playback", "Audio & subtitles", "Shortcuts", "Home", "Side rail", "Accounts", "Application settings", "Player", "Network & storage", "About"], texts);

        Avalonia.Controls.Control Page(string name) => view.GetVisualDescendants().OfType<Avalonia.Controls.Control>().Single(c => c.Name == name);
        IEnumerable<string?> TextsOn(string name) => Page(name).GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text);
        page.Category = SettingsCategory.Player;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("Hardware decoding", TextsOn("PlayerPage"));
        Assert.Contains(Page("PlayerPage").GetVisualDescendants(), c => c.Name == "IntroBox");
        Assert.DoesNotContain("Hardware decoding", TextsOn("PlaybackPage"));
        Assert.DoesNotContain(Page("PlaybackPage").GetVisualDescendants(), c => c.Name == "IntroBox");
        page.Category = SettingsCategory.Playback;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("Skip automatically", TextsOn("PlaybackPage"));
        Assert.Contains("Seek bar previews", TextsOn("PlaybackPage"));
        window.Close();
    }

    [Fact]
    public void PickingACategoryShowsItAndIsRememberedForTheNextVisit()
    {
        var memory = new SettingsMemory();
        var page = new SettingsViewModel(_f.Context, memory);

        page.SelectCategoryCommand.Execute(page.Categories.Single(c => c.Category == SettingsCategory.Accounts));

        Assert.Equal(SettingsCategory.Accounts, page.Category);
        Assert.Equal([SettingsCategory.Accounts], page.Categories.Where(c => c.IsSelected).Select(c => c.Category));
        var next = new SettingsViewModel(_f.Context, memory);
        Assert.Equal(SettingsCategory.Accounts, next.Category);
        Assert.Equal([SettingsCategory.Accounts], next.Categories.Where(c => c.IsSelected).Select(c => c.Category));
    }

    [Fact]
    public void TheShellReopensSettingsOnTheLastCategory()
    {
        var shell = new Features.Shell.ShellViewModel(_f.Context);
        var first = (SettingsViewModel)shell.SettingsItem.Create();
        first.Category = SettingsCategory.About;

        Assert.Equal(SettingsCategory.About, ((SettingsViewModel)shell.SettingsItem.Create()).Category);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void OnlyThePickedCategoryShows()
    {
        var page = new SettingsViewModel(_f.Context);
        var view = new SettingsView { DataContext = page };
        var window = new Avalonia.Controls.Window { Width = 1280, Height = 800, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        string[] Titles() => [.. Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<Avalonia.Controls.TextBlock>()
            .Where(t => t.Classes.Contains("title") && t.IsEffectivelyVisible).Select(t => t.Text!)];

        Assert.Equal(["Appearance"], Titles());

        page.Category = SettingsCategory.AudioAndSubtitles;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Languages", "Subtitle style"], Titles());

        page.Category = SettingsCategory.NetworkAndStorage;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Network", "Storage"], Titles());
        window.Close();
    }

    [Avalonia.Headless.XUnit.AvaloniaTheory]
    [InlineData(2000, 1000, true, 800)]  // wide: as large as it gets, with room to spare
    [InlineData(1280, 800, true, 464)]   // the default window: the cards narrow to give it room
    [InlineData(800, 800, false, 410)]   // narrow: above the cards, a third of the height (under the page note) at most
    [InlineData(800, 1400, false, 528)]  // narrow and tall: as wide as the cards
    public void TheSubtitlePreviewStaysInViewAsLargeAsThePageAllows(double width, double height, bool beside, double previewWidth)
    {
        var page = new SettingsViewModel(_f.Context) { Category = SettingsCategory.AudioAndSubtitles };
        var view = new SettingsView { DataContext = page };
        var window = new Avalonia.Controls.Window { Width = width, Height = height, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var preview = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<SubtitlePreview>().Single();
        var scroller = view.FindControl<ScrollViewer>("SubtitlesScroller")!;
        var at = preview.TranslatePoint(default, view)!.Value;
        var cards = scroller.TranslatePoint(default, view)!.Value;

        Assert.Equal(beside, view.PreviewBeside);
        Assert.Equal(previewWidth, preview.Bounds.Width);
        Assert.Equal(Math.Floor(previewWidth * 9 / 16), preview.Bounds.Height);
        // Outside the scrolling part, so it stays put as the controls scroll, and clear of them.
        Assert.DoesNotContain(scroller, Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(preview));
        if (beside) Assert.True(at.X >= cards.X + scroller.Bounds.Width + 24, $"preview at {at}, cards end at {cards.X + scroller.Bounds.Width}");
        else Assert.True(at.Y + preview.Bounds.Height <= cards.Y, $"preview at {at}, cards start at {cards.Y}");
        Assert.True(at.X + preview.Bounds.Width <= view.Bounds.Width, "the preview runs off the page");
        window.Close();
    }
}
