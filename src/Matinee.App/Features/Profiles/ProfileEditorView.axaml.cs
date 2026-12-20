using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Matinee.App.Features.Profiles;

public partial class ProfileEditorView : UserControl
{
    public ProfileEditorView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        NameBox.Focus();
    }
}
