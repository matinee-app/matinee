namespace Matinee.App.Diagnostics;

/// <summary>
/// Notes an exception nothing caught, just before it ends the process: a <see cref="CrashRecord"/> for the next start,
/// and the log. The process still ends as it would have, so Windows records the crash too. A crash in native code (mpv,
/// a graphics driver) never gets here; only Windows sees that one (<see cref="CrashWatch"/>).
/// </summary>
public sealed class FatalErrors(string logDirectory, string exePath, TimeProvider time, ErrorLog log)
{
    /// <summary>The running app's; null in tests, and when its data folder can't be named.</summary>
    public static FatalErrors? Current { get; private set; }

    /// <summary>Where it writes: the app's own log once there is one, which knows the servers to hide.</summary>
    public ErrorLog Log { get; set; } = log;

    /// <summary>First thing in Main, so a crash during startup is noted as well.</summary>
    public static void Register()
    {
        try
        {
            var logs = ErrorLog.DirectoryIn(AppEnvironment.DataDirectoryOfCurrentUser());
            var fatal = Current = new FatalErrors(logs, Environment.ProcessPath ?? "", TimeProvider.System,
                new ErrorLog(logs, TimeProvider.System, mask: LogMask.ForCurrentUser()));
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception error) fatal.Record(error);
            };
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            // A data folder that can't be named (MATINEE_DATA_DIR): the app itself says so a moment later.
        }
    }

    public void Record(Exception error)
    {
        try
        {
            new CrashRecord(time.GetUtcNow(), Environment.ProcessId, AppInfo.Version, Error: Log.Mask.Apply(error.ToString()))
                .WriteTo(logDirectory, exePath);
        }
        catch (Exception)
        {
            // The process is ending: nothing may get in the way of the log, or of Windows' own record.
        }
        Log.Write("fatal", error);
    }
}
