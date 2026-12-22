using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Shell;

public partial class ShellView : UserControl
{
    /// <summary>How far the list of libraries fades out at an edge with more behind it.</summary>
    private const double FadeHeight = 24;

    public ShellView()
    {
        InitializeComponent();
        RailScroller.ScrollChanged += (_, _) => FadeRailEdges();
        ToolTip.AddToolTipOpeningHandler(RailPanel, OnRailTipOpening);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (DataContext is ShellViewModel shell) shell.RailState.IsWide = e.NewSize.Width >= RailState.MinOpenWidth;
    }

    /// <summary>Fades the top or bottom of the libraries while there are more that way.</summary>
    private void FadeRailEdges()
    {
        var (offset, height) = (RailScroller.Offset.Y, RailScroller.Viewport.Height);
        var (above, below) = (offset > 0.5, offset + height < RailScroller.Extent.Height - 0.5);
        if (height <= 0 || !(above || below))
        {
            RailScroller.OpacityMask = null;
            return;
        }
        var fade = Math.Min(FadeHeight / height, 0.5);
        RailScroller.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(above ? Colors.Transparent : Colors.Black, 0),
                new GradientStop(Colors.Black, fade),
                new GradientStop(Colors.Black, 1 - fade),
                new GradientStop(below ? Colors.Transparent : Colors.Black, 1),
            },
        };
    }

    /// <summary>An entry's tooltip is its name, so an open rail shows it only when the name beside the icon is cut
    /// off.</summary>
    private void OnRailTipOpening(object? sender, CancelRoutedEventArgs e)
    {
        if (e.Source is not Button { DataContext: RailItem } button) return;
        var name = button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("railName"));
        if (name is { IsVisible: true } && !name.TextLayout.TextLines.Any(l => l.HasCollapsed)) e.Cancel = true;
    }

    /// <summary>Home, Search and Settings always show, so they have no menu.</summary>
    private void OnRailMenuRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Button { DataContext: RailItem { HideCommand: null } }) e.Handled = true;
    }

    /// <summary>Choosing a row or Add a server closes the flyout, once the click is done: a button raises Click before it
    /// reads its command, and hiding the flyout here would take the button out of the tree and its bound command with
    /// it, so the click would do nothing.</summary>
    private void OnServerFlyoutClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ServerButton.Flyout?.Hide());

    private void OnProfileFlyoutClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ProfileButton.Flyout?.Hide());

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // After the first frame: the window paints before any request goes to the server.
        if (DataContext is ShellViewModel shell)
            Dispatcher.UIThread.Post(() => shell.StartAsync().Forget(), DispatcherPriority.Background);
    }
}
