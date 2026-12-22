using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>
/// <c>recent-searches.json</c> in <paramref name="directory"/> (one account's folder): the last <see cref="Max"/>
/// searches a result was opened from, newest first. Read once (ahead of time on a pool thread with
/// <see cref="PreloadAsync"/>, at sign-in), then kept in memory, so the search page never waits on the disk; each change
/// is written in the background, in call order. Reads are lenient (missing or corrupt = none) and
/// a write that fails is dropped: the list then lives on in memory for the rest of the session. While the file can't be
/// read (locked by antivirus or a sync client) only this run's searches are known: each use tries again, and nothing is
/// written until the file's own searches have been read, so they are never overwritten unseen.
/// </summary>
public sealed class RecentSearchStore(string directory)
{
    public const int Max = 5;

    private readonly Lock _gate = new();
    private List<string> _queries = [];
    private bool _loaded;
    // Made before the file could be read; made again on top of the file's list once it can.
    private readonly List<Action<List<string>>> _unmerged = [];
    private Task<List<string>?>? _preload;
    private Task _tail = Task.CompletedTask; // the last queued write

    private string FilePath => Path.Combine(directory, "recent-searches.json");

    public IReadOnlyList<string> Load()
    {
        lock (_gate)
        {
            TryLoad();
            return [.. _queries];
        }
    }

    /// <summary>Puts the trimmed query first; the same search in another case moves up and takes the new spelling.
    /// A blank query changes nothing.</summary>
    public IReadOnlyList<string> Add(string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return Load();
        return Change(queries =>
        {
            queries.RemoveAll(q => Same(q, trimmed));
            queries.Insert(0, trimmed);
            if (queries.Count > Max) queries.RemoveRange(Max, queries.Count - Max);
        });
    }

    /// <summary>Starts the first read on a pool thread, so the first <see cref="Load"/> (on the UI thread) finds the
    /// list in memory. Calling it again, or after a read, does nothing more.</summary>
    public Task PreloadAsync()
    {
        lock (_gate)
        {
            if (_loaded) return Task.CompletedTask;
            return _preload ??= Task.Run(Read);
        }
    }

    /// <summary>A null or blank query, or one that isn't in the list, changes nothing (and writes nothing).</summary>
    public IReadOnlyList<string> Remove(string? query)
    {
        var trimmed = query?.Trim() ?? "";
        lock (_gate)
        {
            TryLoad();
            if (!_queries.Exists(q => Same(q, trimmed))) return [.. _queries];
            return Change(queries => queries.RemoveAll(q => Same(q, trimmed)));
        }
    }

    public IReadOnlyList<string> Clear() => Change(queries => queries.Clear());

    /// <summary>Waits up to <paramref name="timeout"/> for the queued writes; false if they're still running.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate) tail = _tail;
        return tail.Wait(timeout);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Under the lock: reads the file once, with this run's changes on top; false while it can't be read (the
    /// next use tries again).</summary>
    private bool TryLoad()
    {
        if (_loaded) return true;
        // A preload still running is waited for, rather than reading the file a second time.
        var queries = _preload?.GetAwaiter().GetResult() ?? Read();
        if (queries is null) return false;
        foreach (var change in _unmerged) change(queries);
        _unmerged.Clear();
        _queries = queries;
        return _loaded = true;
    }

    /// <summary>Null when the file exists but can't be read right now.</summary>
    private List<string>? Read()
    {
        List<string?>? file;
        try
        {
            file = AtomicJsonFile.ReadStrict(FilePath, SettingsJsonContext.Default.ListString);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        var queries = new List<string>();
        foreach (var q in file ?? [])
        {
            if (string.IsNullOrWhiteSpace(q)) continue;
            var trimmed = q.Trim();
            if (!queries.Exists(x => Same(x, trimmed))) queries.Add(trimmed);
        }
        return queries.Count > Max ? queries[..Max] : queries;
    }

    /// <summary>Makes the change, queues a write of the list, and returns it.</summary>
    private IReadOnlyList<string> Change(Action<List<string>> change)
    {
        lock (_gate)
        {
            TryLoad();
            change(_queries);
            if (!_loaded) _unmerged.Add(change);
            QueueWrite();
            return [.. _queries];
        }
    }

    /// <summary>Under the lock.</summary>
    private void QueueWrite()
    {
        _tail = _tail.ContinueWith(_ =>
        {
            try
            {
                List<string?> snapshot;
                lock (_gate)
                {
                    if (!TryLoad()) return; // never over a list nobody has seen; the next change tries again
                    snapshot = [.. _queries];
                }
                AtomicJsonFile.Write(FilePath, snapshot, SettingsJsonContext.Default.ListString);
            }
            catch (Exception)
            {
                // dropped: the list stays in memory, and remembering a search must never break opening a result
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
}
