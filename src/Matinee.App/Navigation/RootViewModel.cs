using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Login;
using Matinee.App.Features.Player;
using Matinee.App.Diagnostics;
using Matinee.App.Updates;
using Matinee.Core.Threading;

namespace Matinee.App.Navigation;

public enum RootScreen { None, Login, Shell, Profiles }

/// <summary>Implemented by root content that has its own back stack (the shell).</summary>
public interface IBackNavigable : INotifyPropertyChanged
{
    /// <summary>Raises PropertyChanged when it changes.</summary>
    bool CanGoBack { get; }

    /// <returns>True when it went back.</returns>
    bool TryGoBack();
}

/// <summary>Root content that holds work to stop when it's replaced (the shell's pages).</summary>
public interface IClosable
{
    void Close();
}

/// <summary>Root content whose current page should reload after playback (resume positions, Next Up changed).</summary>
public interface IRefreshable
{
    void Refresh();
}

/// <summary>
/// What the main window shows (login or the shell), the player layer above it while something plays, and a transient
/// one-line notice. The shell stays in <see cref="Current"/> under the player, so its pages and scroll positions
/// survive playback.
/// </summary>
public sealed partial class RootViewModel(
    Func<LoginRequest, ObservableObject> createLogin,
    Func<ObservableObject> createShell,
    TimeProvider time,
    Func<Features.Profiles.ProfilesRequest, ObservableObject>? createProfiles = null) : ObservableObject
{
    public const string AppTitle = "Matinee";
    private static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ActionNoticeDuration = TimeSpan.FromSeconds(8); // long enough to reach for the button
    // Captured where the root is created (the UI thread in the app). Without one (plain unit tests) work runs inline.
    private readonly UiContext _ui = UiContext.Capture();
    private ITimer? _noticeTimer;
    private bool _refreshAfterPlayer = true;
    private ObservableObject? _heldShell; // the shell under a login shown by ShowLoginOverShell

    [ObservableProperty]
    public partial ObservableObject? Current { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsShellUpdateBanner), nameof(ShowsWindowUpdateBanner), nameof(ShowsWindowBackButton))]
    public partial RootScreen Screen { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    /// <summary>The notice's button ("Undo"); null for a notice without one.</summary>
    [ObservableProperty]
    public partial string? NoticeAction { get; private set; }

    private Action? _noticeAction;

    /// <summary>The shortcuts in use.</summary>
    public Shortcuts.ShortcutService Shortcuts { get; init; } = new();

    /// <summary>The open confirmation, drawn over everything; null when there is none.</summary>
    [ObservableProperty]
    public partial ConfirmDialogViewModel? Dialog { get; private set; }

    /// <summary>Asks a yes/no question over the window. A second question while one is open is answered false at once;
    /// a screen change or the player opening answers the open one false.</summary>
    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel) =>
        await AskAsync(new ConfirmDialogViewModel(title, message, confirmLabel)) is not null;

    /// <summary>Asks for one line of text over the window (a name): the trimmed text, or null when cancelled. Like
    /// <see cref="ConfirmAsync"/>, a second question while one is open is answered null at once.</summary>
    /// <param name="initial">What the box starts with, selected (the name to change).</param>
    public async Task<string?> PromptAsync(string title, string placeholder, string confirmLabel, string initial = "") =>
        await AskAsync(new ConfirmDialogViewModel(title, "", confirmLabel, hasInput: true, placeholder) { Text = initial }) is { } dialog
            ? dialog.Text.Trim()
            : null;

    /// <summary>The dialog when it was confirmed; null when cancelled, dismissed, or another one was already open.</summary>
    private async Task<ConfirmDialogViewModel?> AskAsync(ConfirmDialogViewModel dialog)
    {
        if (Dialog is not null) return null;
        Dialog = dialog;
        try
        {
            return await dialog.Answer ? dialog : null;
        }
        finally
        {
            if (Dialog == dialog) Dialog = null;
        }
    }

    private void CloseDialog() => Dialog?.CancelCommand.Execute(null);

    /// <summary>Non-null while playing. It stays until the player has fully closed (mpv destroyed), so its video window
    /// outlives mpv.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsUpdateBanner), nameof(ShowsShellUpdateBanner), nameof(ShowsWindowUpdateBanner),
        nameof(ShowsWindowBackButton))]
    public partial PlayerViewModel? Player { get; private set; }

    /// <summary>The update banner; null when updates aren't checked (set once by <see cref="AppServices"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsUpdateBanner), nameof(ShowsShellUpdateBanner), nameof(ShowsWindowUpdateBanner))]
    public partial UpdateBannerViewModel? Update { get; set; }

    /// <summary>The banner shows while it has something to say, but never over a video.</summary>
    public bool ShowsUpdateBanner => Update is { IsVisible: true } && Player is null;

    /// <summary>In the shell the banner sits above the page, beside the rail, so the rail isn't pushed down.</summary>
    public bool ShowsShellUpdateBanner => ShowsUpdateBanner && Screen == RootScreen.Shell;

    /// <summary>Elsewhere (login) it takes a row across the window, under the title bar.</summary>
    public bool ShowsWindowUpdateBanner => ShowsUpdateBanner && Screen != RootScreen.Shell;

    partial void OnUpdateChanged(UpdateBannerViewModel? oldValue, UpdateBannerViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnUpdatePropertyChanged;
        if (newValue is not null) newValue.PropertyChanged += OnUpdatePropertyChanged;
    }

    private void OnUpdatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(UpdateBannerViewModel.IsVisible)) return;
        OnPropertyChanged(nameof(ShowsUpdateBanner));
        OnPropertyChanged(nameof(ShowsShellUpdateBanner));
        OnPropertyChanged(nameof(ShowsWindowUpdateBanner));
    }

    /// <summary>The title bar's caption: the app name, or what's playing.</summary>
    [ObservableProperty]
    public partial string TitleText { get; private set; } = AppTitle;

    /// <summary>Whether the whole app is fullscreen, the library as well as a video. The window and the player follow it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullscreenLabel))]
    public partial bool IsFullscreen { get; set; }

    /// <summary>What the profile menu's line does.</summary>
    public string FullscreenLabel => IsFullscreen ? "Exit full screen" : "Full screen";

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ToggleFullscreen() => IsFullscreen = !IsFullscreen;

    partial void OnIsFullscreenChanged(bool value)
    {
        if (Player is { } player) player.IsFullscreen = value;
    }

    /// <summary>The player asked to keep the window on top; off whenever no player is open.</summary>
    [ObservableProperty]
    public partial bool IsPinnedPlayback { get; private set; }

    public void ShowLogin(LoginRequest request) => Show(RootScreen.Login, () => createLogin(request));

    /// <summary>Login over the shell that is showing, which waits unclosed (same pages, same scroll) for
    /// <see cref="RestoreShell"/>. Any other screen change closes it. With no shell to keep, it is
    /// <see cref="ShowLogin"/>.</summary>
    public void ShowLoginOverShell(LoginRequest request) =>
        Show(RootScreen.Login, () => createLogin(request), keepShell: true);

    /// <summary>Drops the login shown over the shell and puts that shell back; nothing happens when none is held.</summary>
    public void RestoreShell() => OnUi(() =>
    {
        if (_heldShell is not { } shell) return;
        _heldShell = null;
        (Current as IClosable)?.Close();
        Current = shell;
        Screen = RootScreen.Shell;
    });

    public void ShowShell() => Show(RootScreen.Shell, createShell);

    /// <summary>"Who's watching?" in place of whatever shows.</summary>
    public void ShowProfiles(Features.Profiles.ProfilesRequest request) => Show(RootScreen.Profiles, () => CreateProfiles(request));

    /// <summary>"Who's watching?" over the shell that is showing, which waits unclosed for <see cref="RestoreShell"/>, as
    /// with <see cref="ShowLoginOverShell"/>.</summary>
    public void ShowProfilesOverShell(Features.Profiles.ProfilesRequest request) =>
        Show(RootScreen.Profiles, () => CreateProfiles(request), keepShell: true);

    private ObservableObject CreateProfiles(Features.Profiles.ProfilesRequest request) =>
        (createProfiles ?? throw new InvalidOperationException("No profile picker was given."))(request);

    /// <summary>Whether back does something (drives the rail's back button): close the player, or go back a page.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsWindowBackButton))]
    public partial bool CanGoBack { get; private set; }

    /// <summary>The window's own back button, for the screens without the rail (login, "Who's watching?"); the shell has
    /// its own over the page and the player its top bar's.</summary>
    public bool ShowsWindowBackButton => CanGoBack && Player is null && Screen != RootScreen.Shell;

    public bool TryGoBack()
    {
        if (Player is { } player)
        {
            player.CloseAsync().Forget();
            return true;
        }
        return Current is IBackNavigable back && back.TryGoBack();
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => TryGoBack();

    /// <summary>Opens the player layer. It goes away by itself when the player closes; a failure shows its notice.</summary>
    public void ShowPlayer(PlayerViewModel player)
    {
        if (Player is not null) return;
        CloseDialog();
        _refreshAfterPlayer = true;
        player.IsFullscreen = IsFullscreen;
        Player = player;
        player.PropertyChanged += OnPlayerPropertyChanged;
        player.Failed += ShowNotice;
        player.Closed += OnPlayerClosed;
        TitleText = Caption(player);
        UpdateCanGoBack();
    }

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender != Player || Player is null) return;
        if (e.PropertyName is nameof(PlayerViewModel.Title) or nameof(PlayerViewModel.Subtitle)) TitleText = Caption(Player);
        else if (e.PropertyName == nameof(PlayerViewModel.IsFullscreen)) IsFullscreen = Player.IsFullscreen;
        else if (e.PropertyName == nameof(PlayerViewModel.IsPinned)) IsPinnedPlayback = Player.IsPinned;
    }

    /// <summary>"Show · S2 E5 · The Trial" for an episode, the name for a movie.</summary>
    private static string Caption(PlayerViewModel player) =>
        player.Subtitle is { Length: > 0 } subtitle ? $"{player.Title} · {subtitle}" : player.Title;

    private void OnPlayerClosed() => OnUi(() =>
    {
        if (Player is not { } player) return;
        player.PropertyChanged -= OnPlayerPropertyChanged;
        player.Failed -= ShowNotice;
        player.Closed -= OnPlayerClosed;
        Player = null;
        IsPinnedPlayback = false;
        TitleText = AppTitle;
        UpdateCanGoBack();
        if (_refreshAfterPlayer) RefreshAfterAsync(player.StopReported).Forget();
    });

    /// <summary>The page shows what the server says (resume position, watched), so it reloads once the server has the
    /// stop report. Not if the user went elsewhere meanwhile, or plays something else: that one's close refreshes.</summary>
    private async Task RefreshAfterAsync(Task reported)
    {
        var page = Current;
        await reported;
        OnUi(() =>
        {
            if (Player is null && Current == page) (page as IRefreshable)?.Refresh();
        });
    }

    partial void OnCurrentChanged(ObservableObject? oldValue, ObservableObject? newValue)
    {
        if (oldValue is IBackNavigable oldBack) oldBack.PropertyChanged -= OnContentPropertyChanged;
        if (newValue is IBackNavigable newBack) newBack.PropertyChanged += OnContentPropertyChanged;
        CloseDialog();
        UpdateCanGoBack();
    }

    private void OnContentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IBackNavigable.CanGoBack) && sender == Current) UpdateCanGoBack();
    }

    private void UpdateCanGoBack() => CanGoBack = Player is not null || (Current is IBackNavigable back && back.CanGoBack);

    /// <summary>A non-blocking message at the bottom of the window that disappears after a few seconds.</summary>
    public void ShowNotice(string message) => ShowNotice(message, null, null, NoticeDuration);

    /// <summary>A notice with a button, up a little longer. The button goes with the notice: when it's pressed, when its
    /// time is up, when another notice takes its place, or when the screen changes (it belongs to that session).</summary>
    public void ShowNotice(string message, string actionLabel, Action action) =>
        ShowNotice(message, actionLabel, action, ActionNoticeDuration);

    private void ShowNotice(string message, string? actionLabel, Action? action, TimeSpan duration)
    {
        Notice = message;
        NoticeAction = actionLabel;
        _noticeAction = action;
        _noticeTimer?.Dispose();
        var shown = ++_noticeCount;
        _noticeTimer = time.CreateTimer(_ => OnUi(() =>
        {
            if (shown == _noticeCount) ClearNotice(); // not a newer one
        }), null, duration, Timeout.InfiniteTimeSpan);
    }

    private int _noticeCount;

    private void ClearNotice()
    {
        Notice = null;
        NoticeAction = null;
        _noticeAction = null;
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void RunNoticeAction()
    {
        var action = _noticeAction;
        ClearNotice();
        action?.Invoke();
    }

    // SessionGuard can trigger this from a background continuation, so the screen is built on the UI thread too. A
    // player still open is closed first (it reports its stop); the screen it covered is going away, so it isn't
    // refreshed.
    private void Show(RootScreen screen, Func<ObservableObject> create, bool keepShell = false) => OnUi(() =>
    {
        var content = create();
        if (_noticeAction is not null) ClearNotice();
        if (Player is { } player)
        {
            _refreshAfterPlayer = false;
            player.CloseAsync().Forget();
        }
        if (keepShell && _heldShell is null && Screen == RootScreen.Shell)
        {
            _heldShell = Current; // waits unclosed under the login
        }
        else
        {
            (Current as IClosable)?.Close();
            if (!keepShell) CloseHeldShell();
        }
        Current = content;
        Screen = screen;
    });

    private void CloseHeldShell()
    {
        (_heldShell as IClosable)?.Close();
        _heldShell = null;
    }

    private void OnUi(Action action) => _ui.Run(action);
}
