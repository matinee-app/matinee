using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Matinee.App.Platform.Windows;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Player;

/// <summary>
/// The player inside the main window: the native video window mpv draws into. Once attached it opens the controls
/// overlay window and links it to the main window. It's removed only after the player has closed (mpv destroyed), so
/// the video window always outlives mpv.
/// </summary>
public sealed class PlayerView : UserControl
{
    private readonly Control _video;
    private PlayerViewModel? _vm;
    private nint _pendingHwnd;
    private bool _started;
    private PlayerOverlayWindow? _overlay;
    private OverlayLink? _link;

    public PlayerView()
    {
        Background = Brushes.Black;
        if (OperatingSystem.IsWindows())
        {
            var host = new VideoHost();
            host.ChildCreated += OnVideoWindowCreated;
            host.LayoutUpdated += (_, _) =>
            {
                if (OperatingSystem.IsWindows()) _link?.Sync(); // the spike resynced on the video host's layout too
            };
            _video = host;
        }
        else
        {
            _video = new Border(); // Matinee v1 is Windows-only; other platforms would use mpv's render API.
        }
        Content = _video;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _vm = DataContext as PlayerViewModel;
        if (_overlay is not null) _overlay.DataContext = _vm;
        TryStart();
    }

    private void OnVideoWindowCreated(nint hwnd)
    {
        _pendingHwnd = hwnd;
        TryStart();
    }

    private void TryStart()
    {
        if (_started || _vm is null || _pendingHwnd == 0) return;
        _started = true;
        _vm.StartWithAsync(_pendingHwnd).Forget();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!OperatingSystem.IsWindows()) return;
        if (TopLevel.GetTopLevel(this) is not Window main || main.TryGetPlatformHandle()?.HandleDescriptor != "HWND") return;
        _overlay = new PlayerOverlayWindow { DataContext = _vm };
        _link = new OverlayLink(main, _overlay);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_overlay is not null) _overlay.AllowClose = true;
        if (OperatingSystem.IsWindows()) _link?.Dispose();
        _link = null;
        _overlay = null;
    }
}
