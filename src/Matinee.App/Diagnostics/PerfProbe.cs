using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Diagnostics;

/// <summary>
/// <c>Matinee.exe --perf-probe</c>: measures the "snappy" targets on the real library, writes
/// <c>perf-probe.json</c> to the data directory and closes the app. Scrolls the largest library from top to bottom one
/// viewport every 100 ms while recording frame intervals, then goes back to Home and samples memory. Needs a saved
/// session, and starts once Home is interactive; when it isn't in time, it writes that and closes. The file holds
/// numbers only: no server, user or token.
/// </summary>
public sealed class PerfProbe(AppServices services, Window window)
{
    private static readonly TimeSpan ScrollStepDelay = TimeSpan.FromMilliseconds(100);

    private string OutputPath => Path.Combine(services.Environment.DataDirectory, "perf-probe.json");

    /// <summary>The largest library; ties go to the first. Null when there are none.</summary>
    public static MediaLibrary? ChooseLibrary(IReadOnlyList<(MediaLibrary Library, int Count)> sizes) =>
        sizes.Count == 0 ? null : sizes.MaxBy(s => s.Count).Library;

    /// <summary>Waits for <see cref="StartupTrace.HomeInteractive"/> (at most <paramref name="homeTimeout"/>), measures,
    /// writes the file and closes the window.</summary>
    public async Task StartAsync(TimeSpan homeTimeout)
    {
        try
        {
            if (services.Root.Current is not ShellViewModel)
            {
                Write(w => w.WriteString("error", "Sign in first."));
                return;
            }
            if (!await HomeInteractiveAsync(homeTimeout))
            {
                Write(w => w.WriteString("error", "Home didn't load."));
                return;
            }
            await MeasureAsync();
        }
        catch (Exception e)
        {
            Write(w => w.WriteString("error", e.GetType().Name + ": " + e.Message));
        }
        finally
        {
            Dispatcher.UIThread.Post(window.Close);
        }
    }

    private static async Task<bool> HomeInteractiveAsync(TimeSpan timeout)
    {
        var home = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnHome() => home.TrySetResult();
        StartupTrace.HomeInteractive += OnHome;
        try
        {
            await home.Task.WaitAsync(timeout);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        finally
        {
            StartupTrace.HomeInteractive -= OnHome;
        }
    }

    private async Task MeasureAsync()
    {
        if (services.Root.Current is not ShellViewModel shell || services.Server is not { } server)
        {
            Write(w => w.WriteString("error", "Sign in first."));
            return;
        }

        // The largest library, chosen by id (two libraries can share a name).
        var libraries = await shell.GetLibrariesAsync(CancellationToken.None);
        var sizes = new List<(MediaLibrary Library, int Count)>();
        foreach (var library in libraries)
            sizes.Add((library, (await server.GetLibraryItemsAsync(library, LibraryQuery.Default, 0, 1, CancellationToken.None)).TotalCount));
        if (ChooseLibrary(sizes) is not { } chosen)
        {
            Write(w => w.WriteString("error", "No libraries."));
            return;
        }
        var items = sizes.First(s => s.Library == chosen).Count;
        shell.SelectCommand.Execute(shell.Libraries.Concat(shell.Collections).First(r => r.Library?.Id == chosen.Id));
        if (shell.Pages.Current is LibraryViewModel library0 && library0.CurrentLoad is { } load) await load;
        await Task.Delay(500); // first rows realized and their posters requested

        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>()
            .Where(s => s.IsEffectivelyVisible).MaxBy(s => s.Extent.Height)
            ?? throw new InvalidOperationException("No scrollable grid found.");

        // Frame intervals while scrolling.
        var intervals = new List<TimeSpan>();
        var scrolling = true;
        TimeSpan? last = null;
        void OnFrame(TimeSpan time)
        {
            if (last is { } previous) intervals.Add(time - previous);
            last = time;
            if (scrolling) window.RequestAnimationFrame(OnFrame);
        }
        window.RequestAnimationFrame(OnFrame);
        while (scroller.Offset.Y + scroller.Viewport.Height < scroller.Extent.Height - 1)
        {
            scroller.Offset = scroller.Offset.WithY(Math.Min(scroller.Offset.Y + scroller.Viewport.Height,
                scroller.Extent.Height - scroller.Viewport.Height));
            await Task.Delay(ScrollStepDelay);
        }
        await Task.Delay(ScrollStepDelay);
        scrolling = false;
        var frames = FrameStats.Summarize(intervals);

        // Memory after browsing (no video has played).
        shell.SelectCommand.Execute(shell.Home);
        await Task.Delay(TimeSpan.FromSeconds(2));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var workingSetMb = process.WorkingSet64 / (1024.0 * 1024.0);
        var managedMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
        var privateWorkingSetMb = ProcessMemory.PrivateWorkingSet() / (1024.0 * 1024.0);

        Write(w =>
        {
            w.WriteStartObject("marks");
            foreach (var (mark, elapsed) in StartupTrace.Marks) w.WriteNumber(mark, Math.Round(elapsed.TotalMilliseconds));
            w.WriteEndObject();
            w.WriteStartObject("scroll");
            w.WriteNumber("frames", frames.Frames);
            w.WriteNumber("p50Ms", Math.Round(frames.P50Ms, 1));
            w.WriteNumber("p95Ms", Math.Round(frames.P95Ms, 1));
            w.WriteNumber("maxMs", Math.Round(frames.MaxMs, 1));
            w.WriteNumber("over50Ms", frames.Over50Ms);
            w.WriteEndObject();
            w.WriteNumber("items", items);
            w.WriteNumber("privateWorkingSetMb", Math.Round(privateWorkingSetMb, 1)); // the RAM target (Task Manager's Memory)
            w.WriteNumber("workingSetMb", Math.Round(workingSetMb, 1));
            w.WriteNumber("managedMb", Math.Round(managedMb, 1));
        });
    }

    private void Write(Action<Utf8JsonWriter> body)
    {
        Directory.CreateDirectory(services.Environment.DataDirectory);
        using var stream = File.Create(OutputPath);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        body(w);
        w.WriteEndObject();
    }
}
