using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Features.Shell;

/// <summary>The rail's server button and its flyout: the signed-in accounts (the current one checked), switching to
/// another, and adding a server. Follows <see cref="IAccounts"/>; every command waits while a change runs.</summary>
public sealed partial class AccountSwitcherViewModel : ObservableObject
{
    private readonly IAccounts _accounts;

    public AccountSwitcherViewModel(IAccounts accounts)
    {
        _accounts = accounts;
        Refresh();
        accounts.PropertyChanged += OnAccountsChanged;
    }

    /// <summary>One row per signed-in account, in the order <see cref="IAccounts.SignedIn"/> gives.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AccountEntry> Rows { get; private set; } = [];

    /// <summary>The current server's initials ("?" while there is none).</summary>
    [ObservableProperty]
    public partial string Initials { get; private set; } = "?";

    /// <summary>The current server's name, the button's caption ("" while there is none).</summary>
    [ObservableProperty]
    public partial string ServerName { get; private set; } = "";

    /// <summary>The current server and user, for the button's tooltip.</summary>
    [ObservableProperty]
    public partial string ToolTip { get; private set; } = "Servers";

    /// <summary>Stops following the accounts (the service lives for the whole app; this shell does not).</summary>
    public void Close() => _accounts.PropertyChanged -= OnAccountsChanged;

    private bool CanAct => !_accounts.IsBusy;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task PickAsync(AccountEntry? entry)
    {
        if (entry is null || entry.IsCurrent) return;
        await _accounts.SwitchToAsync(entry.Id);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void AddServer() => _accounts.AddServer();

    private void OnAccountsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IAccounts.SignedIn) or nameof(IAccounts.Current):
                Refresh();
                break;
            case nameof(IAccounts.IsBusy):
                PickCommand.NotifyCanExecuteChanged();
                AddServerCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    private void Refresh()
    {
        Rows = _accounts.SignedIn;
        var current = _accounts.Current;
        Initials = current is null ? "?" : ServerInitials.For(current.ServerName);
        ServerName = current?.ServerName ?? "";
        ToolTip = current is null ? "Servers" : $"Server: {current.ServerName}, signed in as {current.UserName}";
    }
}
