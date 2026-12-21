using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Details;
using Matinee.App.Features.Home;
using Matinee.App.Features.Search;
using Matinee.App.Features.Series;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Renders every page with data in a headless window, so XAML, binding and resource mistakes fail here.</summary>
public sealed class ViewSmokeTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private static readonly ImageRef Art = new("x", ImageKind.Primary, "t");

    public void Dispose() => _f.Dispose();

    private static MediaItem Movie(string id, TimeSpan? resume = null) =>
        new(id, $"Movie {id}", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(91), resume, true, Art, Art, Art);

    private static MediaItem Episode(string id) =>
        new(id, $"Episode {id}", MediaItemKind.Episode, "series-1", "Show", 1, 2, TimeSpan.FromMinutes(44), TimeSpan.FromMinutes(10), false, Art, Art, Art);

    private static Window Render(object viewModel)
    {
        var window = new Window { Width = 1280, Height = 800, Content = ViewLocator.Create(viewModel), DataContext = viewModel };
        ((Control)window.Content!).DataContext = viewModel;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public async Task EveryPageRenders()
    {
        _f.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _f.Server.NextUp = [Episode("e1")];
        _f.Server.Resume = [Movie("m1", TimeSpan.FromMinutes(3))];
        _f.Server.Latest = _ => [Movie("m2")];
        _f.Server.Seasons = _ => [new MediaItem("season-1", "Season 1", MediaItemKind.Season, "series-1", "Show", 1, null, null, null, false, Art)];
        _f.Server.Episodes = _ => [Episode("e1"), Episode("e2")];
        _f.Server.Search = _ => [Movie("m3"), Episode("e3")];
        _f.Server.Details = id => new MediaItemDetails(Movie(id, TimeSpan.FromMinutes(5)), "Overview.", 2018, ["Drama"], "PG-13",
            ShellFixture.Source(id) with
            {
                SubtitleTracks = [new SubtitleTrack(3, "eng", "English", false, false, false, null)],
            });

        var shell = new ShellViewModel(_f.Context);
        var shellWindow = Render(shell);
        await shell.StartAsync();
        await shell.Pages.Current!.CurrentLoad!;
        Dispatcher.UIThread.RunJobs();
        Assert.IsType<HomeViewModel>(shell.Pages.Current);

        var series = new SeriesViewModel(new MediaItem("series-1", "Show", MediaItemKind.Series, null, null, null, null, null, null, false), _f.Context, shell);
        await series.OnNavigatedToAsync(CancellationToken.None);
        Render(series);

        var season = new SeasonViewModel(_f.Server.Seasons("series-1")[0], _f.Context, shell, ct => _f.Server.GetEpisodesAsync("series-1", ct));
        await season.OnNavigatedToAsync(CancellationToken.None);
        Render(season);

        var details = new DetailsViewModel(Movie("m1"), _f.Context);
        await details.OnNavigatedToAsync(CancellationToken.None);
        Render(details);

        var search = new SearchViewModel(_f.Context, shell);
        Render(search);

        Render(new SettingsViewModel(_f.Context with { Accounts = new FakeAccounts(new AccountEntry("a1", "Pi", "alex", "http://jellyfin.example.com:8096/", true)) }));

        shellWindow.Close();
}

    [AvaloniaFact]
    public async Task HomeRowCardsAreSpaced()
    {
        _f.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _f.Server.Latest = _ => [Movie("m1"), Movie("m2"), Movie("m3")];
        var shell = new ShellViewModel(_f.Context);
        var window = Render(shell);
        await shell.StartAsync();
        await shell.Pages.Current!.CurrentLoad!;
        Dispatcher.UIThread.RunJobs();

        static List<Avalonia.Controls.Presenters.ContentPresenter> Cards(Features.Cards.CardRow row) =>
            row.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>()
                .Where(c => c.GetVisualParent() is Avalonia.Controls.VirtualizingStackPanel).OrderBy(c => c.Bounds.X).ToList();
        var row = window.GetVisualDescendants().OfType<Features.Cards.CardRow>().First(r => Cards(r).Count >= 3);
        var cards = Cards(row);

        Assert.True(cards.Count >= 2);
        Assert.Equal(row.ItemWidth + Features.Cards.CardRow.Spacing, cards[1].Bounds.X - cards[0].Bounds.X);
        window.Close();
    }

    [AvaloniaFact]
    public async Task PlayerOverlayViewBuilds()
    {
        using var f = new PlayerFixture();
        f.Shell.Server.Episodes = _ => [Episode("e1"), Episode("e2")];
        f.Shell.Server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.Zero, TimeSpan.FromMinutes(1))];
        var request = new Core.Playback.PlayRequest(Episode("e1"), ShellFixture.Source("e1") with
        {
            SubtitleTracks = [new SubtitleTrack(3, "eng", "English", false, false, false, null)],
            Chapters = [new Chapter("Intro", TimeSpan.Zero), new Chapter("Part A", TimeSpan.FromMinutes(1))],
        }, new Core.TrackSelection(1, 3), TimeSpan.Zero);
        var player = f.CreatePlayer(request);
        await player.StartWithAsync(0);
        f.Player.Emit(f.Player.State with { IsBuffering = true, BufferedAhead = TimeSpan.FromSeconds(4), DownloadSpeed = 2_000_000 });

        var window = new Window { Width = 1280, Height = 720, Content = new Features.Player.PlayerOverlayView { DataContext = player } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Skip intro");
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Buffering · 4 s buffered · 2 MB/s");
        window.Close();
    }

    [AvaloniaFact]
    public async Task PlaybackInfoPanelShowsThePlayersNumbers()
    {
        using var f = new PlayerFixture();
        f.Player.Stats = new Core.Playback.PlaybackStats { VideoCodec = "hevc", Width = 3840, Height = 2160, HardwareDecoder = "d3d11va" };
        var player = f.CreatePlayer(new Core.Playback.PlayRequest(PlayerFixture.Movie, ShellFixture.Source("movie-1"),
            new Core.TrackSelection(1, null), TimeSpan.Zero));
        await player.StartWithAsync(0);
        var window = new Window { Width = 1280, Height = 720, Content = new Features.Player.PlayerOverlayView { DataContext = player } };
        window.Show();

        var info = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(ToolTip.GetTip(b), "Playback info (I)"));
        info.Command!.Execute(null);
        await Wait.Until(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Hardware (d3d11va)");
        }, "the info rows");

        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "HEVC · 3840×2160");
        window.Close();
    }

    [AvaloniaFact]
    public async Task NextEpisodeButtonLooksDisabledOnTheLastEpisode()
    {
        // Fluent doesn't dim a disabled button's content, and the player icons set their own stroke.
        using var f = new PlayerFixture();
        f.Shell.Server.Episodes = _ => [Episode("e1"), Episode("e2")];
        var request = new Core.Playback.PlayRequest(Episode("e2"), ShellFixture.Source("e2"), new Core.TrackSelection(1, null), TimeSpan.Zero);
        var player = f.CreatePlayer(request);
        await player.StartWithAsync(0);

        var window = new Window { Width = 1280, Height = 720, Content = new Features.Player.PlayerOverlayView { DataContext = player } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var next = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(ToolTip.GetTip(b), "Next episode (Shift+N)"));
        Assert.False(next.IsEffectivelyEnabled);
        Assert.True(next.Opacity < 1, $"opacity {next.Opacity}");
        window.Close();
    }

    [AvaloniaFact]
    public async Task RefreshButtonAndF5ReloadEverything()
    {
        var shell = new ShellViewModel(_f.Context);
        var view = new ShellView { DataContext = shell };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();

        var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RefreshButton");
        Assert.Same(shell.ReloadAllCommand, button.Command);
        button.Focus();
        Assert.Null(shell.ReloadAllCommand.ExecutionTask);
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.F5, Avalonia.Input.RawInputModifiers.None);
        Assert.NotNull(shell.ReloadAllCommand.ExecutionTask);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheServerButtonOpensAFlyoutWithTheAccountsAndAddAServer()
    {
        var accounts = new FakeAccounts(new AccountEntry("a1", "Pi", "alex", "http://a/", false),
            new AccountEntry("b1", "Den", "bob", "http://b/", true));
        var shell = new ShellViewModel(_f.Context with { Accounts = accounts });
        var view = new ShellView { DataContext = shell };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();

        var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ServerButton");
        Assert.Equal("Server: Den, signed in as bob", ToolTip.GetTip(button));
        Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "DE");

        button.Flyout!.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        var content = (Control)((Flyout)button.Flyout).Content!;
        var texts = content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Pi", texts);
        Assert.Contains("Den", texts);
        Assert.Contains("alex", texts);
        Assert.Contains("Add a server\u2026", texts);
        window.Close();
    }

    /// <summary>Opens the server button's flyout over <paramref name="accounts"/> and clicks the flyout button whose text
    /// is <paramref name="text"/>, the way a mouse click does (the click handler closes the flyout).</summary>
    private async Task<Window> ClickInServerFlyoutAsync(FakeAccounts accounts, string text)
    {
        var shell = new ShellViewModel(_f.Context with { Accounts = accounts });
        var view = new ShellView { DataContext = shell };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();
        var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ServerButton");
        button.Flyout!.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        var content = (Control)((Flyout)button.Flyout).Content!;
        var target = content.GetVisualDescendants().OfType<Button>()
            .First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text));

        ((Avalonia.Automation.Provider.IInvokeProvider)Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(target)).Invoke();
        Dispatcher.UIThread.RunJobs();
        Assert.False(button.Flyout.IsOpen);
        return window;
    }

    private static void Hover(Control control, bool on)
    {
        ((Avalonia.Controls.IPseudoClasses)control.Classes).Set(":pointerover", on);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task TheServerButtonAndItsFlyoutRowsLightUpUnderThePointer()
    {
        var accounts = new FakeAccounts(new AccountEntry("b1", "Den", "bob", "http://b/", true));
        var shell = new ShellViewModel(_f.Context with { Accounts = accounts });
        var view = new ShellView { DataContext = shell };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();
        var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ServerButton");
        var badge = button.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("serverBadge"));

        var idle = (badge.Background, badge.BorderBrush);
        Hover(button, true);
        Assert.NotEqual(idle, (badge.Background, badge.BorderBrush));

        button.Flyout!.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        var content = (Control)((Flyout)button.Flyout).Content!;
        foreach (var item in content.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("menuItem")))
        {
            var presenter = item.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
            var before = presenter.Background;
            Hover(item, true);
            Assert.NotEqual(before, presenter.Background);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void LoginTextActionsBrightenUnderThePointer()
    {
        var login = new Features.Login.LoginViewModel(new Matinee.Jellyfin.ServerProbe(new HttpClient(new Matinee.Jellyfin.Tests.StubHttpHandler()),
                new Matinee.Jellyfin.JellyfinClientInfo("t", "0123456789abcdef0123456789abcdef", "1")),
            (_, _) => throw new InvalidOperationException(), TimeProvider.System,
            new Features.Login.LoginRequest(null, null, () => { }));
        var view = new Features.Login.LoginView { DataContext = login };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var cancel = view.GetVisualDescendants().OfType<Button>()
            .First(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Cancel"));
        var text = cancel.GetVisualDescendants().OfType<TextBlock>().Single();

        var before = text.Foreground;
        Hover(cancel, true);
        Assert.NotEqual(before, text.Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public async Task LoginKeepsTheProbedServerOnScreenReadOnly()
    {
        var http = new Matinee.Jellyfin.Tests.StubHttpHandler();
        http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("true");
        var login = new Features.Login.LoginViewModel(new Matinee.Jellyfin.ServerProbe(new HttpClient(http),
                new Matinee.Jellyfin.JellyfinClientInfo("t", "0123456789abcdef0123456789abcdef", "1")),
            (_, _) => throw new InvalidOperationException(), TimeProvider.System,
            new Features.Login.LoginRequest(null, null, null));
        var view = new Features.Login.LoginView { DataContext = login };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var server = view.FindControl<TextBox>("ServerBox")!;
        Assert.False(server.IsReadOnly);

        login.ServerAddress = "jellyfin.example.com:8096";
        await login.ConnectCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(server.IsEffectivelyVisible);
        Assert.True(server.IsReadOnly);
        Assert.True(view.FindControl<TextBox>("UsernameBox")!.IsFocused);
        var change = view.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Change");

        change.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(server.IsReadOnly);
        Assert.False(view.FindControl<TextBox>("UsernameBox")!.IsEffectivelyVisible);
        Assert.True(server.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingAddAServerInTheFlyoutAddsAServer()
    {
        var accounts = new FakeAccounts(new AccountEntry("b1", "Den", "bob", "http://b/", true));

        var window = await ClickInServerFlyoutAsync(accounts, "Add a server\u2026");

        Assert.Equal(1, accounts.Added);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingAnotherServerInTheFlyoutSwitchesToIt()
    {
        var accounts = new FakeAccounts(new AccountEntry("a1", "Pi", "alex", "http://a/", false),
            new AccountEntry("b1", "Den", "bob", "http://b/", true));

        var window = await ClickInServerFlyoutAsync(accounts, "Pi");

        Assert.Equal(["a1"], accounts.Switched);
        window.Close();
    }
}
