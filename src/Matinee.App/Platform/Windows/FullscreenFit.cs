using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Matinee.App.Platform.Windows;

/// <summary>
/// When the display scaling or the resolution changes: keeps a fullscreen window exactly over its monitor, and any window's
/// content the size of the window.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class FullscreenFit
{
    /// <param name="isFullscreen">Whether it should fill the screen: what the window itself reports can be wrong (see
    /// MainWindow.FollowFullscreen).</param>
    public static void Watch(Window window, Func<bool> isFullscreen)
    {
        // Later: Avalonia tells of the new scaling just before it resizes the window.
        void FitSoon() => Dispatcher.UIThread.Post(() => Fit(window, isFullscreen), DispatcherPriority.Send);
        void OnScreensChanged(object? sender, EventArgs e) => FitSoon();

        window.ScalingChanged += (_, _) => FitSoon();
        window.Screens.Changed += OnScreensChanged;
        window.Closed += (_, _) => window.Screens.Changed -= OnScreensChanged;
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty) FitSoon(); // it may have changed while minimized
        };
    }

    private static void Fit(Window window, Func<bool> isFullscreen)
    {
        if (!window.IsVisible || window.WindowState == WindowState.Minimized) return;
        if (!isFullscreen())
        {
            LayOutForItsSize(window); // maximized, it keeps its size as well
            return;
        }
        // By its corner, which stays in place: too large, it may cover more of the monitor beside it than of its own.
        if ((window.Screens.ScreenFromPoint(window.Position) ?? window.Screens.ScreenFromWindow(window))?.Bounds is not { } screen) return;
        if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || !Win32.GetClientRect(hwnd, out var now)) return;
        if (window.Position != screen.Position || new PixelSize(now.Right, now.Bottom) != screen.Size)
            Win32.SetWindowPos(hwnd, 0, screen.X, screen.Y, screen.Width, screen.Height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        LayOutForItsSize(window);
    }

    /// <summary>After a change of the scaling. Windows doesn't resize a window that fills the screen, so nothing tells Avalonia
    /// (12.2.2) that the same pixels are now fewer or more units: it goes on laying out for the old size, past the edge of the
    /// window or short of it.</summary>
    public static void LayOutForItsSize(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || !Win32.GetClientRect(hwnd, out var now)) return;
        var laidOut = PixelSize.FromSize(window.ClientSize, window.RenderScaling);
        if (Math.Abs(laidOut.Width - now.Right) <= 1 && Math.Abs(laidOut.Height - now.Bottom) <= 1) return;
        const int restored = 0, maximized = 2;
        Win32.SendMessage(hwnd, Win32.WM_SIZE, window.WindowState == WindowState.Maximized ? maximized : restored,
            (now.Bottom << 16) | (now.Right & 0xFFFF));
    }
}
