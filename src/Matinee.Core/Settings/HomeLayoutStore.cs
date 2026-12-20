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
/// the layout then lives on in memory for the rest of the session.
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
        lock (_gate) return [.. Rows];
    }

    /// <summary>Replaces every choice with <paramref name="rows"/>.</summary>
    public void Save(IReadOnlyList<HomeRowChoice> rows)
    {
        lock (_gate)
        {
            _rows = [.. rows.Where(r => !string.IsNullOrWhiteSpace(r.Id))];
            Queue();
        }
    }

    /// <summary>Hides the row <paramref name="id"/> where it stands, or adds it hidden at the end.</summary>
    public void Hide(string id)
    {
        lock (_gate)
        {
            var at = Rows.FindIndex(r => r.Id == id);
            if (at >= 0) Rows[at] = Rows[at] with { Visible = false };
            else Rows.Add(new(id, false));
            Queue();
        }
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the queued writes; false if they're still running.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate) tail = _tail;
        return tail.Wait(timeout);
    }

    private List<HomeRowChoice> Rows => _rows ??= Read();

    private List<HomeRowChoice> Read()
    {
        var file = AtomicJsonFile.Read(FilePath, SettingsJsonContext.Default.HomeLayoutFile);
        return [.. (file?.Rows ?? []).OfType<HomeRowChoiceFile>()
            .Where(r => !string.IsNullOrWhiteSpace(r.Id))
            .Select(r => new HomeRowChoice(r.Id!, r.Visible))];
    }

    /// <summary>Under the lock: bumps the version and queues the write of the choices as they are now.</summary>
    private void Queue()
    {
        _version++;
        var snapshot = new HomeLayoutFile([.. Rows.Select(r => new HomeRowChoiceFile(r.Id, r.Visible))]);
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
