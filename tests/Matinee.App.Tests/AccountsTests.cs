using Avalonia.Headless.XUnit;
using Matinee.App.Features.Login;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Core.Account;
using Matinee.Jellyfin;
using Matinee.Jellyfin.Tests;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Several signed-in accounts: listing, switching, adding, signing out, expiry and start-up.</summary>
public sealed class AccountsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeTimeProvider _time = new(T0.AddDays(1));

    public void Dispose() => _dir.Dispose();

    private const string ServerA = "http://jellyfin.example.com:8096/";
    private const string ServerB = "http://media.example.org:8096/";
    private const string DeviceA = "0123456789abcdef0123456789abcdef";
    private const string DeviceB = "fedcba9876543210fedcba9876543210";
    private const string DeviceC = "00112233445566778899aabbccddeeff";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private AppServices Create(ISecretStore secrets, HttpMessageHandler http) =>
        AppServices.Create(new AppEnvironment(_dir.Path, secrets, http, http, _time));

    /// <summary>Commits a sign-in as an earlier run would have (used at <paramref name="usedAt"/>), with its token when
    /// one is given. The last one seeded is the profile's last account.</summary>
    private async Task<ServerAccount> SeedAsync(InMemorySecretStore secrets, string server, string userId, string userName,
        string? token, string deviceId, DateTimeOffset usedAt)
    {
        var profiles = new ProfileStore(_dir.Path);
        var (serverId, serverName) = server == ServerA ? ("srv-a", "Pi") : ("srv-b", "Den");
        var plan = profiles.ResolveSignIn(new SignInCandidate(ServerTypes.Jellyfin, serverId, serverName, new Uri(server),
            userId, userName, deviceId));
        await profiles.CommitSignInAsync(plan, usedAt, CancellationToken.None);
        if (token is not null) secrets.WriteToken(plan.Account.SignInId, token);
        return plan.Account;
    }

    /// <summary>alex on server A, then bob on server B (current), both with tokens.</summary>
    private async Task<(ServerAccount Alex, ServerAccount Bob)> SeedTwoAsync(InMemorySecretStore secrets, bool alexToken = true) =>
        (await SeedAsync(secrets, ServerA, "user-1", "alex", alexToken ? "tok-alex" : null, DeviceA, T0),
            await SeedAsync(secrets, ServerB, "user-2", "bob", "tok-bob", DeviceB, T0.AddHours(1)));

    /// <summary>Probe, then password sign-in on the login screen showing now; leaves the sign-in task to the caller.</summary>
    private static Task StartSignInAsync(LoginViewModel login, StubHttpHandler http, string address, string serverId,
        string serverName, string userId, string userName, string token)
    {
        http.EnqueueOk($$"""{"Id":"{{serverId}}","ServerName":"{{serverName}}","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk($$"""{"User":{"Id":"{{userId}}","Name":"{{userName}}"},"AccessToken":"{{token}}"}""");
        return Run();

        async Task Run()
        {
            login.ServerAddress = address;
            await login.ConnectCommand.ExecuteAsync(null);
            login.Username = userName;
            await login.SignInCommand.ExecuteAsync(null);
        }
    }

    /// <summary>Waits for a change of session nobody awaits (a login's Cancel): changes run one at a time, so one for an
    /// account that doesn't exist, which changes nothing, ends after it.</summary>
    private static Task ChangesSettled(AppServices services) => services.Accounts.SwitchToAsync("no such account");

    private static void CountShells(RootViewModel root, List<ShellViewModel> shells)
    {
        root.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RootViewModel.Current) && root.Current is ShellViewModel shell) shells.Add(shell);
        };
    }

    [Fact]
    public async Task SignedInListsAccountsWithTokensInTheOrderAdded()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        await SeedAsync(secrets, ServerA, "user-3", "carol", null, DeviceC, T0.AddHours(2)); // no token
        await new ProfileStore(_dir.Path).MarkUsedAsync(bob.Id, T0.AddHours(3), CancellationToken.None);
        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal([new AccountEntry(alex.Id, "Pi", "alex", ServerA, false), new AccountEntry(bob.Id, "Den", "bob", ServerB, true)],
            services.Accounts.SignedIn);
        Assert.Equal(bob.Id, services.Accounts.Current?.Id);

        await services.Accounts.SwitchToAsync(alex.Id);

        Assert.Equal([alex.Id, bob.Id], services.Accounts.SignedIn.Select(a => a.Id));
        Assert.Equal([true, false], services.Accounts.SignedIn.Select(a => a.IsCurrent));
    }

    [Fact]
    public async Task SwitchingOpensTheOtherAccountAndIsRememberedForNextStart()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        var before = services.Root.Current;
        var changes = new List<string?>();
        services.Accounts.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        await services.Accounts.SwitchToAsync(alex.Id);

        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Equal("tok-alex", services.Session?.AccessToken);
        var shell = Assert.IsType<ShellViewModel>(services.Root.Current);
        Assert.NotSame(before, shell);
        Assert.Equal("Pi", shell.Context.ServerName);
        Assert.Contains(nameof(IAccounts.SignedIn), changes);
        Assert.Contains(nameof(IAccounts.Current), changes);

        var next = Create(secrets, new StubHttpHandler());
        Assert.Equal(alex.Id, next.Account?.Id);
    }

    [AvaloniaFact]
    public async Task SwitchingAsksTheOtherServerForItsVersion()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var http = new StubHttpHandler().EnqueueOk("""{"Id":"srv-b","Version":"10.10.3"}""").EnqueueOk("""{"Id":"srv-a","Version":"10.11.4"}""");
        var services = Create(secrets, http);
        await services.RefreshServerAsync();

        await services.Accounts.SwitchToAsync(alex.Id);
        await services.ServerRefreshed();

        var saved = services.Profiles.Load().Profiles[0].Accounts;
        Assert.Equal(("10.11.4", "10.10.3"), (saved.Single(a => a.Id == alex.Id).ServerVersion, saved.Single(a => a.Id == bob.Id).ServerVersion));
    }

    [AvaloniaFact]
    public async Task SwitchingFlushesTheOldAccountsQueuedGridChoice()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        using var held = new HeldGridWrite(services);
        _ = services.SignedInState!.Grids.SaveQuery("lib-1", Core.LibraryQuery.Default with { Descending = true });
        await held.Started;

        await services.Accounts.SwitchToAsync(alex.Id);

        Assert.True(File.Exists(Path.Combine(services.Profiles.AccountDirectory(bob.Id), "grid-state.json")));
    }

    [Fact]
    public async Task ALate401FromTheOldSessionDoesNothingAfterASwitch()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        var oldGuard = services.Guard;
        await services.Accounts.SwitchToAsync(alex.Id);
        var shell = services.Root.Current;

        await oldGuard.RunAsync(() => throw new AuthExpiredException());

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Same(shell, services.Root.Current);
        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Equal("tok-bob", secrets.ReadToken(bob.SignInId));
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
    }

    [Fact]
    public async Task TwoSwitchesAtOnceRunOneAfterTheOther()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        var shells = new List<ShellViewModel>();
        CountShells(services.Root, shells);

        var first = services.Accounts.SwitchToAsync(alex.Id);
        var second = services.Accounts.SwitchToAsync(alex.Id); // a double click on the same row
        var third = services.Accounts.SwitchToAsync(bob.Id);
        await Task.WhenAll(first, second, third);

        Assert.Equal(2, shells.Count); // alex once, then bob
        Assert.Equal(bob.Id, services.Account?.Id);
        Assert.False(services.Accounts.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrBackOnAnAddServerLoginRestoresTheSameShell(bool back)
    {
        var secrets = new InMemorySecretStore();
        var (_, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        var shell = services.Root.Current;

        services.Accounts.AddServer();

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.Equal("", login.ServerAddress);
        Assert.Null(login.ErrorMessage);
        Assert.True(login.CanCancel);
        Assert.True(services.Root.CanGoBack);
        if (back) Assert.True(services.Root.TryGoBack());
        else login.CancelCommand.Execute(null);

        Assert.Same(shell, services.Root.Current);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(bob.Id, services.Account?.Id);
    }

    [Fact]
    public async Task TheNewShellsServerButtonShowsTheAccountItOpensOn()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        (string Initials, string ToolTip, string? Checked)? seen = null;
        services.Root.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RootViewModel.Current) && services.Root.Current is ShellViewModel { Switcher: { } s })
                seen = (s.Initials, s.ToolTip, s.Rows.Single(r => r.IsCurrent).Id);
        };

        await services.Accounts.SwitchToAsync(alex.Id);

        Assert.Equal(("PI", "Server: Pi, signed in as alex", alex.Id), seen);
    }

    [Fact]
    public async Task AddServerSignInAddsAndSwitches()
    {
        var secrets = new InMemorySecretStore();
        var alex = await SeedAsync(secrets, ServerA, "user-1", "alex", "tok-alex", DeviceA, T0);
        var http = new StubHttpHandler();
        var services = Create(secrets, http);
        var shell = services.Root.Current;

        services.Accounts.AddServer();
        await StartSignInAsync(Assert.IsType<LoginViewModel>(services.Root.Current), http, "media.example.org:8096", "srv-b",
            "Den", "user-2", "dave", "tok-dave");
        await services.SignInSettled();

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.NotSame(shell, services.Root.Current);
        Assert.Equal("dave", services.Account?.UserName);
        var accounts = Assert.Single(services.Profiles.Load().Profiles).Accounts;
        Assert.Equal(["alex", "dave"], accounts.Select(a => a.UserName));
        Assert.Equal(["alex", "dave"], services.Accounts.SignedIn.Select(a => a.UserName));
        Assert.Equal("dave", services.Accounts.Current?.UserName);
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
    }

    [Fact]
    public async Task AddServerWithAnExistingAccountUpdatesItAndKeepsItsDeviceId()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets);
        var http = new StubHttpHandler();
        var services = Create(secrets, http);

        services.Accounts.AddServer();
        await StartSignInAsync(Assert.IsType<LoginViewModel>(services.Root.Current), http, "jellyfin.example.com:8096", "srv-a",
            "Pi", "user-1", "alex", "tok-alex-2");
        await services.SignInSettled();

        var auth = http.Requests.Single(r => r.Path.EndsWith("/Users/AuthenticateByName", StringComparison.Ordinal));
        Assert.Contains($"DeviceId=\"{DeviceA}\"", auth.Authorization);
        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Equal(DeviceA, services.Account?.DeviceId);
        Assert.Equal(2, Assert.Single(services.Profiles.Load().Profiles).Accounts.Count);
        Assert.Equal("tok-alex-2", secrets.ReadToken(alex.SignInId));
    }

    [Fact]
    public async Task ASignInFinishingAfterCancelIsIgnored()
    {
        var secrets = new InMemorySecretStore();
        var (_, bob) = await SeedTwoAsync(secrets);
        var stub = new StubHttpHandler();
        var http = new HoldingHandler(stub, "/Users/AuthenticateByName");
        var services = Create(secrets, http);
        var shell = services.Root.Current;
        var before = File.ReadAllText(Path.Combine(_dir.Path, "profiles.json"));

        services.Accounts.AddServer();
        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        var signingIn = StartSignInAsync(login, stub, "jellyfin.example.com:8096", "srv-a", "Pi", "user-9", "eve", "tok-eve");
        await http.Requested.Task;
        login.CancelCommand.Execute(null);
        http.Release.SetResult();
        await signingIn;
        await services.SignInSettled();

        Assert.Same(shell, services.Root.Current);
        Assert.Equal(bob.Id, services.Account?.Id);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_dir.Path, "profiles.json")));
        Assert.Equal(2, secrets.Tokens.Count);
    }

    [Fact]
    public async Task SigningOutOfAnotherAccountKeepsTheCurrentSession()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent);
        var services = Create(secrets, http);
        var shell = services.Root.Current;
        var session = services.Session;
        var changes = new List<string?>();
        services.Accounts.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Empty(services.Accounts.NotSignedIn);

        await services.Accounts.SignOutAsync(alex.Id);

        var logout = Assert.Single(http.Requests);
        Assert.EndsWith("/Sessions/Logout", logout.Path, StringComparison.Ordinal);
        Assert.StartsWith(ServerA, logout.Message.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Contains($"DeviceId=\"{DeviceA}\"", logout.Authorization);
        Assert.Contains("Token=\"tok-alex\"", logout.Authorization);
        Assert.Null(secrets.ReadToken(alex.SignInId));
        Assert.Equal("tok-bob", secrets.ReadToken(bob.SignInId));
        Assert.Same(shell, services.Root.Current);
        Assert.Same(session, services.Session);
        Assert.Equal([bob.Id], services.Accounts.SignedIn.Select(a => a.Id));
        Assert.Equal([alex.Id], services.Accounts.NotSignedIn.Select(a => a.Id));
        Assert.Contains(nameof(IAccounts.SigningOutId), changes);
        Assert.Contains(nameof(IAccounts.SignedIn), changes);
        Assert.Null(services.Accounts.SigningOutId);
        Assert.False(services.Accounts.IsBusy);
    }

    [Fact]
    public async Task SigningOutOfAnotherAccountOfflineStillSignsItOut()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var http = new SilentHandler();
        var services = Create(secrets, http);
        var shell = services.Root.Current;

        var signOut = services.Accounts.SignOutAsync(alex.Id);
        await Wait.Until(() => http.Requests == 1, "the sign-out to ask the server");
        _time.Advance(TimeSpan.FromSeconds(3));
        await signOut;

        Assert.Null(secrets.ReadToken(alex.SignInId));
        Assert.Equal("tok-bob", secrets.ReadToken(bob.SignInId));
        Assert.Same(shell, services.Root.Current);
        Assert.Equal(bob.Id, services.Account?.Id);
    }

    [Fact]
    public async Task SigningOutOfTheCurrentSwitchesToTheMostRecentOther()
    {
        var secrets = new InMemorySecretStore();
        await SeedAsync(secrets, ServerA, "user-3", "carol", "tok-carol", DeviceC, T0); // first in the file, least recent
        var alex = await SeedAsync(secrets, ServerA, "user-1", "alex", "tok-alex", DeviceA, T0.AddHours(1));
        var bob = await SeedAsync(secrets, ServerB, "user-2", "bob", "tok-bob", DeviceB, T0.AddHours(2));
        var services = Create(secrets, new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent));
        var oldGuard = services.Guard;

        await services.Accounts.SignOutAsync(bob.Id);

        Assert.Null(secrets.ReadToken(bob.SignInId));
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Equal(["carol", "alex"], services.Accounts.SignedIn.Select(a => a.UserName));
        await oldGuard.RunAsync(() => throw new AuthExpiredException()); // the old guard is retired
        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Equal(alex.Id, Create(secrets, new StubHttpHandler()).Account?.Id);
    }

    [Fact]
    public async Task SigningOutOfTheCurrentWithNoOtherTokenShowsLogin()
    {
        var secrets = new InMemorySecretStore();
        var (_, bob) = await SeedTwoAsync(secrets, alexToken: false);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent);
        var services = Create(secrets, http);

        await services.Accounts.SignOutAsync(bob.Id);

        var logout = Assert.Single(http.Requests);
        Assert.Equal("/Sessions/Logout", logout.Path);
        Assert.Contains("Token=\"tok-bob\"", logout.Authorization);
        Assert.Contains($"DeviceId=\"{DeviceB}\"", logout.Authorization);
        Assert.Empty(secrets.Tokens);
        Assert.Null(services.Server);
        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.Equal(ServerB, login.ServerAddress);
        Assert.Null(login.ErrorMessage);
        Assert.False(login.CanCancel);
        Assert.Null(services.Account);
        Assert.Null(services.Accounts.Current);
        Assert.Empty(services.Accounts.SignedIn);
        Assert.Equal(bob, services.Profiles.Load().Current?.Account); // the account is kept
    }

    [Fact]
    public async Task ExpiryWithAnotherAccountOffersCancelThatSwitches()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());

        await services.Guard.RunAsync(() => throw new AuthExpiredException());

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.Equal(SessionGuard.ExpiredMessage, login.ErrorMessage);
        Assert.Equal(ServerB, login.ServerAddress);
        Assert.Null(secrets.ReadToken(bob.SignInId));
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
        Assert.True(login.CanCancel);

        login.CancelCommand.Execute(null);
        await ChangesSettled(services);

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(alex.Id, services.Account?.Id);
    }

    [Fact]
    public async Task ExpiryWithNoOtherAccountHasNoCancel()
    {
        var secrets = new InMemorySecretStore();
        var (_, bob) = await SeedTwoAsync(secrets, alexToken: false);
        var services = Create(secrets, new StubHttpHandler());

        await services.Guard.RunAsync(() => throw new AuthExpiredException());

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.Equal(SessionGuard.ExpiredMessage, login.ErrorMessage);
        Assert.Equal(ServerB, login.ServerAddress);
        Assert.False(login.CanCancel);
        Assert.Null(secrets.ReadToken(bob.SignInId));
    }

    [Fact]
    public async Task SwitchingToAnAccountWhoseTokenIsGoneShowsItsExpiry()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        secrets.DeleteToken(alex.SignInId);

        await services.Accounts.SwitchToAsync(alex.Id);

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.Equal(SessionGuard.ExpiredMessage, login.ErrorMessage);
        Assert.Equal(ServerA, login.ServerAddress);
        Assert.True(login.CanCancel); // back to bob, still signed in
        login.CancelCommand.Execute(null);
        await ChangesSettled(services);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(bob.Id, services.Account?.Id);
    }

    [Fact]
    public async Task StartupFallsBackToTheMostRecentAccountWithAToken()
    {
        var secrets = new InMemorySecretStore();
        await SeedAsync(secrets, ServerA, "user-3", "carol", "tok-carol", DeviceC, T0);
        var alex = await SeedAsync(secrets, ServerA, "user-1", "alex", "tok-alex", DeviceA, T0.AddHours(1));
        await SeedAsync(secrets, ServerB, "user-2", "bob", null, DeviceB, T0.AddHours(2)); // the last account, no token
        var http = new StubHttpHandler();

        var services = Create(secrets, http);

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task AnUnreadableTokenCountsAsSignedOut()
    {
        var inner = new InMemorySecretStore();
        var bob = await SeedAsync(inner, ServerB, "user-2", "bob", "tok-bob", DeviceB, T0);
        var alex = await SeedAsync(inner, ServerA, "user-1", "alex", "tok-alex", DeviceA, T0.AddHours(1)); // last, locked
        var secrets = new LockedTokenStore(inner, alex.SignInId);

        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal(bob.Id, services.Account?.Id);
        Assert.Equal([bob.Id], services.Accounts.SignedIn.Select(a => a.Id));
        await services.Accounts.SwitchToAsync(alex.Id);
        Assert.Equal(RootScreen.Login, services.Root.Screen); // its token can't be read: as if expired
        Assert.Contains("[profiles]", File.ReadAllText(services.Log.FilePath));
    }

    [AvaloniaFact]
    public async Task AnExpiryRaisedOffTheUiThreadRunsOnTheUiThread()
    {
        var inner = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(inner);
        var secrets = new ThreadRecordingStore(inner);
        var services = Create(secrets, new StubHttpHandler());
        var guard = services.Guard;
        secrets.Reads.Clear();

        await Task.Run(() => guard.RunAsync(() => throw new AuthExpiredException())); // a page fetch resumed on the pool
        await Wait.Until(() =>
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            return services.Root.Screen == RootScreen.Login;
        }, "the expiry login");

        Assert.NotEmpty(secrets.Reads); // the expiry looked for another signed-in account...
        Assert.All(secrets.Reads, onUi => Assert.True(onUi)); // ...on the UI thread, where switches run
        Assert.Null(inner.ReadToken(bob.SignInId));
        Assert.True(Assert.IsType<LoginViewModel>(services.Root.Current).CanCancel);
        Assert.Equal("tok-alex", inner.ReadToken(alex.SignInId));
    }

    [Fact]
    public async Task SignedInDoesNotReadTokensOnEachGet()
    {
        var inner = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(inner);
        var secrets = new CountingStore(inner);
        var services = Create(secrets, new StubHttpHandler());
        var afterStartUp = secrets.Reads;

        _ = services.Accounts.SignedIn;
        _ = services.Accounts.SignedIn;
        _ = services.Accounts.Current;

        Assert.Equal(afterStartUp, secrets.Reads);
        await services.Accounts.SwitchToAsync(alex.Id);
        var afterSwitch = secrets.Reads;
        _ = services.Accounts.SignedIn;
        Assert.Equal(afterSwitch, secrets.Reads);
        Assert.Equal([alex.Id, services.Profiles.Load().CurrentProfile!.Accounts.Single(a => a.UserName == "bob").Id],
            services.Accounts.SignedIn.Select(a => a.Id));
    }

    [Fact]
    public async Task StartUpReadsALockedLastAccountsTokenOnce()
    {
        var inner = new InMemorySecretStore();
        var (_, bob) = await SeedTwoAsync(inner);
        var secrets = new CountingStore(new LockedTokenStore(inner, bob.SignInId));

        _ = Create(secrets, new StubHttpHandler());

        // start-up (once), then the cached list (once): the fallback doesn't try the locked token again.
        Assert.Equal(2, secrets.ReadIds.Count(id => id == bob.SignInId));
    }

    private sealed class CountingStore(ISecretStore inner) : ISecretStore
    {
        private readonly List<string> _reads = [];
        public int Reads => _reads.Count;
        public IReadOnlyList<string> ReadIds => _reads;

        public string? ReadToken(string signInId)
        {
            _reads.Add(signInId);
            return inner.ReadToken(signInId);
        }

        public void WriteToken(string signInId, string token) => inner.WriteToken(signInId, token);
        public void DeleteToken(string signInId) => inner.DeleteToken(signInId);
        public bool AdoptLegacyToken(string signInId) => inner.AdoptLegacyToken(signInId);
    }

    /// <summary>Records, for each token read, whether it ran on the UI thread.</summary>
    private sealed class ThreadRecordingStore(InMemorySecretStore inner) : ISecretStore
    {
        public System.Collections.Concurrent.ConcurrentQueue<bool> Reads { get; } = new();

        public string? ReadToken(string signInId)
        {
            Reads.Enqueue(Avalonia.Threading.Dispatcher.UIThread.CheckAccess());
            return inner.ReadToken(signInId);
        }

        public void WriteToken(string signInId, string token) => inner.WriteToken(signInId, token);
        public void DeleteToken(string signInId) => inner.DeleteToken(signInId);
        public bool AdoptLegacyToken(string signInId) => inner.AdoptLegacyToken(signInId);
    }

    /// <summary>Holds requests to <paramref name="path"/> until <see cref="Release"/>; the rest go straight through.</summary>
    private sealed class HoldingHandler(StubHttpHandler inner, string path) : DelegatingHandler(inner)
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(path, StringComparison.Ordinal))
            {
                Requested.TrySetResult();
                await Release.Task;
            }
            return await base.SendAsync(request, cancellationToken);
        }
    }

    // Signed-out accounts: listing, signing back in, removing for good

    private string ProfilesFile => Path.Combine(_dir.Path, "profiles.json");

    /// <summary>Keeps <paramref name="path"/> readable but makes writing it fail, on Windows and Linux alike. Windows
    /// refuses to replace a file another handle has open; Linux allows it (locks are advisory), so there the folder is
    /// made read-only instead, which stops the write's temporary file from being created.</summary>
    private static IDisposable BlockWrites(string path)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var folder = Path.GetDirectoryName(path)!;
        var mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new Restore(() =>
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, mode);
        });
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    [Fact]
    public async Task NotSignedInListsTheProfilesAccountsWithoutATokenInFileOrder()
    {
        var secrets = new InMemorySecretStore();
        var carol = await SeedAsync(secrets, ServerA, "user-3", "carol", null, DeviceC, T0);
        var (alex, bob) = await SeedTwoAsync(secrets, alexToken: false);

        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal([new AccountEntry(carol.Id, "Pi", "carol", ServerA, false), new AccountEntry(alex.Id, "Pi", "alex", ServerA, false)],
            services.Accounts.NotSignedIn);
        Assert.Equal([bob.Id], services.Accounts.SignedIn.Select(a => a.Id));
    }

    [Fact]
    public async Task RemovingASignedOutAccountForgetsItAndDeletesItsFolder()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets, alexToken: false);
        var services = Create(secrets, new StubHttpHandler());
        var folder = services.Profiles.AccountDirectory(alex.Id);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "grid-state.json"), "{}");

        await services.Accounts.RemoveAsync(alex.Id);

        Assert.Equal([bob.Id], Assert.Single(services.Profiles.Load().Profiles).Accounts.Select(a => a.Id));
        Assert.False(Directory.Exists(folder));
        Assert.Empty(services.Accounts.NotSignedIn);
        Assert.Equal([bob.Id], services.Accounts.SignedIn.Select(a => a.Id));
        Assert.Equal(bob.Id, services.Account?.Id);
    }

    [Fact]
    public async Task RemovingDeletesALeftoverTokenFile()
    {
        var inner = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(inner);
        var services = Create(new LockedTokenStore(inner, alex.SignInId), new StubHttpHandler());
        Assert.Equal([alex.Id], services.Accounts.NotSignedIn.Select(a => a.Id)); // its token can't be read

        await services.Accounts.RemoveAsync(alex.Id);

        Assert.Null(inner.ReadToken(alex.SignInId));
        Assert.Empty(services.Accounts.NotSignedIn);
    }

    [Fact]
    public async Task RemovingWhenProfilesJsonCantBeWrittenShowsTheNoticeAndKeepsEverything()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets, alexToken: false);
        var services = Create(secrets, new StubHttpHandler());
        var folder = services.Profiles.AccountDirectory(alex.Id);
        Directory.CreateDirectory(folder);

        using (BlockWrites(ProfilesFile)) // reads work, writes fail
            await services.Accounts.RemoveAsync(alex.Id);

        Assert.Equal("Couldn't remove the account. Try again.", services.Root.Notice);
        Assert.Equal(2, Assert.Single(services.Profiles.Load().Profiles).Accounts.Count);
        Assert.True(Directory.Exists(folder));
        Assert.Equal([alex.Id], services.Accounts.NotSignedIn.Select(a => a.Id));
        Assert.False(services.Accounts.IsBusy);
    }

    [Fact]
    public async Task RemovingWhenProfilesJsonCantBeReadShowsTheNotice()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets, alexToken: false);
        var services = Create(secrets, new StubHttpHandler());

        using (new FileStream(ProfilesFile, FileMode.Open, FileAccess.Read, FileShare.None)) // not even reads
            await services.Accounts.RemoveAsync(alex.Id);

        Assert.Equal("Couldn't remove the account. Try again.", services.Root.Notice);
        Assert.Equal(2, Assert.Single(services.Profiles.Load().Profiles).Accounts.Count);
    }

    [Fact]
    public async Task TheCurrentOrASignedInAccountIsNeverRemoved()
    {
        var secrets = new InMemorySecretStore();
        var (alex, bob) = await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        var before = File.ReadAllBytes(ProfilesFile);

        await services.Accounts.RemoveAsync(bob.Id);
        await services.Accounts.RemoveAsync(alex.Id);

        Assert.Equal(before, File.ReadAllBytes(ProfilesFile));
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
        Assert.Equal(bob.Id, services.Account?.Id);
    }

    [Fact]
    public async Task SignInToASignedOutAccountPrefillsLoginOverTheShell()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets, alexToken: false);
        var services = Create(secrets, new StubHttpHandler());
        var shell = services.Root.Current;

        services.Accounts.SignIn(alex.Id);

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.Equal(ServerA, login.ServerAddress);
        Assert.True(login.CanCancel);
        login.CancelCommand.Execute(null);
        Assert.Same(shell, services.Root.Current);
    }

    [Fact]
    public async Task SignInToAnUnknownAccountDoesNothing()
    {
        var secrets = new InMemorySecretStore();
        await SeedTwoAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        var shell = services.Root.Current;

        services.Accounts.SignIn("0000000000000000000000000000ffff");

        Assert.Same(shell, services.Root.Current);
    }

    [Fact]
    public async Task SigningInAgainKeepsTheAccountsIdAndFolder()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets, alexToken: false);
        var http = new StubHttpHandler();
        var services = Create(secrets, http);
        var grids = Path.Combine(services.Profiles.AccountDirectory(alex.Id), "grid-state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(grids)!);
        File.WriteAllText(grids, "{}");

        services.Accounts.SignIn(alex.Id);
        await StartSignInAsync(Assert.IsType<LoginViewModel>(services.Root.Current), http, ServerA, "srv-a", "Pi",
            "user-1", "alex", "tok-alex-2");
        await services.SignInSettled();

        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.True(File.Exists(grids));
        Assert.Empty(services.Accounts.NotSignedIn);
    }

    [Fact]
    public async Task RemovingShowsTheRowBusyAndTheListBusy()
    {
        var secrets = new InMemorySecretStore();
        var (alex, _) = await SeedTwoAsync(secrets, alexToken: false);
        var services = Create(secrets, new StubHttpHandler());
        var seen = new List<(string? Removing, bool Busy)>();
        services.Accounts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAccounts.RemovingId)) seen.Add((services.Accounts.RemovingId, services.Accounts.IsBusy));
        };

        await services.Accounts.RemoveAsync(alex.Id);

        Assert.Equal([(alex.Id, true), (null, true)], seen);
        Assert.Null(services.Accounts.RemovingId);
        Assert.False(services.Accounts.IsBusy);
    }

    /// <summary>A secret store whose token file for <paramref name="lockedId"/> is locked: reading it throws.</summary>
    private sealed class LockedTokenStore(InMemorySecretStore inner, string lockedId) : ISecretStore
    {
        public string? ReadToken(string signInId) =>
            signInId == lockedId ? throw new IOException("the token file is locked") : inner.ReadToken(signInId);

        public void WriteToken(string signInId, string token) => inner.WriteToken(signInId, token);
        public void DeleteToken(string signInId) => inner.DeleteToken(signInId);
        public bool AdoptLegacyToken(string signInId) => inner.AdoptLegacyToken(signInId);
    }
}
