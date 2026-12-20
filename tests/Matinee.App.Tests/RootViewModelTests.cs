using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Shell;
using Matinee.App.Features.Login;
using Matinee.App.Navigation;

namespace Matinee.App.Tests;

public sealed class RootViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private sealed class Login : ObservableObject;

    private sealed class ClosableShell : ObservableObject, IClosable
    {
        public int Closed;
        public void Close() => Closed++;
    }

    [Fact]
    public async Task SystemTitleBarShowsRailBackButtonInsteadOfTheCustomBar()
    {
        ShellViewModel? shell = null;
        var root = new RootViewModel(_ => new Login(), () => shell = new ShellViewModel(_f.Context), TimeProvider.System)
        {
            UseSystemTitleBar = true,
        };
        root.ShowShell();
        await shell!.StartAsync();

        Assert.False(root.ShowsCustomTitleBar);
        Assert.False(root.ShowsRailBackButton);
        shell.Open(ShellFixture.Item("movie-1"));
        Assert.True(root.ShowsRailBackButton);
    }

    [Fact]
    public async Task CustomTitleBarKeepsItsBackButton()
    {
        ShellViewModel? shell = null;
        var root = new RootViewModel(_ => new Login(), () => shell = new ShellViewModel(_f.Context), TimeProvider.System)
        {
            UseSystemTitleBar = false,
        };
        root.ShowShell();
        await shell!.StartAsync();
        shell.Open(ShellFixture.Item("movie-1"));

        Assert.True(root.ShowsCustomTitleBar);
        Assert.False(root.ShowsRailBackButton);
    }

    [Fact]
    public async Task CanGoBackFollowsTheShellsPageStack()
    {
        ShellViewModel? shell = null;
        var root = new RootViewModel(_ => new Login(), () => shell = new ShellViewModel(_f.Context), TimeProvider.System);
        root.ShowShell();
        await shell!.StartAsync();
        Assert.False(root.CanGoBack);

        shell.Open(ShellFixture.Item("movie-1"));
        Assert.True(root.CanGoBack);
        Assert.True(root.GoBackCommand.CanExecute(null));

        root.GoBackCommand.Execute(null);
        Assert.False(root.CanGoBack);
        Assert.IsType<Features.Home.HomeViewModel>(shell.Pages.Current);
    }

    [Fact]
    public async Task LoginScreenHasNoBack()
    {
        ShellViewModel? shell = null;
        var root = new RootViewModel(_ => new Login(), () => shell = new ShellViewModel(_f.Context), TimeProvider.System);
        root.ShowShell();
        await shell!.StartAsync();
        shell.Open(ShellFixture.Item("movie-1"));

        root.ShowLogin(new LoginRequest(null, null));

        Assert.False(root.CanGoBack);
        shell.Open(ShellFixture.Item("movie-2")); // the old shell no longer drives the root
        Assert.False(root.CanGoBack);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task RootMirrorsPinAndDropsItWhenThePlayerCloses()
    {
        using var dir = new TempDir();
        var item = new Core.MediaItem("movie", "Film", Core.MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);
        var source = new Core.PlaybackSource("movie", "ms", new Uri("http://fake/v"), new Dictionary<string, string>(), null,
            TimeSpan.FromMinutes(90), [], [], []);
        var player = new Features.Player.PlayerViewModel(
            new Core.Playback.PlayRequest(item, source, new Core.TrackSelection(null, null), TimeSpan.Zero),
            _ => throw new InvalidOperationException(), new Core.Settings.SettingsStore(dir.Path), TimeProvider.System, a => a());
        var root = new RootViewModel(_ => new Login(), () => new Login(), TimeProvider.System);
        root.ShowPlayer(player);

        player.TogglePinCommand.Execute(null);
        Assert.True(player.IsPinned);
        Assert.True(root.IsPinnedPlayback);

        await player.CloseAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(root.IsPinnedPlayback);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task ShowLoginFromABackgroundThreadBuildsOnTheUiThread()
    {
        // The token expiring while a request runs on a background continuation (SessionGuard).
        bool? builtOnUi = null;
        var root = new RootViewModel(_ =>
        {
            builtOnUi = Avalonia.Threading.Dispatcher.UIThread.CheckAccess();
            return new Login();
        }, () => new Login(), TimeProvider.System);

        await Task.Run(() => root.ShowLogin(new LoginRequest("x", null)));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.True(builtOnUi);
        Assert.Equal(RootScreen.Login, root.Screen);
    }

    [Fact]
    public void RestoreShellBringsBackTheSameShellWithItsPage()
    {
        var shell = new ClosableShell();
        var root = new RootViewModel(_ => new Login(), () => shell, TimeProvider.System);
        root.ShowShell();

        root.ShowLoginOverShell(new LoginRequest(null, null));
        Assert.IsType<Login>(root.Current);
        Assert.Equal(RootScreen.Login, root.Screen);
        root.RestoreShell();

        Assert.Same(shell, root.Current);
        Assert.Equal(RootScreen.Shell, root.Screen);
        Assert.Equal(0, shell.Closed);
    }

    [Fact]
    public void ProfilesOverShellKeepTheShellForRestore()
    {
        var shell = new ClosableShell();
        var picker = new Login();
        var root = new RootViewModel(_ => new Login(), () => shell, TimeProvider.System, _ => picker);
        root.ShowShell();

        root.ShowProfilesOverShell(new Features.Profiles.ProfilesRequest(true, root.RestoreShell));
        Assert.Same(picker, root.Current);
        Assert.Equal(RootScreen.Profiles, root.Screen);
        root.RestoreShell();

        Assert.Same(shell, root.Current);
        Assert.Equal(RootScreen.Shell, root.Screen);
        Assert.Equal(0, shell.Closed);
    }

    [Fact]
    public void ShowProfilesClosesTheShell()
    {
        var shell = new ClosableShell();
        var root = new RootViewModel(_ => new Login(), () => shell, TimeProvider.System, _ => new Login());
        root.ShowShell();

        root.ShowProfiles(new Features.Profiles.ProfilesRequest(false, null));

        Assert.Equal(1, shell.Closed);
        Assert.Equal(RootScreen.Profiles, root.Screen);
    }

    [Fact]
    public void ShowShellAfterLoginOverShellClosesTheHeldShell()
    {
        var shells = new List<ClosableShell>();
        var root = new RootViewModel(_ => new Login(), () => { var s = new ClosableShell(); shells.Add(s); return s; }, TimeProvider.System);
        root.ShowShell();
        root.ShowLoginOverShell(new LoginRequest(null, null));
        Assert.Equal(0, shells[0].Closed);

        root.ShowShell();

        Assert.Equal(1, shells[0].Closed);
        Assert.Same(shells[1], root.Current);
    }

    [Fact]
    public void ShowLoginAfterLoginOverShellClosesTheHeldShell()
    {
        var shell = new ClosableShell();
        var root = new RootViewModel(_ => new Login(), () => shell, TimeProvider.System);
        root.ShowShell();
        root.ShowLoginOverShell(new LoginRequest(null, null));

        root.ShowLogin(new LoginRequest(null, null));

        Assert.Equal(1, shell.Closed);
    }

    [Fact]
    public void LoginOverShellWithoutAShellActsLikeShowLogin()
    {
        var root = new RootViewModel(_ => new Login(), () => new ClosableShell(), TimeProvider.System);

        root.ShowLoginOverShell(new LoginRequest(null, null));

        Assert.IsType<Login>(root.Current);
        root.RestoreShell(); // nothing held: no change
        Assert.IsType<Login>(root.Current);
    }
}
