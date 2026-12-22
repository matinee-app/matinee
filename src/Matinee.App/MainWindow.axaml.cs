using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Matinee.App.Features.Shell;
using Matinee.App.Controls;
using Matinee.App.Focusing;
using Matinee.App.Gamepads;
using Matinee.App.Navigation;
using Matinee.App.Diagnostics;
using Matinee.App.Platform;
using Matinee.App.Shortcuts;
using Matinee.Core.Settings;
using Avalonia;

namespace Matinee.App;

/// <summary>
/// Key handling: while playing, every key goes to the player first (tunnel, so a hidden focused control can't take
/// Space or the arrows). Otherwise Esc goes back on the bubble route, so an open ComboBox dropdown or flyout consumes
/// it first; mouse back and the Back shortcut (Alt+Left) stay on the tunnel route, unless that shortcut was changed to one
/// a text box may want first.
/// </summary>
public partial class MainWindow : Window
{
    private RootViewModel? _root;
    private WindowState _stateBeforeFullscreen = WindowState.Normal;
    private WindowState _lastShownState = WindowState.Normal; // the last Normal or Maximized, for closing while minimized
    private bool _closeAfterPlayer;

    /// <summary>
    /// Why the close this window put off (to stop the player first) was asked for. The close it then makes itself
    /// (<see cref="Window.Close()"/>, <see cref="WindowCloseReason.WindowClosing"/>) is that same close: an operating
    /// system's close stays one for the session watcher. An operating system's reason, once put off, is kept.
    /// </summary>
    public WindowCloseReason? DeferredCloseReason { get; private set; }

    /// <summary>The operating system called off the end it asked for: the close put off is the app's own from now on.</summary>
    public void ForgetDeferredCloseReason() => DeferredCloseReason = null;

    public MainWindow()
    {
        InitializeComponent();
        _screenFocus = new ScreenFocus(Layers, () => Shell is null && _root is { Player: null, Dialog: null });
        _dialogFocus = new ScreenFocus(DialogHost, () => _root?.Dialog is not null);
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKeyDownBubble, RoutingStrategies.Bubble);
        AddHandler(KeyUpEvent, (_, e) => _heldKeys.Remove(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(GotFocusEvent, OnBoxFocused);
        Deactivated += (_, _) => _heldKeys.Clear(); // the release goes to another window
        AddHandler(KeyUpEvent, (_, e) => Root?.Player?.Input.HandleKeyUp(e.Key, e.PhysicalKey), RoutingStrategies.Tunnel);
        Deactivated += (_, _) => Features.Player.PlayerOverlayWindow.ForgetHeldKeyOnceInactive(this, Root?.Player);
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, _) => InputWas(keyboard: false), RoutingStrategies.Tunnel);
        PositionChanged += (_, _) => TrackNormalBounds();
        SizeChanged += (_, _) => TrackNormalBounds();
    }

    // ---- Remembered size and position ----

    private UiStateStore? _uiState;
    private PixelRect? _normalBounds; // the last bounds in the normal state, in screen pixels

    /// <summary>Where the window's placement is kept. Setting it (before the window is shown, and before the data context,
    /// which may make it fullscreen) restores the saved placement, moved onto a connected screen when its monitor is gone.</summary>
    public UiStateStore? UiState
    {
        get => _uiState;
        init
        {
            _uiState = value;
            if (value?.Load().Window is { } saved) Restore(saved);
        }
    }

    private void Restore(WindowPlacement saved)
    {
        var screens = Screens.All;
        if (screens.Count == 0) return;
        var primary = screens.FirstOrDefault(s => s.IsPrimary) ?? screens[0];
        var fit = WindowPlacementRules.Fit(saved, screens.Select(s => Area(s.WorkingArea)).ToList(), Area(primary.WorkingArea));
        var target = Screens.ScreenFromPoint(new PixelPoint(fit.X + fit.Width / 2, fit.Y + 20)) ?? primary;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(fit.X, fit.Y);
        Width = Math.Max(MinWidth, fit.Width / target.Scaling);
        Height = Math.Max(MinHeight, fit.Height / target.Scaling);
        _normalBounds = new PixelRect(fit.X, fit.Y, fit.Width, fit.Height);
        if (fit.Maximized) WindowState = WindowState.Maximized;
    }

    private static ScreenArea Area(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change.GetNewValue<WindowState>() is WindowState.Normal or WindowState.Maximized)
            _lastShownState = change.GetNewValue<WindowState>();
        if (change.Property == MenuFocus.HasPanelProperty) SuspendPageFocus();
    }

    private void TrackNormalBounds()
    {
        if (WindowState != WindowState.Normal || !IsVisible || _root?.IsFullscreen == true) return;
        _normalBounds = new PixelRect(Position, PixelSize.FromSize(ClientSize, DesktopScaling));
    }

    /// <summary>Maximized or fullscreen: the normal bounds plus whether it was maximized (fullscreen itself is saved when it
    /// is switched).</summary>
    private void SavePlacement()
    {
        TrackNormalBounds();
        if (_uiState is null || _normalBounds is not { } b) return;
        var state = _root is { IsFullscreen: true } ? WindowState.FullScreen : WindowState;
        var maximized = WindowPlacementRules.SavedAsMaximized(state, _stateBeforeFullscreen, _lastShownState);
        _uiState.SaveWindow(new WindowPlacement(b.X, b.Y, b.Width, b.Height, maximized));
    }

    private RootViewModel? Root => DataContext as RootViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_root is not null)
        {
            _root.PropertyChanged -= OnRootPropertyChanged;
            _root.Shortcuts.RecordingChanged -= SuspendPageFocus;
        }
        _root = Root;
        if (_root is not null)
        {
            _root.PropertyChanged += OnRootPropertyChanged;
            _root.Shortcuts.RecordingChanged += SuspendPageFocus;
        }
        // The system draws the title bar: the window title is the caption ("Matinee", or what's playing).
        if (_root is not null) Title = _root.TitleText;
        if (_root is { IsFullscreen: true }) FollowFullscreen();
    }

    private void FollowFullscreen()
    {
        if (_root is { IsFullscreen: true })
        {
            _stateBeforeFullscreen = _lastShownState;
            WindowState = WindowState.FullScreen;
            return;
        }
        // Maximized, then fullscreen, then minimized and back, it fills the screen but says it is maximized (Avalonia 12.2.2).
        // Maximizing it would then do nothing.
        WindowState = WindowState.FullScreen;
        WindowState = _stateBeforeFullscreen;
    }

    // A menu is a window of its own, or laid over this one, and this one isn't told of the keys used there: the release of
    // the key that opened it, and the press that closes it and may be held on.
    static MainWindow()
    {
        DropdownWheel.ScrollsThePage();
        WatchActivation();
        KeyDownEvent.AddClassHandler<PopupRoot>(OnKeyDownInPopup, RoutingStrategies.Tunnel, handledEventsToo: true);
        KeyDownEvent.AddClassHandler<OverlayPopupHost>(OnKeyDownInPopup, RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerPressedEvent.AddClassHandler<PopupRoot>((popup, _) => WindowOf(popup)?.InputWas(keyboard: false), RoutingStrategies.Tunnel, handledEventsToo: true);
        KeyUpEvent.AddClassHandler<PopupRoot>((popup, e) => WindowOf(popup)?._heldKeys.Remove(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);
        KeyUpEvent.AddClassHandler<OverlayPopupHost>((popup, e) => WindowOf(popup)?._heldKeys.Remove(e.Key), RoutingStrategies.Tunnel, handledEventsToo: true);

        static void OnKeyDownInPopup(Visual popup, KeyEventArgs e)
        {
            if (WindowOf(popup) is not { } window) return;
            window.Note(e);
            if (window._isRepeat && e.Key == Key.Enter) e.Handled = true; // held since it opened the menu
            if (window.Root?.Player is null && NavKeys.ActionOf(e.Key, e.KeyModifiers) is not null) window.InputWas(keyboard: true);
        }

        static MainWindow? WindowOf(Visual popup)
        {
            var window = TopLevel.GetTopLevel(popup);
            while (window is PopupRoot { ParentTopLevel: var parent }) window = parent;
            return window as MainWindow;
        }
    }

    // Avalonia doesn't say which presses are repeats of a held key.
    private readonly HashSet<Key> _heldKeys = [];
    private KeyEventArgs? _press; // the last one
    private bool _isRepeat; // whether that is a held key's
    private bool _escGoesBack, _escClosedKeyboard; // what the Esc that is down now began with

    /// <returns>True when it was down already.</returns>
    private bool KeyIsDown(Key key)
    {
        var isRepeat = !_heldKeys.Add(key);
        if (key == Key.Escape && !isRepeat) (_escGoesBack, _escClosedKeyboard) = (false, false);
        return isRepeat;
    }

    /// <summary>One press passes here more than once where a popup is part of what opened it: a dropdown of its page, a
    /// submenu of its menu. Counted again, it would look like a held key.</summary>
    private void Note(KeyEventArgs press)
    {
        if (press == _press) return;
        _press = press;
        _gamepadWasLast = press is PadKeyEventArgs;
        _isRepeat = KeyIsDown(press.Key);
    }

    // The keyboard where no shell shows, and in a dialog.
    private readonly ScreenFocus _screenFocus, _dialogFocus;

    private bool _keyboard; // what was used last

    private void InputWas(bool keyboard)
    {
        _keyboard = keyboard;
        if (!keyboard) _gamepadWasLast = false;
        SetValue(MenuFocus.UsesKeyboardProperty, keyboard);
        Shell?.PageFocus.InputWas(keyboard);
        _screenFocus.InputWas(keyboard);
        _dialogFocus.InputWas(keyboard);
    }

    private void OnKeyDownTunnel(object? sender, KeyEventArgs e)
    {
        Note(e);
        _screenFocus.Navigator.LeavesTextBoxes = _dialogFocus.Navigator.LeavesTextBoxes = e is PadKeyEventArgs;
        // Only a key that is about the focus: volume, a shortcut or pausing say nothing about how someone finds their way.
        if (Root?.Player is null && NavKeys.ActionOf(e.Key, e.KeyModifiers) is { } way
            && (way is not (NavAction.Select or NavAction.Menu) || FocusManager?.GetFocusedElement() is not null))
            InputWas(keyboard: true);
        // Held, Enter would open something and then press what the focus starts on there.
        if (e.Key == Key.Enter && _isRepeat && Root is { Player: null } or { Dialog: not null })
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && (TypesOnScreen || (_isRepeat && _escClosedKeyboard)))
        {
            _screenKeyboard?.Close(); // and nothing else, however long it is held
            _escClosedKeyboard = e.Handled = true;
            return;
        }
        if (Root?.Dialog is { } dialog)
        {
            // A dialog owns the keyboard: Esc cancels it, and nothing reaches the page or the player under it.
            if (e.Key == Key.Escape)
            {
                dialog.CancelCommand.Execute(null);
                e.Handled = true; // not also "back" once it has closed
            }
            else if (NavKeys.ActionOf(e.Key, e.KeyModifiers) is { } action && _dialogFocus.HandleKey(action, _isRepeat))
            {
                e.Handled = true;
            }
            else if (RunShortcut(e, beatsTextEditing: true))
            {
                e.Handled = true;
            }
            return;
        }
        if (Root?.Player is { } player)
        {
            // The player has a shortcut of its own for closing it (Alt+Left too), from either window.
            if (player.Input.HandleKey(e.Key, e.KeyModifiers, e.PhysicalKey)) e.Handled = true;
            return;
        }
        if (RunShortcut(e, beatsTextEditing: true) || Navigate(e)) e.Handled = true;
    }

    /// <summary>Tab and the arrows move the focus. On the way down, before the controls: a scroll viewer would scroll with the
    /// arrow, and take the focused card out of the list with it.</summary>
    private bool Navigate(KeyEventArgs e)
    {
        if (Root?.Shortcuts.IsRecording != false || NavKeys.ActionOf(e.Key, e.KeyModifiers) is not { } action) return false;
        if (Shell is not { } shell) return _screenFocus.HandleKey(action, _isRepeat);
        shell.Keyboard.LeavesTextBoxes = e is PadKeyEventArgs;
        shell.Keyboard.Below = NoticeButton; // the notice is the window's, over any screen
        return shell.HandleKey(action, _isRepeat);
    }

    private ShellView? Shell => ShellHost.Presenter?.Child as ShellView;

    /// <summary>The shortcuts outside the player. Handled at the window, so they work with nothing focused too. Those that
    /// beat text editing run on the way down; the others once the focused control has passed on the key.</summary>
    private bool RunShortcut(KeyEventArgs e, bool beatsTextEditing)
    {
        if (e is PadKeyEventArgs || Root is not { Shortcuts: { IsRecording: false } shortcuts } root) return false;
        var chord = KeyChord.From(e.Key, e.KeyModifiers, e.PhysicalKey);
        if (chord.BeatsTextEditing != beatsTextEditing || shortcuts.Set.Find(ShortcutGroup.App, chord)?.App is not { } command) return false;
        if (command == AppCommand.ToggleFullscreen)
        {
            if (!_isRepeat) root.ToggleFullscreenCommand.Execute(null);
            return true;
        }
        if (root.Dialog is not null) return false; // it has the keyboard
        return command == AppCommand.Back ? root.TryGoBack() : root.Current is ShellViewModel shell && shell.Run(command);
    }

    private void OnKeyDownBubble(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Root is not { } root || root is { Player: not null, Dialog: null }) return;
        if (RunShortcut(e, beatsTextEditing: false) || (root.Dialog is null && e.Key == Key.Escape && !root.Shortcuts.IsRecording && Escape(root))) e.Handled = true;
    }

    /// <summary>Back; where there is nothing to go back to, between the page and the rail. Held, it goes on going back if that
    /// is what it began with, and not when it began by closing a menu, say.</summary>
    private bool Escape(RootViewModel root)
    {
        if (_isRepeat && !_escGoesBack) return true;
        if (Shell is { } shell && shell.IsInRail(shell.Keyboard.Focused)) return _isRepeat || shell.SwitchBetweenRailAndPage();
        _escGoesBack = root.TryGoBack();
        return _escGoesBack || (!_isRepeat && Shell?.SwitchBetweenRailAndPage() == true);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        InputWas(keyboard: false);
        if (Root?.Dialog is null && e.GetCurrentPoint(this).Properties.IsXButton1Pressed && Root?.TryGoBack() == true) e.Handled = true;
    }

    /// <summary>Pinned playback keeps the window on top.</summary>
    private void OnRootPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_root is null) return;
        if (e.PropertyName == nameof(RootViewModel.TitleText))
        {
            Title = _root.TitleText;
            return;
        }
        if (e.PropertyName == nameof(RootViewModel.IsPinnedPlayback))
        {
            Topmost = _root.IsPinnedPlayback; // the owned controls overlay rides above it
            return;
        }
        if (e.PropertyName == nameof(RootViewModel.Current))
        {
            Dispatcher.UIThread.Post(ShowFocusInShell, DispatcherPriority.Loaded); // its view is made by the next layout
            return;
        }
        if (e.PropertyName is nameof(RootViewModel.Player) or nameof(RootViewModel.Dialog))
        {
            _screenKeyboard?.Close();
            TakeOverFromPlayer();
            SuspendPageFocus();
            return;
        }
        if (e.PropertyName == nameof(RootViewModel.IsFullscreen)) FollowFullscreen();
    }

    private Features.Player.PlayerInput? _playerInput; // of the player that is open

    /// <summary>A player opened or closed. Its controls have a window of their own, so what was pressed there, and how it was
    /// used, only the player knows.</summary>
    private void TakeOverFromPlayer()
    {
        var (before, now) = (_playerInput, _root?.Player?.Input);
        if (before == now) return;
        _gamepad?.LetGo(); // first: what is held here is passed on below
        _playerInput = now;
        if (before is not null)
        {
            _heldKeys.Clear();
            _heldKeys.UnionWith(before.HeldKeys);
            if (before.UsedKeyboard is { } keyboard) InputWas(keyboard);
        }
        now?.AreHeld(_heldKeys);
    }

    /// <summary>From a screen without the rail, with the keyboard: the shell doesn't know yet how the user got there.</summary>
    private void ShowFocusInShell()
    {
        if (!_keyboard || Shell is not { } shell || shell.Keyboard.Focused is not null) return;
        shell.PageFocus.InputWas(keyboard: true);
        shell.PageFocus.GoToPage();
    }

    /// <summary>The page doesn't look after its focus while something else has the keyboard. While a shortcut is being recorded
    /// too: the button that had the focus is hidden until then.</summary>
    private void SuspendPageFocus()
    {
        if (Shell is { } shell) shell.PageFocus.IsSuspended = GetValue(MenuFocus.HasPanelProperty) || _root is not { Player: null, Dialog: null, Shortcuts.IsRecording: false };
    }

    /// <summary>Closing while playing: stop first (reports the stop, at most a few seconds, and destroys mpv before its
    /// window), then close.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (Root?.Player is { } player && !_closeAfterPlayer)
        {
            e.Cancel = true;
            if (DeferredCloseReason != WindowCloseReason.OSShutdown) DeferredCloseReason = e.CloseReason;
            ClosePlayerThenWindowAsync(player).Forget();
        }
        base.OnClosing(e);
        if (!e.Cancel) SavePlacement();
    }

    /// <summary>The shell's pages are closed, so one with unsaved input (typed keywords) saves it. Best effort: the
    /// save is started, not awaited.</summary>
    protected override void OnClosed(EventArgs e)
    {
        (Root?.Current as IClosable)?.Close();
        base.OnClosed(e);
    }

    private async Task ClosePlayerThenWindowAsync(Features.Player.PlayerViewModel player)
    {
        try
        {
            await player.CloseAsync();
        }
        finally
        {
            // Whatever happened while stopping, the next close goes through.
            _closeAfterPlayer = true;
            Dispatcher.UIThread.Post(Close);
        }
    }
}
