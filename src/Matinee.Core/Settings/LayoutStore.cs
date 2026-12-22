using System.Text.Json.Serialization;
using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>The file shape of a saved layout (<c>home-layout.json</c>, <c>rail-layout.json</c>). Every member is optional, so one bad entry never loses the rest
/// (an entry without an id is dropped; one without "visible" is shown).</summary>
internal sealed record LayoutFile([property: JsonPropertyName("rows")] List<LayoutChoiceFile?>? Rows = null);

internal sealed record LayoutChoiceFile(
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("visible")] bool Visible = true);

/// <summary>
/// <paramref name="fileName"/> in <paramref name="directory"/> (one account's folder): which entries of a list the user
/// arranges are shown, in order. Read once, then kept in memory; each change is written in the background, in call
/// order. Reads are lenient (missing or corrupt = no choices, the default layout) and a write that fails is dropped:
/// the layout then lives on in memory for the rest of the session. A file that can't be read right now (locked by antivirus
/// or a sync client) also loads as no choices, and the next load tries again.
/// </summary>
public class LayoutStore(string directory, string fileName)
{
    private readonly Lock _gate = new();
    private List<LayoutChoice>? _rows; // null until the first read
    private Task _tail = Task.CompletedTask; // the last queued write
    private long _version;

    private string FilePath => Path.Combine(directory, fileName);

    /// <summary>Changes on every save this run (0 before the first): a page that loaded at one version reloads when it
    /// sees another.</summary>
    public long Version
    {
        get { lock (_gate) return _version; }
    }

    /// <summary>After each <see cref="Save"/>, on the caller's thread: <see cref="Load"/> has the new choices.</summary>
    public event Action? Changed;

    public IReadOnlyList<LayoutChoice> Load()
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
    public IReadOnlyList<LayoutChoice> LoadStrict()
    {
        lock (_gate) return [.. _rows ??= Read()];
    }

    /// <summary>Replaces every choice with <paramref name="rows"/>, which come from a layout read with
    /// <see cref="LoadStrict"/>.</summary>
    public void Save(IReadOnlyList<LayoutChoice> rows)
    {
        lock (_gate)
        {
            _rows = [.. rows.Where(r => !string.IsNullOrWhiteSpace(r.Id))];
            Queue(_rows);
        }
        Changed?.Invoke();
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the queued writes; false if they're still running.</summary>
    public bool Flush(TimeSpan timeout)
    {
        Task tail;
        lock (_gate) tail = _tail;
        return tail.Wait(timeout);
    }

    private List<LayoutChoice> Read()
    {
        var file = AtomicJsonFile.ReadStrict(FilePath, SettingsJsonContext.Default.LayoutFile);
        return [.. (file?.Rows ?? []).OfType<LayoutChoiceFile>()
            .Where(r => !string.IsNullOrWhiteSpace(r.Id))
            .Select(r => new LayoutChoice(r.Id!, r.Visible))];
    }

    /// <summary>Under the lock: bumps the version and queues the write of the choices as they are now.</summary>
    private void Queue(List<LayoutChoice> rows)
    {
        _version++;
        var snapshot = new LayoutFile([.. rows.Select(r => new LayoutChoiceFile(r.Id, r.Visible))]);
        _tail = _tail.ContinueWith(_ =>
        {
            try
            {
                AtomicJsonFile.Write(FilePath, snapshot, SettingsJsonContext.Default.LayoutFile);
            }
            catch (Exception)
            {
                // dropped: the layout stays in memory, and saving a row choice must never break the page it is made on
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
}

/// <summary>Which Home rows are shown, in order (see <see cref="HomeLayout"/>).</summary>
public sealed class HomeLayoutStore(string directory) : LayoutStore(directory, "home-layout.json");

/// <summary>Which libraries the side rail shows, in order (see <see cref="RailLayout"/>).</summary>
public sealed class RailLayoutStore(string directory) : LayoutStore(directory, "rail-layout.json");
