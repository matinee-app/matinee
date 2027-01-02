using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Shell;
using Matinee.App.Formatting;
using Matinee.App.Navigation;
using Matinee.App.Shortcuts;
using Matinee.App.Theming;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Segments;
using Matinee.Core.Settings;
using Matinee.Update;

namespace Matinee.App.Features.Settings;

/// <summary>
/// Settings, in categories picked from a list beside the page (<see cref="SettingsCategory"/>): the theme, playback and skipping
/// intros, audio and subtitles, shortcuts, network and storage, accounts, About. Each change is saved at once and only that setting is written (<see cref="SettingsStore.UpdateAsync"/>), so a
/// value the player saved meanwhile (the volume) survives. The player reads settings when a video starts.
/// </summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly ShellContext context;
    private readonly IAccounts? _accounts;

    private static readonly int[] SeekSteps = [5, 10, 15, 30, 60];
    private static readonly int[] CacheSizes = [150, 300, 500, 1000];
    private static readonly int[] PreviewStorageSizes = [50, 100, 200, 500, 1000, 2000];
    private const int PreviewStorageAdvised = 100;
    private static readonly LanguageOption FileDefault = new(null, "File default");
    private static readonly LanguageOption NoLanguage = new(null, "None");

    /// <param name="libraries">The server's libraries for Settings › Home and Side rail: the shell's cached list (the one Home uses);
    /// the server's own list when null.</param>
    /// <param name="rail">The shell's side rail, so its button and the switch here agree.</param>
    public SettingsViewModel(ShellContext context, SettingsMemory? memory = null,
        Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>>? libraries = null, RailState? rail = null)
    {
        this.context = context;
        _memory = memory;
        _libraries = libraries ?? context.Server.GetLibrariesAsync;
        Rail = rail ?? new RailState(context.Settings, context.Notify);
        Categories =
        [
            new(SettingsCategory.Appearance, "Appearance", PersonalHeading, isPersonal: true),
            new(SettingsCategory.Playback, "Playback", null, isPersonal: true),
            new(SettingsCategory.AudioAndSubtitles, "Audio & subtitles", null, isPersonal: true),
            new(SettingsCategory.Shortcuts, "Shortcuts", null, isPersonal: true),
            new(SettingsCategory.Home, "Home", null, isPersonal: true),
            new(SettingsCategory.SideRail, "Side rail", null, isPersonal: true),
            new(SettingsCategory.Accounts, "Accounts", null, isPersonal: true),
            new(SettingsCategory.Player, "Player", ApplicationHeading, isPersonal: false),
            new(SettingsCategory.NetworkAndStorage, "Network & storage", null, isPersonal: false),
            new(SettingsCategory.About, "About", null, isPersonal: false),
        ];
        Category = memory?.Category ?? SettingsCategory.Appearance;
        Categories.Single(c => c.Category == Category).IsSelected = true;
        UpdatePageNote();
        LoadListIfShown();
        if (context.Accounts is not { } accounts) return;
        _accounts = accounts;
        accounts.PropertyChanged += OnAccountsChanged;
        Refresh();
    }

    private readonly SettingsMemory? _memory;
    private readonly Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>> _libraries;

    /// <summary>Settings › Home, for the signed-in account; its rows load the first time the category shows.</summary>
    public HomeLayoutSettings HomeLayout => field ??= new HomeLayoutSettings(context.HomeLayout, _libraries,
        context.ServerName, context.Accounts?.Current?.UserName, context.LogError);

    /// <summary>Settings › Side rail: which libraries it shows, in order; loaded the first time the category shows.</summary>
    public RailLayoutSettings RailLayout => _railLayout ??= new RailLayoutSettings(context.RailLayout, _libraries,
        context.ServerName, context.Accounts?.Current?.UserName, context.LogError);

    private RailLayoutSettings? _railLayout;

    /// <summary>Settings › Side rail: open or slim.</summary>
    public RailState Rail { get; }

    /// <summary>Settings › Shortcuts.</summary>
    public ShortcutSettings Shortcuts => _shortcuts ??= new ShortcutSettings(context.Shortcuts ?? new ShortcutService(),
        (title, message, button) => context.Confirm?.Invoke(title, message, button) ?? Task.FromResult(false),
        set => Save(s => s with { Shortcuts = set.Changes }));

    private ShortcutSettings? _shortcuts;

    private bool _homeLoaded, _railLoaded;

    private void LoadListIfShown()
    {
        if (Category == SettingsCategory.Home && !_homeLoaded)
        {
            _homeLoaded = true;
            HomeLayout.LoadCommand.Execute(null);
        }
        if (Category == SettingsCategory.SideRail && !_railLoaded)
        {
            _railLoaded = true;
            RailLayout.LoadCommand.Execute(null);
        }
    }

    private const string PersonalHeading = "Personal settings", ApplicationHeading = "Application settings";

    /// <summary>Under the page's title: whose settings these are ("Jill's settings") on a personal page, "Shared by
    /// everyone on this PC" on an application one.</summary>
    [ObservableProperty] public partial string PageNote { get; private set; } = "";

    private void UpdatePageNote()
    {
        AppliesFromNextVideo = Category is SettingsCategory.Playback or SettingsCategory.AudioAndSubtitles
            or SettingsCategory.Player or SettingsCategory.NetworkAndStorage;
        PageNote = Categories.Single(c => c.Category == Category).IsPersonal
            ? context.Profiles?.Current is { } profile ? $"{profile.Name}'s settings" : "Your settings"
            : "Shared by everyone on this PC";
    }

    /// <summary>The page's settings are read when a video starts, and the note's line says so.</summary>
    [ObservableProperty] public partial bool AppliesFromNextVideo { get; private set; }

    /// <summary>The list beside the page, in order.</summary>
    public IReadOnlyList<SettingsCategoryItem> Categories { get; }

    /// <summary>The category on show; the next Settings page opens on it too.</summary>
    [ObservableProperty] public partial SettingsCategory Category { get; set; }

    partial void OnCategoryChanged(SettingsCategory value)
    {
        foreach (var item in Categories) item.IsSelected = item.Category == value;
        if (_memory is not null) _memory.Category = value;
        _shortcuts?.Cancel();
        UpdatePageNote();
        LoadListIfShown();
    }

    [RelayCommand]
    private void SelectCategory(SettingsCategoryItem item) => Category = item.Category;

    private bool _loading;
    // The keyword lists last loaded or saved, so committing unchanged text writes nothing.
    private IReadOnlyList<string> _intro = [], _outro = [];

    [ObservableProperty] public partial IReadOnlyList<int> SeekStepChoices { get; private set; } = SeekSteps;
    [ObservableProperty] public partial int SeekStepSeconds { get; set; }
    [ObservableProperty] public partial bool AutoplayNext { get; set; }
    [ObservableProperty] public partial bool HardwareDecoding { get; set; }

    [ObservableProperty] public partial SpeakerMode Speakers { get; set; }

    public IReadOnlyList<SpeakerMode> SpeakerModes { get; } = [SpeakerMode.Automatic, SpeakerMode.Stereo];
    [ObservableProperty] public partial bool SeekBarPreviews { get; set; }
    [ObservableProperty] public partial IReadOnlyList<LanguageOption> AudioLanguages { get; private set; } = [];
    [ObservableProperty] public partial LanguageOption? AudioLanguage { get; set; }
    [ObservableProperty] public partial SubtitleMode SubtitleMode { get; set; }
    [ObservableProperty] public partial IReadOnlyList<LanguageOption> SubtitleLanguages { get; private set; } = [];
    [ObservableProperty] public partial LanguageOption? SubtitleLanguage { get; set; }
    [ObservableProperty] public partial int SubtitleSizePercent { get; set; } = 100;
    [ObservableProperty] public partial IReadOnlyList<int> CacheChoices { get; private set; } = CacheSizes;
    [ObservableProperty] public partial int CacheMiB { get; set; }
    [ObservableProperty] public partial IReadOnlyList<int> PreviewStorageChoices { get; private set; } = PreviewStorageSizes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewStorageAdvisory))]
    public partial int PreviewStorageMiB { get; set; }

    /// <summary>Shown under the storage choice when it's small.</summary>
    public string? PreviewStorageAdvisory => PreviewStorageMiB < PreviewStorageAdvised
        ? "Few videos fit: older ones' previews are made again (reading the file again) when you replay them."
        : null;
    [ObservableProperty] public partial string IntroKeywordsText { get; set; } = "";
    [ObservableProperty] public partial string OutroKeywordsText { get; set; } = "";
    [ObservableProperty] public partial AutoSkipMode AutoSkip { get; set; }

    public IReadOnlyList<AutoSkipMode> AutoSkipModes { get; } = [AutoSkipMode.Off, AutoSkipMode.Intro, AutoSkipMode.IntroAndCredits];

    [ObservableProperty] public partial Core.Playback.MaxResolution MaxResolution { get; set; }
    [ObservableProperty] public partial bool PreferSdr { get; set; }

    /// <summary>The player's night mode (also toggled in the player with N or the moon button).</summary>
    [ObservableProperty] public partial bool NightMode { get; set; }

    /// <summary>The player's fill screen (also toggled in the player with W or the Video menu).</summary>
    [ObservableProperty] public partial bool FillScreen { get; set; }

    /// <summary>The player's clock counts down (also toggled by a click on it).</summary>
    [ObservableProperty] public partial bool ShowTimeLeft { get; set; }

    public IReadOnlyList<ThemeOption> ThemeChoices { get; } = Themes.All;
    [ObservableProperty] public partial ThemeOption? Theme { get; set; }

    public IReadOnlyList<Core.Playback.MaxResolution> MaxResolutions { get; } =
        [Core.Playback.MaxResolution.Any, Core.Playback.MaxResolution.Uhd, Core.Playback.MaxResolution.FullHd, Core.Playback.MaxResolution.Hd];

    public IReadOnlyList<SubtitleMode> SubtitleModes { get; } = [SubtitleMode.Off, SubtitleMode.ForcedOnly, SubtitleMode.Full];

    private SubtitleStyleSettings? _subtitleStyle;

    /// <summary>The "Subtitle style" card.</summary>
    public SubtitleStyleSettings SubtitleStyle =>
        _subtitleStyle ??= new SubtitleStyleSettings(change => Save(s => s with { SubtitleStyle = change(s.SubtitleStyle) }));

    /// <summary>The Account card: the current account first, then the others in the order they were added.</summary>
    [ObservableProperty] public partial IReadOnlyList<AccountRowViewModel> Accounts { get; private set; } = [];

    /// <summary>The profile's signed-out accounts, after the signed-in ones: each can be signed back in to or removed.</summary>
    [ObservableProperty] public partial IReadOnlyList<SignedOutAccountRowViewModel> NotSignedInAccounts { get; private set; } = [];

    public string VersionLabel { get; } = "Matinee " + Diagnostics.AppInfo.Version;

    [RelayCommand] private void ReportProblem() => context.Help?.ReportProblem();

    [RelayCommand] private void SuggestFeature() => context.Help?.SuggestFeature();

    [RelayCommand] private Task SaveReportAsync() => context.Help?.SaveReportAsync() ?? Task.CompletedTask;

    /// <summary>False when this build doesn't check for updates (non-Windows, tests); the About page then has no button.</summary>
    public bool CanCheckForUpdates => context.Updates is not null;

    /// <summary>Check GitHub for a new version by itself. Shown as the setting in effect (setup's choice until the user
    /// picks); a change is saved and applied to the schedule at once.</summary>
    [ObservableProperty] public partial bool AutomaticUpdateChecks { get; set; }

    partial void OnAutomaticUpdateChecksChanged(bool value)
    {
        if (_loading) return;
        Save(s => s with { AutomaticUpdateChecks = value });
        context.Updates?.SetAutomaticChecks(value);
    }

    /// <summary>For this PC, whoever is watching. Applied at once.</summary>
    [ObservableProperty] public partial bool UseGamepad { get; set; }

    partial void OnUseGamepadChanged(bool value)
    {
        if (_loading) return;
        Save(s => s with { UseGamepad = value });
        context.UseGamepad?.Invoke(value);
    }

    /// <summary>The list of what a gamepad's buttons do names them as on the one in use.</summary>
    public Gamepads.PadNamesInUse PadNames => field ??= context.PadNames ?? new();

    /// <summary>The result of the last "Check for updates", or null (an available update shows in the banner instead).</summary>
    [ObservableProperty]
    public partial string? UpdateResult { get; private set; }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (context.Updates is not { } updates) return;
        UpdateResult = null;
        var result = await updates.CheckForUserAsync(CancellationToken.None);
        UpdateResult = result switch
        {
            CheckResult.UpToDate upToDate => $"Matinee is up to date ({upToDate.Latest}).",
            CheckResult.Failed => "Couldn't check for updates.",
            _ => null,
        };
    }

    /// <summary>The last save started by a change (tests await it).</summary>
    internal Task? PendingSave { get; private set; }

    private bool _shown; // loaded at least once

    public override async Task OnNavigatedToAsync(CancellationToken ct)
    {
        // A reload of this page (Refresh, F5 while typing in a keyword box): keep what was typed, as leaving does.
        if (_shown) CommitKeywords();
        if (_shown && _railLoaded) RailLayout.LoadCommand.Execute(null); // the server's libraries may have changed
        _shown = true;
        // The Settings page just closed (or this one, just above) may still be saving its keywords: show what it saved.
        await context.Settings.FlushAsync(ct);
        var s = context.Settings.Load();
        _loading = true;
        try
        {
            SeekStepChoices = WithValue(SeekSteps, s.SeekStepSeconds);
            SeekStepSeconds = s.SeekStepSeconds;
            AutoplayNext = s.AutoplayNext;
            HardwareDecoding = s.HardwareDecoding;
            Speakers = s.Speakers;
            SeekBarPreviews = s.SeekBarPreviews;
            AudioLanguages = Languages(FileDefault, s.DefaultTracks.AudioLanguage);
            AudioLanguage = Pick(AudioLanguages, s.DefaultTracks.AudioLanguage);
            SubtitleMode = s.DefaultTracks.SubtitleMode;
            SubtitleLanguages = Languages(NoLanguage, s.DefaultTracks.SubtitleLanguage);
            SubtitleLanguage = Pick(SubtitleLanguages, s.DefaultTracks.SubtitleLanguage);
            SubtitleSizePercent = (int)Math.Round(s.SubtitleScale * 100);
            CacheChoices = WithValue(CacheSizes, s.CacheMiB);
            CacheMiB = s.CacheMiB;
            PreviewStorageChoices = WithValue(PreviewStorageSizes, s.PreviewStorageMiB);
            PreviewStorageMiB = s.PreviewStorageMiB;
            ShowKeywords(s.IntroKeywords, s.OutroKeywords);
            SubtitleStyle.Load(s.SubtitleStyle, s.SubtitleScale);
            AutoSkip = s.AutoSkip;
            MaxResolution = s.MaxResolution;
            PreferSdr = s.PreferSdr;
            NightMode = s.NightMode;
            FillScreen = s.FillScreen;
            ShowTimeLeft = s.ShowTimeLeft;
            Theme = Themes.Of(s.Theme);
            UseGamepad = s.UseGamepad;
            AutomaticUpdateChecks = context.Updates?.AutomaticChecks(s.AutomaticUpdateChecks) ?? false;
        }
        finally
        {
            _loading = false;
        }
    }

    private static IReadOnlyList<int> WithValue(int[] choices, int value) =>
        choices.Contains(value) ? choices : [.. choices.Append(value).Order()];

    /// <summary>The "none" entry, then the stored language if it isn't a known one, then every known language.</summary>
    private static IReadOnlyList<LanguageOption> Languages(LanguageOption none, string? stored)
    {
        var list = new List<LanguageOption> { none };
        if (stored is { Length: > 0 } && LanguageNames.For(stored) is var option && !LanguageNames.All.Contains(option))
            list.Add(option);
        list.AddRange(LanguageNames.All);
        return list;
    }

    private static LanguageOption Pick(IReadOnlyList<LanguageOption> options, string? stored) =>
        stored is { Length: > 0 } ? options.First(o => o.Code == LanguageCodes.Normalize(stored)) : options[0];

    partial void OnSeekStepSecondsChanged(int value) => Save(s => s with { SeekStepSeconds = value });
    partial void OnAutoplayNextChanged(bool value) => Save(s => s with { AutoplayNext = value });
    partial void OnSpeakersChanged(SpeakerMode value) => Save(s => s with { Speakers = value });
    partial void OnHardwareDecodingChanged(bool value) => Save(s => s with { HardwareDecoding = value });
    partial void OnSeekBarPreviewsChanged(bool value) => Save(s => s with { SeekBarPreviews = value });
    partial void OnCacheMiBChanged(int value) => Save(s => s with { CacheMiB = value });
    partial void OnAutoSkipChanged(AutoSkipMode value) => Save(s => s with { AutoSkip = value });
    partial void OnMaxResolutionChanged(Core.Playback.MaxResolution value) => Save(s => s with { MaxResolution = value });
    partial void OnPreferSdrChanged(bool value) => Save(s => s with { PreferSdr = value });
    partial void OnNightModeChanged(bool value) => Save(s => s with { NightMode = value });
    partial void OnFillScreenChanged(bool value) => Save(s => s with { FillScreen = value });
    partial void OnShowTimeLeftChanged(bool value) => Save(s => s with { ShowTimeLeft = value });

    /// <summary>The whole app changes at once, and the choice is saved.</summary>
    partial void OnThemeChanged(ThemeOption? value)
    {
        if (_loading || value is null) return;
        context.Theme?.Use(value.Theme);
        Save(s => s with { Theme = value.Theme });
    }

    /// <summary>Saves, and trims the stored thumbnails to the new size at once.</summary>
    partial void OnPreviewStorageMiBChanged(int value)
    {
        if (_loading) return;
        Save(s => s with { PreviewStorageMiB = value });
        context.Previews?.TrimAsync(value * 1024L * 1024); // in the background: it can delete thousands of files
    }
    partial void OnSubtitleSizePercentChanged(int value)
    {
        SubtitleStyle.PreviewScale = value / 100.0;
        Save(s => s with { SubtitleScale = value / 100.0 });
    }

    partial void OnAudioLanguageChanged(LanguageOption? value)
    {
        if (value is not null) Save(s => s with { DefaultTracks = s.DefaultTracks with { AudioLanguage = value.Code } });
    }

    partial void OnSubtitleModeChanged(SubtitleMode value) =>
        Save(s => s with { DefaultTracks = s.DefaultTracks with { SubtitleMode = value } });

    partial void OnSubtitleLanguageChanged(LanguageOption? value)
    {
        if (value is not null) Save(s => s with { DefaultTracks = s.DefaultTracks with { SubtitleLanguage = value.Code } });
    }

    /// <summary>Applies the two keyword fields (on leaving the field, Enter, or leaving the page). Saves only when the
    /// lists changed.</summary>
    [RelayCommand]
    public void CommitKeywords()
    {
        var intro = ChapterKeywords.Normalize(IntroKeywordsText.Split(','));
        var outro = ChapterKeywords.Normalize(OutroKeywordsText.Split(','));
        var changed = !intro.SequenceEqual(_intro) || !outro.SequenceEqual(_outro);
        ShowKeywords(intro, outro);
        if (changed) Save(s => s with { IntroKeywords = intro, OutroKeywords = outro });
    }

    /// <summary>Typed keywords that were never committed (Ctrl+F, a rail switch, closing the window) are kept.</summary>
    protected override void OnClosed()
    {
        if (_accounts is not null) _accounts.PropertyChanged -= OnAccountsChanged;
        _shortcuts?.Close();
        _railLayout?.Close();
        CommitKeywords();
    }

    [RelayCommand]
    private void ResetKeywords()
    {
        ShowKeywords(ChapterKeywords.Default.Intro, ChapterKeywords.Default.Outro);
        Save(s => s with { IntroKeywords = ChapterKeywords.Default.Intro, OutroKeywords = ChapterKeywords.Default.Outro });
    }

    private void ShowKeywords(IReadOnlyList<string> intro, IReadOnlyList<string> outro)
    {
        _intro = intro;
        _outro = outro;
        IntroKeywordsText = string.Join(", ", intro);
        OutroKeywordsText = string.Join(", ", outro);
    }

    private void Save(Func<AppSettings, AppSettings> change)
    {
        if (_loading) return;
        PendingSave = SaveQuietlyAsync(change);
    }

    private async Task SaveQuietlyAsync(Func<AppSettings, AppSettings> change)
    {
        try
        {
            await context.Settings.UpdateAsync(change, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            context.LogError?.Invoke("settings", e);
            context.Notify("Couldn't save the setting.");
        }
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void AddServer() => _accounts?.AddServer();

    private bool CanAct => _accounts is { IsBusy: false };

    private void OnAccountsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IAccounts.SignedIn) or nameof(IAccounts.Current) or nameof(IAccounts.NotSignedIn):
                Refresh();
                break;
            case nameof(IAccounts.IsBusy) or nameof(IAccounts.SigningOutId) or nameof(IAccounts.RemovingId):
                AddServerCommand.NotifyCanExecuteChanged();
                foreach (var row in Accounts) row.Refresh();
                foreach (var row in NotSignedInAccounts) row.Refresh();
                break;
        }
    }

    private void Refresh()
    {
        if (_accounts is not { } accounts) return;
        Accounts = [.. accounts.SignedIn.OrderBy(a => !a.IsCurrent).Select(a => new AccountRowViewModel(a, accounts))];
        NotSignedInAccounts = [.. accounts.NotSignedIn.Select(a => new SignedOutAccountRowViewModel(a, accounts))];
    }
}

/// <summary>The groups of settings, each its own page: first the personal ones (the profile in use keeps its own), then
/// the application's (shared by everyone on the PC).</summary>
public enum SettingsCategory { Appearance, Playback, AudioAndSubtitles, Shortcuts, Home, SideRail, Accounts, Player, NetworkAndStorage, About }

/// <summary>One entry in the category list.</summary>
public sealed partial class SettingsCategoryItem(SettingsCategory category, string label, string? heading, bool isPersonal)
    : ObservableObject
{
    public SettingsCategory Category { get; } = category;
    public string Label { get; } = label;

    /// <summary>The group's heading, shown above the group's first category; null on the others.</summary>
    public string? Heading { get; } = heading;

    /// <summary>A personal category (the profile's own settings) rather than an application one.</summary>
    public bool IsPersonal { get; } = isPersonal;

    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>One of the profile's signed-out accounts in Settings, with Sign in (login prefilled with it) and Remove
/// (forget it for good, after asking).</summary>
public sealed partial class SignedOutAccountRowViewModel : ObservableObject
{
    private readonly AccountEntry _entry;
    private readonly IAccounts _accounts;

    internal SignedOutAccountRowViewModel(AccountEntry entry, IAccounts accounts)
    {
        _entry = entry;
        _accounts = accounts;
        IsBusy = accounts.RemovingId == entry.Id;
    }

    public string ServerName => _entry.ServerName;
    public string UserName => $"Not signed in as {_entry.UserName}";
    public string ServerAddress => _entry.ServerAddress;

    /// <summary>This row's account is being removed.</summary>
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    private bool CanAct => !_accounts.IsBusy;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void SignIn() => _accounts.SignIn(_entry.Id);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task RemoveAsync()
    {
        var confirmed = await _accounts.ConfirmAsync($"Remove {_entry.ServerName}?",
            "Matinee forgets this account and your choices for it (track picks, library sort and filter). Signing in again starts fresh.",
            "Remove");
        if (confirmed) await _accounts.RemoveAsync(_entry.Id);
    }

    internal void Refresh()
    {
        IsBusy = _accounts.RemovingId == _entry.Id;
        SignInCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>What Settings remembers between visits while the app runs: the category last open. Not saved to disk.</summary>
public sealed class SettingsMemory
{
    public SettingsCategory Category { get; set; } = SettingsCategory.Appearance;
}

/// <summary>One signed-in account in Settings, with its own Sign out button. Signing out asks first.</summary>
public sealed partial class AccountRowViewModel : ObservableObject
{
    private readonly AccountEntry _entry;
    private readonly IAccounts _accounts;

    internal AccountRowViewModel(AccountEntry entry, IAccounts accounts)
    {
        _entry = entry;
        _accounts = accounts;
        IsBusy = accounts.SigningOutId == entry.Id;
    }

    public string ServerName => _entry.ServerName;
    public string UserName => $"Signed in as {_entry.UserName}";
    public string ServerAddress => _entry.ServerAddress;

    /// <summary>This row's account is being signed out.</summary>
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    private bool CanAct => !_accounts.IsBusy;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task SignOutAsync()
    {
        var confirmed = await _accounts.ConfirmAsync($"Sign out of {_entry.ServerName}?",
            $"You'll need your password to sign in as {_entry.UserName} again.", "Sign out");
        if (confirmed) await _accounts.SignOutAsync(_entry.Id);
    }

    internal void Refresh()
    {
        IsBusy = _accounts.SigningOutId == _entry.Id;
        SignOutCommand.NotifyCanExecuteChanged();
    }
}
