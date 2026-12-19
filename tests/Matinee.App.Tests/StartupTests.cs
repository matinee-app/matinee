using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Matinee.App.Navigation;
using Matinee.Core.Account;
using Matinee.Jellyfin;
using Matinee.Jellyfin.Tests;
using static Matinee.App.Tests.LegacySeed;

namespace Matinee.App.Tests;

public sealed class StartupTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private AppServices Create(ISecretStore secrets, HttpMessageHandler http) =>
        AppServices.Create(new AppEnvironment(_dir.Path, secrets, http, http, TimeProvider.System));

    private const string DeviceA = "0123456789abcdef0123456789abcdef";

    /// <summary>Commits a sign-in into the new layout, as an earlier run of this version would have, with its token.</summary>
    private async Task<ServerAccount> SeedAccountAsync(InMemorySecretStore secrets, string userId, string userName, string token,
        string deviceId = DeviceA)
    {
        var profiles = new ProfileStore(_dir.Path);
        var plan = profiles.ResolveSignIn(new SignInCandidate(ServerTypes.Jellyfin, "srv-1", "Pi",
            new Uri("http://jellyfin.example.com:8096/"), userId, userName, deviceId));
        await profiles.CommitSignInAsync(plan, TimeProvider.System.GetUtcNow(), CancellationToken.None);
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

    [AvaloniaFact]
    public async Task SignedInStartFromNewLayoutShowsShell()
    {
        var secrets = new InMemorySecretStore();
        var account = await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");

        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(account, services.Account);
        Assert.Equal("tok-abc", services.Session?.AccessToken);
    }

    [AvaloniaFact]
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

    [AvaloniaFact]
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

    [AvaloniaFact]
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

    [AvaloniaFact]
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

    [AvaloniaFact]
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

    [AvaloniaFact]
    public async Task ExpiryDeletesOnlyThatAccountsToken()
    {
        var secrets = new InMemorySecretStore();
        var alex = await SeedAccountAsync(secrets, "user-1", "alex", "tok-alex");
        var bob = await SeedAccountAsync(secrets, "user-2", "bob", "tok-bob", deviceId: "fedcba9876543210fedcba9876543210");
        var services = Create(secrets, new StubHttpHandler());
        Assert.Equal(bob.Id, services.Account?.Id);

        await services.Guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.Null(secrets.ReadToken(bob.SignInId));
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
    }

    [AvaloniaFact]
    public async Task RequestsCarryTheAccountsDeviceId()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        var http = new StubHttpHandler(); // nothing queued: the request is recorded, then fails
        var services = Create(secrets, http);

        await Assert.ThrowsAnyAsync<Exception>(() => services.Server!.GetLibrariesAsync(CancellationToken.None));

        Assert.Contains($"DeviceId=\"{DeviceA}\"", http.Requests[0].Authorization);
    }

    [AvaloniaFact]
    public void StartupWithoutAccountShowsLogin()
    {
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());

        var window = new MainWindow { DataContext = services.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.NotNull(window.Content);
    }

    [AvaloniaFact]
    public void TokenWithoutAccountShowsLogin()
    {
        var services = Create(new InMemorySecretStore("tok-abc"), new StubHttpHandler());

        Assert.Equal(RootScreen.Login, services.Root.Screen);
    }

    [AvaloniaFact]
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
        Assert.Equal(account.SignInId, secrets.Tokens.Keys.Single());
        Assert.NotNull(services.Server);
    }

    [AvaloniaFact]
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

    [AvaloniaFact]
    public async Task FillServerIdSavesItAndSwitchesTheCacheKey()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler().EnqueueOk("""{"Id":"srv1","ServerName":"Pi","Version":"10.10.3"}""");
        var services = Create(new InMemorySecretStore("tok-abc"), http);
        var before = services.Account!.CacheKey;
        var imagesBefore = services.SignedInState!.Images.CacheKey;
        Assert.Null(services.Account.ServerId);

        await services.FillServerIdAsync();

        Assert.Equal("srv1", services.Profiles.Load().Current!.Value.Account.ServerId);
        Assert.Equal("srv1", services.Account!.ServerId);
        Assert.NotEqual(before, services.Account.CacheKey);
        Assert.NotEqual(imagesBefore, services.SignedInState!.Images.CacheKey);
        Assert.Equal(services.Account.CacheKey, services.SignedInState.Images.CacheKey);
    }

    [AvaloniaFact]
    public async Task FillServerIdIsANoOpWhenKnown()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        var http = new StubHttpHandler();
        var services = Create(secrets, http);

        await services.FillServerIdAsync();

        Assert.Empty(http.Requests);
    }

    [AvaloniaFact]
    public async Task FillServerIdFailureIsLoggedAndHarmless()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.InternalServerError);
        var services = Create(new InMemorySecretStore("tok-abc"), http);

        await services.FillServerIdAsync();

        Assert.Null(services.Account!.ServerId);
        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Contains("[profiles]", File.ReadAllText(services.Log.FilePath));
    }

    [AvaloniaFact]
    public async Task FillServerIdAfterSignOutWritesNothing()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new GatedHandler();
        var services = Create(new InMemorySecretStore("tok-abc"), http);
        var profilesFile = Path.Combine(_dir.Path, "profiles.json");
        var before = File.ReadAllText(profilesFile);

        var filling = services.FillServerIdAsync();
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

    [AvaloniaFact]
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

    [AvaloniaFact]
    public async Task ExitWritesTheSignedInAccountsQueuedGridChoice()
    {
        var secrets = new InMemorySecretStore();
        var account = await SeedAccountAsync(secrets, "user-1", "alex", "tok-abc");
        var services = Create(secrets, new StubHttpHandler());

        _ = services.SignedInState!.Grids.SaveQuery("lib-1", Core.LibraryQuery.Default with { Descending = true });
        services.OnExit(sessionEnding: false, closingForSetup: true);

        Assert.True(File.Exists(Path.Combine(services.Profiles.AccountDirectory(account.Id), "grid-state.json")));
    }

    [AvaloniaFact]
    public async Task SignOutStillSignsOutWhenTokenDeleteFails()
    {
        SeedLegacyAccount(_dir.Path);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent);
        var services = Create(new FailingSecretStore("tok-abc"), http);

        await services.SignOutAsync();

        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.Null(services.Server);
    }

    [AvaloniaFact]
    public void UnhandledErrorsBecomeANotice()
    {
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());

        services.HandleUnhandled(new InvalidOperationException("boom"));

        Assert.Equal("Something went wrong.", services.Root.Notice);
        Assert.Contains("[unhandled] System.InvalidOperationException: boom", File.ReadAllText(services.Log.FilePath));
    }

    [AvaloniaFact]
    public async Task ExpiredSessionPrefillsLastServer()
    {
        SeedLegacyAccount(_dir.Path);
        var services = Create(new InMemorySecretStore(), new StubHttpHandler()); // account kept, token gone

        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        Assert.Equal("http://jellyfin.example.com:8096/", login.ServerAddress);
    }

    [AvaloniaFact]
    public async Task TitleBarBackButtonAppearsOnPushedPages()
    {
        SeedLegacyAccount(_dir.Path);
        var services = Create(new InMemorySecretStore("tok-abc"), new StubHttpHandler());
        var window = new MainWindow { DataContext = services.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var back = window.FindControl<Avalonia.Controls.Button>("BackButton")!;
        Assert.True(window.ExtendClientAreaToDecorationsHint);
        Assert.False(back.IsVisible);

        var shell = Assert.IsType<Features.Shell.ShellViewModel>(services.Root.Current);
        shell.Open(new Core.MediaItem("m1", "Film", Core.MediaItemKind.Movie, null, null, null, null, null, null, false));
        Dispatcher.UIThread.RunJobs();
        Assert.True(back.IsVisible);

        back.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(back.IsVisible);
    }

    [AvaloniaFact]
    public void TitleBarHasOneTitleAndOnlyCaptionButtonsFromTheDecorations()
    {
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());
        var window = new MainWindow { DataContext = services.Root };
        window.Show();

        // Avalonia 12 draws its own title bar (with the title text) over extended windows unless the decorations
        // theme says otherwise: Matinee's theme draws only the three caption buttons.
        var theme = window.WindowDecorationsTheme;
        Assert.NotNull(theme);
        var template = theme.Setters.OfType<Avalonia.Styling.Setter>()
            .Single(s => s.Property == Avalonia.Controls.Chrome.WindowDrawnDecorations.TemplateProperty).Value;
        var built = ((Avalonia.Controls.Chrome.IWindowDrawnDecorationsTemplate)template!).Build();
        var overlay = built.Result.Overlay!;
        // WindowDrawnDecorations wires the clicks of these named parts (the element roles alone do nothing).
        foreach (var part in new[] { "PART_MinimizeButton", "PART_MaximizeButton", "PART_CloseButton" })
            Assert.IsType<Button>(built.NameScope.Find(part));
        var parts = new[] { overlay }.Concat(overlay.GetLogicalDescendants()).OfType<Control>().ToList();
        Assert.Equal(
            [Avalonia.Input.WindowDecorationsElementRole.MinimizeButton, Avalonia.Input.WindowDecorationsElementRole.MaximizeButton, Avalonia.Input.WindowDecorationsElementRole.CloseButton],
            parts.OfType<Button>().Select(Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole));
        Assert.Empty(parts.OfType<TextBlock>());

        // Our own bar: the empty area drags the window, the back button stays clickable.
        Assert.Equal(Avalonia.Input.WindowDecorationsElementRole.TitleBar,
            Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(window.FindControl<Grid>("TitleBar")!));
        Assert.Equal(Avalonia.Input.WindowDecorationsElementRole.User,
            Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(window.FindControl<Button>("BackButton")!));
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
    public async Task ShellShowsTheSavedServerName()
    {
        SeedLegacyAccount(_dir.Path, serverName: "Living room");

        var services = Create(new InMemorySecretStore("tok-abc"), new StubHttpHandler());

        var shell = Assert.IsType<Features.Shell.ShellViewModel>(services.Root.Current);
        Assert.Equal("Living room", shell.Context.ServerName);
        Assert.Equal("Living room", services.SignedInState?.Account.ServerName);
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
