using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Settings;

/// <summary>
/// Reordering Settings › Home's rows: drag a row by its grip (a line marks the gap it would land in), or Alt+↑/↓ on a
/// row, where focus stays on the moved row so the keys keep moving the same one. There are no per-row arrow buttons: a
/// second click on one landed on the row that had just slid under the pointer.
/// </summary>
internal static class HomeRowDrag
{
    /// <summary>What a dragged row carries: its id. In-process, so nothing outside Matinee can drop one.</summary>
    private static readonly DataFormat<string> RowFormat = DataFormat.CreateInProcessFormat<string>("matinee-home-row");

    public static IDataTransfer DataFor(HomeRowSetting row)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(RowFormat, row.Id));
        return data;
    }

    /// <summary>Makes <paramref name="list"/> (an ItemsControl of <see cref="HomeRowSetting"/>) reorderable;
    /// <paramref name="owner"/> gives the page the rows belong to.</summary>
    public static void Attach(ItemsControl list, Func<HomeLayoutSettings?> owner)
    {
        DragDrop.SetAllowDrop(list, true);
        list.AddHandler(InputElement.PointerPressedEvent, (_, e) => StartDragAsync(e, owner).Forget(), RoutingStrategies.Bubble);
        DragDrop.AddDragOverHandler(list, (_, e) => Over(list, e, owner()));
        DragDrop.AddDragLeaveHandler(list, (_, _) => owner()?.ShowDropAt(null));
        DragDrop.AddDropHandler(list, (_, e) => Dropped(list, e, owner()));
        // Tunnel: before a scroll viewer or a control takes the arrow keys.
        list.AddHandler(InputElement.KeyDownEvent, (_, e) => Key(list, e, owner()), RoutingStrategies.Tunnel);
    }

    private static async Task StartDragAsync(PointerPressedEventArgs e, Func<HomeLayoutSettings?> owner)
    {
        if (e.Source is not Visual source || !e.GetCurrentPoint(source).Properties.IsLeftButtonPressed) return;
        var grip = source.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.Classes.Contains("grip"));
        if (grip?.DataContext is not HomeRowSetting row) return;
        e.Handled = true;
        try
        {
            await DragDrop.DoDragDropAsync(e, DataFor(row), DragDropEffects.Move);
        }
        finally
        {
            owner()?.ShowDropAt(null); // a drag cancelled outside the list leaves no mark
        }
    }

    private static bool Carries(DragEventArgs e) => e.DataTransfer.Contains(RowFormat);

    private static void Over(ItemsControl list, DragEventArgs e, HomeLayoutSettings? page)
    {
        if (page is null || !Carries(e))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        e.DragEffects = DragDropEffects.Move;
        page.ShowDropAt(GapAt(list, e.GetPosition(list)));
        e.Handled = true;
    }

    private static void Dropped(ItemsControl list, DragEventArgs e, HomeLayoutSettings? page)
    {
        if (page is null || !Carries(e)) return;
        var id = e.DataTransfer.TryGetValue(RowFormat);
        var row = page.Rows.FirstOrDefault(r => r.Id == id);
        if (row is not null) page.MoveToInsertion(row, GapAt(list, e.GetPosition(list)));
        page.ShowDropAt(null);
        e.Handled = true;
    }

    /// <summary>The gap at <paramref name="point"/> (in the list's coordinates): before the first row whose middle is
    /// below it, or after the last.</summary>
    private static int GapAt(ItemsControl list, Point point)
    {
        for (var i = 0; i < list.ItemCount; i++)
        {
            if (list.ContainerFromIndex(i) is not { } row) continue;
            if (row.TranslatePoint(new Point(0, row.Bounds.Height / 2), list) is { } middle && point.Y < middle.Y) return i;
        }
        return list.ItemCount;
    }

    private static void Key(ItemsControl list, KeyEventArgs e, HomeLayoutSettings? page)
    {
        if (page is null || e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Avalonia.Input.Key.Up or Avalonia.Input.Key.Down)) return;
        if ((e.Source as StyledElement)?.DataContext is not HomeRowSetting row) return;
        e.Handled = true; // at the end of the list too: Alt+arrow never scrolls the page instead
        if (!page.MoveBy(row, e.Key == Avalonia.Input.Key.Up ? -1 : 1)) return;
        // The moved row's container may be a new one: give focus back to the row, not to the place it left.
        Dispatcher.UIThread.Post(() =>
            list.ContainerFromItem(row)?.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault()?.Focus(NavigationMethod.Directional));
    }
}
