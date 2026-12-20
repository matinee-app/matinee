using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Matinee.App.Features.Search;

/// <summary>
/// The search page. Arrow keys between box, chips, recent searches and cards are XY focus (set in the XAML); this
/// class adds what XY focus can't know: Down from the box goes to the chips or the first recent search, Up from the
/// first recent search comes back, Esc steps back toward the box (and clears it), Delete forgets a recent search, and
/// typing while a card has focus goes into the box. Esc in an empty box is left to the window (back).
/// </summary>
public partial class SearchView : UserControl
{
    private SearchViewModel? _vm;

    public SearchView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown);
        AddHandler(TextInputEvent, OnTextInput);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        QueryBox.Focus();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.FocusRequested -= FocusBox;
        _vm = DataContext as SearchViewModel;
        if (_vm is not null) _vm.FocusRequested += FocusBox;
    }

    private void FocusBox()
    {
        QueryBox.Focus();
        QueryBox.SelectAll();
    }

    private IEnumerable<Button> RecentButtons => RecentList.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("recent"));

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Hidden (the player is up, focus left on a card under it): the keys aren't for this page.
        if (e.KeyModifiers != KeyModifiers.None || _vm is null || !IsEffectivelyVisible) return;
        var inBox = e.Source is Visual source && (source == QueryBox || QueryBox.IsVisualAncestorOf(source));
        var recent = (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { } b && b.Classes.Contains("recent") ? b : null;
        switch (e.Key)
        {
            case Key.Escape when inBox:
                if (_vm.Query.Length == 0) return; // the window's Esc (back) runs
                _vm.Query = "";
                e.Handled = true;
                break;
            case Key.Escape:
                FocusBox();
                e.Handled = true;
                break;
            case Key.Down when inBox:
                Control? next = _vm.ShowChips
                    ? ChipRow.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault()
                    : RecentButtons.FirstOrDefault();
                if (next?.Focus(NavigationMethod.Directional) == true) e.Handled = true;
                break;
            case Key.Up when recent is not null && recent == RecentButtons.FirstOrDefault():
                QueryBox.Focus(NavigationMethod.Directional);
                e.Handled = true;
                break;
            case Key.Delete when recent?.DataContext is RecentSearchViewModel search:
                search.RemoveCommand.Execute(null);
                RecentButtons.FirstOrDefault()?.Focus(NavigationMethod.Directional);
                if (!_vm.ShowRecent) QueryBox.Focus();
                e.Handled = true;
                break;
        }
    }

    /// <summary>A letter typed while a card, chip or recent search has focus goes on the end of the query. Space is left
    /// alone: it presses the focused button.</summary>
    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (!IsEffectivelyVisible) return; // under the player: the letter isn't for the search box
        if (e.Source is Visual source && (source == QueryBox || QueryBox.IsVisualAncestorOf(source))) return;
        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl)) return;
        QueryBox.Focus();
        QueryBox.Text = (QueryBox.Text ?? "") + e.Text;
        QueryBox.CaretIndex = QueryBox.Text.Length;
        QueryBox.ClearSelection();
        e.Handled = true;
    }
}
