using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Matinee.App.Platform.Windows;

/// <summary>
/// Keeps the controls overlay window exactly over the video area of the main window, and makes the two behave as one
/// window for activation. These are the video overlay spike's workarounds (docs/superpowers/spikes/2026-11-17-video-overlay.md):
/// <list type="number">
/// <item>Placement from the main window's client rect in physical pixels, on <c>WM_WINDOWPOSCHANGED</c> (the video
/// child's own rect is stale until Avalonia's layout pass), plus Avalonia's move/size/DPI/state events.</item>
/// <item>One activation unit: the overlay never shows activated and has <c>WS_EX_NOACTIVATE</c>; when a click on it
/// activates it anyway (Avalonia calls SetFocus), the main frame keeps painting active, and paints inactive only when
/// the overlay loses activation to another app.</item>
/// </list>
/// Avalonia still raises <c>Deactivated</c> on the main window while the overlay is active: use <see cref="IsAppActive"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class OverlayLink : IDisposable
{
    private readonly Window _main;
    private readonly Window _overlay;
    private readonly nint _mainHwnd;
    private readonly Win32Properties.CustomWndProcHookCallback _mainHook;
    private readonly Win32Properties.CustomWndProcHookCallback _overlayHook;
    private nint _overlayHwnd;
    private readonly ActivationTracker _activation = new();
    private bool _disposed;

    public OverlayLink(Window main, Window overlay)
    {
        _main = main;
        _overlay = overlay;
        _mainHwnd = main.TryGetPlatformHandle()?.Handle ?? 0;

        overlay.WindowDecorations = WindowDecorations.None;
        overlay.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        overlay.ShowInTaskbar = false;
        overlay.ShowActivated = false;   // Show(owner) would otherwise activate the overlay
        overlay.CanResize = false;
        // 1/255 alpha: invisible but still hit-tested. Assigned outright: the theme already gives every Window an opaque
        // background, which would cover the video.
        overlay.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        _mainHook = MainWndProc;
        _overlayHook = OverlayWndProc;
        WndProcHookChain.Add(main, _mainHook);
        WndProcHookChain.Add(overlay, _overlayHook);

        main.PositionChanged += OnMainMoved;
        main.Resized += OnMainResized;
        main.ScalingChanged += OnMainScalingChanged;
        main.PropertyChanged += OnMainPropertyChanged;
        overlay.Opened += OnOverlayOpened;
        overlay.ScalingChanged += OnOverlayScalingChanged;

        overlay.Show(main); // owned: stays above the owner, hides and minimizes with it
    }

    /// <summary>The app is active when either window is. Never use <c>MainWindow.IsActive</c> alone.</summary>
    public bool IsAppActive => _main.IsActive || _overlay.IsActive;

    /// <summary>Places the overlay over the main window's client area (the system title bar is outside it).</summary>
    public void Sync()
    {
        if (_disposed || _overlayHwnd == 0 || _mainHwnd == 0) return;
        if (!Win32.GetClientRect(_mainHwnd, out var rc)) return;
        var origin = new Win32.POINT();
        Win32.ClientToScreen(_mainHwnd, ref origin);
        var rect = OverlayPlacement.Compute(new PixelPoint(origin.X, origin.Y),
            new PixelSize(rc.Right - rc.Left, rc.Bottom - rc.Top), _main.RenderScaling, _main.OffScreenMargin);
        Win32.SetWindowPos(_overlayHwnd, 0, rect.X, rect.Y, rect.Width, rect.Height,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
    }

    private nint MainWndProc(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32.WM_WINDOWPOSCHANGED) Sync();
        if (msg == Win32.WM_ACTIVATE && (wParam & 0xFFFF) != Win32.WA_INACTIVE) _activation.MainActivated();
        if (msg == Win32.WM_NCACTIVATE && _activation.KeepMainFrameActive(activating: wParam != 0))
        {
            handled = true;
            return 1; // TRUE without default processing: the frame stays drawn as active
        }
        return 0;
    }

    private nint OverlayWndProc(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32.WM_MOUSEACTIVATE:
                // Avalonia's SetFocus follows on the button-down. A click on the video while another app is in front:
                // the overlay never activates itself, and Avalonia's SetFocus only activates it inside Matinee, so the
                // keyboard would stay with that app. Matinee received this click, so Windows lets it come to the
                // foreground. Answered MA_NOACTIVATE: see ActivationTracker.OverlayMouseActivate for why the default
                // answer could swallow the click.
                var answer = _activation.OverlayMouseActivate(bringForward: () =>
                {
                    var foreground = Win32.GetForegroundWindow();
                    if (foreground != _mainHwnd && foreground != _overlayHwnd) Win32.SetForegroundWindow(_mainHwnd);
                });
                handled = true;
                return answer;
            case Win32.WM_ACTIVATE when (wParam & 0xFFFF) == Win32.WA_INACTIVE:
                _activation.OverlayDeactivated();
                // The overlay lost activation to another app: let the main frame paint inactive now.
                if (lParam != _mainHwnd) Win32.SendMessage(_mainHwnd, Win32.WM_NCACTIVATE, 0, 0);
                break;
        }
        return 0;
    }

    private void OnOverlayOpened(object? sender, EventArgs e)
    {
        _overlayHwnd = _overlay.TryGetPlatformHandle()?.Handle ?? 0;
        if (_overlayHwnd != 0)
        {
            var ex = Win32.GetWindowLongPtr(_overlayHwnd, Win32.GWL_EXSTYLE);
            Win32.SetWindowLongPtr(_overlayHwnd, Win32.GWL_EXSTYLE, ex | (nint)Win32.WS_EX_NOACTIVATE);
        }
        Sync();
    }

    private void OnMainMoved(object? sender, PixelPointEventArgs e) => Sync();

    private void OnMainResized(object? sender, WindowResizedEventArgs e) => Sync();

    private void OnMainScalingChanged(object? sender, EventArgs e) => Sync();

    /// <summary>Windows proposes the overlay a size of its own then, and Avalonia takes it once it has told of the scaling.</summary>
    private void OnOverlayScalingChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (_disposed) return;
        Sync();
        FullscreenFit.LayOutForItsSize(_overlay);
    }, DispatcherPriority.Send);

    private void OnMainPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Window.WindowStateProperty) return;
        Sync();
        // Fullscreen and maximize finish over several messages: settle once more after they're processed.
        Dispatcher.UIThread.Post(Sync, DispatcherPriority.Background);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _main.PositionChanged -= OnMainMoved;
        _main.Resized -= OnMainResized;
        _main.ScalingChanged -= OnMainScalingChanged;
        _main.PropertyChanged -= OnMainPropertyChanged;
        _overlay.Opened -= OnOverlayOpened;
        _overlay.ScalingChanged -= OnOverlayScalingChanged;
        WndProcHookChain.Remove(_main, _mainHook);
        WndProcHookChain.Remove(_overlay, _overlayHook);
        _overlay.Close();
    }
}
