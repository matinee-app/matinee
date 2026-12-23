using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Matinee.App.Diagnostics;

namespace Matinee.App;

public partial class App : Application
{
    // Held while Matinee runs (InstallerIdentity.RunningMutex), so the uninstaller can ask for it to be closed first
    // (Matinee.iss's InitializeUninstall). Never read: the field only keeps the mutex from being collected.
    [SuppressMessage("CodeQuality", "IDE0052", Justification = "Holds the mutex for the process's lifetime.")]
    private static Mutex? _running;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = AppServices.Create(AppEnvironment.ForCurrentUser());
            if (FatalErrors.Current is { } fatal) fatal.Log = services.Log;
            // Process-wide, so set here for the real app only: tests build many AppServices side by side.
            Images.RemoteImage.Loader = services.ImageLoader;
            // Before the window exists, so its first frame has the profile's colours.
            Follow(services.Theme);
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                services.HandleUnhandled(e.Exception);
                e.Handled = true;
            };
            // Faults of fire-and-forget work, and (the backstop) of any task nobody observed, take the same path.
            Diagnostics.TaskExtensions.FaultReporter = error => Dispatcher.UIThread.Post(() => services.HandleUnhandled(error));
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Diagnostics.TaskExtensions.Report(e.Exception);
                e.SetObserved();
            };
            var window = new MainWindow { UiState = services.UiState, DataContext = services.Root };
            desktop.MainWindow = window;
            services.FilePicker = new Features.Profiles.StoragePictureFilePicker(window);
            services.ReportPicker = new StorageReportFilePicker(window);
            if (OperatingSystem.IsWindows())
            {
                var mediaControls = new Platform.Windows.WindowsMediaControls(window, services.Log.Write);
                services.MediaControls = mediaControls;
                window.Closed += (_, _) =>
                {
                    if (OperatingSystem.IsWindows()) mediaControls.Dispose();
                };
            }
            var gamepads = new Gamepads.SdlGamepads(services.Log.Write);
            window.UseGamepads(gamepads, services.KeepAwake, names: services.PadNames);
#if DEBUG
            gamepads.TakeMadeUpPresses(window);
            if (OperatingSystem.IsWindows())
                Features.Player.PlayerPicture.TakeRequests(window, Path.Combine(services.Environment.DataDirectory, "picture"));
#endif
            services.UseGamepad = on =>
            {
                if (on) gamepads.Start();
                else gamepads.Stop();
            };
            window.Closed += (_, _) => gamepads.Dispose();
            if (OperatingSystem.IsWindows())
            {
                Platform.Windows.FullscreenFit.Watch(window, () => services.Root.IsFullscreen);
                WatchTheSession(desktop, window, services);
                WatchTheKeyboardLayout(services);
                // Held until the process ends: the uninstaller waits while it exists (see Matinee.iss). Only by an
                // installed copy: a portable one is no business of the uninstaller's.
                var isInstalled = IsInstalled(services);
                services.IsInstalled = isInstalled;
                // In the background: nothing waits for the log before the first frame.
                Task.Run(() => services.Log.Write("app",
                    $"Matinee {AppInfo.Version} started ({(isInstalled ? "installed" : "portable")}), {AppInfo.Windows()}, {AppInfo.Runtime}.")).Forget();
                if (isInstalled)
                    _running = new Mutex(false, Matinee.Update.InstallerIdentity.RunningMutex);
            }
            StartupTrace.HomeInteractive += () => StartupTrace.WriteIfEnabled(services.Environment.DataDirectory);
            window.Opened += (_, _) =>
            {
                StartupTrace.Mark("window-shown");
                services.StartUpdates();
                window.RequestAnimationFrame(_ =>
                {
                    StartupTrace.Mark("first-frame");
                    // After the first frame, never before: it sends a request.
                    Dispatcher.UIThread.Post(() => services.RefreshServerAsync().Forget(), DispatcherPriority.Background);
                    Dispatcher.UIThread.Post(() => services.CheckForCrashAsync().Forget(), DispatcherPriority.Background);
                    Dispatcher.UIThread.Post(() => services.FillProfileColorsAsync().Forget(), DispatcherPriority.Background);
                    if (services.Settings.Load().UseGamepad) services.UseGamepad(true);
                });
                // Started once: it waits for Home (or reports that there's no session, or that Home never loaded).
                if (StartupTrace.PerfProbeRequested) new PerfProbe(services, window).StartAsync(TimeSpan.FromSeconds(60)).Forget();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Shows the theme in use, now and whenever it changes.</summary>
    internal void Follow(Theming.ThemeService theme)
    {
        Show();
        theme.PropertyChanged += (_, _) => Show();

        void Show() => RequestedThemeVariant = Theming.Themes.Of(theme.Current).Variant;
    }

    /// <summary>
    /// This copy was set up by Matinee's setup (only me or all users), not unzipped: the update service's kind, or, where
    /// there is none (a build that isn't a release version), the same check made here.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsInstalled(AppServices services) =>
        (services.Updates?.Kind ?? Matinee.Update.InstallFolder.KindOf(AppContext.BaseDirectory, Path.GetTempPath(),
            new Updates.InnoInstallRecords())) != Matinee.Update.InstallKind.Portable;

    /// <summary>Every window as it opens, the player overlay too: Windows tells the one in front of a new layout.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WatchTheKeyboardLayout(AppServices services)
    {
        if (services.Environment.KeyNames is not Platform.Windows.WindowsKeyNames names) return;
        Avalonia.Controls.Window.WindowOpenedEvent.AddClassHandler(typeof(Avalonia.Controls.Window), (sender, _) =>
        {
            if (sender is Avalonia.Controls.Window window && OperatingSystem.IsWindows()) names.Watch(window, services.Shortcuts);
        });
    }

    /// <summary>
    /// Setup's close request (Restart Manager, on every top-level window: the main window and the player overlay, which
    /// is a top-level window of its own) is only noted here: on exit, the update downloaded this run is installed unless
    /// setup asked for the close or Windows is ending the session. Closing the app is Avalonia's part, for setup and a
    /// session end alike: its own window gets the message too, raises <c>ShutdownRequested</c> and shuts down. Never
    /// shut down from here as well: Avalonia throws when asked while a shutdown runs, and Matinee then crashes and may
    /// still be there when setup gives up. Its window may get the message before any of ours: an OS-started request, or a
    /// main-window close for the operating system, counts as the session ending too (see <see cref="Platform.Windows.SessionWatcher.OnShutdownRequested"/> and
    /// <see cref="Platform.Windows.SessionWatcher.OnWindowClosing"/>).
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WatchTheSession(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, AppServices services)
    {
        var watcher = new Platform.Windows.SessionWatcher();
        // Every window, as it opens: the main window (not shown yet) and each player overlay. Never removed: the
        // watcher lives as long as the app, and this runs once per process.
        Avalonia.Controls.Window.WindowOpenedEvent.AddClassHandler(typeof(Avalonia.Controls.Window), (sender, _) =>
        {
            if (sender is Avalonia.Controls.Window window && OperatingSystem.IsWindows()) watcher.Attach(window);
        });
        WatchMainWindow(watcher, window);
        desktop.ShutdownRequested += (_, _) =>
        {
            if (OperatingSystem.IsWindows()) watcher.OnShutdownRequested(Platform.Windows.SessionWatcher.IsSystemShuttingDown());
        };
        desktop.Exit += (_, _) => services.OnExit(watcher.SessionEnding, watcher.ClosingForSetup);
    }

    /// <summary>
    /// The main window's closes, for the session watcher. A close put off while the player stops, which the window then
    /// makes itself, is passed on as the close it was (an operating system's stays one); a called-off session end
    /// makes it the app's own.
    /// </summary>
    internal static void WatchMainWindow(Platform.Windows.SessionWatcher watcher, MainWindow window)
    {
        window.Closing += (_, e) => watcher.OnWindowClosing(window.DeferredCloseReason ?? e.CloseReason);
        window.Closed += (_, _) => watcher.OnWindowClosed();
        watcher.EndCalledOff += window.ForgetDeferredCloseReason;
    }
}
