using Matinee.Core.Storage;

namespace Matinee.Core.Tracks;

/// <summary>
/// Per-series audio/subtitle preferences, persisted to <c>{dataDirectory}/track-memory.json</c>
/// (a JSON object keyed by series id). Loads lazily; a missing or corrupt file starts empty. While the
/// file can't be read (locked by antivirus or a sync client) only this run's choices are known: each use tries again,
/// and nothing is saved until the file's own choices have been read, so they are never overwritten unseen.
/// Safe to call from several threads; overlapping saves run one at a time.
/// </summary>
public sealed class TrackMemoryStore(string dataDirectory)
{
    private const string FileName = "track-memory.json";
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private Dictionary<string, TrackPreference> _entries = [];
    private bool _loaded;
    // Made before the file could be read; made again on top of the file's choices once it can.
    private readonly List<Action<Dictionary<string, TrackPreference>>> _unmerged = [];

    private string FilePath => Path.Combine(dataDirectory, FileName);

    public TrackPreference? Get(string seriesId)
    {
        lock (_gate)
        {
            TryLoad();
            return _entries.GetValueOrDefault(seriesId);
        }
    }

    public void Set(string seriesId, TrackPreference preference) => Change(entries => entries[seriesId] = preference);

    /// <summary>The user picked tracks for an episode of <paramref name="seriesId"/> (details page or mid-playback): the
    /// pick becomes the series' preference, by language, mode and title tag (<see cref="TrackPreferences.FromPick"/>).</summary>
    public void RememberPick(string seriesId, AudioTrack? audio, SubtitleTrack? subtitle) => Change(entries =>
        entries[seriesId] = TrackPreferences.FromPick(audio, subtitle, entries.GetValueOrDefault(seriesId)));

    /// <summary>Throws, leaving the file as it is, when it can't be read or written.</summary>
    public async Task SaveAsync(CancellationToken ct)
    {
        await _saveGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Copied inside the save gate: a save that waited its turn never writes older choices over newer ones.
            Dictionary<string, TrackPreference> snapshot;
            lock (_gate)
            {
                Load();
                snapshot = new Dictionary<string, TrackPreference>(_entries);
            }
            await AtomicJsonFile.WriteAsync(FilePath, snapshot, TrackMemoryJsonContext.Default.DictionaryStringTrackPreference, ct)
                .ConfigureAwait(false);
        }
        finally
        {
            _saveGate.Release();
        }
    }

    /// <summary>Saves; false when the file can't be read or written (the preferences stay in memory for this run, and the next
    /// change saves again).</summary>
    public async Task<bool> TrySaveAsync()
    {
        try
        {
            await SaveAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Change(Action<Dictionary<string, TrackPreference>> change)
    {
        lock (_gate)
        {
            TryLoad();
            change(_entries);
            if (!_loaded) _unmerged.Add(change);
        }
    }

    /// <summary>Under the lock: loads the file if it can be read now; otherwise the next use tries again.</summary>
    private void TryLoad()
    {
        try
        {
            Load();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // playback goes on with this run's choices
        }
    }

    /// <summary>Under the lock: reads the file once, with this run's choices on top. Throws while it can't be read.</summary>
    private void Load()
    {
        if (_loaded) return;
        var entries = AtomicJsonFile.ReadStrict(FilePath, TrackMemoryJsonContext.Default.DictionaryStringTrackPreference) ?? [];
        foreach (var change in _unmerged) change(entries);
        _unmerged.Clear();
        _entries = entries;
        _loaded = true;
    }
}
