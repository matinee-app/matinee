using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Shell;

public partial class ShellView : UserControl
{
    public ShellView() => InitializeComponent();

    /// <summary>Choosing a row or Add a server closes the flyout.</summary>
    private void OnServerFlyoutClick(object? sender, RoutedEventArgs e) => ServerButton.Flyout?.Hide();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // After the first frame: the window paints before any request goes to the server.
        if (DataContext is ShellViewModel shell)
            Dispatcher.UIThread.Post(() => shell.StartAsync().Forget(), DispatcherPriority.Background);
    }
}
