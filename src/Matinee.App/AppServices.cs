using System.Net;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Matinee.App.Features.Player;
using Matinee.App.Features.Login;
using Matinee.App.Features.Shell;
using Matinee.App.Images;
using Matinee.App.Navigation;
using Matinee.App.Platform.Windows;
using Matinee.App.Playback;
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

/// <summary>What differs between the real app and tests: where data lives, the secret store, the HTTP stack, time.</summary>
public sealed record AppEnvironment(
    string DataDirectory,
    ISecretStore Secrets,
    HttpMessageHandler ApiHandler,
    HttpMessageHandler ImageHandler,
    TimeProvider Time,
    Func<Action<string, Exception>, UpdateService?>? CreateUpdates = null)
{
    /// <summary>Set to a folder, Matinee keeps everything there (sign-in, settings, caches, logs) instead of
    /// %LOCALAPPDATA%\Matinee: a throwaway instance next to the real one, such as the screenshot lab's.</summary>
    public const string DataDirectoryVariable = "MATINEE_DATA_DIR";

    public static AppEnvironment ForCurrentUser()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Matinee runs on Windows.");
        var data = ResolveDataDirectory(Environment.GetEnvironmentVariable(DataDirectoryVariable),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        return new AppEnvironment(data, new DpapiSecretStore(data), CreateHandler(), CreateHandler(), TimeProvider.System,
            log => UpdateServiceFactory.CreateForCurrentUser(data, TimeProvider.System, log));
    }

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
    TrackMemoryStore trackMemory, GridStateStore grids)
{
    public ServerAccount Account { get; } = account;
    public JellyfinSession Session { get; } = session;
    public JellyfinServer Server { get; } = server;
    public JellyfinClientInfo Client { get; } = client;
    public TrackMemoryStore TrackMemory { get; } = trackMemory;
    public GridStateStore Grids { get; } = grids;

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
        Environment = env;
        Log = new ErrorLog(Path.Combine(env.DataDirectory, "logs"), env.Time);
        Profiles = new ProfileStore(env.DataDirectory);
        Settings = new SettingsStore(env.DataDirectory);
        Previews = new Playback.PreviewDiskCache(Path.Combine(env.DataDirectory, "trickplay"));
        UiState = new UiStateStore(env.DataDirectory);
        Secrets = env.Secrets;
        Api = new HttpClient(env.ApiHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
        Images = new HttpClient(env.ImageHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
        Root = new RootViewModel(CreateLogin, CreateShell, env.Time);
        Guard = new SessionGuard(() => { }, Secrets, signInId: "");
        Guard.Retire(); // nobody has signed in yet: nothing to guard
        Launcher = new PlayerLauncher(Root, CreatePlayer);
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

    private readonly Platform.IKeepAwake? _keepAwake = OperatingSystem.IsWindows() ? new Platform.Windows.WindowsKeepAwake() : null;

    /// <summary>The system's media controls (media flyout, media keys, taskbar buttons), set by the app once the main
    /// window exists; null in tests. Each player started afterwards drives them.</summary>
    public Platform.IMediaControls? MediaControls { get; set; }

    /// <summary>Null where updating isn't supported (not Windows) and in tests that don't pass one.</summary>
    public UpdateService? Updates { get; }

    /// <summary>Set by the app lifetime: closes the main window and ends the process.</summary>
    public Action? Exit { get; set; }

    /// <summary>Starts the update schedule (first check 10 s later) unless automatic checks are off. Called once the
    /// window is up, never before the first frame.</summary>
    public void StartUpdates() => Updates?.Start(Updates.AutomaticChecks(Settings.Load().AutomaticUpdateChecks));

    /// <summary>
    /// Setup asked Matinee to close so it can update it: settings are written, then the app closes, unless the request
    /// was called off meanwhile (<paramref name="stillWanted"/> false: Restart Manager cancelled it).
    /// </summary>
    public async Task CloseForSetupAsync(Func<bool>? stillWanted = null)
    {
        await Settings.FlushAsync(CancellationToken.None);
        Dispatcher.UIThread.Post(() =>
        {
            if (stillWanted?.Invoke() != false) Exit?.Invoke();
        });
    }

    /// <summary>
    /// The app is exiting. On a plain close the update downloaded this run is installed, unseen
    /// (<see cref="UpdateService.InstallOnClose"/> decides whether it can be); never while Windows is shutting down or
    /// signing out, nor when setup itself asked Matinee to close.
    /// </summary>
    public void OnExit(bool sessionEnding, bool closingForSetup)
    {
        _signedIn?.Grids.Flush(TimeSpan.FromSeconds(2)); // a queued grid choice gets a moment to land before the process ends
        if (!sessionEnding && !closingForSetup) Updates?.InstallOnClose();
    }

    public ImageLoader ImageLoader { get; }

    /// <summary>Unexpected errors, playback failures and mpv's warnings (local, redacted, capped).</summary>
    public ErrorLog Log { get; }

    public AppEnvironment Environment { get; }
    public RootViewModel Root { get; }
    /// <summary>The only <see cref="ProfileStore"/> over the data directory: its writes are gated per instance.</summary>
    public ProfileStore Profiles { get; }
    public SettingsStore Settings { get; }

    /// <summary>The window's placement (grid choices are per account, in <see cref="SignedIn.Grids"/>).</summary>
    public UiStateStore UiState { get; }
    public ISecretStore Secrets { get; }
    public HttpClient Api { get; }
    public HttpClient Images { get; }

    /// <summary>The current session's guard (a new one per session); a retired one while nobody has signed in.</summary>
    public SessionGuard Guard { get; private set; }
    public IPlaybackLauncher Launcher { get; }
    public TimeProvider Time => Environment.Time;

    private SignedIn? _signedIn;

    /// <summary>Null while signed out.</summary>
    internal SignedIn? SignedInState => _signedIn;

    private Task? _signingIn;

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
    /// the last profile's last account when its token is there, else login.</summary>
    private void Start()
    {
        LegacyMigration.RunIfNeeded(Environment.DataDirectory, Profiles, Secrets, e => Log.Write("profiles", e));
        if (Profiles.Load().Current is { Account: var account } && Secrets.ReadToken(account.SignInId) is { } token)
        {
            UseSession(account, new JellyfinSession(account.ServerUri, account.UserId, token, account.UserName));
            Root.ShowShell();
        }
        else
        {
            Root.ShowLogin(new LoginRequest(null, Profiles.Load().Current?.Account));
        }
    }

    /// <summary>Signs <paramref name="account"/> in for this run: its client info (its own device id), the server, and
    /// its stores in its folder.</summary>
    private void UseSession(ServerAccount account, JellyfinSession session)
    {
        var client = ClientFor(account.DeviceId);
        var folder = Profiles.AccountDirectory(account.Id);
        _signedIn = new SignedIn(account, session, new JellyfinServer(Api, session, client), client,
            new TrackMemoryStore(folder), new GridStateStore(folder));
        Guard.Retire();
        Guard = new SessionGuard(
            () => Root.ShowLogin(new LoginRequest(SessionGuard.ExpiredMessage, Profiles.Load().Current?.Account)), Secrets,
            account.SignInId);
    }

    private static JellyfinClientInfo ClientFor(string deviceId) =>
        new(System.Environment.MachineName, deviceId, AppVersion);

    private static string AppVersion =>
        typeof(AppServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    /// <summary>Login, prefilled with the current account's address. Every attempt on this screen sends the device id
    /// <see cref="LoginDevice"/> picks for its address and user, and the account keeps the id that was sent.</summary>
    private ObservableObject CreateLogin(LoginRequest request)
    {
        var prefilled = request.Prefill;
        var device = new LoginDevice(prefilled, Profiles.Load().CurrentProfile?.Accounts ?? []);
        // The probe is unauthenticated: any id will do.
        var probe = new ServerProbe(Api, ClientFor(device.DeviceIdFor(prefilled?.ServerUri ?? AnyServer, null)));
        var login = new LoginViewModel(probe, (uri, userName) =>
            {
                var deviceId = device.DeviceIdFor(uri, userName);
                return new LoginAttempt(new JellyfinAuthenticator(Api, ClientFor(deviceId)), deviceId);
            }, Time, request);
        login.SignedIn += (session, server, deviceId) => (_signingIn = SignedInAsync(session, server, deviceId)).Forget();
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
    private async Task SignedInAsync(JellyfinSession session, PublicServerInfo server, string deviceId)
    {
        var candidate = new SignInCandidate(ServerTypes.Jellyfin, server.ServerId, server.ServerName, server.ServerUri,
            session.UserId, session.UserName ?? "", deviceId);
        var migrationFailed = false;
        LegacyMigration.RunIfNeeded(Environment.DataDirectory, Profiles, Secrets, e =>
        {
            migrationFailed = true;
            Log.Write("profiles", e);
        });
        SignInPlan? plan;
        try
        {
            plan = migrationFailed ? null : Profiles.ResolveSignIn(candidate);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("profiles", e);
            plan = null;
        }
        var account = plan?.Account ?? new ServerAccount(StorageIds.New(), candidate.ServerType, candidate.ServerId,
            candidate.ServerName, candidate.ServerUri, candidate.UserId, candidate.UserName, StorageIds.New(), candidate.DeviceId);
        if (plan is not null)
        {
            try
            {
                Secrets.WriteToken(account.SignInId, session.AccessToken);
            }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
            {
                // Signed in for this run; the next start asks to sign in again.
            }
        }
        UseSession(account, session);
        Root.ShowShell();
        if (plan is null) return;
        try
        {
            await Profiles.CommitSignInAsync(plan, Time.GetUtcNow(), CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The session works for this run; next start just asks to sign in again.
        }
    }

    /// <summary>
    /// A migrated account has no server id yet. Asks its server for it (one request), and when the same session is still
    /// the current one, saves it and moves the session's cache keys over to it. Every failure is logged and swallowed:
    /// the account just keeps its address-based key until the next start.
    /// </summary>
    public async Task FillServerIdAsync()
    {
        if (_signedIn is not { Account.ServerId: null } signedIn) return;
        try
        {
            var id = await new ServerProbe(Api, signedIn.Client).GetServerIdAsync(signedIn.Account.ServerUri, CancellationToken.None);
            if (id is null || !ReferenceEquals(_signedIn, signedIn)) return;
            await Profiles.SetServerIdAsync(signedIn.Account.Id, id, CancellationToken.None);
            if (!ReferenceEquals(_signedIn, signedIn)) return;
            _signedIn = new SignedIn(signedIn.Account with { ServerId = id }, signedIn.Session, signedIn.Server, signedIn.Client,
                signedIn.TrackMemory, signedIn.Grids);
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
        var planner = new PlaybackPlanner(server, trackMemory, () => Settings.Load().DefaultTracks);
        var player = new PlayerViewModel(request,
            p => new PlaybackSession(p, server, planner, trackMemory, Settings.Load, Time),
            Settings, Time)
        {
            PlayerFactory = CreateMpvPlayer,
            ShowsBackButton = Root.UseSystemTitleBar,
            KeepAwake = _keepAwake,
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
        return new ShellViewModel(new ShellContext(
            server,
            account.ServerName,
            Guard,
            new PlaybackPlanner(server, signedIn.TrackMemory, () => Settings.Load().DefaultTracks),
            Launcher,
            signedIn.TrackMemory,
            Settings,
            Time,
            Root.ShowNotice,
            new Core.UserData.UserDataHub(server),
            new Core.Collections.CollectionIndex(server),
            signedIn.Grids,
            new AccountInfo(account.ServerName, account.UserName, account.ServerUri.ToString()),
            SignOutAsync,
            Previews,
            Updates,
            Platform.Windows.BrowserLink.Open));
    }

    /// <summary>The seek-bar thumbnails Matinee makes, kept between plays (<c>trickplay\</c> in the data directory).</summary>
    public Playback.PreviewDiskCache Previews { get; }

    /// <summary>Last-resort handler for anything a command didn't catch: tell the user instead of crashing.</summary>
    public void HandleUnhandled(Exception error)
    {
        Log.Write("unhandled", error);
        Root.ShowNotice("Something went wrong.");
    }

    /// <summary>Revokes the token on the server (best effort, at most a few seconds), forgets the account's token, and
    /// returns to login. Works offline. The account, its folder and its device id are kept, so login offers the same
    /// server and signing back in as the same user keeps their choices.</summary>
    public async Task SignOutAsync()
    {
        if (_signedIn is { } signedIn)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await new JellyfinAuthenticator(Api, signedIn.Client).LogoutAsync(signedIn.Session, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // The server didn't answer in time; the token is forgotten locally anyway.
            }
            try
            {
                Secrets.DeleteToken(signedIn.Account.SignInId);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Signed out for this run regardless; a leftover file is tried again next sign-out.
            }
        }
        Guard.Retire();
        _signedIn = null;
        Root.ShowLogin(new LoginRequest(null, Profiles.Load().Current?.Account));
    }
}
