using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Controls;
using Matinee.App.Diagnostics;
using Matinee.App.Features.Shell;
using Matinee.App.Focusing;

namespace Matinee.App.Features.Library;

public partial class LibraryView : UserControl
{
    private const double HorizontalMargins = 80;
    private LibraryViewModel? _vm;

    /// <summary>Years sit indented under their decade in the filter flyout.</summary>
    public static readonly IValueConverter YearIndent =
        new FuncValueConverter<bool, Thickness>(isYear => isYear ? new Thickness(14, 0, 0, 0) : default);

    public LibraryView()
    {
        InitializeComponent();
        Scroller.SizeChanged += (_, e) =>
        {
            if (DataContext is LibraryViewModel vm) vm.OnViewportWidthChanged(e.NewSize.Width - HorizontalMargins);
        };
        Scroller.ScrollChanged += (_, _) =>
        {
            if (DataContext is LibraryViewModel vm) vm.ScrollOffset = Scroller.Offset.Y;
        };
        VirtualizedPage.KeepScrollWhenShownAgain(this, Scroller);
        NavGroup.SetItems(RowsList, new LineItems(RowsList, Scroller, line => ((GridRowViewModel)line).Row.Count,
            (line, i) => ((GridRowViewModel)line).Slots[i].Card?.Item.Id, id => _vm?.IndexOfLoaded(id) ?? -1));
        // The choices load with the grid; opening the flyout asks again if that failed.
        ((Avalonia.Controls.Primitives.PopupFlyoutBase)FilterButton.Flyout!).Opening += (_, _) => _vm?.LoadFilterOptionsAsync().Forget();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.RestoreScroll -= OnRestoreScroll;
            _vm.ScrollToIndex -= OnScrollToIndex;
            _vm.Replaced -= OnReplaced;
        }
        _vm = DataContext as LibraryViewModel;
        if (_vm is not null)
        {
            _vm.RestoreScroll += OnRestoreScroll;
            _vm.ScrollToIndex += OnScrollToIndex;
            _vm.Replaced += OnReplaced;
        }
    }

    private void OnReplaced() => NavGroup.ForgetPlace(RowsList);

    /// <summary>After the reloaded rows have been laid out, so the extent is there to scroll into.</summary>
    private void OnRestoreScroll(double y) =>
        Dispatcher.UIThread.Post(() => Scroller.Offset = new Vector(Scroller.Offset.X, y), DispatcherPriority.Background);

    /// <summary>A–Z: puts the row holding the item at the top. Rows are all the same height, so a realized one gives
    /// the offset without realizing the rows in between.</summary>
    private void OnScrollToIndex(int index)
    {
        if (_vm is null) return;
        var row = -1;
        for (var i = 0; i < _vm.Rows.Count; i++)
        {
            var r = _vm.Rows[i].Row;
            if (index >= r.Start && index < r.Start + r.Count)
            {
                row = i;
                break;
            }
        }
        if (row < 0) return;
        var height = RowsList.GetRealizedContainers().Select(c => c.Bounds.Height).FirstOrDefault(h => h > 0);
        if (height <= 0)
        {
            RowsList.ScrollIntoView(row);
            FocusAfterJump(index);
            return;
        }
        Scroller.Offset = new Vector(Scroller.Offset.X, row * height);
        FocusAfterJump(index);
    }

    /// <summary>A letter chosen with the keyboard goes on into the grid, unless the user went elsewhere meanwhile; after a
    /// click the focus stays out of sight. The letter itself has no focus now: it is off while the server is asked.</summary>
    private void FocusAfterJump(int index)
    {
        if (this.FindAncestorOfType<ShellView>() is not { PageFocus.IsKeyboard: true, Keyboard: var keyboard }) return;
        if (keyboard.Focused is { } focused && !LetterList.IsVisualAncestorOf(focused)) return;
        keyboard.FocusItem(RowsList, index);
    }
}
