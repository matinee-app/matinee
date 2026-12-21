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
        InputBox.KeyDown += (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Enter || DataContext is not ConfirmDialogViewModel dialog) return;
            if (dialog.ConfirmCommand.CanExecute(null)) dialog.ConfirmCommand.Execute(null);
            e.Handled = true;
        };
        Backdrop.PointerPressed += (_, e) =>
        {
            (DataContext as ConfirmDialogViewModel)?.CancelCommand.Execute(null);
            e.Handled = true;
        };
    }

    // Focus starts on Cancel, so an Enter that was already on its way when the dialog opened can't confirm; a dialog
    // that asks for text starts in its box: empty, so that Enter can't confirm either, or holding the name to change,
    // selected, where it confirms no change.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is ConfirmDialogViewModel { HasInput: true })
            {
                InputBox.Focus();
                InputBox.SelectAll();
            }
            else
            {
                CancelButton.Focus();
            }
        }, DispatcherPriority.Loaded);
    }
}
