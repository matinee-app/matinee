using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using Matinee.App.Updates;
using Matinee.Update;
using Microsoft.Extensions.Time.Testing;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Jellyfin.Tests;

namespace Matinee.App.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySecretStore _secrets = new("tok-abc");
    private readonly StubHttpHandler _http = new();

    public void Dispose() => _dir.Dispose();

    private (AppServices Services, SettingsViewModel Account) SignedIn()
    {
        LegacySeed.SeedLegacyAccount(_dir.Path);
        var services = AppServices.Create(new AppEnvironment(_dir.Path, _secrets, _http, _http, TimeProvider.System));
        var shell = Assert.IsType<ShellViewModel>(services.Root.Current);
        return (services, Assert.IsType<SettingsViewModel>(shell.SettingsItem.Create()));
    }

    [AvaloniaFact]
    public void ShowsServerAndUser()
    {
        var (_, account) = SignedIn();

        var row = Assert.Single(account.Accounts);
        Assert.Equal(("Pi", "Signed in as alex", "http://jellyfin.example.com:8096/"), (row.ServerName, row.UserName, row.ServerAddress));
    }

    [AvaloniaFact]
    public async Task SignOutRevokesClearsAndShowsLogin()
    {
        var (services, _) = SignedIn();
        var signedIn = services.Account!;
        _http.Enqueue(System.Net.HttpStatusCode.NoContent);

        await services.Accounts.SignOutAsync(services.Accounts.Current!.Id);

        var logout = Assert.Single(_http.Requests);
        Assert.Equal("/Sessions/Logout", logout.Path);
        Assert.Contains("Token=\"tok-abc\"", logout.Authorization);
        Assert.Contains($"DeviceId=\"{signedIn.DeviceId}\"", logout.Authorization);
        Assert.Empty(_secrets.Tokens);
        Assert.Equal(signedIn, services.Profiles.Load().Current?.Account); // the account and its device id are kept
        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.Null(services.Server);
    }

    [AvaloniaFact]
    public async Task LateAuthExpiryFromOldSessionDoesNotSignOutNewOne()
    {
        var (services, account) = SignedIn();
        var oldShell = Assert.IsType<ShellViewModel>(services.Root.Current);
        oldShell.Selected = oldShell.Search; // a page with work tied to the old session
        var oldPage = oldShell.Pages.Current!;
        _http.Enqueue(System.Net.HttpStatusCode.NoContent); // logout

        await services.Accounts.SignOutAsync(services.Accounts.Current!.Id);
        Assert.True(oldPage.IsClosed); // the old shell's pages were closed

        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        _http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk("""{"User":{"Id":"user-1","Name":"alex"},"AccessToken":"tok-new"}""");
        login.ServerAddress = "jellyfin.example.com:8096";
        await login.ConnectCommand.ExecuteAsync(null);
        login.Username = "alex";
        await login.SignInCommand.ExecuteAsync(null);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        await services.SignInSettled();

        // A slow request from the old shell finally comes back 401.
        await oldShell.Context.Guard.RunAsync(() => throw new Jellyfin.AuthExpiredException());

        Assert.Equal("tok-new", _secrets.Tokens.Values.Single());
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
    }

    [AvaloniaFact]
    public async Task SignOutStillSignsOutWhenServerUnreachable()
    {
        var (services, _) = SignedIn();
        _http.EnqueueException(new HttpRequestException("No route to host"));

        await services.Accounts.SignOutAsync(services.Accounts.Current!.Id);

        Assert.Empty(_secrets.Tokens);
        Assert.Equal(RootScreen.Login, services.Root.Screen);
    }

    private static readonly AccountEntry Home = new("a1", "Home Jellyfin", "mate", "http://home/", false);
    private static readonly AccountEntry Den = new("b1", "Den", "bob", "http://den/", true);

    private static SettingsViewModel Settings(FakeAccounts accounts, out ShellFixture f)
    {
        f = new ShellFixture();
        return new SettingsViewModel(f.Context with { Accounts = accounts });
    }

    [Fact]
    public async Task SignOutAsksFirstWithTheServerAndUserName()
    {
        var accounts = new FakeAccounts(Home, Den);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        await vm.Accounts.Single(r => r.ServerName == "Home Jellyfin").SignOutCommand.ExecuteAsync(null);

        Assert.Equal(("Sign out of Home Jellyfin?", "You'll need your password to sign in as mate again.", "Sign out"),
            Assert.Single(accounts.Asked));
    }

    [Fact]
    public async Task CancelledSignOutDoesNothing()
    {
        var accounts = new FakeAccounts(Home, Den) { Answer = false };
        var vm = Settings(accounts, out var f);
        using var _ = f;

        await vm.Accounts[0].SignOutCommand.ExecuteAsync(null);

        Assert.Empty(accounts.SignedOut);
    }

    [Fact]
    public async Task ConfirmedSignOutSignsOutThatAccount()
    {
        var accounts = new FakeAccounts(Home, Den) { Answer = true };
        var vm = Settings(accounts, out var f);
        using var _ = f;

        await vm.Accounts.Single(r => r.ServerName == "Home Jellyfin").SignOutCommand.ExecuteAsync(null);

        Assert.Equal(["a1"], accounts.SignedOut);
    }

    [Fact]
    public void TheCurrentAccountIsFirst()
    {
        var vm = Settings(new FakeAccounts(Home, Den), out var f);
        using var _ = f;

        Assert.Equal(["Den", "Home Jellyfin"], vm.Accounts.Select(r => r.ServerName));
    }

    [Fact]
    public void TheListFollowsTheAccounts()
    {
        var accounts = new FakeAccounts(Home, Den);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        accounts.Set(Den);

        Assert.Equal(["Den"], vm.Accounts.Select(r => r.ServerName));
    }

    [Fact]
    public void ButtonsAreDisabledWhileBusyAndTheSigningOutRowShowsIt()
    {
        var accounts = new FakeAccounts(Home, Den);
        var vm = Settings(accounts, out var f);
        using var _ = f;
        Assert.True(vm.AddServerCommand.CanExecute(null));
        Assert.All(vm.Accounts, r => Assert.True(r.SignOutCommand.CanExecute(null)));

        accounts.SetBusy(true, "a1");

        Assert.False(vm.AddServerCommand.CanExecute(null));
        Assert.All(vm.Accounts, r => Assert.False(r.SignOutCommand.CanExecute(null)));
        Assert.Equal([false, true], vm.Accounts.Select(r => r.IsBusy));

        accounts.SetBusy(false);

        Assert.True(vm.AddServerCommand.CanExecute(null));
        Assert.All(vm.Accounts, r => Assert.False(r.IsBusy));
    }

    private static readonly AccountEntry Old = new("c1", "Old box", "carol", "http://old/", false);
    private static readonly AccountEntry Attic = new("d1", "Attic", "dave", "http://attic/", false);

    [Fact]
    public void SignedOutAccountsShowAfterTheSignedInOnes()
    {
        var accounts = new FakeAccounts(Home, Den);
        accounts.SetNotSignedIn(Old, Attic);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        Assert.Equal(["Den", "Home Jellyfin"], vm.Accounts.Select(r => r.ServerName));
        Assert.Equal([("Old box", "Not signed in as carol", "http://old/"), ("Attic", "Not signed in as dave", "http://attic/")],
            vm.NotSignedInAccounts.Select(r => (r.ServerName, r.UserName, r.ServerAddress)));

        accounts.SetNotSignedIn(Attic);
        Assert.Equal(["Attic"], vm.NotSignedInAccounts.Select(r => r.ServerName));
    }

    [Fact]
    public async Task RemoveAsksFirstAndRemovesOnYes()
    {
        var accounts = new FakeAccounts(Den) { Answer = true };
        accounts.SetNotSignedIn(Old);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        await vm.NotSignedInAccounts.Single().RemoveCommand.ExecuteAsync(null);

        Assert.Equal(("Remove Old box?",
                "Matinee forgets this account and your choices for it (track picks, library sort and filter). Signing in again starts fresh.",
                "Remove"),
            Assert.Single(accounts.Asked));
        Assert.Equal(["c1"], accounts.Removed);
    }

    [Fact]
    public async Task RemoveDoesNothingOnNo()
    {
        var accounts = new FakeAccounts(Den) { Answer = false };
        accounts.SetNotSignedIn(Old);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        await vm.NotSignedInAccounts.Single().RemoveCommand.ExecuteAsync(null);

        Assert.Single(accounts.Asked);
        Assert.Empty(accounts.Removed);
    }

    [Fact]
    public void SignInOpensLoginForThatAccount()
    {
        var accounts = new FakeAccounts(Den);
        accounts.SetNotSignedIn(Old);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        vm.NotSignedInAccounts.Single().SignInCommand.Execute(null);

        Assert.Equal(["c1"], accounts.SignedInTo);
    }

    [AvaloniaFact]
    public void ARemovingRowShowsRemovingAndEveryButtonWaits()
    {
        var accounts = new FakeAccounts(Den);
        accounts.SetNotSignedIn(Old, Attic);
        var vm = Settings(accounts, out var f);
        using var _ = f;
        vm.Category = SettingsCategory.Accounts;
        var view = new SettingsView { DataContext = vm };
        var window = new Avalonia.Controls.Window { Width = 800, Height = 1400, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        List<(bool Indicator, bool Buttons)> Rows() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view)
            .OfType<Avalonia.Controls.TextBlock>().Where(t => t.Tag is "RemovingIndicator")
            .Select(t => (t.IsVisible, ((Avalonia.Controls.Panel)t.Parent!).Children.OfType<Avalonia.Controls.StackPanel>()
                .Single(p => p.Tag is "SignedOutButtons").IsVisible)).ToList();
        Assert.Equal([(false, true), (false, true)], Rows());

        accounts.SetRemoving(true, "c1");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal([(true, false), (false, true)], Rows());
        var attic = vm.NotSignedInAccounts.Single(r => r.ServerName == "Attic");
        Assert.False(attic.RemoveCommand.CanExecute(null));
        Assert.False(attic.SignInCommand.CanExecute(null));
        Assert.False(vm.Accounts.Single().SignOutCommand.CanExecute(null));
        accounts.SetRemoving(false, null);
        Assert.True(attic.RemoveCommand.CanExecute(null));
        window.Close();
    }

    [AvaloniaFact]
    public void SignedInRowsSignOutAndSignedOutRowsSignInOrRemove()
    {
        var accounts = new FakeAccounts(Den);
        accounts.SetNotSignedIn(Old);
        var vm = Settings(accounts, out var f);
        using var _ = f;
        vm.Category = SettingsCategory.Accounts;
        var view = new SettingsView { DataContext = vm };
        var window = new Avalonia.Controls.Window { Width = 800, Height = 1400, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var buttons = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<Avalonia.Controls.Button>()
            .Where(b => b.IsEffectivelyVisible && b.Content is "Sign out" or "Sign in" or "Remove" or "Add a server")
            .Select(b => (string)b.Content!).ToList();

        Assert.Equal(["Sign out", "Sign in", "Remove", "Add a server"], buttons);
        window.Close();
    }

    [AvaloniaFact]
    public void OnlyTheSigningOutRowShowsItIsBusy()
    {
        var accounts = new FakeAccounts(Home, Den);
        var vm = Settings(accounts, out var f);
        using var _ = f;
        vm.Category = SettingsCategory.Accounts;
        var view = new SettingsView { DataContext = vm };
        var window = new Avalonia.Controls.Window { Width = 800, Height = 1400, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        // The rows, in order (the current account first), as (indicator visible, button visible).
        List<(bool Indicator, bool Button)> Rows() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view)
            .OfType<Avalonia.Controls.Button>().Where(b => b.Content is "Sign out")
            .Select(b => (((Avalonia.Controls.Panel)b.Parent!).Children.OfType<Avalonia.Controls.TextBlock>()
                .Single(t => t.Tag is "SigningOutIndicator").IsVisible, b.IsVisible)).ToList();

        Assert.Equal([(false, true), (false, true)], Rows());

        accounts.SetBusy(true, "a1");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal([(false, true), (true, false)], Rows());
        window.Close();
    }

    [Fact]
    public void TheRowLeadsWithTheServerName()
    {
        var vm = Settings(new FakeAccounts(Den), out var f);
        using var _ = f;

        Assert.Equal(("Den", "Signed in as bob", "http://den/"),
            (vm.Accounts[0].ServerName, vm.Accounts[0].UserName, vm.Accounts[0].ServerAddress));
    }

    [Fact]
    public void AddServerOpensLogin()
    {
        var accounts = new FakeAccounts(Den);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        vm.AddServerCommand.Execute(null);

        Assert.Equal(1, accounts.Added);
    }

    [Fact]
    public void ClosingTheShellStopsTheSwitcherAndSettingsFollowingTheAccounts()
    {
        var accounts = new FakeAccounts(Home, Den);
        using var f = new ShellFixture();
        var shell = new ShellViewModel(f.Context with { Accounts = accounts });
        var settings = Assert.IsType<SettingsViewModel>(shell.SettingsItem.Create());
        shell.Pages.Push(settings);
        var switcher = shell.Switcher!;

        shell.Close();
        accounts.Set(Den);

        Assert.Equal(2, switcher.Rows.Count);
        Assert.Equal(2, settings.Accounts.Count);
    }

    [Fact]
    public void LeavingTheSettingsPageStopsItFollowingTheAccounts()
    {
        var accounts = new FakeAccounts(Home, Den);
        var vm = Settings(accounts, out var f);
        using var _ = f;

        vm.Close();
        accounts.Set(Den);

        Assert.Equal(2, vm.Accounts.Count);
    }

    [Fact]
    public async Task ReenteringSettingsWaitsForTheSaveInFlight()
    {
        // Closing Settings starts exactly such a save (its keywords); a page opened at once must show what it saved.
        using var f = new ShellFixture();
        using var gate = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = Task.Run(() => f.Settings.UpdateAsync(s =>
        {
            entered.TrySetResult();
            gate.Wait();
            return s with { IntroKeywords = ["prologue"] };
        }, CancellationToken.None));
        await entered.Task.WaitAsync(Wait.DefaultTimeout);

        var vm = new SettingsViewModel(f.Context);
        var opening = vm.OnNavigatedToAsync(CancellationToken.None);
        Assert.False(opening.IsCompleted); // held until the save lets go of the file

        gate.Set();
        await opening.WaitAsync(Wait.DefaultTimeout);
        await save;
        Assert.Equal("prologue", vm.IntroKeywordsText);
    }

    [Fact]
    public async Task RefreshOnSettingsKeepsTypedKeywords()
    {
        using var f = new ShellFixture();
        var shell = new ShellViewModel(f.Context);
        shell.Selected = shell.SettingsItem;
        var settings = Assert.IsType<SettingsViewModel>(shell.Pages.Current);
        await settings.CurrentLoad!;

        settings.IntroKeywordsText = "Intro, Opening"; // typed, cursor still in the box: never committed
        await shell.ReloadAllCommand.ExecuteAsync(null);
        await settings.CurrentLoad!;

        var expected = Matinee.Core.Segments.ChapterKeywords.Normalize(["Intro", "Opening"]);
        Assert.Equal(string.Join(", ", expected), settings.IntroKeywordsText);
        Assert.Equal(expected, f.Settings.Load().IntroKeywords);
    }

    private sealed class StubSource(byte[]? manifest, byte[]? signature) : IUpdateSource
    {
        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) =>
            (name == "release.json" ? manifest : signature) is { } bytes ? Task.FromResult(bytes) : throw new IOException("offline");

        public Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    internal static UpdateService UpdatesOver(string version, bool online)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var json = Encoding.UTF8.GetBytes(
            $"{{\"schema\":1,\"version\":\"{version}\",\"tag\":\"v{version}\",\"packages\":{{\"win-x64\":{{\"file\":\"m.zip\",\"size\":1,\"sha256\":\"{new string('0', 64)}\",\"installer\":{{\"file\":\"s.exe\",\"size\":1,\"sha256\":\"{new string('0', 64)}\"}}}}}}}}");
        var signature = key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var source = online ? new StubSource(json, signature) : new StubSource(null, null);
        return new UpdateService(new UpdateChecker(source, key.ExportSubjectPublicKeyInfoPem()), source, new AppVersion(0, 6, 0), "win-x64",
            Path.GetTempPath(), Path.GetTempPath(), Path.GetTempPath(), new FakeInstallRecords(), new NoLauncher(), () => false, new FakeTimeProvider(), (_, _) => { });
    }

    private sealed class NoLauncher : ISetupLauncher
    {
        public Task<int>? TryStart(string setup, IReadOnlyList<string> args, string installFolder) => null;
    }

    [Fact]
    public async Task AboutCheckReportsUpToDate()
    {
        using var f = new ShellFixture();
        var vm = new SettingsViewModel(f.Context with { Updates = UpdatesOver("0.6.0", online: true) });

        await vm.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Equal("Matinee is up to date (0.6.0).", vm.UpdateResult);
    }

    [Fact]
    public async Task AboutCheckReportsFailure()
    {
        using var f = new ShellFixture();
        var vm = new SettingsViewModel(f.Context with { Updates = UpdatesOver("0.6.0", online: false) });

        await vm.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't check for updates.", vm.UpdateResult);
    }

    [Fact]
    public async Task AboutCheckSaysNothingExtraWhenAnUpdateIsAvailable()
    {
        using var f = new ShellFixture();
        var updates = UpdatesOver("0.7.0", online: true);
        var offers = new List<UpdateOffer>();
        updates.Offered += offers.Add;
        var vm = new SettingsViewModel(f.Context with { Updates = updates });

        await vm.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Null(vm.UpdateResult);
        // Offered as the user's own check, so a banner hidden with "Later" shows it again.
        Assert.True(offers[^1].Manual);
    }

    [Fact]
    public async Task AutomaticUpdateChecksShowsOnUntilPickedAndSavesThePick()
    {
        using var f = new ShellFixture();
        var vm = new SettingsViewModel(f.Context with { Updates = UpdatesOver("0.6.0", online: true) });
        await vm.OnNavigatedToAsync(CancellationToken.None);
        Assert.True(vm.AutomaticUpdateChecks); // never picked, no setup choice: on
        Assert.Null(f.Settings.Load().AutomaticUpdateChecks); // loading writes nothing

        vm.AutomaticUpdateChecks = false;
        await vm.PendingSave!;

        Assert.False(f.Settings.Load().AutomaticUpdateChecks);
        var reopened = new SettingsViewModel(f.Context with { Updates = UpdatesOver("0.6.0", online: true) });
        await reopened.OnNavigatedToAsync(CancellationToken.None);
        Assert.False(reopened.AutomaticUpdateChecks);
    }

    [Fact]
    public void NoUpdateServiceHidesTheButton()
    {
        using var f = new ShellFixture();

        Assert.False(new SettingsViewModel(f.Context).CanCheckForUpdates);
    }
}
