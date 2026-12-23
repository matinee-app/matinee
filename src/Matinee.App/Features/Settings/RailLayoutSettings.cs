using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Controls;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Settings;

namespace Matinee.App.Features.Settings;

/// <summary>Settings › Side rail: the signed-in account's libraries, and its collections and playlists, each in order and
/// shown or hidden. Every change is saved at once (<see cref="RailLayoutStore"/>), and a change made elsewhere (a library
/// hidden from the rail itself) shows here. Until the libraries load, or when they or the saved layout can't be read, the
/// lists are empty and nothing is saved, so a failed load never wipes the saved layout.</summary>
public sealed partial class RailLayoutSettings : ObservableObject
{
    private readonly RailLayoutStore? _store;
    private readonly Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>> _libraries;
    private readonly string _serverName;
    private IReadOnlyList<MediaLibrary> _available = [];

    private readonly Action<string, Exception>? _logError;

    public RailLayoutSettings(RailLayoutStore? store, Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>> libraries,
        string serverName, string? userName, Action<string, Exception>? logError = null)
    {
        _logError = logError;
        _store = store;
        _libraries = libraries;
        _serverName = serverName;
        Owner = userName is null ? $"Libraries on {serverName}" : $"Libraries on {serverName} · {userName}";
        Libraries = new RailLayoutList(this);
        Collections = new RailLayoutList(this);
        if (store is not null) store.Changed += OnStoreChanged;
    }

    /// <summary>Whose layout this is: the account the rail shows.</summary>
    public string Owner { get; }

    public RailLayoutList Libraries { get; }

    /// <summary>Collections and playlists.</summary>
    public RailLayoutList Collections { get; }

    [ObservableProperty] public partial bool HasRows { get; private set; }

    [ObservableProperty] public partial string? ErrorMessage { get; private set; }

    /// <summary>Loads the libraries and lists them; also the Retry after a failure.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        ErrorMessage = null;
        try
        {
            _available = await _libraries(CancellationToken.None);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _logError?.Invoke("page", e);
            Fail(ServerErrors.IsUnreachable(e) ? $"Can't reach {_serverName}." : "Couldn't load your libraries.");
            return;
        }
        try
        {
            Show(RailLayout.Resolve(_available, _store?.LoadStrict() ?? []));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logError?.Invoke("page", e);
            Fail("Couldn't read your side rail layout.");
        }
    }

    private void Fail(string message)
    {
        _available = [];
        Show([]);
        ErrorMessage = message;
    }

    /// <summary>Back to the server's order with everything shown; choices for libraries this server doesn't have now are
    /// kept.</summary>
    [RelayCommand]
    private void Reset()
    {
        if (!HasRows) return;
        Show(RailLayout.Resolve(_available, []));
        Save();
    }

    private IReadOnlyList<RailEntry> Shown => [.. Libraries.Entries, .. Collections.Entries];

    /// <summary>Lists <paramref name="entries"/>, unless they are what the lists already show: the page's own saves come
    /// back here too, and must not rebuild the row the user is working on.</summary>
    private void Show(IReadOnlyList<RailEntry> entries)
    {
        if (entries.SequenceEqual(Shown)) return;
        Libraries.Show(entries.Where(e => e.Group == RailGroup.Libraries));
        Collections.Show(entries.Where(e => e.Group == RailGroup.Collections));
        HasRows = entries.Count > 0;
    }

    private void OnStoreChanged()
    {
        if (HasRows && _store is not null) Show(RailLayout.Resolve(_available, _store.Load()));
    }

    internal void Save() => _store?.Save(RailLayout.Merge(Shown, _store.Load()));

    /// <summary>The page is gone: stop following the store, which outlives it.</summary>
    public void Close()
    {
        if (_store is not null) _store.Changed -= OnStoreChanged;
    }
}

/// <summary>One of the two lists in Settings › Side rail. A row moves within its own list only.</summary>
public sealed class RailLayoutList(RailLayoutSettings owner) : IReorderSource
{
    public ObservableCollection<RailLayoutRow> Rows { get; } = [];

    internal IEnumerable<RailEntry> Entries => Rows.Select(r => new RailEntry(r.Library, r.Visible));

    internal void Show(IEnumerable<RailEntry> entries)
    {
        Rows.Clear();
        foreach (var entry in entries) Rows.Add(new RailLayoutRow(entry, owner));
    }

    string IReorderSource.KeyOf(object row) => ((RailLayoutRow)row).Library.Id;

    bool IReorderSource.MoveTo(object row, int index) => MoveTo((RailLayoutRow)row, index);

    /// <summary>Moves <paramref name="row"/> to <paramref name="index"/> and saves; false, saving nothing, when it is
    /// there already or there is no such place.</summary>
    public bool MoveTo(RailLayoutRow row, int index)
    {
        var at = Rows.IndexOf(row);
        if (at < 0 || index == at || index < 0 || index >= Rows.Count) return false;
        Rows.Move(at, index);
        owner.Save();
        return true;
    }
}

/// <summary>One library in Settings › Side rail: shown in the rail or not.</summary>
public sealed partial class RailLayoutRow : ObservableObject
{
    private readonly RailLayoutSettings _owner;
    private readonly bool _ready;

    internal RailLayoutRow(RailEntry entry, RailLayoutSettings owner)
    {
        Library = entry.Library;
        _owner = owner;
        Visible = entry.Visible;
        _ready = true;
    }

    internal MediaLibrary Library { get; }

    public string Title => Library.Name;

    [ObservableProperty] public partial bool Visible { get; set; }

    partial void OnVisibleChanged(bool value)
    {
        if (_ready) _owner.Save();
    }
}
