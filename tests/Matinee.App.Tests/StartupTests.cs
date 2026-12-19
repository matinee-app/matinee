using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Matinee.App.Navigation;
using Matinee.Core.Account;
using Matinee.Jellyfin.Tests;

namespace Matinee.App.Tests;

public sealed class StartupTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private AppServices Create(ISecretStore secrets, StubHttpHandler http) =>
        AppServices.Create(new AppEnvironment(_dir.Path, secrets, http, http, TimeProvider.System));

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
        Assert.Equal("tok-abc", secrets.LegacyToken);
        Assert.Equal(new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), new AccountStore(_dir.Path).Load());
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
    }

    [AvaloniaFact]
    public async Task SignOutStillSignsOutWhenTokenDeleteFails()
    {
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), CancellationToken.None);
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
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), CancellationToken.None);
        var services = Create(new InMemorySecretStore(), new StubHttpHandler()); // account kept, token gone

        var login = Assert.IsType<Features.Login.LoginViewModel>(services.Root.Current);
        Assert.Equal("http://jellyfin.example.com:8096/", login.ServerAddress);
    }

    [AvaloniaFact]
    public async Task TitleBarBackButtonAppearsOnPushedPages()
    {
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), CancellationToken.None);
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
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), CancellationToken.None);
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
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Living room", "user-1", "alex"), CancellationToken.None);

        var services = Create(new InMemorySecretStore("tok-abc"), new StubHttpHandler());

        var shell = Assert.IsType<Features.Shell.ShellViewModel>(services.Root.Current);
        Assert.Equal("Living room", shell.Context.ServerName);
        Assert.Equal("Living room", services.SignedInState?.Account.ServerName);
    }

    [AvaloniaFact]
    public async Task PlaybackFailureIsLogged()
    {
        await new AccountStore(_dir.Path).SaveAsync(
            new SavedAccount(new Uri("http://jellyfin.example.com:8096/"), "Pi", "user-1", "alex"), CancellationToken.None);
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
