using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>
/// <c>recent-searches.json</c> in <paramref name="directory"/> (one account's folder): the last <see cref="Max"/>
/// searches a result was opened from, newest first. Read once (ahead of time on a pool thread with
/// <see cref="PreloadAsync"/>, at sign-in), then kept in memory, so the search page never waits on the disk; each change
/// is written in the background, in call order. Reads are lenient (missing or corrupt = none) and
/// a write that fails is dropped: the list then lives on in memory for the rest of the session.
/// </summary>
public sealed class RecentSearchStore(string directory)
{
    public const int Max = 5;

    private readonly Lock _gate = new();
    private List<string>? _queries; // null until the first read
    private Task<List<string>>? _preload;
    private Task _tail = Task.CompletedTask; // the last queued write

    private string FilePath => Path.Combine(directory, "recent-searches.json");

    public IReadOnlyList<string> Load()
    {
        lock (_gate) return [.. Queries];
    }

    /// <summary>Puts the trimmed query first; the same search in another case moves up and takes the new spelling.
    /// A blank query changes nothing.</summary>
    public IReadOnlyList<string> Add(string query)
    {
        var trimmed = query.Trim();
        lock (_gate)
        {
            if (trimmed.Length == 0) return [.. Queries];
            Queries.RemoveAll(q => Same(q, trimmed));
            Queries.Insert(0, trimmed);
            if (Queries.Count > Max) Queries.RemoveRange(Max, Queries.Count - Max);
            return Save();
        }
    }

    /// <summary>Starts the first read on a pool thread, so the first <see cref="Load"/> (on the UI thread) finds the
    /// list in memory. Calling it again, or after a read, does nothing more.</summary>
    public Task PreloadAsync()
    {
        lock (_gate)
        {
            if (_queries is not null) return Task.CompletedTask;
            return _preload ??= Task.Run(Read);
        }
    }

    /// <summary>A null or blank query, or one that isn't in the list, changes nothing (and writes nothing).</summary>
    public IReadOnlyList<string> Remove(string? query)
    {
        var trimmed = query?.Trim() ?? "";
        lock (_gate)
        {
            if (Queries.RemoveAll(q => Same(q, trimmed)) == 0) return [.. Queries];
            return Save();
        }
    }

    public IReadOnlyList<string> Clear()
    {
        lock (_gate)
        {
            Queries.Clear();
            return Save();
        }
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the queued writes; false if they're still running.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate) tail = _tail;
        return tail.Wait(timeout);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // A preload still running is waited for, rather than reading the file a second time.
    private List<string> Queries => _queries ??= _preload?.GetAwaiter().GetResult() ?? Read();

    private List<string> Read()
    {
        var file = AtomicJsonFile.Read(FilePath, SettingsJsonContext.Default.ListString);
        var queries = new List<string>();
        foreach (var q in file ?? [])
        {
            if (string.IsNullOrWhiteSpace(q)) continue;
            var trimmed = q.Trim();
            if (!queries.Exists(x => Same(x, trimmed))) queries.Add(trimmed);
        }
        return queries.Count > Max ? queries[..Max] : queries;
    }

    /// <summary>Under the lock: queues the write of the list as it is now, and returns it.</summary>
    private IReadOnlyList<string> Save()
    {
        List<string?> snapshot = [.. Queries];
        _tail = _tail.ContinueWith(_ =>
        {
            try
            {
                AtomicJsonFile.Write(FilePath, snapshot, SettingsJsonContext.Default.ListString);
            }
            catch (Exception)
            {
                // dropped: the list stays in memory, and remembering a search must never break opening a result
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        return [.. Queries];
    }
}
