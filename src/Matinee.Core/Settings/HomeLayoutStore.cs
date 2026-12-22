using System.Text.Json.Serialization;
using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>The file shape of <c>home-layout.json</c>. Every member is optional, so one bad entry never loses the rest
/// (an entry without an id is dropped; one without "visible" is shown).</summary>
internal sealed record HomeLayoutFile([property: JsonPropertyName("rows")] List<HomeRowChoiceFile?>? Rows = null);

internal sealed record HomeRowChoiceFile(
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("visible")] bool Visible = true);

/// <summary>
/// <c>home-layout.json</c> in <paramref name="directory"/> (one account's folder): which Home rows are shown, in order
/// (see <see cref="HomeLayout"/>). Read once, then kept in memory; each change is written in the background, in call
/// order. Reads are lenient (missing or corrupt = no choices, the default layout) and a write that fails is dropped:
/// the layout then lives on in memory for the rest of the session. A file that can't be read right now (locked by antivirus
/// or a sync client) also loads as no choices, and the next load tries again.
/// </summary>
public sealed class HomeLayoutStore(string directory)
{
    private readonly Lock _gate = new();
    private List<HomeRowChoice>? _rows; // null until the first read
    private Task _tail = Task.CompletedTask; // the last queued write
    private long _version;

    private string FilePath => Path.Combine(directory, "home-layout.json");

    /// <summary>Changes on every save this run (0 before the first): a page that loaded at one version reloads when it
    /// sees another.</summary>
    public long Version
    {
        get { lock (_gate) return _version; }
    }

    public IReadOnlyList<HomeRowChoice> Load()
    {
        try
        {
            return LoadStrict();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>As <see cref="Load"/>, but throws when the file exists and can't be read right now. For a page that
    /// edits the layout: it must not save over choices it couldn't show.</summary>
    public IReadOnlyList<HomeRowChoice> LoadStrict()
    {
        lock (_gate) return [.. _rows ??= Read()];
    }

    /// <summary>Replaces every choice with <paramref name="rows"/>, which come from a layout read with
    /// <see cref="LoadStrict"/>.</summary>
    public void Save(IReadOnlyList<HomeRowChoice> rows)
    {
        lock (_gate)
        {
            _rows = [.. rows.Where(r => !string.IsNullOrWhiteSpace(r.Id))];
            Queue(_rows);
        }
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the queued writes; false if they're still running.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate) tail = _tail;
        return tail.Wait(timeout);
    }

    private List<HomeRowChoice> Read()
    {
        var file = AtomicJsonFile.ReadStrict(FilePath, SettingsJsonContext.Default.HomeLayoutFile);
        return [.. (file?.Rows ?? []).OfType<HomeRowChoiceFile>()
            .Where(r => !string.IsNullOrWhiteSpace(r.Id))
            .Select(r => new HomeRowChoice(r.Id!, r.Visible))];
    }

    /// <summary>Under the lock: bumps the version and queues the write of the choices as they are now.</summary>
    private void Queue(List<HomeRowChoice> rows)
    {
        _version++;
        var snapshot = new HomeLayoutFile([.. rows.Select(r => new HomeRowChoiceFile(r.Id, r.Visible))]);
        _tail = _tail.ContinueWith(_ =>
        {
            try
            {
                AtomicJsonFile.Write(FilePath, snapshot, SettingsJsonContext.Default.HomeLayoutFile);
            }
            catch (Exception)
            {
                // dropped: the layout stays in memory, and saving a row choice must never break Home or Settings
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
}
