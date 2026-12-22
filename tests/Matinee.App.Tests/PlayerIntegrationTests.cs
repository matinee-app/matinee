using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Details;
using Matinee.App.Features.Player;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.App.Playback;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Tests.Fakes;
using Matinee.Core.Threading;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>A root with a signed-in shell, a details page open, and a player factory over a <see cref="FakePlayer"/>.</summary>
public sealed class PlayerFixture : IDisposable
{
    private sealed class Login : ObservableObject;

    public ShellFixture Shell { get; } = new();
    public FakePlayer Player { get; } = new();
    public RootViewModel Root { get; }
    public ShellViewModel ShellVm { get; private set; } = null!;
    public PlayerLauncher Launcher { get; }
    public Func<nint, IPlayer> PlayerFactory { get; set; }

    public static readonly MediaItem Movie = ShellFixture.Item("movie-1");

    public PlayerFixture()
    {
        PlayerFactory = _ => Player;
        Shell.Server.Details = id => new MediaItemDetails(ShellFixture.Item(id), "Overview.", 2018, [], null,
            ShellFixture.Source(id) with
            {
                SubtitleTracks = [new SubtitleTrack(3, "eng", "English", false, false, false, null)],
            });
        Shell.Server.Sources = ShellFixture.Source;
        Root = new RootViewModel(_ => new Login(), () => ShellVm = new ShellViewModel(Shell.Context), Time) { Shortcuts = Shell.Shortcuts };
        Launcher = new PlayerLauncher(Root, CreatePlayer);
    }

    // The UI context of the test that made this fixture (each headless test has its own dispatcher). Posted work runs
    // there, inline when already on it, like the app's dispatcher post.
    private readonly UiContext _ui = UiContext.Capture();
    private readonly List<PlayerViewModel> _players = [];

    private void OnUi(Action action) => _ui.Run(action);

    /// <summary>The clock of the notices, the players and their sessions: a notice stays, and the controls stay up, however
    /// slow the test.</summary>
    public FakeTimeProvider Time { get; } = new();

    public PlayerViewModel CreatePlayer(PlayRequest request)
    {
        var player = new PlayerViewModel(request, p => new PlaybackSession(p, Shell.Server, Shell.Context.Planner, Shell.Memory,
                Shell.Settings.Load, Time, OnUi), Shell.Settings, Time, OnUi, Shell.Shortcuts)
        {
            PlayerFactory = hwnd => PlayerFactory(hwnd),
        };
        _players.Add(player);
        return player;
    }

    public async Task<DetailsViewModel> OpenDetailsAsync()
    {
        Root.ShowShell();
        await ShellVm.StartAsync();
        ShellVm.Open(Movie);
        var details = Assert.IsType<DetailsViewModel>(ShellVm.Pages.Current);
        await details.CurrentLoad!;
        return details;
    }

    /// <summary>Launches the movie and starts its player (the headless platform never creates the video window).</summary>
    public async Task<PlayerViewModel> PlayAsync()
    {
        await Launcher.LaunchAsync(new PlayRequest(Movie, ShellFixture.Source(Movie.Id), new TrackSelection(1, null), TimeSpan.Zero),
            CancellationToken.None);
        var player = Root.Player!;
        await player.StartWithAsync(0);
        return player;
    }

    /// <summary>Closes every player this fixture made: closing disposes its timers at once, so none fires into a later
    /// test.</summary>
    public void Dispose()
    {
        foreach (var player in _players) _ = player.CloseAsync();
        Shell.Dispose();
    }
}

public sealed class PlayerIntegrationTests : IDisposable
{
    private readonly PlayerFixture _f = new();

    public void Dispose() => _f.Dispose();

    private MainWindow Window()
    {
        var window = new MainWindow { DataContext = _f.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [AvaloniaFact]
    public async Task LaunchShowsPlayerAndHidesShellKeepingItsPages()
    {
        var details = await _f.OpenDetailsAsync();
        var window = Window();

        var player = await _f.PlayAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Same(player, _f.Root.Player);
        Assert.Same(details, _f.ShellVm.Pages.Current);
        Assert.False(Named<ContentControl>(window, "ShellHost").IsVisible);
        Assert.True(Named<ContentControl>(window, "PlayerHost").IsVisible);
        Assert.Equal("movie-1", _f.Root.TitleText);
        Assert.Single(_f.Player.Loads);
    }

    /// <summary>After a click on the video its controls window has the keyboard, and going fullscreen hands it back to the
    /// main window. Taken for leaving the app, that let the held F's next repeat leave fullscreen again.</summary>
    [AvaloniaFact]
    public async Task AHeldKeyStaysHeldWhenFocusMovesBetweenThePlayersWindows()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        var player = await _f.PlayAsync();
        var overlay = new Features.Player.PlayerOverlayWindow { DataContext = player };
        overlay.Show(window);
        Raise(window, "Deactivated");
        Raise(overlay, "Activated");

        overlay.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, null);
        Raise(overlay, "Deactivated");
        Raise(window, "Activated");
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, null); // the repeat
        Assert.True(player.IsFullscreen);

        Raise(window, "Deactivated"); // another app: F is let go there
        Dispatcher.UIThread.RunJobs();
        Raise(window, "Activated");
        window.KeyPress(Key.F, RawInputModifiers.None, PhysicalKey.F, null);
        Assert.False(player.IsFullscreen);
        overlay.AllowClose = true;
        overlay.Close();

        static void Raise(Window on, string change) =>
            ((Action)on.PlatformImpl!.GetType().GetProperty(change)!.GetValue(on.PlatformImpl)!).Invoke();
    }

    [AvaloniaFact]
    public async Task ClosingPlayerReturnsToSamePageAndRefreshesIt()
    {
        var details = await _f.OpenDetailsAsync();
        var window = Window();
        var player = await _f.PlayAsync();
        var detailsCalls = _f.Shell.Server.Calls.Count(c => c.StartsWith("GetItemDetailsAsync", StringComparison.Ordinal));

        await player.CloseAsync();
        await details.CurrentLoad!;
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_f.Root.Player);
        Assert.Same(details, _f.ShellVm.Pages.Current);
        Assert.True(Named<ContentControl>(window, "ShellHost").IsVisible);
        Assert.Equal("Matinee", _f.Root.TitleText);
        Assert.Equal(detailsCalls + 1, _f.Shell.Server.Calls.Count(c => c.StartsWith("GetItemDetailsAsync", StringComparison.Ordinal)));
    }

    /// <summary>The page reads the new resume position, so it reloads once the server has the stop report.</summary>
    [AvaloniaFact]
    public async Task ThePageShowsAtOnceAndRefreshesWhenTheStopIsReported()
    {
        await _f.OpenDetailsAsync();
        Window();
        var player = await _f.PlayAsync();
        var answer = new TaskCompletionSource();
        _f.Shell.Server.BeforeCall = (member, _) =>
            member == nameof(IMediaServer.ReportPlaybackStoppedAsync) ? answer.Task : Task.CompletedTask;
        int Loads() => _f.Shell.Server.Calls.Count(c => c.StartsWith("GetItemDetailsAsync", StringComparison.Ordinal));
        var before = Loads();

        var close = player.CloseAsync();
        await Wait.Until(() => _f.Root.Player is null, "the player to go away");
        Assert.Equal(before, Loads());

        answer.SetResult();
        await close;
        await Wait.Until(() => Loads() == before + 1, "the page to refresh");
    }

    [AvaloniaFact]
    public async Task RootBackClosesPlayer()
    {
        await _f.OpenDetailsAsync();
        Window();
        await _f.PlayAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(_f.Root.CanGoBack);
        _f.Root.GoBackCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_f.Root.Player);
        Assert.Equal(1, _f.Player.DisposeCount);
    }

    [AvaloniaFact]
    public async Task SessionExpiryDuringPlaybackClosesPlayerFirst()
    {
        await _f.OpenDetailsAsync();
        await _f.PlayAsync();

        _f.Root.ShowLogin(new Matinee.App.Features.Login.LoginRequest("Your session expired. Sign in again.", null));

        Assert.Null(_f.Root.Player);
        Assert.Equal(1, _f.Player.DisposeCount);
        Assert.Contains(_f.Shell.Server.Calls, c => c.StartsWith(nameof(IMediaServer.ReportPlaybackStoppedAsync), StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ClosingWindowDuringPlaybackStopsPlaybackFirst()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        await _f.PlayAsync();
        var closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, _f.Player.DisposeCount);
        Assert.Contains(_f.Shell.Server.Calls, c => c.StartsWith(nameof(IMediaServer.ReportPlaybackStoppedAsync), StringComparison.Ordinal));
        Assert.True(closed);
    }

    /// <summary>Closes the window as the operating system does (Restart Manager by way of Avalonia's own window).</summary>
    private static void CloseForTheOS(Window window) =>
        typeof(Window).GetMethod("CloseCore", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, [WindowCloseReason.OSShutdown, false, false]);

    private static (Platform.Windows.SessionWatcher Watcher, Func<bool> Closed) Watched(MainWindow window)
    {
        var watcher = new Platform.Windows.SessionWatcher();
        App.WatchMainWindow(watcher, window);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        return (watcher, () => closed);
    }

    /// <summary>
    /// The operating system closes Matinee while it plays: the window puts the close off, stops the player, then closes
    /// itself. That is still the operating system's close, not a plain one (no install on close).
    /// </summary>
    [AvaloniaFact]
    public async Task AnOSCloseDeferredForThePlayerIsStillAnOSClose()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        await _f.PlayAsync();
        var (watcher, closed) = Watched(window);

        CloseForTheOS(window);
        Dispatcher.UIThread.RunJobs();

        Assert.True(closed());
        Assert.Equal(1, _f.Player.DisposeCount);
        Assert.True(watcher.SessionEnding);
    }

    /// <summary>The session end is called off while the player stops: the window still closes, now as a plain close.</summary>
    [AvaloniaFact]
    public async Task AnOSCloseCalledOffWhileThePlayerStopsBecomesAPlainClose()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        await _f.PlayAsync();
        var (watcher, closed) = Watched(window);

        CloseForTheOS(window);
        watcher.OnMessage(0x16, 0, 0x1); // WM_ENDSESSION FALSE, ENDSESSION_CLOSEAPP: Restart Manager called it off
        Dispatcher.UIThread.RunJobs();

        Assert.True(closed());
        Assert.False(watcher.SessionEnding);
    }

    /// <summary>The user closes Matinee while it plays: put off for the player, then a plain close.</summary>
    [AvaloniaFact]
    public async Task AUserCloseDeferredForThePlayerIsAPlainClose()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        await _f.PlayAsync();
        var (watcher, closed) = Watched(window);

        window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.True(closed());
        Assert.False(watcher.SessionEnding);
    }

    [AvaloniaFact]
    public async Task TitleBarNamesTheEpisodeBeingWatched()
    {
        await _f.OpenDetailsAsync();
        var episode = new MediaItem("ep-7", "The Trial", MediaItemKind.Episode, "s", "Show", 2, 5, TimeSpan.FromMinutes(44), null, false);

        await _f.Launcher.LaunchAsync(new PlayRequest(episode, ShellFixture.Source("ep-7"), new TrackSelection(1, null), TimeSpan.Zero),
            CancellationToken.None);

        Assert.Equal("Show · S2 E5 · The Trial", _f.Root.TitleText);
    }

    [AvaloniaFact]
    public async Task MissingLibMpvShowsNoticeInsteadOfCrashing()
    {
        await _f.OpenDetailsAsync();
        _f.PlayerFactory = _ => throw new DllNotFoundException("libmpv-2.dll");

        await _f.PlayAsync();

        Assert.Null(_f.Root.Player);
        Assert.Equal("Can't play: libmpv is missing or broken.", _f.Root.Notice);
    }

    [AvaloniaFact]
    public async Task SecondStartIsIgnored()
    {
        await _f.OpenDetailsAsync();
        var player = await _f.PlayAsync();

        await player.StartWithAsync(7);

        Assert.Single(_f.Player.Loads);
    }

    [AvaloniaFact]
    public async Task FullscreenIsTheSameInTheLibraryAndInAVideo()
    {
        await _f.OpenDetailsAsync();
        var window = Window();

        _f.Root.ToggleFullscreenCommand.Execute(null);
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        var player = await _f.PlayAsync();
        Assert.True(player.IsFullscreen);
        await player.CloseAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(WindowState.FullScreen, window.WindowState);

        player = await _f.PlayAsync();
        player.ToggleFullscreenCommand.Execute(null);
        Assert.Equal(WindowState.Normal, window.WindowState);
        await player.CloseAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((WindowState.Normal, false), (window.WindowState, _f.Root.IsFullscreen));
    }
}

public sealed class KeyRoutingTests : IDisposable
{
    private readonly PlayerFixture _f = new();

    public void Dispose() => _f.Dispose();

    private MainWindow Window()
    {
        var window = new MainWindow { DataContext = _f.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public async Task EscClosesComboBoxDropdownWithoutGoingBack()
    {
        var details = await _f.OpenDetailsAsync();
        var window = Window();
        var combo = window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        combo.Focus();
        combo.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(combo.IsDropDownOpen);
        Assert.Same(details, _f.ShellVm.Pages.Current);
    }

    [AvaloniaFact]
    public async Task EscGoesBackWithNoDropdownOpen()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible).Focus();

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();

        Assert.IsNotType<DetailsViewModel>(_f.ShellVm.Pages.Current);
    }

    [AvaloniaFact]
    public async Task KeysReachPlayerWhilePlaying()
    {
        var details = await _f.OpenDetailsAsync();
        var window = Window();
        window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible).Focus();
        await _f.PlayAsync();
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.True(_f.Player.State.IsPaused);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(_f.Root.Player);
        Assert.Same(details, _f.ShellVm.Pages.Current);
    }

    [AvaloniaFact]
    public async Task LaunchingPlayerTakesFocusFromTheShell()
    {
        // A text box (or any control) focused in the hidden shell must not keep the keyboard: typed keys would also
        // reach it as text.
        await _f.OpenDetailsAsync();
        var window = Window();
        var combo = window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        combo.Focus();
        Assert.Same(combo, window.FocusManager!.GetFocusedElement());

        await _f.PlayAsync();
        Dispatcher.UIThread.RunJobs();

        var focused = window.FocusManager!.GetFocusedElement() as Avalonia.Visual;
        Assert.NotSame(combo, focused);
        Assert.False(focused is not null && window.GetVisualDescendants().OfType<ContentControl>()
            .First(c => c.Name == "ShellHost").IsVisualAncestorOf(focused));
    }

    [AvaloniaFact]
    public async Task SingleClickOnVideoDoesNotTogglePause()
    {
        await _f.OpenDetailsAsync();
        var player = await _f.PlayAsync();
        var overlay = new Window { Width = 1280, Height = 720, Content = new PlayerOverlayView { DataContext = player } };
        overlay.Show();
        Dispatcher.UIThread.RunJobs();
        var center = new Avalonia.Point(640, 300);

        overlay.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        overlay.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(_f.Player.State.IsPaused);
        Assert.False(player.IsFullscreen);

        overlay.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        overlay.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(_f.Player.State.IsPaused);
        Assert.True(player.IsFullscreen);
    }

    [AvaloniaFact]
    public async Task OnlyTheBarsContentKeepsTheControlsUp()
    {
        // The bars' faded strips cover a lot of a windowed video: resting there must not hold the controls up, and a
        // double-click there is one on the video.
        await _f.OpenDetailsAsync();
        var player = await _f.PlayAsync();
        var view = new PlayerOverlayView { DataContext = player };
        var overlay = new Window { Width = 1280, Height = 720, Content = view };
        overlay.Show();
        Dispatcher.UIThread.RunJobs();
        Control Named(string name) => view.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
        Avalonia.Point Centre(Control c) => Avalonia.VisualExtensions.TranslatePoint(c, new Avalonia.Point(c.Bounds.Width / 2, c.Bounds.Height / 2), view)!.Value;
        var top = Named("TopBar");
        var bottom = Named("BottomBar");
        var title = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("title"));

        overlay.MouseMove(new Avalonia.Point(640, bottom.Bounds.Top + 10)); // the bottom strip, above the seek bar
        Assert.False(player.IsPointerOverControls);
        overlay.MouseMove(new Avalonia.Point(640, top.Bounds.Bottom - 8)); // the top strip, under the title
        Assert.False(player.IsPointerOverControls);

        var video = Named("VideoArea");
        Assert.Same(video, view.InputHitTest(new Avalonia.Point(640, bottom.Bounds.Top + 10)));
        Assert.Same(video, view.InputHitTest(new Avalonia.Point(640, top.Bounds.Bottom - 8)));

        overlay.MouseMove(Centre(Named("SeekBarControl")));
        Assert.True(player.IsPointerOverControls);
        overlay.MouseMove(new Avalonia.Point(640, 360));
        Assert.False(player.IsPointerOverControls);
        overlay.MouseMove(Centre(title));
        Assert.True(player.IsPointerOverControls);
    }

    [AvaloniaFact]
    public async Task AltLeftWhilePlayingClosesPlayer()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        await _f.PlayAsync();
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_f.Root.Player);
        Assert.Equal(1, _f.Player.DisposeCount);
    }

    [AvaloniaFact]
    public async Task MouseBackOnOverlayClosesPlayer()
    {
        await _f.OpenDetailsAsync();
        var main = Window();
        var player = await _f.PlayAsync();
        var overlay = new PlayerOverlayWindow { Width = 800, Height = 600, DataContext = player };
        overlay.Show(main);
        Dispatcher.UIThread.RunJobs();

        overlay.MouseDown(new Avalonia.Point(400, 300), MouseButton.XButton1, RawInputModifiers.None);
        overlay.MouseUp(new Avalonia.Point(400, 300), MouseButton.XButton1, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_f.Root.Player);
    }

    [AvaloniaFact]
    public async Task AltLeftOnOverlayClosesPlayer()
    {
        await _f.OpenDetailsAsync();
        var main = Window();
        var player = await _f.PlayAsync();
        var overlay = new PlayerOverlayWindow { Width = 800, Height = 600, DataContext = player };
        overlay.Show(main);
        Dispatcher.UIThread.RunJobs();

        overlay.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_f.Root.Player);
    }
}
