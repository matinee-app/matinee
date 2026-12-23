using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Controls;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Settings;

namespace Matinee.App.Features.Settings;

/// <summary>Settings › Home: the signed-in account's Home rows, in order, each shown or hidden. Every change is saved at
/// once (<see cref="HomeLayoutStore"/>). The rows come from the server's libraries: until they load, or when they
/// or the saved layout can't be read, the list is empty and nothing is saved, so a failed load never wipes the saved
/// layout.</summary>
public sealed partial class HomeLayoutSettings(
    HomeLayoutStore? store,
    Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>> libraries,
    string serverName,
    string? userName,
    Action<string, Exception>? logError = null) : ObservableObject, IReorderSource
{
    private IReadOnlyList<HomeRowSpec> _available = [];

    /// <summary>Whose layout this is: the account Home shows.</summary>
    public string Owner { get; } = userName is null ? $"Rows on Home for {serverName}" : $"Rows on Home for {serverName} · {userName}";

    public ObservableCollection<HomeRowSetting> Rows { get; } = [];

    [ObservableProperty] public partial string? ErrorMessage { get; private set; }

    /// <summary>Loads the libraries and lists the rows; also the Retry after a failure.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        ErrorMessage = null;
        try
        {
            _available = HomeLayout.Available(await libraries(CancellationToken.None));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            logError?.Invoke("page", e);
            _available = [];
            Rows.Clear();
            ErrorMessage = ServerErrors.IsUnreachable(e) ? $"Can't reach {serverName}." : "Couldn't load your libraries.";
            return;
        }
        IReadOnlyList<LayoutChoice> saved;
        try
        {
            saved = store?.LoadStrict() ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logError?.Invoke("page", e);
            _available = [];
            Rows.Clear();
            ErrorMessage = "Couldn't read your Home layout.";
            return;
        }
        Show(HomeLayout.Resolve(_available, saved));
    }

    /// <summary>Back to the default order and visibility; choices for rows this server doesn't have now are kept.</summary>
    [RelayCommand]
    private void Reset()
    {
        if (_available.Count == 0) return;
        Show(HomeLayout.Default(_available));
        Save();
    }

    private void Show(IReadOnlyList<HomeLayoutRow> layout)
    {
        Rows.Clear();
        foreach (var row in layout) Rows.Add(new HomeRowSetting(row.Row, row.Visible, this));
    }

    string IReorderSource.KeyOf(object row) => ((HomeRowSetting)row).Id;

    bool IReorderSource.MoveTo(object row, int index) => MoveTo((HomeRowSetting)row, index);

    /// <summary>Moves <paramref name="row"/> to <paramref name="index"/> and saves; false, saving nothing, when it is
    /// there already or there is no such place.</summary>
    public bool MoveTo(HomeRowSetting row, int index)
    {
        var at = Rows.IndexOf(row);
        if (at < 0 || index == at || index < 0 || index >= Rows.Count) return false;
        Rows.Move(at, index);
        Save();
        return true;
    }

    internal void Save()
    {
        if (store is null) return;
        store.Save(HomeLayout.Merge([.. Rows.Select(r => new HomeLayoutRow(r.Spec, r.Visible))], store.Load()));
    }
}

/// <summary>One row in Settings › Home: shown or not.</summary>
public sealed partial class HomeRowSetting : ObservableObject
{
    private readonly HomeLayoutSettings _owner;
    private readonly bool _ready;

    internal HomeRowSetting(HomeRowSpec spec, bool visible, HomeLayoutSettings owner)
    {
        Spec = spec;
        _owner = owner;
        Visible = visible;
        _ready = true;
    }

    internal HomeRowSpec Spec { get; }

    public string Id => Spec.Id;

    public string Title => Spec.Title;

    [ObservableProperty] public partial bool Visible { get; set; }

    partial void OnVisibleChanged(bool value)
    {
        if (_ready) _owner.Save();
    }
}
