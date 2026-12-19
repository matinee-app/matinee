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

/// <summary>Who is signed in, where: the saved account, its session and the server over it. Always set and cleared as
/// one, so nothing signed-in can be half there.</summary>
public sealed record SignedIn(SavedAccount Account, JellyfinSession Session, JellyfinServer Server);

/// <summary>
/// The composition root: every service is created here by hand (no container, no reflection) so cold start stays
/// cheap. Startup reads two small local files and never touches the network before the first frame.
/// </summary>
public sealed class AppServices
{
    private AppServices(AppEnvironment env)
    {
        Environment = env;
        Log = new ErrorLog(Path.Combine(env.DataDirectory, "logs"), env.Time);
        Accounts = new AccountStore(env.DataDirectory);
        Settings = new SettingsStore(env.DataDirectory);
        Previews = new Playback.PreviewDiskCache(Path.Combine(env.DataDirectory, "trickplay"));
        TrackMemory = new TrackMemoryStore(env.DataDirectory);
        UiState = new UiStateStore(env.DataDirectory);
        Grids = new GridStateStore(env.DataDirectory);
        Secrets = env.Secrets;
        Api = new HttpClient(env.ApiHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
        Images = new HttpClient(env.ImageHandler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
        Client = new JellyfinClientInfo(System.Environment.MachineName, Accounts.DeviceId, AppVersion);
        Root = new RootViewModel(CreateLogin, CreateShell, env.Time);
        Guard = new SessionGuard(Root, Secrets);
        Launcher = new PlayerLauncher(Root, CreatePlayer);
        ImageLoader = new ImageLoader(() => _signedIn is { } s ? new ImageSource(s.Server, CacheKeyOf(s.Account)) : null, new DiskImageCache(Path.Combine(env.DataDirectory, "images"), Images),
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
        Grids.Flush(TimeSpan.FromSeconds(2)); // a queued grid choice gets a moment to land before the process ends
        if (!sessionEnding && !closingForSetup) Updates?.InstallOnClose();
    }

    public ImageLoader ImageLoader { get; }

    /// <summary>Unexpected errors, playback failures and mpv's warnings (local, redacted, capped).</summary>
    public ErrorLog Log { get; }

    public AppEnvironment Environment { get; }
    public RootViewModel Root { get; }
    public AccountStore Accounts { get; }
    public SettingsStore Settings { get; }
    public TrackMemoryStore TrackMemory { get; }
    public UiStateStore UiState { get; }

    /// <summary>Each library grid's sort and filter (for now over the data directory; later per account).</summary>
    public GridStateStore Grids { get; }
    public ISecretStore Secrets { get; }
    public HttpClient Api { get; }
    public HttpClient Images { get; }
    public JellyfinClientInfo Client { get; }
    /// <summary>The current session's guard (a new one per session).</summary>
    public SessionGuard Guard { get; private set; }
    public IPlaybackLauncher Launcher { get; }
    public TimeProvider Time => Environment.Time;

    private SignedIn? _signedIn;

    /// <summary>Null while signed out.</summary>
    internal SignedIn? SignedInState => _signedIn;

    /// <summary>The signed-in server; null while signed out.</summary>
    /// <summary>Until profiles replace the saved account: the server's cache key from its address alone.</summary>
    private static string CacheKeyOf(SavedAccount account) => ServerKeys.CacheKeyFor(null, account.ServerUri);

    public JellyfinServer? Server => _signedIn?.Server;

    public JellyfinSession? Session => _signedIn?.Session;

    public SavedAccount? Account => _signedIn?.Account;

    public static AppServices Create(AppEnvironment env)
    {
        var services = new AppServices(env);
        services.Start();
        Diagnostics.StartupTrace.Mark("services");
        return services;
    }

    private void Start()
    {
        var account = Accounts.Load();
        var token = Secrets.ReadToken();
        if (account is not null && token is not null)
        {
            UseSession(account, new JellyfinSession(account.ServerUri, account.UserId, token, account.UserName));
            Root.ShowShell();
        }
        else
        {
            Root.ShowLogin(null);
        }
    }

    private void UseSession(SavedAccount account, JellyfinSession session)
    {
        _signedIn = new SignedIn(account, session, new JellyfinServer(Api, session, Client));
        Guard.Retire();
        Guard = new SessionGuard(Root, Secrets);
    }

    private static string AppVersion =>
        typeof(AppServices).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    private ObservableObject CreateLogin(string? message)
    {
        var login = new LoginViewModel(new ServerProbe(Api, Client), new JellyfinAuthenticator(Api, Client), Time,
            message, Accounts.Load()?.ServerUri.ToString());
        login.SignedIn += OnSignedIn;
        return login;
    }

    private void OnSignedIn(JellyfinSession session, PublicServerInfo server) => SignedInAsync(session, server).Forget();

    /// <summary>Stores what's needed to skip login next time (token via the secret store), then opens the shell.</summary>
    private async Task SignedInAsync(JellyfinSession session, PublicServerInfo server)
    {
        var account = new SavedAccount(server.ServerUri, server.ServerName, session.UserId, session.UserName ?? "");
        try
        {
            Secrets.WriteToken(session.AccessToken);
        }
        catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
        {
            // Signed in for this run; the next start asks to sign in again.
        }
        UseSession(account, session);
        Root.ShowShell();
        try
        {
            await Accounts.SaveAsync(account, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The session works for this run; next start just asks to sign in again.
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
        var serverKey = CacheKeyOf(signedIn.Account);
        var planner = new PlaybackPlanner(server, TrackMemory, () => Settings.Load().DefaultTracks);
        var player = new PlayerViewModel(request,
            p => new PlaybackSession(p, server, planner, TrackMemory, Settings.Load, Time),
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
        var (account, _, server) = _signedIn ?? throw new InvalidOperationException("The shell needs a signed-in session.");
        return new ShellViewModel(new ShellContext(
            server,
            account.ServerName,
            Guard,
            new PlaybackPlanner(server, TrackMemory, () => Settings.Load().DefaultTracks),
            Launcher,
            TrackMemory,
            Settings,
            Time,
            Root.ShowNotice,
            new Core.UserData.UserDataHub(server),
            new Core.Collections.CollectionIndex(server),
            Grids,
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

    /// <summary>Revokes the token on the server (best effort, at most a few seconds), forgets the account and token,
    /// and returns to login. Works offline. The device id is kept.</summary>
    public async Task SignOutAsync()
    {
        if (Session is { } session)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                await new JellyfinAuthenticator(Api, Client).LogoutAsync(session, timeout.Token);
            }
            catch (OperationCanceledException)
            {
                // The server didn't answer in time; the token is forgotten locally anyway.
            }
        }
        try
        {
            Secrets.DeleteToken();
            Accounts.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Signed out for this run regardless; a leftover file is tried again next sign-out.
        }
        Guard.Retire();
        _signedIn = null;
        Root.ShowLogin(null);
    }
}
