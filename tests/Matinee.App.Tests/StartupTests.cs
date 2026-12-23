using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Matinee.App.Navigation;
using Matinee.Core.Account;
using Matinee.Jellyfin.Tests;
using Microsoft.Extensions.Time.Testing;
using static Matinee.App.Tests.LegacySeed;

namespace Matinee.App.Tests;

public sealed class StartupTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    private AppServices Create(ISecretStore secrets, HttpMessageHandler http) =>
        AppServices.Create(new AppEnvironment(_dir.Path, secrets, http, http, _time));

    private const string DeviceA = "0123456789abcdef0123456789abcdef";

    /// <summary>Commits a sign-in into the new layout, as an earlier run of this version would have, with its token.</summary>
    private async Task<ServerAccount> SeedAccountAsync(InMemorySecretStore secrets, string userId, string userName, string token,
        string deviceId = DeviceA)
    {
        var profiles = new ProfileStore(_dir.Path);
        var plan = profiles.ResolveSignIn(new SignInCandidate(ServerTypes.Jellyfin, "srv-1", "Pi",
            new Uri("http://jellyfin.example.com:8096/"), userId, userName, deviceId));
        await profiles.CommitSignInAsync(plan, _time.GetUtcNow(), CancellationToken.None);
        secrets.WriteToken(plan.Account.SignInId, token);
        return plan.Account;
    }

    /// <summary>Probe, then password sign-in as <paramref name="userName"/> on the login screen showing now.</summary>
    private static async Task SignInAsync(AppServices services, StubHttpHandler http, string userId, string userName, string token)
    {
        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk($$"""{"User":{"Id":"{{userId}}","Name":"{{userName}}"},"AccessToken":"{{token}}"}""");
        login.ServerAddress = "jellyfin.example.com:8096";
        await login.ConnectCommand.ExecuteAsync(null);
        login.Username = userName;
        await login.SignInCommand.ExecuteAsync(null);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        await services.SignInSettled();
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);

    /// <summary>Saved at once, not when closing: a TV's PC may just be switched off.</summary>
    [AvaloniaFact]
    public void FullscreenComesBackAfterARestartWithTheWindowItLeavesTo()
    {
        var first = Create(new InMemorySecretStore(), new StubHttpHandler());
        first.UiState.SaveWindow(new Core.Settings.WindowPlacement(100, 100, 900, 600, Maximized: true));
        first.Root.ToggleFullscreenCommand.Execute(null);

        var second = Create(new InMemorySecretStore(), new StubHttpHandler());
        var window = new MainWindow { UiState = second.UiState, DataContext = second.Root };
        window.Show();
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        window.Close();
        Assert.Equal(new Core.Settings.UiState(new(100, 100, 900, 600, Maximized: true), IsFullscreen: true), second.UiState.Load());

        window = new MainWindow { UiState = second.UiState, DataContext = second.Root };
        window.Show();
        second.Root.ToggleFullscreenCommand.Execute(null);
        Assert.Equal(WindowState.Maximized, window.WindowState);
        window.Close();
        Assert.False(second.UiState.Load().IsFullscreen);
    }

    [Fact]
    public async Task SignedInStartFromNewLayoutShowsShell()
    {
        var secrets = new InMemorySecretStore();
        var account = await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");

        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(account, services.Account);
        Assert.Equal("tok-abc", services.Session?.AccessToken);
    }

    [Fact]
    public async Task SignOutKeepsTheAccountAndItsFolder()
    {
        SeedLegacyAccount(_dir.Path);
        File.WriteAllText(Path.Combine(_dir.Path, "track-memory.json"), """{"series-1":{"Audio":"jpn","Subtitle":"eng"}}""");
        var secrets = new InMemorySecretStore("tok-abc");
        var services = Create(secrets, new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent));
        var account = services.Account!;

        await services.SignOutAsync();

        Assert.Equal(account, services.Profiles.Load().Current?.Account);
        Assert.Null(secrets.ReadToken(account.SignInId));
        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        Assert.Equal("http://jellyfin.example.com:8096/", login.ServerAddress);
        Assert.True(File.Exists(Path.Combine(services.Profiles.AccountDirectory(account.Id), "track-memory.json")));
    }

    [Fact]
    public async Task MigratedAccountWithoutTokenPrefillsAndReusesOnSignIn()
    {
        SeedLegacyAccount(_dir.Path);
        File.WriteAllText(Path.Combine(_dir.Path, "device.json"), $$"""{"DeviceId":"{{DeviceA}}"}""");
        var http = new StubHttpHandler();
        var secrets = new InMemorySecretStore(); // the session had expired: no token.bin
        var services = Create(secrets, http);
        var migrated = services.Profiles.Load().Current!.Value.Account;
        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        Assert.Equal("http://jellyfin.example.com:8096/", login.ServerAddress);

        await SignInAsync(services, http, "user-1", "alex", "tok-new");

        var auth = http.Requests.Single(r => r.Path.EndsWith("/Users/AuthenticateByName", StringComparison.Ordinal));
        Assert.Contains($"DeviceId=\"{DeviceA}\"", auth.Authorization);
        Assert.Equal(migrated.Id, services.Account?.Id);
        Assert.Equal(DeviceA, services.Account?.DeviceId);
        Assert.Equal("tok-new", secrets.ReadToken(migrated.SignInId));
        Assert.Equal(migrated.Id, Assert.Single(Assert.Single(services.Profiles.Load().Profiles).Accounts).Id);
    }

    [Fact]
    public async Task AMigrationThatFailedAtStartupRunsAtSignInAndKeepsTheChoices()
    {
        SeedLegacyAccount(_dir.Path);
        const string track = """{"series-1":{"Audio":"jpn","Subtitle":"eng"}}""";
        File.WriteAllText(Path.Combine(_dir.Path, "track-memory.json"), track);
        var uiState = Path.Combine(_dir.Path, "ui-state.json");
        File.WriteAllText(uiState, """{"Window":null,"Queries":{"lib-1":{"Sort":"DateAdded","Descending":true,"UnwatchedOnly":true,"FavoritesOnly":false}}}""");
        var http = new StubHttpHandler();
        var secrets = new InMemorySecretStore(); // the session had expired: no token.bin
        AppServices services;
        using (new FileStream(uiState, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            services = Create(secrets, http);
            Assert.False(File.Exists(Path.Combine(_dir.Path, "profiles.json")));
        }

        await SignInAsync(services, http, "user-1", "alex", "tok-new");

        var account = Assert.Single(Assert.Single(services.Profiles.Load().Profiles).Accounts);
        Assert.Equal(account.Id, services.Account?.Id);
        Assert.Equal("tok-new", secrets.ReadToken(account.SignInId));
        Assert.Equal(track, File.ReadAllText(Path.Combine(services.Profiles.AccountDirectory(account.Id), "track-memory.json")));
        Assert.Equal(new Core.LibraryQuery(Core.LibrarySort.DateAdded, true, true, false),
            services.SignedInState!.Grids.QueryFor("lib-1"));
    }

    [Fact]
    public async Task ASignInWhileTheMigrationStillFailsIsKeptInMemoryOnly()
    {
        SeedLegacyAccount(_dir.Path);
        var uiState = Path.Combine(_dir.Path, "ui-state.json");
        File.WriteAllText(uiState, """{"Window":null,"Queries":{"lib-1":{"Sort":"DateAdded","Descending":true,"UnwatchedOnly":true,"FavoritesOnly":false}}}""");
        var http = new StubHttpHandler();
        using (new FileStream(uiState, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var services = Create(new InMemorySecretStore(), http);

            await SignInAsync(services, http, "user-1", "alex", "tok-new");

            Assert.False(File.Exists(Path.Combine(_dir.Path, "profiles.json")));
        }

        Assert.True(LegacyMigration.RunIfNeeded(_dir.Path, new ProfileStore(_dir.Path), new InMemorySecretStore()));
    }

    [Fact]
    public async Task SigningInAsAnotherUserCreatesASecondAccount()
    {
        SeedLegacyAccount(_dir.Path);
        File.WriteAllText(Path.Combine(_dir.Path, "track-memory.json"), """{"series-1":{"Audio":"jpn","Subtitle":"eng"}}""");
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent);
        var secrets = new InMemorySecretStore("tok-abc");
        var services = Create(secrets, http);
        var alex = services.Account!;
        var alexFolder = services.Profiles.AccountDirectory(alex.Id);
        var before = Snapshot(alexFolder);
        await services.SignOutAsync();

        await SignInAsync(services, http, "user-2", "bob", "tok-bob");

        Assert.Equal("bob", services.Profiles.Load().Current?.Account.UserName);
        var accounts = Assert.Single(services.Profiles.Load().Profiles).Accounts;
        Assert.Equal(["alex", "bob"], accounts.Select(a => a.UserName));
        Assert.NotEqual(alex.Id, services.Account!.Id);
        Assert.NotEqual(accounts[0].DeviceId, accounts[1].DeviceId); // two users never look like one device
        var auth = http.Requests.Single(r => r.Path.EndsWith("/Users/AuthenticateByName", StringComparison.Ordinal));
        Assert.Contains($"DeviceId=\"{accounts[1].DeviceId}\"", auth.Authorization);
        Assert.Equal(before, Snapshot(alexFolder));
    }

    [Fact]
    public async Task RequestsCarryTheAccountsDeviceId()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        var http = new StubHttpHandler(); // nothing queued: the request is recorded, then fails
        var services = Create(secrets, http);

        await Assert.ThrowsAnyAsync<Exception>(() => services.Server!.GetLibrariesAsync(CancellationToken.None));

        Assert.Contains($"DeviceId=\"{DeviceA}\"", http.Requests[0].Authorization);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("tok-abc")] // a token.bin with no account.json beside it
    public void AStartWithoutAnAccountShowsLoginWithNowhereToGoBackTo(string? legacyToken)
    {
        var services = Create(new InMemorySecretStore(legacyToken), new StubHttpHandler());

        Assert.Equal(RootScreen.Login, services.Root.Screen);
        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        Assert.False(login.CanCancel);
        Assert.False(login.CanSwitchProfile);
        Assert.False(services.Root.CanGoBack);
        Assert.False(services.Root.TryGoBack());
        Assert.Same(login, services.Root.Current);
    }

    [Fact]
    public async Task SignedInSavesAccountAndTokenAndShowsShell()
    {
        var http = new StubHttpHandler();
        var secrets = new InMemorySecretStore();
        var services = Create(secrets, http);
        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk("""{"User":{"Id":"user-1","Name":"alex"},"AccessToken":"tok-abc"}""");

        login.ServerAddress = "jellyfin.example.com:8096";
        await login.ConnectCommand.ExecuteAsync(null);
        login.Username = "alex";
        login.Password = "pw";
        await login.SignInCommand.ExecuteAsync(null);

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal("tok-abc", secrets.Tokens.Values.Single());
        await services.SignInSettled();
        var account = services.Profiles.Load().Current!.Value.Account;
        Assert.Equal((new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"),
            (account.ServerUri, account.ServerName, account.UserId, account.UserName));
        Assert.Equal("10.10.3", account.ServerVersion);
        Assert.Equal(account.SignInId, secrets.Tokens.Keys.Single());
        Assert.NotNull(services.Server);
    }

    [Fact]
    public async Task SignInStillWorksWhenTokenCannotBeStored()
    {
        var http = new StubHttpHandler();
        var services = Create(new FailingSecretStore(), http);
        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk("""{"User":{"Id":"user-1","Name":"alex"},"AccessToken":"tok-abc"}""");

        login.ServerAddress = "jellyfin.example.com:8096";
        await login.ConnectCommand.ExecuteAsync(null);
        login.Username = "alex";
        await login.SignInCommand.ExecuteAsync(null);

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.NotNull(services.Server); // works for this run; next start asks to sign in again
        await services.SignInSettled();
    }

    private void Crashed() =>
        new Diagnostics.CrashRecord(_time.GetUtcNow(), 7, "0.28.1", Error: "boom").WriteTo(Path.Combine(_dir.Path, "logs"), Environment.ProcessPath!);

    [AvaloniaFact]
    public async Task AfterACrashANoticeLeadsToAboutOnce()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        Crashed();
        var services = Create(secrets, new SilentHandler());

        await services.CheckForCrashAsync();

        Assert.Equal(("Matinee closed unexpectedly last time.", "Report"), (services.Root.Notice, services.Root.NoticeAction));
        services.Root.RunNoticeActionCommand.Execute(null);
        var shell = Assert.IsType<Features.Shell.ShellViewModel>(services.Root.Current);
        Assert.Equal(Features.Settings.SettingsCategory.About, Assert.IsType<Features.Settings.SettingsViewModel>(shell.Pages.Current).Category);

        var next = Create(secrets, new SilentHandler());
        await next.CheckForCrashAsync();
        Assert.Null(next.Root.Notice);
    }

    [AvaloniaFact]
    public async Task TheCrashNoticeWaitsForThePlayerToClose()
    {
        using var fixture = new PlayerFixture();
        var player = fixture.CreatePlayer(new Core.Playback.PlayRequest(PlayerFixture.Movie, ShellFixture.Source(PlayerFixture.Movie.Id),
            new Core.TrackSelection(null, null), TimeSpan.Zero));
        Crashed();
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());
        services.Root.ShowPlayer(player);

        await services.CheckForCrashAsync();
        Assert.Null(services.Root.Notice);

        await player.CloseAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Report", services.Root.NoticeAction);
    }

    [AvaloniaFact]
    public async Task TheCrashNoticeWaitsForAProfileToBePicked()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        Crashed();
        var services = Create(secrets, new SilentHandler());
        services.ShowPicker();

        await services.CheckForCrashAsync();
        Assert.Null(services.Root.Notice);

        services.Root.ShowShell();
        Assert.Equal("Report", services.Root.NoticeAction);
    }

    [Fact]
    public async Task AfterACrashWithNobodySignedInTheNoticeLeadsToTheBugForm()
    {
        Crashed();
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());
        var opened = new List<Uri>();
        services.OpenUrl = uri =>
        {
            opened.Add(uri);
            return true;
        };

        await services.CheckForCrashAsync();
        services.Root.RunNoticeActionCommand.Execute(null);

        Assert.Contains("template=bug_report.yml", Assert.Single(opened).Query);
    }

    [Fact]
    public async Task RefreshServerSavesItAndSwitchesTheCacheKey()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler().EnqueueOk("""{"Id":"srv1","ServerName":"Pi","Version":"10.10.3"}""");
        var services = Create(new InMemorySecretStore("tok-abc"), http);
        var before = services.Account!.CacheKey;
        var imagesBefore = services.SignedInState!.Images.CacheKey;
        Assert.Null(services.Account.ServerId);

        await services.RefreshServerAsync();

        Assert.Equal("srv1", services.Profiles.Load().Current!.Value.Account.ServerId);
        Assert.Equal("srv1", services.Account!.ServerId);
        Assert.NotEqual(before, services.Account.CacheKey);
        Assert.NotEqual(imagesBefore, services.SignedInState!.Images.CacheKey);
        Assert.Equal(services.Account.CacheKey, services.SignedInState.Images.CacheKey);
    }

    [Fact]
    public async Task AnUpdatedServersVersionIsSavedAtTheNextStart()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        var http = new StubHttpHandler()
            .EnqueueOk("""{"Id":"srv-other","ServerName":"Pi","Version":"10.11.4"}""")
            .EnqueueOk("""{"Id":"srv-1","ServerName":"Pi","Version":"10.11.4"}""");
        var services = Create(secrets, http);

        await services.RefreshServerAsync();

        var saved = services.Profiles.Load().Current!.Value.Account;
        Assert.Equal(("srv-1", "10.11.4"), (saved.ServerId, saved.ServerVersion)); // a known id is never replaced
        Assert.Equal("10.11.4", services.Account!.ServerVersion);

        var file = Path.Combine(_dir.Path, "profiles.json");
        File.AppendAllText(file, "\n\n"); // gone if it's written again
        await services.RefreshServerAsync();
        Assert.EndsWith("\n\n", File.ReadAllText(file));
    }

    [Fact]
    public async Task RefreshServerFailureIsLoggedAndHarmless()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.InternalServerError);
        var services = Create(new InMemorySecretStore("tok-abc"), http);

        await services.RefreshServerAsync();

        Assert.Null(services.Account!.ServerId);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Contains("[profiles]", File.ReadAllText(services.Log.FilePath));
    }

    [Fact]
    public async Task RefreshServerAfterSignOutWritesNothing()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new GatedHandler();
        var services = Create(new InMemorySecretStore("tok-abc"), http);
        var profilesFile = Path.Combine(_dir.Path, "profiles.json");
        var before = File.ReadAllText(profilesFile);

        var filling = services.RefreshServerAsync();
        await http.Requested.Task;
        await services.SignOutAsync();
        http.Release.SetResult();
        await filling;

        Assert.Equal(before, File.ReadAllText(profilesFile));
        Assert.Null(services.Account);
    }

    /// <summary>Holds the server-info request until released; anything else (the sign-out's logout) is answered at once.</summary>
    private sealed class GatedHandler : HttpMessageHandler
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("/System/Info/Public", StringComparison.Ordinal))
                return new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
            Requested.TrySetResult();
            await Release.Task;
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"Id":"srv1","ServerName":"Pi","Version":"10.10.3"}""", System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    [Fact]
    public async Task SignInStillWorksWhenProfilesCannotBeRead()
    {
        var http = new StubHttpHandler();
        var secrets = new InMemorySecretStore();
        var services = Create(secrets, http);
        File.WriteAllText(Path.Combine(_dir.Path, "profiles.json"), "{}");

        using (new FileStream(Path.Combine(_dir.Path, "profiles.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            await SignInAsync(services, http, "user-1", "alex", "tok-abc");

        Assert.Equal("alex", services.Account?.UserName); // works for this run; next start asks to sign in again
        Assert.Empty(secrets.Tokens);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(_dir.Path, "profiles.json")));
        Assert.Contains("[profiles]", File.ReadAllText(services.Log.FilePath));
    }

    [Fact]
    public async Task ExitWritesTheSignedInAccountsQueuedGridChoice()
    {
        var secrets = new InMemorySecretStore();
        var account = await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        var services = Create(secrets, new StubHttpHandler());
        services.FlushTimeout = Timeout.InfiniteTimeSpan; // however slow the write is

        _ = services.SignedInState!.Grids.SaveQuery("lib-1", Core.LibraryQuery.Default with { Descending = true });
        services.OnExit(sessionEnding: false, closingForSetup: true);

        Assert.True(File.Exists(Path.Combine(services.Profiles.AccountDirectory(account.Id), "grid-state.json")));
    }

    /// <summary>A setting changed just before setup (or the user) closes Matinee is still saved.</summary>
    [Fact]
    public async Task ExitWaitsForASettingsSaveUnderWay()
    {
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());
        services.FlushTimeout = Timeout.InfiniteTimeSpan; // however slow the write is
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread? exiting = null;
        var exited = false;

        // Held until the exit waits for it, or, were there no such wait, until the exit is over.
        var save = Task.Run(() => services.Settings.UpdateAsync(settings =>
        {
            started.SetResult();
            SpinWait.SpinUntil(() => Volatile.Read(ref exited)
                || Volatile.Read(ref exiting)?.ThreadState.HasFlag(ThreadState.WaitSleepJoin) == true);
            return settings with { Volume = 37 };
        }, CancellationToken.None));
        await started.Task;
        Volatile.Write(ref exiting, Thread.CurrentThread);
        services.OnExit(sessionEnding: false, closingForSetup: true);
        var saved = services.Settings.Load().Volume;
        Volatile.Write(ref exited, true);
        await save;

        Assert.Equal(37, saved);
    }

    [Fact]
    public async Task SignOutStillSignsOutWhenTokenDeleteFails()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent);
        var services = Create(new FailingSecretStore("tok-abc"), http);

        await services.SignOutAsync();

        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.Null(services.Server);
    }

    [Fact]
    public void UnhandledErrorsBecomeANotice()
    {
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());

        services.HandleUnhandled(new InvalidOperationException("boom"));

        Assert.Equal("Something went wrong.", services.Root.Notice);
        Assert.Contains("[unhandled] System.InvalidOperationException: boom", File.ReadAllText(services.Log.FilePath));
    }

    [AvaloniaFact]
    public async Task StartupDefersNetworkUntilAfterTheFirstRenderPass()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler(); // no queued responses: every request is recorded

        var services = Create(new InMemorySecretStore("tok-abc"), http);
        var window = new MainWindow { DataContext = services.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Render); // layout and the first frame, nothing below it

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.NotNull(services.Server);
        Assert.Empty(http.Requests);

        // Then the deferred work: the test can see the requests it makes.
        await Wait.Until(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return http.Requests.Count > 0;
        }, "the first request");
    }

    [AvaloniaFact]
    public async Task PlaybackFailureIsLogged()
    {
        SeedLegacyAccount(_dir.Path);
        var services = Create(new InMemorySecretStore("tok-abc"), new StubHttpHandler());
        var request = new Core.Playback.PlayRequest(ShellFixture.Item("movie-1"), ShellFixture.Source("movie-1"),
            new Core.TrackSelection(1, null), TimeSpan.Zero);

        await services.Launcher.LaunchAsync(request, CancellationToken.None);
        var player = services.Root.Player!;
        await player.StartAsync(new Matinee.Tests.Fakes.FakePlayer
        {
            LoadBehaviour = _ => Task.FromException(new Core.Playback.PlayerException("Couldn't open the stream: refused")),
        });

        Assert.Contains("[playback] Couldn't open the stream: refused", File.ReadAllText(services.Log.FilePath));
    }
}
