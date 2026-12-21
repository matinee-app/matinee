using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Matinee.App.Diagnostics;
using Matinee.App.Features.Home;
using Matinee.App.Features.Shell;

namespace Matinee.App.Tests;

[Collection(nameof(StartupTraceTests))] // StartupTrace is process-wide: every test that marks or waits for Home is in here
public class StartupTraceTests
{
    [Fact]
    public void FirstMarkWinsAndFormatIsOneLinePerMark()
    {
        StartupTrace.Reset();
        StartupTrace.Mark("main");
        var first = StartupTrace.Marks[0].Elapsed;
        StartupTrace.Mark("services");
        StartupTrace.Mark("main");

        Assert.Equal(["main", "services"], StartupTrace.Marks.Select(m => m.Name));
        Assert.Equal(first, StartupTrace.Marks[0].Elapsed);
        var lines = StartupTrace.Format().Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Matches(@"^main \d+ ms$", lines[0]);
        Assert.Matches(@"^services \d+ ms$", lines[1]);
    }

    private static async Task<bool> HomeMarked(Action<ShellFixture> arrange, Action<HomeViewModel>? whileLoading = null)
    {
        using var f = new ShellFixture();
        arrange(f);
        StartupTrace.Reset();
        var raised = false;
        void OnHome() => raised = true;
        StartupTrace.HomeInteractive += OnHome;
        try
        {
            var home = new HomeViewModel(f.Context, new ShellViewModel(f.Context));
            home.Open();
            var window = new Window { Content = new HomeView { DataContext = home }, Width = 1280, Height = 800 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            whileLoading?.Invoke(home);
            await home.CurrentLoad!;
            Dispatcher.UIThread.RunJobs();
            // Home marks itself on the frame after its load: once a frame asked for now is drawn, so is that one.
            var drawn = false;
            window.RequestAnimationFrame(_ => drawn = true);
            await Wait.Until(() =>
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                return drawn;
            }, "the next frame");
            window.Close();
            return raised;
        }
        finally
        {
            StartupTrace.HomeInteractive -= OnHome;
        }
    }

    [AvaloniaFact]
    public async Task HomeThatLoadedIsMarkedInteractive() => Assert.True(await HomeMarked(_ => { }));

    [AvaloniaFact]
    public async Task HomeThatFailedIsNotMarkedInteractive() =>
        Assert.False(await HomeMarked(f => f.Server.Throws["GetLibrariesAsync"] = new HttpRequestException("down")));

    [AvaloniaFact]
    public async Task HomeClosedWhileLoadingIsNotMarkedInteractive()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.False(await HomeMarked(
            f => f.Server.BeforeCall = (member, _) => member == "GetNextUpAsync" ? gate.Task : Task.CompletedTask,
            home =>
            {
                home.Close(); // the window closed during startup
                gate.SetResult();
            }));
    }
}
