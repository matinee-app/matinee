using Matinee.Core.Storage;

namespace Matinee.App.Diagnostics;

/// <summary>
/// Finds out whether this copy of Matinee crashed since it last looked: from the note Matinee left itself
/// (<see cref="FatalErrors"/>) and from Windows' event log, which also has crashes in native code. A power cut or a
/// Windows shutdown leaves neither. Reads files and the event log: never on the UI thread.
/// </summary>
public sealed class CrashWatch(string logDirectory, string exePath, int processId, string? version, ICrashEvents? events,
    TimeProvider time, LogMask mask)
{
    private const string ExceptionInfo = "Exception Info: ";

    /// <summary>Windows reuses process ids; what belongs to one crash is written within seconds.</summary>
    private static readonly TimeSpan OneCrash = TimeSpan.FromMinutes(1);

    private string StatePath => CrashRecord.FileOf(exePath, logDirectory, "crash-watch");

    /// <summary>The last crash found, for a report; null when there was none.</summary>
    public CrashRecord? Latest => AtomicJsonFile.Read(StatePath, CrashJsonContext.Default.CrashWatchState)?.Latest;

    /// <summary>The newest crash since the last check, each returned only once. On the first run only the time is
    /// remembered: what Windows has from before then was never asked about. Never throws.</summary>
    public CrashRecord? Check()
    {
        try
        {
            var state = AtomicJsonFile.ReadStrict(StatePath, CrashJsonContext.Default.CrashWatchState);
            var now = time.GetUtcNow();
            var found = Newest(state);
            var latest = state?.Latest;
            var isKnown = found is not null && latest is not null && IsSame(found, latest);
            // Windows may write about a crash after it was already found: only the details are new then.
            if (isKnown) latest = latest! with { Module = latest.Module ?? found!.Module, Code = latest.Code ?? found!.Code, Error = latest.Error ?? found!.Error };
            else latest = found ?? latest;
            // Before it is returned: one that can't be remembered would be shown at every start.
            AtomicJsonFile.Write(StatePath, new CrashWatchState(now, processId, version, latest), CrashJsonContext.Default.CrashWatchState);
            File.Delete(CrashRecord.FileOf(exePath, logDirectory, "crash")); // it is in the state now
            return isKnown ? null : found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private CrashRecord? Newest(CrashWatchState? state)
    {
        var own = CrashRecord.ReadFrom(logDirectory, exePath);
        var recorded = state is null ? null : FromEvents(state);
        if (own is null || recorded is null) return own ?? recorded;
        if (IsSame(own, recorded)) return own with { Module = recorded.Module, Code = recorded.Code };
        return own.Time > recorded.Time ? own : recorded;
    }

    private CrashRecord? FromEvents(CrashWatchState previous)
    {
        IReadOnlyList<CrashEvent> all;
        try
        {
            all = events?.Since(previous.LastCheck) ?? [];
        }
        catch (Exception)
        {
            return null; // switched off, damaged or not allowed: Matinee's own note is still there
        }
        var ours = all.Where(IsOurs).OrderBy(e => e.Time).ToList();
        if (ours.Count == 0) return null;
        // One crash can have several entries; the first with the failing file says what happened.
        var entry = ours.FirstOrDefault(e => e.Id == CrashEvent.ApplicationError && IsOneCrash(e, ours[^1])) ?? ours[^1];
        var text = all.FirstOrDefault(e => e.Id == CrashEvent.DotNetRuntime && IsOneCrash(e, entry))?.Text;
        if (text?.IndexOf(ExceptionInfo, StringComparison.Ordinal) is >= 0 and var start) text = text[(start + ExceptionInfo.Length)..];
        return new CrashRecord(entry.Time, entry.ProcessId, entry.Version ?? previous.Version, entry.Module, entry.Code,
            text is null ? null : mask.Apply(text));

        // .NET's entry has no path. It can be the only one, for native code too (Windows Error Reporting is off): then it is
        // ours when it names the process of our last start.
        bool IsOurs(CrashEvent e) => e.Id == CrashEvent.ApplicationError
            ? string.Equals(e.Path, exePath, StringComparison.OrdinalIgnoreCase)
            : e.ProcessId == previous.ProcessId && e.Text?.Contains("Application: " + ExeName, StringComparison.OrdinalIgnoreCase) == true;
    }

    private string ExeName => exePath[(exePath.LastIndexOfAny(['\\', '/']) + 1)..];

    private static bool IsOneCrash(CrashEvent a, CrashEvent b) => IsSame(a.ProcessId, a.Time, b.ProcessId, b.Time);

    private static bool IsSame(CrashRecord a, CrashRecord b) => IsSame(a.ProcessId, a.Time, b.ProcessId, b.Time);

    private static bool IsSame(int processA, DateTimeOffset timeA, int processB, DateTimeOffset timeB) =>
        processA == processB && (timeA - timeB).Duration() <= OneCrash;
}

/// <param name="ProcessId">The start that looked, to recognize its own crash later; so is <paramref name="Version"/>.</param>
internal sealed record CrashWatchState(DateTimeOffset LastCheck, int ProcessId, string? Version, CrashRecord? Latest);
