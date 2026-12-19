using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using Matinee.App.Updates;
using Matinee.Update;
using Microsoft.Extensions.Time.Testing;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Core.Account;
using Matinee.Jellyfin.Tests;

namespace Matinee.App.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySecretStore _secrets = new("tok-abc");
    private readonly StubHttpHandler _http = new();

    public void Dispose() => _dir.Dispose();

    private async Task<(AppServices Services, SettingsViewModel Account)> SignedIn()
    {
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), CancellationToken.None);
        var services = AppServices.Create(new AppEnvironment(_dir.Path, _secrets, _http, _http, TimeProvider.System));
        var shell = Assert.IsType<ShellViewModel>(services.Root.Current);
        return (services, Assert.IsType<SettingsViewModel>(shell.SettingsItem.Create()));
    }

    [AvaloniaFact]
    public async Task ShowsServerAndUser()
    {
        var (_, account) = await SignedIn();

        Assert.Equal(("Pi", "alex", "http://jellyfin.example.com:8096/"), (account.ServerName, account.UserName, account.ServerAddress));
    }

    [AvaloniaFact]
    public async Task SignOutRevokesClearsAndShowsLogin()
    {
        var (services, account) = await SignedIn();
        var deviceId = services.Accounts.DeviceId;
        _http.Enqueue(System.Net.HttpStatusCode.NoContent);

        await account.SignOutCommand.ExecuteAsync(null);

        var logout = Assert.Single(_http.Requests);
        Assert.Equal("/Sessions/Logout", logout.Path);
        Assert.Contains("Token=\"tok-abc\"", logout.Authorization);
        Assert.Null(_secrets.LegacyToken);
        Assert.Null(new AccountStore(_dir.Path).Load());
        Assert.Equal(deviceId, new AccountStore(_dir.Path).DeviceId);
        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.Null(services.Server);
    }

    [AvaloniaFact]
    public async Task LateAuthExpiryFromOldSessionDoesNotSignOutNewOne()
    {
        var (services, account) = await SignedIn();
        var oldShell = Assert.IsType<ShellViewModel>(services.Root.Current);
        oldShell.Selected = oldShell.Search; // a page with work tied to the old session
        var oldPage = oldShell.Pages.Current!;
        _http.Enqueue(System.Net.HttpStatusCode.NoContent); // logout

        await account.SignOutCommand.ExecuteAsync(null);
        Assert.True(oldPage.IsClosed); // the old shell's pages were closed

        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        _http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk("""{"User":{"Id":"user-1","Name":"alex"},"AccessToken":"tok-new"}""");
        login.ServerAddress = "jellyfin.example.com:8096";
        await login.ConnectCommand.ExecuteAsync(null);
        login.Username = "alex";
        await login.SignInCommand.ExecuteAsync(null);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);

        // A slow request from the old shell finally comes back 401.
        await oldShell.Context.Guard.RunAsync(() => throw new Jellyfin.AuthExpiredException());

        Assert.Equal("tok-new", _secrets.LegacyToken);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
    }

    [AvaloniaFact]
    public async Task SignOutStillSignsOutWhenServerUnreachable()
    {
        var (services, account) = await SignedIn();
        _http.EnqueueException(new HttpRequestException("No route to host"));

        await account.SignOutCommand.ExecuteAsync(null);

        Assert.Null(_secrets.LegacyToken);
        Assert.Equal(RootScreen.Login, services.Root.Screen);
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
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var vm = new SettingsViewModel(f.Context);
        var opening = vm.OnNavigatedToAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.False(opening.IsCompleted);

        gate.Set();
        await opening.WaitAsync(TimeSpan.FromSeconds(5));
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
