using Avalonia;
using Matinee.App.Diagnostics;

namespace Matinee.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        FatalErrors.Register();
        StartupTrace.Mark("main");
        StartupTrace.PerfProbeRequested = args.Contains("--perf-probe");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
