using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using Matinee.App.Diagnostics;

namespace Matinee.App.Platform.Windows;

/// <summary>Crash entries from Windows' Application log, which any user may read.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCrashEvents : ICrashEvents
{
    // Where event 1000 keeps what we read. The names of these fields differ between Windows versions, the order doesn't.
    private const int VersionField = 1, ModuleField = 3, CodeField = 6, ProcessIdField = 8, PathField = 10;

    public IReadOnlyList<CrashEvent> Since(DateTimeOffset time)
    {
        var from = time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var query = new EventLogQuery("Application", PathType.LogName,
            "*[System[((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='.NET Runtime'] and EventID=1026))"
            + $" and TimeCreated[@SystemTime>'{from}']]]");
        var found = new List<CrashEvent>();
        using var reader = new EventLogReader(query);
        while (reader.ReadEvent() is { } record)
        {
            using (record)
            {
                if (Read(record) is { } entry) found.Add(entry);
            }
        }
        return found;
    }

    private static CrashEvent? Read(EventRecord record)
    {
        if (record.TimeCreated is not { } created) return null;
        var at = new DateTimeOffset(created);
        var fields = record.Properties;
        if (record.Id == CrashEvent.DotNetRuntime)
            return record.ProcessId is { } id && fields.Count > 0
                ? new CrashEvent(record.Id, at, id, null, null, null, null, fields[0].Value as string)
                : null;
        return fields.Count > PathField && ProcessId(fields[ProcessIdField].Value) is { } processId
            ? new CrashEvent(record.Id, at, processId, Text(VersionField), Text(ModuleField), Text(CodeField), Text(PathField), null)
            : null;

        string? Text(int field) => fields[field].Value as string;
    }

    /// <summary>A number on Windows 11; hexadecimal text, with or without 0x, on older versions.</summary>
    internal static int? ProcessId(object? value) => value switch
    {
        int id => id,
        uint id => (int)id,
        string text when int.TryParse(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text,
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) => id,
        _ => null,
    };
}
