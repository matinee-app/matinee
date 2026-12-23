using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Matinee.App.Features.Player;
using Matinee.App.Features.Login;
using Matinee.App.Features.Profiles;
using Matinee.App.Features.Shell;
using Matinee.App.Images;
using Matinee.App.Navigation;
using Matinee.App.Platform.Windows;
using Matinee.App.Playback;
using Matinee.App.Shortcuts;
using Matinee.Core;
using Matinee.Core.Account;
using Matinee.Core.Playback;
using Matinee.Core.Trickplay;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Jellyfin;
using Matinee.Mpv;
using Matinee.App.Diagnostics;
using Matinee.App.Updates;

namespace Matinee.App;

/// <summary>What differs between the real app and tests: where data lives, the secret store, the HTTP stack, time, the
/// keyboard layout's key names.</summary>
public sealed record AppEnvironment(
    string DataDirectory,
    ISecretStore Secrets,
    HttpMessageHandler ApiHandler,
    HttpMessageHandler ImageHandler,
    TimeProvider Time,
    Func<Action<string, Exception>, UpdateService?>? CreateUpdates = null,
    IKeyNames? KeyNames = null,
    ICrashEvents? CrashEvents = null)
{
    /// <summary>Set to a folder, Matinee keeps everything there (sign-in, settings, caches, logs) instead of
    /// %LOCALAPPDATA%\Matinee: a throwaway instance next to the real one, such as the screenshot lab's.</summary>
    public const string DataDirectoryVariable = "MATINEE_DATA_DIR";

    public static AppEnvironment ForCurrentUser()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Matinee runs on Windows.");
        var data = DataDirectoryOfCurrentUser();
        return new AppEnvironment(data, new DpapiSecretStore(data), CreateHandler(), CreateHandler(), TimeProvider.System,
            log => UpdateServiceFactory.CreateForCurrentUser(data, TimeProvider.System, log), new WindowsKeyNames(), new WindowsCrashEvents());
    }

    internal static string DataDirectoryOfCurrentUser() =>
        ResolveDataDirectory(Environment.GetEnvironmentVariable(DataDirectoryVariable),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>The <see cref="DataDirectoryVariable"/> folder made full when it's set (blank counts as unset), else
    /// Matinee's folder in <paramref name="localAppData"/>.</summary>
    internal static string ResolveDataDirectory(string? overrideValue, string localAppData) =>
        string.IsNullOrWhiteSpace(overrideValue) ? Path.Combine(localAppData, "Matinee") : Path.GetFullPath(overrideValue);

    private static SocketsHttpHandler CreateHandler() => new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    };
}

/// <summary>Who is signed in, where: the server account, its session, the server over it with the account's client
/// info, and the account's own stores. Always set and cleared as one, so nothing signed-in can be half there.
/// A class, not a record: a <c>with</c> would copy <see cref="Images"/> and keep the old account's cache key.</summary>
public sealed class SignedIn(ServerAccount account, JellyfinSession session, JellyfinServer server, JellyfinClientInfo client,
    TrackMemoryStore trackMemory, GridStateStore grids, RecentSearchStore recentSearches, HomeLayoutStore homeLayout,
    RailLayoutStore railLayout)
{
    public ServerAccount Account { get; } = account;
    public JellyfinSession Session { get; } = session;
    public JellyfinServer Server { get; } = server;
    public JellyfinClientInfo Client { get; } = client;
    public TrackMemoryStore TrackMemory { get; } = trackMemory;
    public GridStateStore Grids { get; } = grids;
    public RecentSearchStore RecentSearches { get; } = recentSearches;
    public HomeLayoutStore HomeLayout { get; } = homeLayout;
    public RailLayoutStore RailLayout { get; } = railLayout;

    /// <summary>The images' server and cache key, made once per session (the key is a hash).</summary>
    public ImageSource Images { get; } = new(server, account.CacheKey);
}

/// <summary>
/// The composition root: every service is created here by hand (no container, no reflection) so cold start stays
/// cheap. Startup reads a few small local files and never touches the network before the first frame.
/// </summary>
public sealed class AppServices
{
    private AppServices(AppEnvironment env)
    {
        Shortcuts = new ShortcutService(env.KeyNames);
        Environment = env;
        Log = new ErrorLog(ErrorLog.DirectoryIn(env.DataDirectory), env.Time, mask: LogMask.ForCurrentUser());
        Profiles = new ProfileStore(env.DataDirectory);
        _sharedSettings = new SettingsStore(env.DataDirectory);
        Previews = new Playback.PreviewDiskCache(Path.Combine(env.DataDirectory, "trickplay"));
        UiState = new UiStateStore(env.DataDirectory);
        Secrets = env.Secrets;
        Api = new HttpClient(env.ApiHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
        Images = new HttpClient(env.ImageHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
        Root = new RootViewModel(CreateLogin, CreateShell, env.Time, CreateProfiles)
        {
            Shortcuts = Shortcuts,
            IsFullscreen = UiState.Load().IsFullscreen,
        };
        Root.PropertyChanged += (_, e) => // at once: a TV's PC may just be switched off
        {
            if (e.PropertyName == nameof(RootViewModel.IsFullscreen)) UiState.SaveFullscreen(Root.IsFullscreen);
        };
        _accounts = new AppAccounts(this);
        Avatars = new AvatarStore(Profiles, (area, e) => Log.Write(area, e));
        _profiles = new AppProfiles(this);
        Guard = new SessionGuard(() => { }, Secrets, signInId: "");
        Guard.Retire(); // nobody has signed in yet: nothing to guard
        Launcher = new PlayerLauncher(Root, CreatePlayer);
        Crashes = new CrashWatch(ErrorLog.DirectoryIn(env.DataDirectory), System.Environment.ProcessPath ?? "",
            System.Environment.ProcessId, AppInfo.Version, env.CrashEvents, env.Time, Log.Mask);
        Help = new HelpDesk(() => Account?.ServerVersion, CreateReport, () => ReportPicker, uri => OpenUrl(uri),
            Root.ShowNotice, LogError, env.Time);
        ImageLoader = new ImageLoader(() => _signedIn?.Images, new DiskImageCache(Path.Combine(env.DataDirectory, "images"), Images),
            new DisplayTrackedCache<string, Bitmap>(48L * 1024 * 1024, b => (long)b.PixelSize.Width * b.PixelSize.Height * 4));
        Updates = env.CreateUpdates?.Invoke(Log.Write);
        if (Updates is not null)
        {
            // Created here (on the UI thread, which the banner captures); the first check only starts in StartUpdates.
            Func<bool> isMetered = OperatingSystem.IsWindows() ? MeteredConnection.IsMetered : () => false;
            Root.Update = new UpdateBannerViewModel(Updates, isMetered, Platform.Windows.BrowserLink.Open,
                e => Log.Write("update", e));
        }
    }

    public Platform.IKeepAwake? KeepAwake { get; } = OperatingSystem.IsWindows() ? new Platform.Windows.WindowsKeepAwake() : null;

    /// <summary>The system's media controls (media flyout, media keys, taskbar buttons), set by the app once the main
    /// window exists; null in tests. Each player started afterwards drives them.</summary>
    public Platform.IMediaControls? MediaControls { get; set; }

    /// <summary>Starts or stops reading gamepads, set by the app once the main window exists; null in tests.</summary>
    public Action<bool>? UseGamepad { get; set; }

    /// <summary>What is printed on the gamepad in use.</summary>
    public Gamepads.PadNamesInUse PadNames { get; } = new();

    /// <summary>The system's picture picker for the profile editor, set by the app once the main window exists; null in
    /// tests.</summary>
    public IPictureFilePicker? FilePicker { get; set; }

    /// <summary>Profile pictures on disk.</summary>
    internal AvatarStore Avatars { get; }

    /// <summary>Null where updating isn't supported (not Windows) and in tests that don't pass one.</summary>
    public UpdateService? Updates { get; }

    /// <summary>Starts the update schedule (first check 10 s later) unless automatic checks are off. Called once the
    /// window is up, never before the first frame.</summary>
    public void StartUpdates() => Updates?.Start(Updates.AutomaticChecks(Settings.Load().AutomaticUpdateChecks));

    /// <summary>
    /// The app is exiting. On a plain close the update downloaded this run is installed, unseen
    /// (<see cref="UpdateService.InstallOnClose"/> decides whether it can be); never while Windows is shutting down or
    /// signing out, nor when setup itself asked Matinee to close.
    /// </summary>
    public void OnExit(bool sessionEnding, bool closingForSetup)
    {
        Settings.FlushAsync(CancellationToken.None).Wait(FlushTimeout); // a save under way gets a moment to land before the process ends
        _signedIn?.Grids.Flush(FlushTimeout);
        _signedIn?.RecentSearches.Flush(FlushTimeout);
        _signedIn?.HomeLayout.Flush(FlushTimeout);
        _signedIn?.RailLayout.Flush(FlushTimeout);
        Log.Write("app", $"Closed ({(closingForSetup ? "by setup" : sessionEnding ? "Windows is ending the session" : "normally")}).");
        if (!sessionEnding && !closingForSetup) Updates?.InstallOnClose();
    }

    public ImageLoader ImageLoader { get; }

    /// <summary>Unexpected errors, playback failures and mpv's warnings (local, redacted, capped).</summary>
    public ErrorLog Log { get; }

    public AppEnvironment Environment { get; }
    public RootViewModel Root { get; }
    /// <summary>The only <see cref="ProfileStore"/> over the data directory: its writes are gated per instance.</summary>
    public ProfileStore Profiles { get; }
    private readonly SettingsStore _sharedSettings;
    private (string Id, SettingsStore Store)? _profileSettings;

    /// <summary>The settings of the profile in use: its personal settings over the shared ones (see
    /// <see cref="SettingsStore.ForProfile"/>). Unbound (the shared file alone) while no profile is in use. Whatever holds
    /// a store keeps that profile's: a player's volume save after a switch lands in the profile the video started in.</summary>
    public SettingsStore Settings
    {
        get
        {
            if (_profileId is not { } id) return _sharedSettings;
            if (_profileSettings is { } bound && bound.Id == id) return bound.Store;
            var store = _sharedSettings.ForProfile(Profiles.ProfileDirectory(id),
                // The profile in use exists, even before a first sign-in's profile reaches profiles.json (or if that write
                // failed); one no longer in use exists only while profiles.json lists it, so a removed profile's folder
                // is never recreated by a late save.
                () => _profileId == id || Profiles.Load().Profiles.Any(p => p.Id == id));
            _profileSettings = (id, store);
            return store;
        }
    }

    /// <summary>The window's placement and fullscreen (grid choices are per account, in <see cref="SignedIn.Grids"/>).</summary>
    public UiStateStore UiState { get; }
    public ISecretStore Secrets { get; }
    public HttpClient Api { get; }
    public HttpClient Images { get; }

    /// <summary>The current session's guard (a new one per session); a retired one while nobody has signed in.</summary>
    public SessionGuard Guard { get; private set; }
    public IPlaybackLauncher Launcher { get; }
    public TimeProvider Time => Environment.Time;

    /// <summary>Whether setup installed this copy; null when nobody has looked (tests).</summary>
    public bool? IsInstalled { get; set; }

    /// <summary>The system's Save as dialog, set by the app once the main window exists; null in tests.</summary>
    public IReportFilePicker? ReportPicker { get; set; }

    /// <summary>Opens a link in the browser; tests put their own here.</summary>
    internal Func<Uri, bool> OpenUrl { get; set; } = Platform.Windows.BrowserLink.Open;

    /// <summary>Crashes of this copy, the last one kept for a report.</summary>
    internal CrashWatch Crashes { get; }

    /// <summary>The Help card's links and report.</summary>
    public HelpDesk Help { get; }

    private ProblemReport CreateReport() => new(
        new ReportFacts(AppInfo.Version, IsInstalled switch { true => "installed", false => "portable", null => null },
            AppInfo.Windows(), AppInfo.Runtime, OperatingSystem.IsWindows() ? Platform.Windows.GraphicsCards.Names() : null,
            Account?.ServerVersion),
        Crashes.Latest, Log);

    private SignedIn? _signedIn;

    /// <summary>Null while signed out.</summary>
    internal SignedIn? SignedInState => _signedIn;

    private Task? _signingIn;

    private bool _refreshServers; // not before the first frame, and not in a test that doesn't ask for it
    private Task? _refreshing;

    /// <summary>Test hook: the last switch's <see cref="RefreshServerAsync"/>, if any.</summary>
    internal Task ServerRefreshed() => _refreshing ?? Task.CompletedTask;

    /// <summary>Test hook: the last sign-in's save, if any (it finishes after the shell opens).</summary>
    internal Task SignInSettled() => _signingIn ?? Task.CompletedTask;

    /// <summary>The signed-in server; null while signed out.</summary>
    public JellyfinServer? Server => _signedIn?.Server;

    public JellyfinSession? Session => _signedIn?.Session;

    public ServerAccount? Account => _signedIn?.Account;

    public static AppServices Create(AppEnvironment env)
    {
        var services = new AppServices(env);
        services.Start();
        Diagnostics.StartupTrace.Mark("services");
        return services;
    }

    /// <summary>Migrates the single-account files if this is the first start since profiles, then opens the shell for
    /// the last profile's last account when its token is there, else for its most recently used account with a token,
    /// else login. Only local files are read.</summary>
    private void Start()
    {
        LegacyMigration.RunIfNeeded(Environment.DataDirectory, Profiles, Secrets, e => Log.Write("profiles", e));
        var snapshot = Profiles.Load();
        foreach (var account in snapshot.Profiles.SelectMany(p => p.Accounts)) Log.Mask.AddServer(account.ServerUri);
        if (snapshot.Profiles.Count >= 2)
        {
            // Who's watching? No profile is in use until one is picked (so none reads as "in use" in manage mode); the
            // picker's focus starts on the last used one (IProfiles.LastUsedId).
            _accounts.Refresh();
            _profiles.Refresh();
            Root.ShowProfiles(new ProfilesRequest(Manage: false, Back: null));
            return;
        }
        UseProfile(snapshot.CurrentProfile?.Id);
        var last = snapshot.Current?.Account;
        var start = last is not null && ReadTokenOf(last) is { } token
            ? new StoredSignIn(last, token)
            : MostRecentSignedIn(snapshot.CurrentProfile, except: last?.Id); // the last one was just tried: not twice
        if (start is not null) OpenSession(start.Account, start.Token);
        else
        {
            Root.ShowLogin(new LoginRequest(null, last));
            _accounts.Refresh();
            _profiles.Refresh();
        }
    }

    // The profile in use: set at start-up from the last profile, changed only by a switch (or the first sign-in). Held
    // here rather than read from profiles.json each time, so a failed write of lastProfileId can't send a later sign-in
    // or listing to another profile.
    private string? _profileId;

    /// <summary>The theme of the profile in use.</summary>
    public Theming.ThemeService Theme { get; } = new();

    /// <summary>The shortcuts of the profile in use.</summary>
    public ShortcutService Shortcuts { get; }

    private void UseProfile(string? id)
    {
        _profileId = id;
        var settings = id is null ? null : Settings.Load();
        Shortcuts.Use(settings is null ? ShortcutSet.Default : ShortcutSet.From(settings.Shortcuts));
        Theme.Use(settings?.Theme ?? AppTheme.System);
    }

    /// <summary>The profile in use as <paramref name="snapshot"/> has it; null when there's none.</summary>
    private Profile? CurrentProfileIn(ProfileSnapshot snapshot) =>
        _profileId is null ? null : snapshot.Profiles.FirstOrDefault(p => p.Id == _profileId);

    internal string? CurrentProfileId => _profileId;

    /// <summary>The picker in place of a login with nowhere else to go; null with a single profile.</summary>
    private Action? SwitchProfileFrom(ProfileSnapshot snapshot) =>
        snapshot.Profiles.Count >= 2 ? () => Root.ShowProfiles(new ProfilesRequest(Manage: false, Back: null)) : null;

    /// <summary>An account and the token stored for it.</summary>
    private sealed record StoredSignIn(ServerAccount Account, string Token);

    /// <summary>The account's stored token; null when there is none, or when it can't be read right now (a locked or
    /// unreadable file counts as signed out, and is logged).</summary>
    private string? ReadTokenOf(ServerAccount account)
    {
        try
        {
            return Secrets.ReadToken(account.SignInId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Log.Write("profiles", e);
            return null;
        }
    }

    /// <summary>The profile's most recently used account with a token, other than <paramref name="except"/>.</summary>
    private StoredSignIn? MostRecentSignedIn(Profile? profile, string? except)
    {
        foreach (var account in profile?.ByRecency() ?? [])
            if (account.Id != except && ReadTokenOf(account) is { } token) return new StoredSignIn(account, token);
        return null;
    }

    /// <summary>Starts a session from a stored token and shows its shell: start-up and every switch.</summary>
    private void OpenSession(ServerAccount account, string token)
    {
        UseSession(account, new JellyfinSession(account.ServerUri, account.UserId, token, account.UserName));
        _accounts.Refresh(); // before the shell is built, so its server button shows this account from the start
        _profiles.Refresh();
        Root.ShowShell();
    }

    /// <summary>The one place a session starts. Ends the one before it (<see cref="EndSession"/>), then signs
    /// <paramref name="account"/> in for this run: its client info (its own device id), the server, its stores in its
    /// folder, and a new guard.</summary>
    private void UseSession(ServerAccount account, JellyfinSession session)
    {
        EndSession();
        Log.Mask.AddServer(account.ServerUri);
        var client = ClientFor(account.DeviceId);
        var folder = Profiles.AccountDirectory(account.Id);
        _signedIn = new SignedIn(account, session, new JellyfinServer(Api, session, client), client,
            new TrackMemoryStore(folder), new GridStateStore(folder), new RecentSearchStore(folder),
            new HomeLayoutStore(folder), new RailLayoutStore(folder));
        _signedIn.RecentSearches.PreloadAsync().Forget(); // off the UI thread, long before the search page asks for it
        // A 401 can surface on a pool thread (a page fetch resumed there); the expiry runs on the UI thread, like every
        // other change of session, so it can't race a switch or the UI's reads of the session.
        Guard = new SessionGuard(() => _ui.Run(() => SessionExpiredAsync(session).Forget()), Secrets, account.SignInId);
    }

    /// <summary>How long exit and a change of session wait for each store's queued writes. Tests set it, so that none
    /// depends on how fast a write is.</summary>
    internal TimeSpan FlushTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Ends the current session, if any: its guard is retired (its late 401s do nothing) and its queued grid
    /// choice gets a moment to land before its stores are dropped.</summary>
    private void EndSession()
    {
        Guard.Retire();
        _signedIn?.Grids.Flush(FlushTimeout);
        _signedIn?.RecentSearches.Flush(FlushTimeout);
        _signedIn?.HomeLayout.Flush(FlushTimeout);
        _signedIn?.RailLayout.Flush(FlushTimeout);
        _signedIn = null;
    }

    // One change of session at a time: a switch, a sign-in's save, a sign-out or an expiry. One that arrives while
    // another runs waits for it, then checks again against the session now current.
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    // Where AppServices was created: the UI thread in the app (none in plain unit tests, where work runs inline).
    private readonly Matinee.Core.Threading.UiContext _ui = Matinee.Core.Threading.UiContext.Capture();
    private readonly AppAccounts _accounts;
    private readonly AppProfiles _profiles;

    /// <summary>The profiles and the changes between them (the picker and the rail's profile button).</summary>
    public IProfiles ProfileService => _profiles;

    /// <summary>The signed-in accounts and the changes between them (the shell's server button and Settings).</summary>
    public IAccounts Accounts => _accounts;

    private async Task GatedAsync(Func<Task> change)
    {
        await _sessionGate.WaitAsync();
        _accounts.SetBusy(true);
        _profiles.SetBusy(true);
        try
        {
            await change();
        }
        finally
        {
            _accounts.SetBusy(false);
            _profiles.SetBusy(false);
            _accounts.Refresh();
            _profiles.Refresh();
            _sessionGate.Release();
        }
    }

    /// <summary>The current profile's accounts, in file order: those with a token, the current one marked, and those
    /// without (signed out, or whose token can't be read). The current account is always signed in (its session holds its
    /// token), listed at the end when it's kept in memory only. Each token is read once.</summary>
    internal (IReadOnlyList<AccountEntry> SignedIn, IReadOnlyList<AccountEntry> NotSignedIn) ListAccounts()
    {
        var current = _signedIn?.Account;
        var accounts = CurrentProfileIn(Profiles.Load())?.Accounts ?? [];
        var signedIn = new List<AccountEntry>();
        var notSignedIn = new List<AccountEntry>();
        foreach (var account in accounts)
        {
            if (account.Id == current?.Id) signedIn.Add(EntryFor(current, isCurrent: true));
            else if (ReadTokenOf(account) is not null) signedIn.Add(EntryFor(account, isCurrent: false));
            else notSignedIn.Add(EntryFor(account, isCurrent: false));
        }
        if (current is not null && !accounts.Any(a => a.Id == current.Id)) signedIn.Add(EntryFor(current, isCurrent: true));
        return (signedIn, notSignedIn);
    }

    internal AccountEntry? CurrentEntry => _signedIn?.Account is { } account ? EntryFor(account, isCurrent: true) : null;

    private static AccountEntry EntryFor(ServerAccount account, bool isCurrent) =>
        new(account.Id, account.ServerName, account.UserName, account.ServerUri.ToString(), isCurrent);

    /// <summary>Switches to the account (nothing for the current one). When its token is gone, it's the session-expired
    /// login for it.</summary>
    internal Task SwitchToAsync(string accountId) => GatedAsync(async () =>
    {
        if (_signedIn?.Account.Id == accountId) return;
        if (CurrentProfileIn(Profiles.Load())?.Accounts.FirstOrDefault(a => a.Id == accountId) is not { } account) return;
        if (ReadTokenOf(account) is { } token) await OpenAndRememberAsync(account, token);
        else ShowExpired(account);
    });

    /// <summary><see cref="OpenSession"/>, then the account is the one the next start opens on.</summary>
    private async Task OpenAndRememberAsync(ServerAccount account, string token)
    {
        OpenSession(account, token);
        if (_refreshServers) (_refreshing = RefreshServerAsync()).Forget();
        try
        {
            await Profiles.MarkUsedAsync(account.Id, Time.GetUtcNow(), CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e); // switched for this run; the next start opens on the previous account
        }
    }

    /// <summary>Login over the kept shell, empty, with Cancel back to it.</summary>
    internal void AddServer() => Root.ShowLoginOverShell(new LoginRequest(null, null, Root.RestoreShell));

    /// <summary>Login over the kept shell, prefilled with one of the current profile's accounts, with Cancel back to the
    /// shell; nothing for an account the profile doesn't have. Signing in matches the kept account, so its choices come
    /// back.</summary>
    internal void SignInAgain(string accountId)
    {
        if (CurrentProfileIn(Profiles.Load())?.Accounts.FirstOrDefault(a => a.Id == accountId) is not { } account) return;
        Root.ShowLoginOverShell(new LoginRequest(null, account, Root.RestoreShell));
    }

    /// <summary>The guard of <paramref name="session"/> saw a 401 (and deleted its token). Once any change running now
    /// is done, the session-expired login shows, unless that session has already ended.</summary>
    private Task SessionExpiredAsync(JellyfinSession session) => GatedAsync(() =>
    {
        if (_signedIn is { } signedIn && ReferenceEquals(signedIn.Session, session)) ShowExpired(signedIn.Account);
        return Task.CompletedTask;
    });

    /// <summary>Ends the session and shows login for <paramref name="account"/> with the expiry message; its Cancel
    /// switches to the most recently used other account still signed in, and there's none when there's no such account.</summary>
    private void ShowExpired(ServerAccount account)
    {
        EndSession();
        var snapshot = Profiles.Load();
        Action? cancel = MostRecentSignedIn(CurrentProfileIn(snapshot), except: account.Id) is { } next
            ? () => SwitchToAsync(next.Account.Id).Forget()
            : null;
        Root.ShowLogin(new LoginRequest(SessionGuard.ExpiredMessage, account, cancel, cancel is null ? SwitchProfileFrom(snapshot) : null));
    }

    private static JellyfinClientInfo ClientFor(string deviceId) =>
        new(System.Environment.MachineName, deviceId, AppVersion);

    private static string AppVersion => AppInfo.Version ?? "0.0.0";

    /// <summary>Login, prefilled with the current account's address. Every attempt on this screen sends the device id
    /// <see cref="LoginDevice"/> picks for its address and user, and the account keeps the id that was sent.</summary>
    private ObservableObject CreateLogin(LoginRequest request)
    {
        var prefilled = request.Prefill;
        var profileId = _profileId; // the sign-in goes to the profile this login was shown for
        var device = new LoginDevice(prefilled, CurrentProfileIn(Profiles.Load())?.Accounts ?? []);
        // The probe is unauthenticated: any id will do.
        var probe = new ServerProbe(Api, ClientFor(device.DeviceIdFor(prefilled?.ServerUri ?? AnyServer, null)));
        var login = new LoginViewModel(probe, (uri, userName) =>
            {
                Log.Mask.AddServer(uri); // before anything about it can be logged
                var deviceId = device.DeviceIdFor(uri, userName);
                return new LoginAttempt(new JellyfinAuthenticator(Api, ClientFor(deviceId)), deviceId);
            }, Time, request) { LogError = LogError };
        login.SignedIn += (session, server, deviceId) =>
        {
            // Cancelled while the sign-in was in flight: the screen it was for is gone.
            if (!ReferenceEquals(Root.Current, login)) return;
            (_signingIn = GatedAsync(() => SignedInAsync(session, server, deviceId, profileId))).Forget();
        };
        return login;
    }

    private static readonly Uri AnyServer = new("http://localhost/");

    /// <summary>
    /// Saves the sign-in to skip login next time, and opens the shell: the account it matches in the current profile
    /// (else a new one), its token, then <c>profiles.json</c>. If <c>profiles.json</c> can't be read right now, the
    /// session works for this run on an account kept in memory only, and the next start asks to sign in again. A
    /// migration that failed at startup is tried first, so signing in as the migrated user reuses its account and folder;
    /// if it fails again, the sign-in is kept in memory only too, rather than committing a <c>profiles.json</c> that would
    /// stop the migration for good.
    /// </summary>
    /// <param name="deviceId">The id the attempt sent, so the account stores the device its token was issued to.</param>
    /// <param name="profileId">The profile the login was shown for; null before there is any profile.</param>
    private async Task SignedInAsync(JellyfinSession session, PublicServerInfo server, string deviceId, string? profileId)
    {
        var candidate = new SignInCandidate(ServerTypes.Jellyfin, server.ServerId, server.ServerName, server.ServerUri,
            session.UserId, session.UserName ?? "", deviceId, server.Version.ToString());
        var migrationFailed = false;
        LegacyMigration.RunIfNeeded(Environment.DataDirectory, Profiles, Secrets, e =>
        {
            migrationFailed = true;
            Log.Write("profiles", e);
        });
        SignInPlan? plan;
        try
        {
            plan = migrationFailed ? null : Profiles.ResolveSignIn(candidate, profileId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e);
            plan = null;
        }
        var account = plan?.Account ?? new ServerAccount(StorageIds.New(), candidate.ServerType, candidate.ServerId,
            candidate.ServerName, candidate.ServerUri, candidate.UserId, candidate.UserName, StorageIds.New(), candidate.DeviceId, candidate.ServerVersion);
        if (plan is not null)
        {
            try
            {
                Secrets.WriteToken(account.SignInId, session.AccessToken);
            }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e);
                // Signed in for this run; the next start asks to sign in again.
            }
        }
        UseSession(account, session);
        if (plan is not null) UseProfile(plan.ProfileId);
        _accounts.Refresh();
        _profiles.Refresh();
        Root.ShowShell();
        if (plan is null) return;
        try
        {
            await Profiles.CommitSignInAsync(plan, Time.GetUtcNow(), CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e);
            // The session works for this run; next start just asks to sign in again.
        }
    }

    /// <summary>
    /// Asks the current account's server for its id and version (one request), and when the same session is still the
    /// current one, saves what is new: the version, for a problem report, and the id a migrated account doesn't have
    /// yet, which moves the session's cache keys over to it. A known id is never replaced. Once this has been called,
    /// every switch of account asks too. Every failure is logged and swallowed: what was known stays until the next start.
    /// </summary>
    public async Task RefreshServerAsync()
    {
        _refreshServers = true;
        if (_signedIn is not { } signedIn) return;
        try
        {
            var known = signedIn.Account;
            var (id, version) = await new ServerProbe(Api, signedIn.Client).GetServerIdentityAsync(known.ServerUri, CancellationToken.None);
            id = known.ServerId ?? id;
            version ??= known.ServerVersion;
            if ((id == known.ServerId && version == known.ServerVersion) || !ReferenceEquals(_signedIn, signedIn)) return;
            await Profiles.SetServerIdentityAsync(known.Id, id, version, CancellationToken.None);
            if (!ReferenceEquals(_signedIn, signedIn)) return;
            _signedIn = new SignedIn(known with { ServerId = id, ServerVersion = version }, signedIn.Session, signedIn.Server, signedIn.Client,
                signedIn.TrackMemory, signedIn.Grids, signedIn.RecentSearches, signedIn.HomeLayout,
                signedIn.RailLayout);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Write("profiles", e);
        }
    }

    /// <summary>mpv target-colorspace-hint. auto passed the plan 3 HDR10 re-check (see the spike verdict).</summary>
    private const string ColorspaceHint = "auto";

    /// <summary>A player for one request: the session runs over the signed-in server, the series' track memory and the
    /// settings; the view supplies the video window mpv draws into.</summary>
    private PlayerViewModel CreatePlayer(PlayRequest request)
    {
        var signedIn = _signedIn ?? throw new InvalidOperationException("Playback needs a signed-in session.");
        var server = signedIn.Server;
        var serverKey = signedIn.Images.CacheKey;
        var trackMemory = signedIn.TrackMemory;
        var settings = Settings; // the whole video stays with the profile it started in
        var planner = new PlaybackPlanner(server, trackMemory, () => settings.Load().DefaultTracks, () => settings.Load().Versions);
        var player = new PlayerViewModel(request,
            p => new PlaybackSession(p, server, planner, trackMemory, settings.Load, Time, logError: LogError),
            settings, Time, shortcuts: Shortcuts)
        {
            PlayerFactory = CreateMpvPlayer,
            KeepAwake = KeepAwake,
            LogError = LogError,
            TrickplayFactory = (r, p) => CreatePreviews(server, serverKey, r, p),
        };
        player.Failed += message => Log.Write("playback", message);
        if (MediaControls is { } controls)
            MediaControlsBridge.Attach(player, controls,
                (image, ct) => ImageLoader.GetBytesAsync(image, MediaControlsBridge.ArtworkWidth, ct));
        return player;
    }

    /// <summary>Preview frames are 320 px wide: sharp enough for the 240 px thumbnail at 125 %.</summary>
    private const int PreviewWidth = 320;

    private static readonly TimeSpan PreviewInterval = TimeSpan.FromSeconds(10);

    /// <summary>The preview slots for a video: the server tiles' own interval, or 10 s for frames Matinee makes.</summary>
    internal static PreviewSlots SlotsFor(PlaybackSource source) =>
        new(source.Duration, source.Trickplay?.Interval ?? PreviewInterval);

    /// <summary>The server's trickplay tiles when it has them (no hidden mpv, no disk, no background fill: only the
    /// hovered slot and its neighbours on the same sheet are fetched). Otherwise a hidden mpv makes the thumbnails,
    /// filled in from the start of playback and kept on disk within the storage setting.</summary>
    private Playback.TrickplayService? CreatePreviews(IMediaServer server, string serverKey, PlayRequest request, IPlayer player)
    {
        var source = request.Source;
        Playback.IFrameSource frames;
        if (source.Trickplay is { } manifest)
        {
            frames = new Playback.ServerTileFrameSource(server, source.ItemId, source.MediaSourceId, manifest);
        }
        else
        {
            // Created on the previews' loop; if libmpv can't start, that video's previews just turn off (and it's logged).
            frames = new Playback.GrabberFrameSource(() => MpvFrameGrabber.Create(line => Log.Write("mpv", line)),
                source.StreamUri, source.RequestHeaders, PreviewWidth);
        }
        // How many seconds the player's cache holds at this file's bitrate: nearly that much ahead means it's full.
        double? cacheSeconds = source.Bitrate is > 0 and var bitrate ? Settings.Load().CacheMiB * 8.0 * 1024 * 1024 / bitrate : null;
        var slots = SlotsFor(source);
        var store = source.Trickplay is null
            ? Previews.Open(new Playback.PreviewCacheKey(serverKey, source.ItemId, source.MediaSourceId, source.Duration, source.Bitrate),
                Settings.Load().PreviewStorageMiB * 1024L * 1024)
            : null;
        return new Playback.TrickplayService(frames, slots, player, action => Dispatcher.UIThread.Post(action), store,
            cacheFull: state => cacheSeconds is { } seconds && state.BufferedAhead?.TotalSeconds >= 0.9 * seconds,
            log: e => Log.Write("trickplay", e),
            fill: source.Trickplay is null,
            neighbour: source.Trickplay is { } tiles ? SameSheet(tiles, slots) : null);
    }

    /// <summary>
    /// The server's tiles: a hover's neighbour is made only when it's on the hovered slot's sheet. The tile source keeps
    /// one sheet decoded (about 23 MB), so a neighbour on the next sheet would fetch and decode it, and the next hover
    /// the first one again.
    /// </summary>
    internal static Func<int, int, bool> SameSheet(TrickplayManifest tiles, PreviewSlots slots) =>
        (hovered, other) => tiles.SameSheet(slots.Middle(hovered), slots.Middle(other));

    private IPlayer CreateMpvPlayer(nint videoWindow)
    {
        var settings = Settings.Load();
        return MpvPlayer.Create(
            new ChildWindowSurface(videoWindow, ColorspaceHint),
            new PlayerOptions(settings.HardwareDecoding, settings.SubtitleScale, settings.CacheMiB,
                Log: line => Log.Write("mpv", line), SubtitleStyle: settings.SubtitleStyle),
            action => Dispatcher.UIThread.Post(action));
    }

    private ObservableObject CreateShell()
    {
        var signedIn = _signedIn ?? throw new InvalidOperationException("The shell needs a signed-in session.");
        var (account, server) = (signedIn.Account, signedIn.Server);
        var settings = Settings; // this shell's profile, for as long as the shell lives
        return new ShellViewModel(new ShellContext(
            server,
            account.ServerName,
            Guard,
            new PlaybackPlanner(server, signedIn.TrackMemory, () => settings.Load().DefaultTracks, () => settings.Load().Versions),
            Launcher,
            signedIn.TrackMemory,
            settings,
            Time,
            Root.ShowNotice,
            new Core.UserData.UserDataHub(server),
            new Core.Collections.CollectionIndex(server),
            signedIn.Grids,
            Accounts,
            Previews,
            Updates,
            uri => OpenUrl(uri),
            ProfileService,
            signedIn.RecentSearches,
            Root.PromptAsync,
            signedIn.HomeLayout,
            Root.ConfirmAsync,
            Root.ShowNotice,
            Shortcuts,
            signedIn.RailLayout,
            Theme,
            on => UseGamepad?.Invoke(on),
            PadNames,
            LogError,
            Help));
    }

    /// <summary>The seek-bar thumbnails Matinee makes, kept between plays (<c>trickplay\</c> in the data directory).</summary>
    public Playback.PreviewDiskCache Previews { get; }

    /// <summary>Last-resort handler for anything a command didn't catch: tell the user instead of crashing.</summary>
    public void HandleUnhandled(Exception error)
    {
        Log.Write("unhandled", error);
        Root.ShowNotice("Something went wrong.");
    }

    /// <summary>Tells the user once when this copy crashed since the last start. Called after the first frame; it reads
    /// Windows' event log, so in the background.</summary>
    internal async Task CheckForCrashAsync()
    {
        if (await Task.Run(Crashes.Check) is null) return;
        if (CanShow()) ShowCrashNotice();
        else Root.PropertyChanged += ShowLater;

        // A video isn't interrupted, and picking a profile would take the notice away.
        bool CanShow() => Root.Player is null && Root.Screen != RootScreen.Profiles;

        void ShowLater(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is not (nameof(RootViewModel.Player) or nameof(RootViewModel.Screen)) || !CanShow()) return;
            Root.PropertyChanged -= ShowLater;
            ShowCrashNotice();
        }
    }

    /// <summary>Its button opens Settings › About, for a report to attach; without a shell there are no Settings, so the
    /// bug form itself.</summary>
    private void ShowCrashNotice() => Root.ShowNotice("Matinee closed unexpectedly last time.", "Report", () =>
    {
        if (Root.Current is ShellViewModel shell) shell.ShowSettings(Features.Settings.SettingsCategory.About);
        else Help.ReportProblem();
    });

    /// <summary>A failure the app deals with, for the log; expected ones (<see cref="ServerErrors.IsExpected"/>) are left out.</summary>
    private void LogError(string area, Exception error)
    {
        if (!ServerErrors.IsExpected(error)) Log.Write(area, error);
    }

    /// <summary>Signs the current account out (<see cref="IAccounts.SignOutAsync"/>); nothing happens while signed out.</summary>
    public Task SignOutAsync() => _signedIn is { } signedIn ? SignOutAsync(signedIn.Account.Id) : Task.CompletedTask;

    private static readonly TimeSpan RevokeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Revokes the account's token on its server (best effort, at most a few seconds; skipped when there's no
    /// token) and forgets it locally. Works offline. The account, its folder and its device id are kept, so login offers
    /// the same server and signing back in as the same user keeps their choices. Signing out of the current account
    /// ends its session and switches to the most recently used other account still signed in, else shows login
    /// prefilled with this one; any other account's sign-out leaves the session alone.</summary>
    internal Task SignOutAsync(string accountId) => GatedAsync(async () =>
    {
        var current = _signedIn;
        var isCurrent = current?.Account.Id == accountId;
        var account = isCurrent
            ? current!.Account
            : CurrentProfileIn(Profiles.Load())?.Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null) return;
        _accounts.SetSigningOut(accountId);
        try
        {
            var session = isCurrent
                ? current!.Session
                : ReadTokenOf(account) is { } token
                    ? new JellyfinSession(account.ServerUri, account.UserId, token, account.UserName)
                    : null;
            if (session is not null) await RevokeAsync(account, session);
            try
            {
                Secrets.DeleteToken(account.SignInId);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e);
                // Signed out for this run regardless; a leftover file is tried again next sign-out.
            }
            if (!isCurrent) return;
            EndSession();
            var snapshot = Profiles.Load();
            if (MostRecentSignedIn(CurrentProfileIn(snapshot), except: account.Id) is { } next)
                await OpenAndRememberAsync(next.Account, next.Token);
            else
                Root.ShowLogin(new LoginRequest(null, account, SwitchProfile: SwitchProfileFrom(snapshot)));
        }
        finally
        {
            _accounts.SetSigningOut(null);
        }
    });

    private const string RemoveFailedNotice = "Couldn't remove the account. Try again.";

    /// <summary>Forgets one of the current profile's signed-out accounts for good: it leaves the profile, and a leftover
    /// token and its folder are deleted. A signed-in account (the current one, or any whose token can be read) is never
    /// removed. When <c>profiles.json</c> can't be written nothing is removed and a notice says so.</summary>
    internal Task RemoveAccountAsync(string accountId) => GatedAsync(async () =>
    {
        if (_signedIn?.Account.Id == accountId || _profileId is not { } profileId) return;
        ServerAccount? account;
        try
        {
            // Strict: a profiles.json that can't be read right now must not look like an account already gone.
            account = CurrentProfileIn(Profiles.LoadStrict())?.Accounts.FirstOrDefault(a => a.Id == accountId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e);
            Root.ShowNotice(RemoveFailedNotice);
            return;
        }
        if (account is null || ReadTokenOf(account) is not null) return;
        _accounts.SetRemoving(accountId);
        try
        {
            ServerAccount? removed;
            try
            {
                removed = await Profiles.RemoveAccountAsync(profileId, accountId, CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e);
                Root.ShowNotice(RemoveFailedNotice);
                return;
            }
            if (removed is null) return;
            try
            {
                Secrets.DeleteToken(account.SignInId); // one that can't be read is still deleted when it can be
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e);
            }
            try
            {
                var folder = Profiles.AccountDirectory(account.Id);
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e); // a leftover folder is harmless
            }
        }
        finally
        {
            _accounts.SetRemoving(null);
        }
    });

    // Profiles

    private ObservableObject CreateProfiles(ProfilesRequest request) => new ProfilePickerViewModel(ProfileService, request);

    /// <summary>Every profile in file order, the one in use marked; colours resolved to a palette key.</summary>
    /// <remarks>Also the last used profile (<c>lastProfileId</c>, else the first), from the same read.</remarks>
    internal (IReadOnlyList<ProfileEntry> All, string? LastUsedId) ListProfiles()
    {
        var snapshot = Profiles.Load();
        return ([.. snapshot.Profiles.Select(p =>
            new ProfileEntry(p.Id, p.Name, ProfilePalette.Resolve(p.Color).Key, p.Avatar, p.Id == _profileId))],
            snapshot.CurrentProfile?.Id);
    }

    /// <summary>The picker in manage mode over the shell, with Back to it.</summary>
    internal void ShowPicker() => Root.ShowProfilesOverShell(new ProfilesRequest(Manage: true, Back: Root.RestoreShell));

    /// <summary>Ends the session, makes the profile the one in use (and the one the next start remembers), and opens its
    /// most recently used signed-in account, else its login.</summary>
    internal Task SwitchProfileAsync(string profileId) => GatedAsync(async () =>
    {
        var snapshot = Profiles.Load();
        if (snapshot.Profiles.FirstOrDefault(p => p.Id == profileId) is not { } profile) return;
        EndSession();
        UseProfile(profileId);
        try
        {
            await Profiles.SetLastProfileAsync(profileId, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e); // in use for this run; the next start opens on the previous profile or the picker
        }
        if (MostRecentSignedIn(profile, except: null) is { } next)
        {
            await OpenAndRememberAsync(next.Account, next.Token);
            return;
        }
        var last = profile.Accounts.FirstOrDefault(a => a.Id == profile.LastAccountId)
            ?? (profile.Accounts.Count > 0 ? profile.Accounts[0] : null);
        Root.ShowLogin(new LoginRequest(null, last, SwitchProfile: SwitchProfileFrom(snapshot)));
    });

    private const string SaveFailedNotice = "Couldn't save the profile. Try again.";

    internal async Task<string> CreateProfileAsync(string name, string color, PictureChange picture)
    {
        var id = "";
        await GatedAsync(async () =>
        {
            try
            {
                id = await Profiles.CreateProfileAsync(name, color, CancellationToken.None);
                if (picture is PictureChange.Replace replace)
                    await Profiles.UpdateProfileAsync(id, name, color, Avatars.Save(id, replace.Png), CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e);
                Root.ShowNotice(SaveFailedNotice);
            }
        });
        return id;
    }

    /// <summary>Saves the name, colour and picture. A new picture is written before the profile points at it, and the
    /// old file is deleted only after.</summary>
    internal Task UpdateProfileAsync(string profileId, string name, string color, PictureChange picture) => GatedAsync(async () =>
    {
        if (Profiles.Load().Profiles.FirstOrDefault(p => p.Id == profileId) is not { } profile) return;
        try
        {
            var avatar = picture switch
            {
                PictureChange.Replace replace => Avatars.Save(profileId, replace.Png),
                PictureChange.Remove => null,
                _ => profile.Avatar,
            };
            // A colour key from a newer build shows as the fallback; saving that unchanged keeps the stored key.
            if (profile.Color is { } stored && ProfilePalette.Colors.All(c => c.Key != stored)
                && color == ProfilePalette.Resolve(stored).Key)
                color = stored;
            await Profiles.UpdateProfileAsync(profileId, name, color, avatar, CancellationToken.None);
            if (profile.Avatar is { } old && old != avatar) Avatars.Delete(profileId, old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e);
            Root.ShowNotice(SaveFailedNotice);
        }
    });

    /// <summary>Signs every account of the profile out on its server (best effort, all at once, a few seconds at most),
    /// forgets their tokens, removes the profile, then deletes its folders. The profile in use is never removed.</summary>
    internal Task RemoveProfileAsync(string profileId) => GatedAsync(async () =>
    {
        if (profileId == _profileId) return;
        if (Profiles.Load().Profiles.FirstOrDefault(p => p.Id == profileId) is not { } profile) return;
        await Task.WhenAll(profile.Accounts.Select(async account =>
        {
            if (ReadTokenOf(account) is { } token)
                await RevokeAsync(account, new JellyfinSession(account.ServerUri, account.UserId, token, account.UserName));
        }));
        foreach (var account in profile.Accounts)
        {
            try
            {
                Secrets.DeleteToken(account.SignInId);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e);
            }
        }
        IReadOnlyList<ServerAccount>? removed;
        try
        {
            removed = await Profiles.RemoveProfileAsync(profileId, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e);
            Root.ShowNotice("Couldn't remove the profile. Try again.");
            return;
        }
        foreach (var account in removed ?? profile.Accounts)
        {
            try
            {
                var folder = Profiles.AccountDirectory(account.Id);
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("profiles", e); // a leftover folder is harmless
            }
        }
        Avatars.DeleteProfile(profileId);
    });

    /// <summary>Gives profiles with no colour one (the first sign-in's profile from before colours, or an older build's).
    /// Run after the first frame; every failure is logged and swallowed.</summary>
    public async Task FillProfileColorsAsync()
    {
        try
        {
            var fill = ProfilePalette.FillMissing(Profiles.Load().Profiles);
            if (fill.Count == 0) return;
            await Profiles.FillColorsAsync(fill, CancellationToken.None);
            _profiles.Refresh();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Write("profiles", e);
        }
    }

    private async Task RevokeAsync(ServerAccount account, JellyfinSession session)
    {
        using var timeout = new CancellationTokenSource(RevokeTimeout, Time);
        try
        {
            await new JellyfinAuthenticator(Api, ClientFor(account.DeviceId)).LogoutAsync(session, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // The server didn't answer in time; the token is forgotten locally anyway.
        }
    }
}

/// <summary>The <see cref="IAccounts"/> the shell uses: list and state here, the changes themselves in
/// <see cref="AppServices"/>. Change notifications are raised on the UI thread it was created on.</summary>
internal sealed class AppAccounts(AppServices services) : IAccounts
{
    private readonly Matinee.Core.Threading.UiContext _ui = Matinee.Core.Threading.UiContext.Capture();
    private volatile bool _isBusy;
    private volatile string? _signingOutId;
    private volatile string? _removingId;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    // A snapshot, recomputed by Refresh at the end of start-up and of every gated change: the getters (bound by the UI)
    // do no IO, where listing reads profiles.json and every token file.
    private volatile IReadOnlyList<AccountEntry> _signedIn = [];
    private volatile IReadOnlyList<AccountEntry> _notSignedIn = [];
    private volatile AccountEntry? _current;

    public IReadOnlyList<AccountEntry> SignedIn => _signedIn;
    public IReadOnlyList<AccountEntry> NotSignedIn => _notSignedIn;
    public string? RemovingId => _removingId;
    public AccountEntry? Current => _current;
    public bool IsBusy => _isBusy;
    public string? SigningOutId => _signingOutId;

    public Task SwitchToAsync(string accountId) => services.SwitchToAsync(accountId);
    public void AddServer() => services.AddServer();
    public Task SignOutAsync(string accountId) => services.SignOutAsync(accountId);
    public void SignIn(string accountId) => services.SignInAgain(accountId);
    public Task RemoveAsync(string accountId) => services.RemoveAccountAsync(accountId);
    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel) =>
        services.Root.ConfirmAsync(title, message, confirmLabel);

    internal void SetBusy(bool busy)
    {
        _isBusy = busy;
        Raise(nameof(IsBusy));
    }

    internal void SetSigningOut(string? accountId)
    {
        _signingOutId = accountId;
        Raise(nameof(SigningOutId));
    }

    internal void SetRemoving(string? accountId)
    {
        _removingId = accountId;
        Raise(nameof(RemovingId));
    }

    /// <summary>Re-reads who is signed in and which one is current, then tells listeners. Called after start-up and
    /// after any change.</summary>
    internal void Refresh()
    {
        (_signedIn, _notSignedIn) = services.ListAccounts();
        _current = services.CurrentEntry;
        Raise(nameof(SignedIn));
        Raise(nameof(NotSignedIn));
        Raise(nameof(Current));
    }

    private void Raise(string name) =>
        _ui.Run(() => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name)));
}

/// <summary>The <see cref="IProfiles"/> the picker and the rail use: list and state here, the changes in
/// <see cref="AppServices"/>. Change notifications are raised on the UI thread it was created on.</summary>
internal sealed class AppProfiles(AppServices services) : IProfiles
{
    private readonly Matinee.Core.Threading.UiContext _ui = Matinee.Core.Threading.UiContext.Capture();
    private volatile bool _isBusy;
    private volatile IReadOnlyList<ProfileEntry> _all = [];
    private volatile string? _lastUsedId;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<ProfileEntry> All => _all;
    public ProfileEntry? Current => _all.FirstOrDefault(p => p.IsCurrent);
    public string? LastUsedId => _lastUsedId;
    public bool IsBusy => _isBusy;
    public IPictureFilePicker? FilePicker => services.FilePicker;

    public Task SwitchToAsync(string profileId) => services.SwitchProfileAsync(profileId);
    public Task<string> CreateAsync(string name, string color, PictureChange picture) => services.CreateProfileAsync(name, color, picture);
    public Task UpdateAsync(string profileId, string name, string color, PictureChange picture) =>
        services.UpdateProfileAsync(profileId, name, color, picture);
    public Task RemoveAsync(string profileId) => services.RemoveProfileAsync(profileId);
    public void ShowPicker() => services.ShowPicker();
    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel) =>
        services.Root.ConfirmAsync(title, message, confirmLabel);
    public Avalonia.Media.Imaging.Bitmap? PictureOf(ProfileEntry entry) => services.Avatars.Load(entry.Id, entry.Avatar);

    internal void SetBusy(bool busy)
    {
        _isBusy = busy;
        Raise(nameof(IsBusy));
    }

    /// <summary>Re-reads the profiles, then tells listeners.</summary>
    internal void Refresh()
    {
        (_all, _lastUsedId) = services.ListProfiles();
        Raise(nameof(All));
        Raise(nameof(Current));
    }

    private void Raise(string name) =>
        _ui.Run(() => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name)));
}
