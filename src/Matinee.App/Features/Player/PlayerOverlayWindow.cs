using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Player;

/// <summary>The owned, borderless, transparent window the controls are drawn in, kept over the video by
/// <see cref="Platform.Windows.OverlayLink"/> (which sets its window style). Keys pressed while it has focus go to the
/// same player handler as the main window's. Closing it on its own (Alt+F4 while it has focus) closes the main window
/// instead, so the video never keeps playing without its controls.</summary>
public sealed class PlayerOverlayWindow : Window
{
    // A menu is a window of its own, and has the keyboard while it's open. (In tests it lies over this window, which hears no
    // more of its keys than of the other's.)
    static PlayerOverlayWindow()
    {
        Listen<PopupRoot>();
        Listen<OverlayPopupHost>();

        static void Listen<T>() where T : Control
        {
            KeyDownEvent.AddClassHandler<T>((menu, e) => Of(menu)?.OnKeyDown(menu, e), RoutingStrategies.Tunnel);
            KeyUpEvent.AddClassHandler<T>((menu, e) => Of(menu)?.OnKeyUp(menu, e), RoutingStrategies.Tunnel);
            PointerPressedEvent.AddClassHandler<T>((menu, _) => (Of(menu)?.Content as PlayerOverlayView)?.OnPointerPressed(), RoutingStrategies.Tunnel);
        }

        static PlayerOverlayWindow? Of(Control menu)
        {
            var window = TopLevel.GetTopLevel(menu);
            while (window is PopupRoot { ParentTopLevel: var parent }) window = parent;
            return window as PlayerOverlayWindow;
        }
    }

    public PlayerOverlayWindow()
    {
        Title = "Matinee";
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; // over a video, whatever the app's theme
        // See-through (1/255 alpha, still hit-tested): the theme's opaque window background would hide the video.
        Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(1, 0, 0, 0));
        Content = new PlayerOverlayView();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) =>
        {
            if (Owner is Window owner) ForgetHeldKeyOnceInactive(owner, DataContext as PlayerViewModel);
        };
        Activated += (_, _) => RestoreFocus();
        Opened += (_, _) =>
        {
            if (Owner is not Window owner) return;
            void OnOwnerActivated(object? sender, EventArgs e) => RestoreFocus();
            owner.Activated += OnOwnerActivated;
            Closed += (_, _) => owner.Activated -= OnOwnerActivated;
        };
        AddHandler(PointerPressedEvent, (_, _) => ((PlayerOverlayView)Content).OnPointerPressed(), RoutingStrategies.Tunnel);
        // The mouse back button over the video closes the player, as it goes back everywhere else.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsXButton1Pressed || DataContext is not PlayerViewModel player) return;
            e.Handled = true;
            player.CloseAsync().Forget();
        }, RoutingStrategies.Tunnel);
        // A click on it while another app is in front brings Matinee forward: OverlayLink, on WM_MOUSEACTIVATE.
        PointerExited += (_, _) => (DataContext as PlayerViewModel)?.OnPointerExited();
    }

    // Once the change is over: the window that loses the keyboard drops the focus.
    private void RestoreFocus() => Dispatcher.UIThread.Post(() => (Content as PlayerOverlayView)?.OnActivated());

    /// <summary>One of the player's windows (<paramref name="main"/> or its overlay) lost the keyboard. Unless the other one
    /// got it, as when fullscreen hands it from the overlay back to the main window, a held key's release may go to
    /// another app. Looked at once the change is over: the one is deactivated before the other is activated.</summary>
    internal static void ForgetHeldKeyOnceInactive(Window main, PlayerViewModel? player)
    {
        if (player is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!main.IsActive && !main.OwnedWindows.Any(w => w.IsActive)) player.Input.ForgetHeldKeys();
        });
    }

    /// <summary>Set by the player view just before it closes the overlay itself.</summary>
    public bool AllowClose { get; set; }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var ownerGoing = e.CloseReason is WindowCloseReason.OwnerWindowClosing or WindowCloseReason.ApplicationShutdown
            or WindowCloseReason.OSShutdown;
        if (!AllowClose && !ownerGoing && Owner is Window owner)
        {
            e.Cancel = true;
            owner.Close(); // stops playback first (MainWindow), then closes the app
        }
        base.OnClosing(e);
    }

    private void OnKeyUp(object? sender, KeyEventArgs e) => (DataContext as PlayerViewModel)?.Input.HandleKeyUp(e.Key, e.PhysicalKey);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is PlayerViewModel player && player.Input.HandleKey(e.Key, e.KeyModifiers, e.PhysicalKey)) e.Handled = true;
    }
}
