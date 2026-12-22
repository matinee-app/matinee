using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Matinee.App.Features.Profiles;

public partial class ProfilePickerView : UserControl
{
    private ProfilePickerViewModel? _vm;

    public ProfilePickerView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FocusStartTile();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as ProfilePickerViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnViewModelChanged;
    }

    // Back from the editor (or a change of tiles) puts focus on a tile again, so Enter and the arrows keep working.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProfilePickerViewModel.Editor) && _vm?.Editor is null) FocusStartTile();
    }

    /// <summary>Focuses the tile of <see cref="ProfilePickerViewModel.FocusedTile"/> once its button exists.</summary>
    private void FocusStartTile() => Dispatcher.UIThread.Post(() =>
    {
        if (_vm?.FocusedTile is not { } tile) return;
        var buttons = TileButtons();
        var index = _vm.Tiles.ToList().IndexOf(tile);
        if (index >= 0 && index < buttons.Count) buttons[index].Focus(NavigationMethod.Directional);
    }, DispatcherPriority.Loaded);

    /// <summary>The profile tiles in order, then Add profile.</summary>
    private List<Button> TileButtons() =>
    [
        .. TileList.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("profileTile")),
        AddTile,
    ];
}
