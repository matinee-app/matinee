using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Shell;

public partial class ShellView : UserControl
{
    public ShellView() => InitializeComponent();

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
