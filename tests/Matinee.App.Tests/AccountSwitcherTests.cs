using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Shell;

namespace Matinee.App.Tests;

public sealed class AccountSwitcherTests
{
    private static readonly AccountEntry Alex = new("a1", "Home Jellyfin", "alex", "http://a/", false);
    private static readonly AccountEntry Bob = new("b1", "Den", "bob", "http://b/", true);

    private sealed partial class Accounts : ObservableObject, IAccounts
    {
        public IReadOnlyList<AccountEntry> SignedIn { get; private set; } = [Alex, Bob];
        public AccountEntry? Current => SignedIn.FirstOrDefault(a => a.IsCurrent);
        public bool IsBusy { get; private set; }
        public string? SigningOutId => null;
        public IReadOnlyList<AccountEntry> NotSignedIn => [];
        public string? RemovingId => null;
        public void SignIn(string accountId) { }
        public Task RemoveAsync(string accountId) => Task.CompletedTask;
        public List<string> Switched { get; } = [];
        public int Added { get; private set; }

        public Task SwitchToAsync(string accountId)
        {
            Switched.Add(accountId);
            return Task.CompletedTask;
        }

        public void AddServer() => Added++;
        public Task SignOutAsync(string accountId) => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string title, string message, string confirmLabel) => Task.FromResult(true);

        public void Set(params AccountEntry[] entries)
        {
            SignedIn = entries;
            OnPropertyChanged(nameof(SignedIn));
            OnPropertyChanged(nameof(Current));
        }

        public void SetBusy(bool busy)
        {
            IsBusy = busy;
            OnPropertyChanged(nameof(IsBusy));
        }
    }

    [Fact]
    public void RowsMatchSignedInInOrderWithTheCurrentChecked()
    {
        var vm = new AccountSwitcherViewModel(new Accounts());

        Assert.Equal([Alex, Bob], vm.Rows);
        Assert.Equal([false, true], vm.Rows.Select(r => r.IsCurrent));
        Assert.Equal("DE", vm.Initials);
        Assert.Equal("Server: Den, signed in as bob", vm.ToolTip);
    }

    [Fact]
    public async Task PickingAnotherRowSwitchesAndPickingTheCurrentDoesNot()
    {
        var accounts = new Accounts();
        var vm = new AccountSwitcherViewModel(accounts);

        await vm.PickCommand.ExecuteAsync(Bob);
        Assert.Empty(accounts.Switched);

        await vm.PickCommand.ExecuteAsync(Alex);
        Assert.Equal(["a1"], accounts.Switched);
    }

    [Fact]
    public void AddServerOpensLogin()
    {
        var accounts = new Accounts();
        new AccountSwitcherViewModel(accounts).AddServerCommand.Execute(null);
        Assert.Equal(1, accounts.Added);
    }

    [Fact]
    public void CommandsAreDisabledWhileBusy()
    {
        var accounts = new Accounts();
        var vm = new AccountSwitcherViewModel(accounts);
        Assert.True(vm.PickCommand.CanExecute(Alex));
        Assert.True(vm.AddServerCommand.CanExecute(null));

        accounts.SetBusy(true);
        Assert.False(vm.PickCommand.CanExecute(Alex));
        Assert.False(vm.AddServerCommand.CanExecute(null));

        accounts.SetBusy(false);
        Assert.True(vm.PickCommand.CanExecute(Alex));
        Assert.True(vm.AddServerCommand.CanExecute(null));
    }

    [Fact]
    public void TheListUpdatesWhenTheAccountsChange()
    {
        var accounts = new Accounts();
        var vm = new AccountSwitcherViewModel(accounts);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        accounts.Set(Alex with { IsCurrent = true });

        Assert.Equal([Alex with { IsCurrent = true }], vm.Rows);
        Assert.Equal("HJ", vm.Initials);
        Assert.Equal("Server: Home Jellyfin, signed in as alex", vm.ToolTip);
        Assert.Contains(nameof(AccountSwitcherViewModel.Rows), changed);
    }

    [Fact]
    public void NothingCurrentShowsAQuestionMark()
    {
        var accounts = new Accounts();
        accounts.Set();
        var vm = new AccountSwitcherViewModel(accounts);

        Assert.Equal("?", vm.Initials);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void ToolTipNamesServerAndUser()
    {
        var accounts = new Accounts();
        var vm = new AccountSwitcherViewModel(accounts);
        Assert.Equal("Server: Den, signed in as bob", vm.ToolTip);

        accounts.Set();
        Assert.Equal("Servers", vm.ToolTip);
    }

    [Fact]
    public void ServerNameIsTheCaption()
    {
        var accounts = new Accounts();
        var vm = new AccountSwitcherViewModel(accounts);
        Assert.Equal("Den", vm.ServerName);

        accounts.Set();
        Assert.Equal("", vm.ServerName);
    }
}
