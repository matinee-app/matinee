using System.Globalization;
using System.Text;

namespace Matinee.App.Diagnostics;

/// <summary>
/// Unexpected errors, playback failures and mpv's warnings, in <c>{directory}/matinee.log</c>, for a bug report. Always
/// on, local only (nothing is ever sent), every line masked (<see cref="LogMask"/>), and capped: past
/// <c>capacityBytes</c> the file becomes <c>matinee.1.log</c> (replacing the older one) and a new one starts. No handle
/// stays open, so the user can open or delete it any time. Each category writes at most <see cref="EntriesPerMinute"/>
/// entries a minute. Writing never throws: logging must not take the app down.
/// </summary>
public sealed class ErrorLog(string directory, TimeProvider time, long capacityBytes = 1024 * 1024, LogMask? mask = null)
{
    /// <summary>At most this many entries per category per minute: a damaged stream can make mpv repeat a warning many
    /// times a second, which would push real errors out of the log and keep mpv's event thread on the disk.</summary>
    public const int EntriesPerMinute = 20;

    private readonly Lock _gate = new();

    public string FilePath { get; } = Path.Combine(directory, "matinee.log");

    /// <summary>What is hidden in every line.</summary>
    public LogMask Mask { get; } = mask ?? new LogMask("");

    /// <summary>The log's folder in a data folder.</summary>
    public static string DirectoryIn(string dataDirectory) => Path.Combine(dataDirectory, "logs");

    /// <summary>The file before it, once there is one.</summary>
    public string PreviousPath => Path.Combine(directory, "matinee.1.log");

    // Per category: when its current one-minute window started, entries written in it, entries skipped in it.
    private readonly Dictionary<string, (DateTimeOffset Start, int Written, int Skipped)> _windows = [];

    /// <summary>One entry: <c>2026-11-19T12:00:00.000Z [category] text</c>, further lines indented by two spaces.</summary>
    public void Write(string category, string message) => Write(category, () => message);

    /// <summary>The exception's type and message, its inner exceptions and its stack (<see cref="Exception.ToString"/>).</summary>
    public void Write(string category, Exception error) => Write(category, error.ToString);

    // The one catch-all in the app: the log is called from the last-resort handler and from mpv's event thread, and
    // nothing it meets (an exception that can't describe itself, an unexpected file API error) may escape.
    private void Write(string category, Func<string> describe)
    {
        try
        {
            if (!Admit(category, out var skippedBefore)) return; // skipped entries cost nothing, not even describe()
            var now = time.GetUtcNow();
            var entry = skippedBefore > 0
                ? Format(now, category, $"({skippedBefore} more entries skipped in the last minute)") + Format(now, category, describe())
                : Format(now, category, describe());
            Append(entry);
        }
        catch (Exception)
        {
        }
    }

    /// <returns>False when <paramref name="category"/> already wrote <see cref="EntriesPerMinute"/> entries this minute;
    /// <paramref name="skippedBefore"/> is how many the window that just ended skipped.</returns>
    private bool Admit(string category, out int skippedBefore)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            skippedBefore = 0;
            if (!_windows.TryGetValue(category, out var window) || now - window.Start >= TimeSpan.FromMinutes(1))
            {
                skippedBefore = window.Skipped;
                window = (now, 0, 0);
            }
            if (window.Written >= EntriesPerMinute)
            {
                _windows[category] = window with { Skipped = window.Skipped + 1 };
                return false;
            }
            _windows[category] = window with { Written = window.Written + 1 };
            return true;
        }
    }

    private string Format(DateTimeOffset now, string category, string message)
    {
        var stamp = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var entry = new StringBuilder();
        var first = true;
        foreach (var raw in message.Split('\n'))
        {
            var line = Mask.Apply(raw.TrimEnd('\r'));
            entry.Append(first ? $"{stamp} [{category}] " : "  ").Append(line).Append(Environment.NewLine);
            first = false;
        }
        return entry.ToString();
    }

    private void Append(string entry)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var size = new FileInfo(FilePath) is { Exists: true } current ? current.Length : 0;
                if (size > 0 && size + Encoding.UTF8.GetByteCount(entry) > capacityBytes) TryRollOver();
                File.AppendAllText(FilePath, entry, Encoding.UTF8);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A full disk, a read-only folder, the file open elsewhere: the entry is lost, the app carries on.
                // (Anything else reaches the catch-all in Write.)
            }
        }
    }

    /// <summary>Under the gate. When matinee.1.log can't be replaced (held open without delete sharing), the entry still
    /// goes into matinee.log, which grows past the cap until a later rollover succeeds: losing entries is worse.</summary>
    private void TryRollOver()
    {
        try
        {
            File.Move(FilePath, PreviousPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
