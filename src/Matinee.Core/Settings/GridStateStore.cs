using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>
/// <c>grid-state.json</c> in <paramref name="directory"/>: each library grid's sort and filter, by grid key. Reads are
/// lenient (missing or corrupt = the default query); a write that fails is dropped, because remembering a toolbar
/// choice must never break the toolbar.
/// </summary>
public sealed class GridStateStore(string directory)
{

    private readonly Lock _gate = new();
    // Saved, maybe not yet on disk. The number is the save's place in the queue: only that save's own write may clear it.
    private readonly Dictionary<string, (LibraryQuery Query, long Save)> _pending = [];
    private long _saves;
    private Task _tail = Task.CompletedTask; // the last queued write

    /// <summary>Test hook: runs on the write queue just before each grid choice is written.</summary>
    internal Action? BeforeQueryWrite { get; set; }

    private string FilePath => Path.Combine(directory, "grid-state.json");

    /// <summary>What's on disk for the grid, unless a newer choice is still queued.</summary>
    public LibraryQuery QueryFor(string key)
    {
        lock (_gate)
        {
            if (_pending.TryGetValue(key, out var pending)) return pending.Query;
            var file = AtomicJsonFile.Read(FilePath, SettingsJsonContext.Default.DictionaryStringLibraryQueryFile);
            return file is not null && file.TryGetValue(key, out var entry) && entry is not null ? ToQuery(entry) : LibraryQuery.Default;
        }
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the queued grid writes; false if they're still running.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate) tail = _tail;
        return tail.Wait(timeout);
    }

    /// <summary>Remembers a grid's choice at once (<see cref="QueryFor"/> returns it) and writes it in the background,
    /// one write at a time in call order, so a toolbar click never waits on the disk. A write that fails leaves the
    /// choice in memory for the rest of the session. The task completes when this write has finished; it never
    /// faults.</summary>
    public Task SaveQuery(string key, LibraryQuery query)
    {
        lock (_gate)
        {
            var save = ++_saves;
            _pending[key] = (query, save);
            return _tail = _tail.ContinueWith(_ =>
            {
                BeforeQueryWrite?.Invoke();
                bool written;
                try
                {
                    written = Update(key, query);
                }
                catch (Exception)
                {
                    written = false; // never fault the queue
                }
                lock (_gate)
                    if (written && _pending.TryGetValue(key, out var current) && current.Save == save) _pending.Remove(key);
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    /// <summary>False when the file couldn't be read or written (the failure is swallowed).</summary>
    private bool Update(string key, LibraryQuery query)
    {
        lock (_gate)
        {
            try
            {
                var current = AtomicJsonFile.ReadStrict(FilePath, SettingsJsonContext.Default.DictionaryStringLibraryQueryFile);
                var queries = new Dictionary<string, LibraryQueryFile>(current ?? []) { [key] = ToFile(query) };
                AtomicJsonFile.Write(FilePath, queries, SettingsJsonContext.Default.DictionaryStringLibraryQueryFile);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private static LibraryQuery ToQuery(LibraryQueryFile file) => new(
        Enum.TryParse<LibrarySort>(file.Sort, ignoreCase: false, out var sort) && Enum.IsDefined(sort) ? sort : LibrarySort.Name,
        file.Descending, file.UnwatchedOnly, file.FavoritesOnly)
    {
        Genres = Names(file.Genres),
        OfficialRatings = Names(file.OfficialRatings),
        Years = file is { YearFrom: { } from, YearTo: { } to } && from <= to ? new YearRange(from, to) : null,
    };

    private static List<string> Names(List<string?>? names) =>
        (names ?? []).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).Distinct().ToList();

    private static LibraryQueryFile ToFile(LibraryQuery query) =>
        new(query.Sort.ToString(), query.Descending, query.UnwatchedOnly, query.FavoritesOnly,
            query.Genres.Count == 0 ? null : [.. query.Genres], query.OfficialRatings.Count == 0 ? null : [.. query.OfficialRatings],
            query.Years?.From, query.Years?.To);
}
