using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Matinee.App.Navigation;

public partial class ConfirmDialog : UserControl
{
    public ConfirmDialog()
    {
        InitializeComponent();
        Card.PointerPressed += (_, e) => e.Handled = true; // only the backdrop cancels
        Backdrop.PointerPressed += (_, e) =>
        {
            (DataContext as ConfirmDialogViewModel)?.CancelCommand.Execute(null);
            e.Handled = true;
        };
    }

    // Focus starts on Cancel, so an Enter that was already on its way when the dialog opened can't confirm.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() => CancelButton.Focus(), DispatcherPriority.Loaded);
    }
}
