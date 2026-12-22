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

    internal static UpdateBannerViewModel Banner(BannerState state, int percent = 0, bool needsAdmin = false, bool setupExited = false,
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

    /// <summary>The buttons on show, each as its name and its text.</summary>
    private static List<string> VisibleButtons(Window window) => window.GetVisualDescendants().OfType<Button>()
        .Where(b => b.IsEffectivelyVisible)
        .Select(b => $"{b.Name}: {b.GetVisualDescendants().OfType<TextBlock>().Single().Text}").ToList();

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static string Message(Window window) => Named<TextBlock>(window, "Message").Text!;

    private static bool BarShown(Window window) => window.FindDescendantOfType<ProgressBar>()!.IsEffectivelyVisible;

    private static bool ShieldShown(Window window, string name = "Shield") =>
        Named<Avalonia.Controls.Shapes.Path>(window, name).IsEffectivelyVisible;

    [AvaloniaTheory]
    [InlineData(BannerState.Available, "Matinee 0.7.0 is available.", "DownloadButton: Download", "LaterButton: Later")]
    [InlineData(BannerState.Downloading, "Downloading Matinee 0.7.0… 42%", "CancelButton: Cancel")]
    [InlineData(BannerState.Ready, "Matinee 0.7.0 is ready.", "RestartButton: Restart to update", "LaterButton: Later")]
    [InlineData(BannerState.Installing, "Installing Matinee 0.7.0…")]
    [InlineData(BannerState.Failed, "Couldn't download the update.", "RetryButton: Retry", "LaterButton: Later")]
    [InlineData(BannerState.Blocked, "Matinee is already being updated.", "LaterButton: Later")]
    public void EachStateShowsItsMessageAndButtons(BannerState state, string message, params string[] buttons)
    {
        var window = Show(state, percent: state == BannerState.Downloading ? 42 : 0);

        Assert.Equal(message, Message(window));
        Assert.Equal(buttons, VisibleButtons(window));
        Assert.Equal(state == BannerState.Downloading, BarShown(window));
        window.Close();
    }

    [AvaloniaFact]
    public void SetupThatExitedShowsRestartAgain()
    {
        var window = Show(BannerState.Failed, setupExited: true);

        Assert.Equal("The update wasn't installed.", Message(window));
        Assert.Equal(["RestartButton: Restart to update", "LaterButton: Later"], VisibleButtons(window));
        window.Close();
    }

    /// <summary>The shield says an admin prompt comes next: starting setup on an all-users install, also from Retry after
    /// a failed install. Retry after a failed download only downloads again.</summary>
    [AvaloniaTheory]
    [InlineData(BannerState.Ready, false, false, "Shield", false)]
    [InlineData(BannerState.Ready, true, false, "Shield", true)]
    [InlineData(BannerState.Failed, true, true, "RetryShield", true)]
    [InlineData(BannerState.Failed, true, false, "RetryShield", false)]
    public void TheShieldShowsWhenTheButtonStartsSetupForAllUsers(BannerState state, bool needsAdmin, bool installFailed,
        string shield, bool shown)
    {
        var window = Show(state, needsAdmin: needsAdmin, installFailed: installFailed);

        Assert.Equal(shown, ShieldShown(window, shield));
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
