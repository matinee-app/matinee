using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Controls;

namespace Matinee.App.Tests;

/// <summary>The one drag-to-reorder list, over a plain panel and a virtualized one. (Headless has no drag source, so a
/// drag is started here by its drop events, with the data the grip puts on it.)</summary>
public sealed class ReorderListTests
{
    private sealed class Row(string id)
    {
        public string Id { get; } = id;
    }

    private sealed class Source(IEnumerable<string> ids) : IReorderSource
    {
        public ObservableCollection<Row> Rows { get; } = new(ids.Select(i => new Row(i)));
        public List<string> Moves { get; } = [];
        public string Order => string.Join(' ', Rows.Select(r => r.Id));

        public string KeyOf(object row) => ((Row)row).Id;

        public bool MoveTo(object row, int index)
        {
            Moves.Add($"{((Row)row).Id}>{index}");
            Rows.Move(Rows.IndexOf((Row)row), index);
            return true;
        }
    }

    private const double RowHeight = 40;

    private static (Window Window, ReorderList List, Source Source, ScrollViewer Scroller) Shown(int rows, bool virtualized = false, bool movable = true)
    {
        var source = new Source(Enumerable.Range(0, rows).Select(i => $"r{i}"));
        var list = new ReorderList
        {
            ItemsSource = source.Rows,
            Source = movable ? source : null,
            ItemTemplate = new FuncDataTemplate<Row>((_, _) => new StackPanel
            {
                Height = RowHeight, Orientation = Avalonia.Layout.Orientation.Horizontal,
                Children = { new Button { Content = "one", Width = 60 }, new Button { Content = "two", Width = 60 } },
            }),
            ItemsPanel = new FuncTemplate<Panel?>(() => virtualized ? new VirtualizingStackPanel() : new StackPanel()),
        };
        var scroller = new ScrollViewer { Content = list };
        var window = new Window { Width = 400, Height = 400, Content = scroller };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, list, source, scroller);
    }

    private static Point At(Window window, ReorderList list, int row, double fraction) =>
        list.TranslatePoint(new Point(200, (row + fraction) * RowHeight), window)!.Value;

    private static void Drag(Window window, Point to, IDataTransfer data, bool drop = true)
    {
        window.DragDrop(to, RawDragEventType.DragEnter, data, DragDropEffects.Move);
        window.DragDrop(to, RawDragEventType.DragOver, data, DragDropEffects.Move);
        if (drop) window.DragDrop(to, RawDragEventType.Drop, data, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();
    }

    private static string Marks(ReorderList list) => string.Join(' ', list.GetRealizedContainers()
        .Select(c => (Index: list.IndexFromContainer(c), c.Classes))
        .Where(c => c.Classes.Contains(":dropabove") || c.Classes.Contains(":dropbelow"))
        .Select(c => c.Index + (c.Classes.Contains(":dropabove") ? "^" : "_")));

    [AvaloniaTheory]
    [InlineData(0, 2, 0.75, "r1 r2 r0 r3")] // lower half: after it
    [InlineData(0, 2, 0.25, "r1 r0 r2 r3")] // upper half: before it
    [InlineData(3, 0, 0.25, "r3 r0 r1 r2")]
    [InlineData(0, 3, 0.75, "r1 r2 r3 r0")]
    public void ADropLandsInTheGapUnderThePointer(int row, int over, double fraction, string expected)
    {
        var (window, list, source, _) = Shown(4);

        Drag(window, At(window, list, over, fraction), list.DataFor(source.Rows[row]));

        Assert.Equal(expected, source.Order);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PressingTheGripStartsADragAndItsEndClearsTheMark(bool movable)
    {
        var (window, list, source, _) = Shown(4, movable: movable);
        var end = new TaskCompletionSource<DragDropEffects>();
        var started = new List<IDataTransfer>();
        list.StartDrag = (_, data, _) =>
        {
            started.Add(data);
            return end.Task;
        };

        var button = list.ContainerFromIndex(1)!.GetVisualDescendants().OfType<Button>().First();
        window.MouseDown(button.TranslatePoint(new Point(5, 5), window)!.Value, MouseButton.Left);
        window.MouseUp(button.TranslatePoint(new Point(5, 5), window)!.Value, MouseButton.Left);
        Assert.Empty(started); // only the grip drags

        window.MouseDown(At(window, list, 1, 0.5).WithX(12), MouseButton.Left);
        if (!movable)
        {
            Assert.Empty(started);
            window.Close();
            return;
        }
        var data = Assert.Single(started);
        Drag(window, At(window, list, 3, 0.75), data, drop: false);
        Assert.Equal("3_", Marks(list));

        end.SetResult(DragDropEffects.None); // Esc, or let go outside
        await end.Task;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", Marks(list));

        Drag(window, At(window, list, 3, 0.75), data);
        Assert.Equal(["r1>3"], source.Moves); // it carried the row that was pressed
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1, 0.25)]
    [InlineData(1, 0.75)]
    [InlineData(0, 0.75)]
    [InlineData(2, 0.25)]
    public void ADropOnItsOwnPlaceMovesNothing(int over, double fraction)
    {
        var (window, list, source, _) = Shown(4);

        Drag(window, At(window, list, over, fraction), list.DataFor(source.Rows[1]));

        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void TheMarkShowsTheGapAndGoesAfterADropOrALeave()
    {
        var (window, list, source, _) = Shown(4);
        var data = list.DataFor(source.Rows[0]);

        Drag(window, At(window, list, 2, 0.75), data, drop: false);
        Assert.Equal("3^", Marks(list));
        Drag(window, At(window, list, 3, 0.75), data, drop: false);
        Assert.Equal("3_", Marks(list));
        window.DragDrop(new Point(1, 1), RawDragEventType.DragLeave, data, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", Marks(list));

        Drag(window, At(window, list, 2, 0.75), data);
        Assert.Equal("", Marks(list));
        window.Close();
    }

    [AvaloniaFact]
    public void OtherDataIsIgnored()
    {
        var (window, list, source, _) = Shown(4);
        var text = new DataTransfer();
        text.Add(DataTransferItem.CreateText("r0"));
        var stranger = list.DataFor(new Row("not here")); // a row of another list

        Drag(window, At(window, list, 2, 0.75), text, drop: false);
        Assert.Equal("", Marks(list));
        Drag(window, At(window, list, 2, 0.75), text);
        Drag(window, At(window, list, 2, 0.75), stranger, drop: false);
        Assert.Equal("", Marks(list));
        Drag(window, At(window, list, 2, 0.75), stranger);

        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void AListWithoutASourceHasNoGripsAndCantBeReordered()
    {
        var (window, list, source, _) = Shown(4, movable: false);
        Assert.DoesNotContain(list.GetVisualDescendants().OfType<Control>(), c => c.Classes.Contains("grip") && c.IsVisible);

        list.GetVisualDescendants().OfType<Button>().First().Focus();
        window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
        Assert.Empty(source.Moves);

        list.Source = source; // may be known only after the rows show
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(4, list.GetVisualDescendants().OfType<Control>().Count(c => c.Classes.Contains("grip") && c.IsVisible));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltArrowsMoveTheRowAndFocusStaysOnTheSameControl(bool virtualized)
    {
        var (window, list, source, _) = Shown(virtualized ? 200 : 20, virtualized);
        Button Second(int index) => list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<Button>().Last();
        Second(0).Focus(NavigationMethod.Tab);

        for (var i = 1; i <= 15; i++) // past the bottom of the window
        {
            window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("r0", source.Rows[i].Id);
            var focused = Assert.IsType<Button>(window.FocusManager!.GetFocusedElement());
            Assert.Equal(("two", source.Rows[i]), (focused.Content, focused.DataContext));
        }

        window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("r0", source.Rows[14].Id);
        window.Close();
    }

    private static void AltArrow(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.Alt, key == Key.Up ? PhysicalKey.ArrowUp : PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltArrowsMoveTheRowUnderTheMouseAndKeepMovingItUntilTheMouseMoves(bool virtualized)
    {
        var (window, list, source, _) = Shown(5, virtualized);
        window.MouseMove(At(window, list, 1, 0.5));

        AltArrow(window, Key.Down);
        Assert.Equal("r0 r2 r1 r3 r4", source.Order);
        AltArrow(window, Key.Down); // r2 is under the pointer now, but r1 is the one being moved
        Assert.Equal("r0 r2 r3 r1 r4", source.Order);
        var focused = Assert.IsAssignableFrom<Control>(window.FocusManager!.GetFocusedElement());
        Assert.Equal("r1", ((Row)focused.DataContext!).Id); // so it's highlighted

        window.MouseMove(At(window, list, 1, 0.5) + new Point(2, 1)); // a nudge of the desk
        AltArrow(window, Key.Up);
        Assert.Equal("r0 r2 r1 r3 r4", source.Order);

        window.MouseMove(At(window, list, 0, 0.5));
        AltArrow(window, Key.Down);
        Assert.Equal("r2 r0 r1 r3 r4", source.Order);
        window.Close();
    }

    [AvaloniaFact]
    public void TheMouseOrTheKeyboardPicksTheRowWhicheverCameLast()
    {
        var (window, list, source, _) = Shown(4);
        window.MouseMove(At(window, list, 0, 0.5));
        list.ContainerFromIndex(2)!.GetVisualDescendants().OfType<Button>().First().Focus(NavigationMethod.Tab);

        AltArrow(window, Key.Down);
        Assert.Equal("r0 r1 r3 r2", source.Order);

        window.MouseMove(At(window, list, 0, 0.6));
        AltArrow(window, Key.Down);
        Assert.Equal("r1 r0 r3 r2", source.Order);
        window.Close();
    }

    [AvaloniaFact]
    public void AfterScrollingTheRowNowUnderTheMouseMoves()
    {
        var (window, _, source, scroller) = Shown(40, virtualized: true);
        window.MouseMove(new Point(200, 100));
        AltArrow(window, Key.Down);
        Assert.Equal(["r2>3"], source.Moves);

        window.MouseWheel(new Point(200, 100), new Vector(0, -4));
        Dispatcher.UIThread.RunJobs();
        Assert.True(scroller.Offset.Y > 0);
        var under = (int)((scroller.Offset.Y + 100) / RowHeight);
        AltArrow(window, Key.Down);

        Assert.Equal($"r{under}>{under + 1}", source.Moves[^1]);
        window.Close();
    }

    [AvaloniaFact]
    public void ARowTheMouseOnlySeemsToBeOnDoesntMove()
    {
        var (window, _, source, scroller) = Shown(4);
        window.MouseMove(new Point(200, 300)); // below the rows
        AltArrow(window, Key.Down);

        var over = new Border { Background = Avalonia.Media.Brushes.Black }; // a dialog over the page
        window.Content = null;
        window.Content = new Panel { Children = { scroller, over } };
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(new Point(200, 60));
        AltArrow(window, Key.Down);

        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void AfterADropTheKeysGoOnWithTheDroppedRow()
    {
        var (window, list, source, _) = Shown(5);
        window.MouseMove(At(window, list, 0, 0.5));
        Drag(window, At(window, list, 2, 0.75), list.DataFor(source.Rows[0]));
        Assert.Equal("r1 r2 r0 r3 r4", source.Order);

        AltArrow(window, Key.Down);

        Assert.Equal("r1 r2 r3 r0 r4", source.Order);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(200, 300, true)] // below the rows
    [InlineData(200, 20, true)] // a row's empty space
    [InlineData(70, 20, false)] // a button in a row
    public void AClickOnEmptySpaceTakesTheHighlightAway(double x, double y, bool cleared)
    {
        var (window, list, _, scroller) = Shown(4);
        window.Content = null;
        window.Content = new Panel { Background = Avalonia.Media.Brushes.Black, Children = { scroller } };
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(At(window, list, 1, 0.5));
        AltArrow(window, Key.Down);
        Assert.NotNull(window.FocusManager!.GetFocusedElement());

        window.MouseDown(new Point(x, y), MouseButton.Left);
        window.MouseUp(new Point(x, y), MouseButton.Left);

        Assert.Equal(cleared, window.FocusManager!.GetFocusedElement() is not Button);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TabWalksTheRowsAsShownThenLeaves(bool virtualized)
    {
        var (window, list, source, scroller) = Shown(14, virtualized); // the last ones are off screen
        var (before, after) = (new Button { Content = "before" }, new Button { Content = "after" });
        window.Content = null;
        DockPanel.SetDock(before, Dock.Top);
        DockPanel.SetDock(after, Dock.Bottom);
        window.Content = new DockPanel { Children = { before, new Panel { Children = { scroller } }, after }, LastChildFill = true };
        ((DockPanel)window.Content).Children.Move(1, 2);
        KeyboardNavigation.SetTabIndex(before, 1);
        KeyboardNavigation.SetTabIndex(scroller, 2);
        KeyboardNavigation.SetTabNavigation(scroller, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(after, 3);
        source.Rows.Move(0, 13); // r1 r2 … r13 r0
        source.Rows.Move(5, 1);
        Dispatcher.UIThread.RunJobs();

        List<string> Walk(RawInputModifiers modifiers)
        {
            List<string> seen = [];
            while (true)
            {
                window.KeyPress(Key.Tab, modifiers, PhysicalKey.Tab, null);
                Dispatcher.UIThread.RunJobs();
                var at = (Button)window.FocusManager!.GetFocusedElement()!;
                if (at.DataContext is not Row row) return [.. seen, (string)at.Content!];
                seen.Add($"{row.Id} {at.Content}");
                Assert.True(seen.Count < 40, "Tab goes round in circles");
            }
        }

        var rows = source.Rows.SelectMany(r => new[] { $"{r.Id} one", $"{r.Id} two" }).ToList();
        before.Focus(NavigationMethod.Tab);
        Assert.Equal([.. rows, "after"], Walk(RawInputModifiers.None));
        Assert.Equal([.. rows.AsEnumerable().Reverse(), "before"], Walk(RawInputModifiers.Shift));
        window.Close();
    }

    [AvaloniaFact]
    public void PlainArrowsAndTheEndsMoveNothing()
    {
        var (window, list, source, _) = Shown(4);
        list.GetVisualDescendants().OfType<Button>().First().Focus();

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);

        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void InAScrolledVirtualizedListADropLandsUnderThePointer()
    {
        var (window, list, source, scroller) = Shown(200, virtualized: true);
        scroller.Offset = new Vector(0, 100 * RowHeight);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(list.ContainerFromIndex(0)); // really virtualized

        Drag(window, At(window, list, 104, 0.75), list.DataFor(source.Rows[0]), drop: false);
        Assert.Equal("105^", Marks(list));
        Drag(window, At(window, list, 104, 0.75), list.DataFor(source.Rows[0]));

        Assert.Equal(["r0>104"], source.Moves);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(395, 1)]
    [InlineData(5, -1)]
    public async Task HoldingADragNearAnEdgeScrollsUntilItLeaves(double y, int direction)
    {
        var (window, list, source, scroller) = Shown(200, virtualized: true);
        var start = 100 * RowHeight;
        scroller.Offset = new Vector(0, start);
        Dispatcher.UIThread.RunJobs();
        var data = list.DataFor(source.Rows[100]);

        Drag(window, new Point(200, y), data, drop: false);
        for (var i = 0; i < 100 && Math.Abs(scroller.Offset.Y - start) < 40; i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal(direction, Math.Sign(scroller.Offset.Y - start));
        Assert.NotEqual("", Marks(list)); // the mark follows the rows

        window.DragDrop(new Point(200, y), RawDragEventType.DragLeave, data, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();
        var left = scroller.Offset.Y;
        await Task.Delay(80);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(left, scroller.Offset.Y);
        window.Close();
    }
}
