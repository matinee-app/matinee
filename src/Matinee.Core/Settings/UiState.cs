using Matinee.Core.Storage;

namespace Matinee.Core.Settings;

/// <summary>The main window's normal-state bounds, in screen pixels, and whether it was maximized.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

/// <summary>What the UI remembers between launches that isn't a setting: the window.</summary>
public sealed record UiState(WindowPlacement? Window)
{
    public static UiState Empty { get; } = new((WindowPlacement?)null);
}

/// <summary>The file shape. <c>Queries</c> is no longer used: older versions kept each grid's sort and filter here, so
/// it is read and written back untouched for them.</summary>
internal sealed record UiStateFile(WindowPlacement? Window, Dictionary<string, LibraryQueryFile>? Queries);

/// <summary>The filter fields are null in files written before filters existed.</summary>
internal sealed record LibraryQueryFile(string? Sort, bool Descending, bool UnwatchedOnly, bool FavoritesOnly,
    List<string?>? Genres = null, List<string?>? OfficialRatings = null, int? YearFrom = null, int? YearTo = null);

/// <summary>
/// <c>ui-state.json</c> in the data directory. Reads are lenient (missing or corrupt = empty); a write that fails is
/// dropped, because remembering a window position must never break closing the window.
/// </summary>
public sealed class UiStateStore(string dataDirectory)
{
    private string FilePath => Path.Combine(dataDirectory, "ui-state.json");

    public UiState Load()
    {
        var file = AtomicJsonFile.Read(FilePath, SettingsJsonContext.Default.UiStateFile);
        return file is null ? UiState.Empty : new UiState(file.Window);
    }

    public void SaveWindow(WindowPlacement placement)
    {
        try
        {
            var current = AtomicJsonFile.ReadStrict(FilePath, SettingsJsonContext.Default.UiStateFile) ?? new UiStateFile(null, null);
            AtomicJsonFile.Write(FilePath, current with { Window = placement }, SettingsJsonContext.Default.UiStateFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // dropped: closing the window matters more than remembering where it was
        }
    }
}
