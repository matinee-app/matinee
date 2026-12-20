using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Updates;
using Matinee.Update;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class UpdateBannerViewTests
{
    private sealed class NoSource : IUpdateSource
    {
        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) => throw new NotSupportedException();

        public Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class NoLauncher : ISetupLauncher
    {
        public Task<int>? TryStart(string setup, IReadOnlyList<string> args, string installFolder) => null;
    }

    private static UpdateBannerViewModel Banner(BannerState state, int percent = 0, bool needsAdmin = false, bool setupExited = false,
        bool installFailed = false)
    {
        var temp = Path.GetTempPath();
        var service = new UpdateService(new UpdateChecker(new NoSource(), "-"), new NoSource(), new AppVersion(0, 6, 0), "win-x64",
            temp, temp, temp, new FakeInstallRecords(), new NoLauncher(), () => false, new FakeTimeProvider(), (_, _) => { });
        var banner = new UpdateBannerViewModel(service, () => false, _ => true);
        banner.Preview(state, percent: percent, needsAdmin: needsAdmin, setupExited: setupExited, installFailed: installFailed);
        return banner;
    }

    private static Window Show(BannerState state, int percent = 0, bool needsAdmin = false, bool setupExited = false,
        bool installFailed = false)
    {
        var banner = Banner(state, percent, needsAdmin, setupExited, installFailed);
        var window = new Window { Width = 900, Height = 200, Content = new UpdateBanner { DataContext = banner } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static List<string> VisibleButtons(Window window) => window.GetVisualDescendants().OfType<Button>()
        .Where(b => b.IsEffectivelyVisible).Select(b => b.Name!).ToList();

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static string Message(Window window) => Named<TextBlock>(window, "Message").Text!;

    private static bool BarShown(Window window) => window.FindDescendantOfType<ProgressBar>()!.IsEffectivelyVisible;

    private static bool ShieldShown(Window window, string name = "Shield") =>
        Named<Avalonia.Controls.Shapes.Path>(window, name).IsEffectivelyVisible;

    [AvaloniaFact]
    public void AvailableShowsDownloadAndLater()
    {
        var window = Show(BannerState.Available);

        Assert.Equal("Matinee 0.7.0 is available.", Message(window));
        Assert.Equal(["DownloadButton", "LaterButton"], VisibleButtons(window));
        Assert.Equal("Download", Named<Button>(window, "DownloadButton").Content);
        Assert.False(BarShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public void DownloadingShowsProgressAndCancel()
    {
        var window = Show(BannerState.Downloading, percent: 42);

        Assert.Equal("Downloading Matinee 0.7.0… 42%", Message(window));
        Assert.Equal(["CancelButton"], VisibleButtons(window));
        Assert.True(BarShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public void ReadyShowsRestartAndLater()
    {
        var window = Show(BannerState.Ready);

        Assert.Equal("Matinee 0.7.0 is ready.", Message(window));
        Assert.Equal(["RestartButton", "LaterButton"], VisibleButtons(window));
        var label = Named<Button>(window, "RestartButton").GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal("Restart to update", label.Text);
        Assert.False(ShieldShown(window));
        Assert.False(BarShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public void ReadyForAllUsersShowsTheShield()
    {
        var window = Show(BannerState.Ready, needsAdmin: true);

        Assert.True(ShieldShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public void InstallingShowsNoButtons()
    {
        var window = Show(BannerState.Installing);

        Assert.Equal("Installing Matinee 0.7.0…", Message(window));
        Assert.Empty(VisibleButtons(window));
        Assert.False(BarShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public void FailedShowsRetryAndLater()
    {
        var window = Show(BannerState.Failed);

        Assert.Equal("Couldn't download the update.", Message(window));
        Assert.Equal(["RetryButton", "LaterButton"], VisibleButtons(window));
        var label = Named<Button>(window, "RetryButton").GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.Equal("Retry", label.Text);
        Assert.False(ShieldShown(window, "RetryShield"));
        Assert.False(BarShown(window));
        window.Close();
    }

    /// <summary>Retry after a failed install starts the setup again: on an all-users install that is a UAC prompt.</summary>
    [AvaloniaFact]
    public void RetryAfterAFailedInstallForAllUsersShowsTheShield()
    {
        var window = Show(BannerState.Failed, needsAdmin: true, installFailed: true);

        Assert.Equal("Couldn't install Matinee 0.7.0.", Message(window));
        Assert.Equal(["RetryButton", "LaterButton"], VisibleButtons(window));
        Assert.True(ShieldShown(window, "RetryShield"));
        window.Close();
    }

    /// <summary>Retry after a failed download only downloads again: no admin prompt, no shield.</summary>
    [AvaloniaFact]
    public void RetryAfterAFailedDownloadForAllUsersHasNoShield()
    {
        var window = Show(BannerState.Failed, needsAdmin: true);

        Assert.False(ShieldShown(window, "RetryShield"));
        window.Close();
    }

    [AvaloniaFact]
    public void SetupThatExitedShowsRestartAgain()
    {
        var window = Show(BannerState.Failed, setupExited: true);

        Assert.Equal("The update wasn't installed.", Message(window));
        Assert.Equal(["RestartButton", "LaterButton"], VisibleButtons(window));
        window.Close();
    }

    [AvaloniaFact]
    public void BlockedShowsOnlyLater()
    {
        var window = Show(BannerState.Blocked);

        Assert.Equal("Matinee is already being updated.", Message(window));
        Assert.Equal(["LaterButton"], VisibleButtons(window));
        Assert.False(BarShown(window));
        window.Close();
    }

    /// <summary>Item 53: the banner owns a row above the page, so it pushes the page down instead of covering its top.</summary>
    [AvaloniaFact]
    public void TheBannerPushesThePageDownInsteadOfCoveringIt()
    {
        using var dir = new TempDir();
        var http = new Jellyfin.Tests.StubHttpHandler();
        var services = AppServices.Create(new AppEnvironment(dir.Path, new InMemorySecretStore(), http, http, TimeProvider.System));
        var window = new MainWindow { DataContext = services.Root };
        window.Show();
        services.Root.Update = Banner(BannerState.Available);
        Dispatcher.UIThread.RunJobs();

        var banner = window.FindControl<ContentControl>("UpdateHost")!;
        var page = window.FindControl<ContentControl>("ShellHost")!;
        Assert.True(banner.IsEffectivelyVisible);
        var bannerBottom = banner.TranslatePoint(new Avalonia.Point(0, banner.Bounds.Height), window)!.Value.Y;
        var pageTop = page.TranslatePoint(new Avalonia.Point(0, 0), window)!.Value.Y;
        Assert.True(pageTop >= bannerBottom, $"The page starts at {pageTop}, above the banner's bottom ({bannerBottom}).");

        // Hidden, the row takes no room: the page starts at the top of the window's client area.
        services.Root.Update.Preview(BannerState.Hidden);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, page.TranslatePoint(new Avalonia.Point(0, 0), window)!.Value.Y);
        window.Close();
    }

    /// <summary>In the shell the banner pushes only the page down: the rail still starts at the top.</summary>
    [AvaloniaFact]
    public async Task InTheShellTheBannerPushesThePageButNotTheRail()
    {
        using var f = new PlayerFixture();
        f.Root.ShowShell();
        await f.ShellVm.StartAsync();
        var window = new MainWindow { DataContext = f.Root };
        window.Show();
        f.Root.Update = Banner(BannerState.Available);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Named<ContentControl>(window, "UpdateHost").IsEffectivelyVisible);
        var banner = Named<ContentControl>(window, "ShellUpdateHost");
        Assert.True(banner.IsEffectivelyVisible);
        const double titleBarHeight = 0; // the system's title bar is outside the client area
        var top = (Control c) => c.TranslatePoint(new Point(0, 0), window)!.Value.Y;
        var shell = window.FindDescendantOfType<Features.Shell.ShellView>()!;
        Assert.Equal(titleBarHeight, top(shell));
        var bannerBottom = banner.TranslatePoint(new Point(0, banner.Bounds.Height), window)!.Value.Y;
        Assert.True(top(Named<ContentControl>(window, "PageHost")) >= bannerBottom);

        f.Root.Update.Preview(BannerState.Hidden);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(titleBarHeight, top(Named<ContentControl>(window, "PageHost")));
        window.Close();
    }
}
