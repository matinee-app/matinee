using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>
/// <c>grid-state.json</c> in <paramref name="directory"/>: each library grid's sort and filter, by grid key. Reads are
/// lenient (missing or corrupt = the default query); a write that fails is dropped, because remembering a toolbar
/// choice must never break the toolbar.
/// <para>A key "family:id" (<see cref="MemberKey"/>, one person's page) is a member of the family "family": until the
/// member has a choice of its own it gets the family's entry, so an entry saved under the bare family key (every
/// person's page used to share "person") seeds them all. Only the <see cref="MembersKept"/> members saved last are
/// kept per family, so visiting many people never grows the file without bound.</para>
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

    /// <summary>How many members of one family keep their own choice on disk; the least recently saved go first.</summary>
    internal int MembersKept { get; init; } = 200;

    /// <summary>The key of one member of a family of grids ("person" + "p-1" = "person:p-1").</summary>
    public static string MemberKey(string family, string id) => family + ":" + id;

    private static string? FamilyOf(string key) => key.IndexOf(':') is var at and > 0 ? key[..at] : null;

    private string FilePath => Path.Combine(directory, "grid-state.json");

    /// <summary>What's on disk for the grid, unless a newer choice is still queued; a member without its own falls back
    /// to its family's.</summary>
    public LibraryQuery QueryFor(string key)
    {
        lock (_gate)
        {
            if (_pending.TryGetValue(key, out var own)) return own.Query;
            var file = AtomicJsonFile.Read(FilePath, SettingsJsonContext.Default.DictionaryStringLibraryQueryFile);
            if (Entry(file, key) is { } entry) return ToQuery(entry);
            if (FamilyOf(key) is not { } family) return LibraryQuery.Default;
            if (_pending.TryGetValue(family, out var shared)) return shared.Query;
            return Entry(file, family) is { } familyEntry ? ToQuery(familyEntry) : LibraryQuery.Default;
        }
    }

    private static LibraryQueryFile? Entry(Dictionary<string, LibraryQueryFile>? file, string key) =>
        file is not null && file.TryGetValue(key, out var entry) ? entry : null;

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
                // Rebuilt in order with this key last, so the file's order is the order of the latest saves.
                var queries = new Dictionary<string, LibraryQueryFile>();
                foreach (var (k, v) in current ?? []) if (k != key) queries[k] = v;
                queries[key] = ToFile(query);
                if (FamilyOf(key) is { } family)
                {
                    var members = queries.Keys.Where(k => FamilyOf(k) == family).ToList();
                    foreach (var oldest in members.Take(members.Count - MembersKept)) queries.Remove(oldest);
                }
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
