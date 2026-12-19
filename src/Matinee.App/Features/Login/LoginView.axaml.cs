using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Matinee.App.Features.Login;

public partial class LoginView : UserControl
{
    private LoginViewModel? _vm;

    public LoginView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ServerBox.Focus();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as LoginViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
    }

    // Keep the caret where the user types next: the user name once the server answers, the address again after Change.
    // Posted so the target's panel has become visible (bindings update before layout).
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LoginViewModel.Step) || _vm is null) return;
        var target = _vm.Step switch
        {
            LoginStep.Server => ServerBox,
            LoginStep.Credentials => UsernameBox,
            _ => null,
        };
        if (target is not null) Dispatcher.UIThread.Post(() => target.Focus(), DispatcherPriority.Loaded);
    }
}
