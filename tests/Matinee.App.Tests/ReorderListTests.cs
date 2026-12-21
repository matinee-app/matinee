using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Controls;

namespace Matinee.App.Tests;

/// <summary>The one drag-to-reorder list, over a plain panel and a virtualized one, driven by the mouse and keys.</summary>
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

    /// <summary>The middle of the row's grip.</summary>
    private static Point Grip(Window window, ReorderList list, int row)
    {
        var grip = list.ContainerFromIndex(row)!.GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("grip"));
        return grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
    }

    private static void MoveTo(Window window, Point to)
    {
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Presses the row's grip and moves just far enough for a drag.</summary>
    private static void PickUp(Window window, ReorderList list, int row)
    {
        var grip = Grip(window, list, row);
        window.MouseDown(grip, MouseButton.Left);
        MoveTo(window, grip + new Point(0, 5));
    }

    /// <summary>Holds the dragged row's middle at <paramref name="listY"/> in the list.</summary>
    private static void DragTo(Window window, ReorderList list, double listY) =>
        MoveTo(window, list.TranslatePoint(new Point(12, listY), window)!.Value);

    private static double Middle(int row) => (row + 0.5) * RowHeight;

    private static void Drop(Window window)
    {
        window.MouseUp(new Point(12, 12), MouseButton.Left); // where the mouse last moved is what counts
        Dispatcher.UIThread.RunJobs();
    }

    private static string Shifts(ReorderList list) =>
        string.Join(' ', list.GetRealizedContainers().OrderBy(list.IndexFromContainer).Select(ReorderList.ShiftOf));

    private static List<int> Hidden(ReorderList list) =>
        [.. list.GetRealizedContainers().Where(c => c.Classes.Contains(":dragged")).Select(list.IndexFromContainer)];

    private static T Part<T>(ReorderList list, string name) where T : Control =>
        list.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static double GhostTop(ReorderList list) => Part<Image>(list, "PART_Ghost").GetBaseValue(Canvas.TopProperty).Value; // where it is or is sliding to

    private static double LiftedTop(ReorderList list) => Part<Border>(list, "PART_Lifted").GetBaseValue(Canvas.TopProperty).Value;

    /// <summary>How far the row is drawn from its place now, part way through a slide or not.</summary>
    private static double Seen(ReorderList list, int row) => list.ContainerFromIndex(row)!.RenderTransform?.Value.M32 ?? 0;

    /// <summary>A slide no machine is slow enough to finish: what's asserted "on its way" really is.</summary>
    private static readonly TimeSpan Endless = TimeSpan.FromHours(1);

    /// <summary>Waits for something that must happen; the limit only ends a test that has failed, on a slow machine too.</summary>
    private static async Task WaitFor(Func<bool> done)
    {
        for (var waited = Stopwatch.StartNew(); !done() && waited.Elapsed < TimeSpan.FromSeconds(30);)
        {
            await Task.Delay(10);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(done());
    }

    /// <summary>No drag, and once the row has glided into place nothing of it is left.</summary>
    private static async Task AssertAtRest(ReorderList list)
    {
        Assert.Null(list.Landing);
        await WaitFor(() => !list.IsGliding && list.GetRealizedContainers().All(c => (c.RenderTransform?.Value.M32 ?? 0) == 0));
        Assert.Null(list.Landing);
        Assert.All(list.GetRealizedContainers(), c => Assert.Equal(0, ReorderList.ShiftOf(c)));
        Assert.Empty(Hidden(list));
        Assert.All(list.GetVisualDescendants().OfType<Canvas>().Where(c => c.Name == "PART_DragLayer"), c => Assert.False(c.IsVisible));
    }

    [AvaloniaTheory]
    [InlineData(0, 2, "0 -40 -40 0", "r1 r2 r0 r3", false)]
    [InlineData(0, 2, "0 -40 -40 0", "r1 r2 r0 r3", true)]
    [InlineData(3, 0, "40 40 40 0", "r3 r0 r1 r2", false)]
    [InlineData(3, 0, "40 40 40 0", "r3 r0 r1 r2", true)]
    [InlineData(0, 3, "0 -40 -40 -40", "r1 r2 r3 r0", false)]
    [InlineData(0, 3, "0 -40 -40 -40", "r1 r2 r3 r0", true)]
    public async Task ADropLandsWhereTheGhostIs(int from, int to, string shifts, string order, bool virtualized)
    {
        var (window, list, source, _) = Shown(4, virtualized);

        PickUp(window, list, from);
        DragTo(window, list, Middle(to));
        Assert.Equal(to, list.Landing);
        Assert.Equal(to * RowHeight, GhostTop(list));
        Assert.Equal(shifts, Shifts(list));
        Assert.Empty(source.Moves); // only the drop moves it

        Drop(window);
        Assert.Equal(order, source.Order);
        Assert.Equal([$"r{from}>{to}"], source.Moves);
        await AssertAtRest(list);
        window.Close();
    }

    [AvaloniaFact]
    public void ThePickedUpRowStartsAsItsOwnGhost()
    {
        var (window, list, _, _) = Shown(4);

        PickUp(window, list, 0);

        Assert.Equal(0, list.Landing);
        Assert.Equal(0, GhostTop(list));
        Assert.Equal(5, LiftedTop(list)); // where the mouse has taken it
        Assert.Equal([0], Hidden(list));
        Assert.True(Part<Canvas>(list, "PART_DragLayer").IsVisible);
        foreach (var image in new[] { Part<Image>(list, "PART_Ghost"), Part<Image>(list, "PART_LiftedImage") })
        {
            Assert.NotNull(image.Source);
            Assert.Equal(list.ContainerFromIndex(0)!.Bounds.Size, new Size(image.Width, image.Height));
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task ADropOnItsOwnPlaceMovesNothing()
    {
        var (window, list, source, _) = Shown(4);
        PickUp(window, list, 1);
        DragTo(window, list, Middle(3));
        DragTo(window, list, Middle(1) + 5);

        Drop(window);

        Assert.Empty(source.Moves);
        await AssertAtRest(list);
        window.Close();
    }

    [AvaloniaFact]
    public async Task OnlyTheGripStartsADragAndAClickOnItDoesNothing()
    {
        var (window, list, source, _) = Shown(4);
        var button = list.ContainerFromIndex(1)!.GetVisualDescendants().OfType<Button>().First();
        window.MouseDown(button.TranslatePoint(new Point(5, 5), window)!.Value, MouseButton.Left);
        DragTo(window, list, Middle(3));
        Assert.Null(list.Landing);
        Drop(window);

        window.MouseDown(Grip(window, list, 1), MouseButton.Left);
        MoveTo(window, Grip(window, list, 1) + new Point(1, 2)); // a hand isn't perfectly still
        await AssertAtRest(list);
        Drop(window);

        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void TheLiftedRowStaysInTheList()
    {
        var (window, list, source, _) = Shown(4);
        PickUp(window, list, 1);

        DragTo(window, list, -300);
        Assert.Equal(0, LiftedTop(list));
        DragTo(window, list, 3000);
        Assert.Equal(3 * RowHeight, LiftedTop(list));
        MoveTo(window, new Point(-200, Middle(2))); // beside the window
        Drop(window);

        Assert.Equal(["r1>2"], source.Moves);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("esc")]
    [InlineData("capture")]
    [InlineData("rows")]
    [InlineData("source")]
    [InlineData("gone")]
    public async Task ACancelledDragPutsEverythingBack(string how)
    {
        var (window, list, source, _) = Shown(4);
        IPointer? pointer = null;
        list.PointerMoved += (_, e) => pointer = e.Pointer;
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        Assert.Equal(2, list.Landing);

        if (how == "esc") window.KeyPress(Key.Escape, RawInputModifiers.LeftMouseButton, PhysicalKey.Escape, null);
        if (how == "capture") pointer!.Capture(null);
        if (how == "rows") source.Rows.Add(new Row("new"));
        if (how == "source") list.Source = null;
        if (how == "gone") window.Content = null;
        Dispatcher.UIThread.RunJobs();

        await AssertAtRest(list);
        MoveTo(window, new Point(12, 100));
        Drop(window);
        await AssertAtRest(list);
        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void EscDuringADragGoesNoFurther()
    {
        var (window, list, _, _) = Shown(4);
        var seen = 0;
        window.KeyDown += (_, _) => seen++; // the window's own Esc: back to the last page
        PickUp(window, list, 0);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal(0, seen);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal(1, seen);
        window.Close();
    }

    [AvaloniaFact]
    public void OtherMouseButtonsDontEndADrag()
    {
        var (window, list, source, _) = Shown(4);
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        var at = list.TranslatePoint(new Point(12, Middle(2)), window)!.Value;

        window.MouseDown(at, MouseButton.Right, RawInputModifiers.LeftMouseButton);
        window.MouseUp(at, MouseButton.Right, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, list.Landing);

        Drop(window);
        Assert.Equal(["r0>2"], source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void AltArrowsDoNothingMidDrag()
    {
        var (window, list, source, _) = Shown(4);
        PickUp(window, list, 0);

        AltArrow(window, Key.Down);

        Assert.Empty(source.Moves);
        Assert.Equal(0, list.Landing);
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
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        Drop(window);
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
    public async Task ARowScrolledOutOfSightStillDrops()
    {
        var (window, list, source, scroller) = Shown(200, virtualized: true);
        PickUp(window, list, 0);
        MoveTo(window, new Point(12, 200)); // away from the edges

        scroller.Offset = new Vector(0, 100 * RowHeight);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(list.ContainerFromIndex(0)); // its container is another row's now
        Assert.Empty(Hidden(list));
        var landing = list.Landing!.Value;
        Assert.InRange(landing, 103, 106);
        Assert.Equal(landing * RowHeight, GhostTop(list));
        Assert.Equal(100 * RowHeight + 200 - RowHeight / 2, LiftedTop(list));

        Drop(window);
        Assert.Equal([$"r0>{landing}"], source.Moves);
        await AssertAtRest(list);
        window.Close();
    }

    [AvaloniaFact]
    public void TurningTheWheelMidDragKeepsTheRowUnderTheMouse()
    {
        var (window, list, _, scroller) = Shown(200, virtualized: true);
        PickUp(window, list, 2);
        MoveTo(window, new Point(12, 200));
        var (before, landing) = (LiftedTop(list) - scroller.Offset.Y, list.Landing);

        window.MouseWheel(new Point(12, 200), new Vector(0, -4), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();

        Assert.True(scroller.Offset.Y > 0);
        Assert.Equal(before, LiftedTop(list) - scroller.Offset.Y, 3);
        Assert.True(list.Landing > landing);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(395, 1)]
    [InlineData(5, -1)]
    public async Task HoldingADragNearAnEdgeScrollsUntilItEnds(double y, int direction)
    {
        var (window, list, _, scroller) = Shown(200, virtualized: true);
        var start = 100 * RowHeight;
        scroller.Offset = new Vector(0, start);
        Dispatcher.UIThread.RunJobs();
        PickUp(window, list, 105);

        MoveTo(window, new Point(12, y));
        var landing = list.Landing!.Value;
        await WaitFor(() => Math.Abs(scroller.Offset.Y - start) >= 80);
        Assert.Equal(direction, Math.Sign(scroller.Offset.Y - start));
        Assert.Equal(direction, Math.Sign(list.Landing!.Value - landing)); // the ghost follows

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        var left = scroller.Offset.Y;
        // Timers run in the order they fall due: a scroll timer still running would tick between two ticks of this one.
        var ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) => ticks++;
        timer.Start();
        await WaitFor(() => ticks >= 3);
        timer.Stop();
        Assert.Equal(left, scroller.Offset.Y);
        window.Close();
    }

    // ---- Slides ----

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowsSlideRatherThanJump(bool virtualized)
    {
        var (window, list, _, _) = Shown(4, virtualized);
        var time = list.SlideTime;
        list.SlideTime = Endless;
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        Assert.Equal(-40, ReorderList.ShiftOf(list.ContainerFromIndex(1)!));
        Assert.True(Seen(list, 1) > -40);

        list.SlideTime = time;
        window.KeyPress(Key.Escape, RawInputModifiers.LeftMouseButton, PhysicalKey.Escape, null);
        await AssertAtRest(list);
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        await WaitFor(() => Seen(list, 1) == -40);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheMoveIsMadeBeforeTheGlideEnds(bool virtualized)
    {
        var (window, list, source, _) = Shown(4, virtualized);
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2) + 8);
        await WaitFor(() => Seen(list, 1) == -40 && Seen(list, 2) == -40);
        list.SlideTime = Endless;

        Drop(window);

        Assert.Equal("r1 r2 r0 r3", source.Order);
        Assert.True(list.IsGliding);
        Assert.Equal([2], Hidden(list)); // its picture is still on the way
        Assert.False(Part<Image>(list, "PART_Ghost").IsVisible);
        Assert.Equal(0, Seen(list, 0)); // r1 had made way: it's simply in its new place
        Assert.Equal(2 * RowHeight, LiftedTop(list)); // where it's going
        window.Close();
    }

    [AvaloniaFact]
    public void ARowLetGoMidSlideGoesOnFromWhereItIs()
    {
        var (window, list, source, _) = Shown(4);
        list.SlideTime = Endless;
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2)); // r1 has barely started up

        Drop(window);

        Assert.Equal("r1 r2 r0 r3", source.Order);
        Assert.InRange(Seen(list, 0), 1, 40); // still near its old place, one row lower
        Assert.Equal(0, ReorderList.ShiftOf(list.ContainerFromIndex(0)!)); // on its way to the new one
        window.Close();
    }

    [AvaloniaFact]
    public async Task EscGlidesTheRowBack()
    {
        var (window, list, source, _) = Shown(4);
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        await WaitFor(() => Seen(list, 1) == -40);
        list.SlideTime = Endless;

        window.KeyPress(Key.Escape, RawInputModifiers.LeftMouseButton, PhysicalKey.Escape, null);

        Assert.True(list.IsGliding);
        Assert.True(Seen(list, 1) < 0);
        Assert.Equal(0, ReorderList.ShiftOf(list.ContainerFromIndex(1)!));
        Assert.Equal(0, LiftedTop(list)); // where it's going
        Assert.Empty(source.Moves);
        window.Close();
    }

    [AvaloniaFact]
    public void ARowScrolledIntoViewIsAlreadyInPlace()
    {
        var (window, list, _, scroller) = Shown(200, virtualized: true);
        list.SlideTime = Endless;
        PickUp(window, list, 0);
        MoveTo(window, new Point(12, 200));

        scroller.Offset = new Vector(0, 100 * RowHeight);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(-40, Seen(list, 101));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("row added")]
    [InlineData("new drag")]
    [InlineData("list removed")]
    public async Task AChangeDuringTheGlideLeavesNoRowHidden(string change)
    {
        var (window, list, source, _) = Shown(4);
        PickUp(window, list, 0);
        DragTo(window, list, Middle(2));
        var time = list.SlideTime;
        list.SlideTime = Endless;
        Drop(window); // r1 r2 r0 r3
        Assert.True(list.IsGliding);

        if (change == "row added") source.Rows.Add(new Row("new"));
        if (change == "list removed") window.Content = null;
        if (change == "new drag")
        {
            PickUp(window, list, 3);
            Assert.False(list.IsGliding);
            Assert.Equal([3], Hidden(list));
            Assert.Equal(3, list.Landing);
            Assert.True(Part<Image>(list, "PART_Ghost").IsVisible);
            list.SlideTime = time;
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        }
        else Assert.False(list.IsGliding);
        await AssertAtRest(list);
        window.Close();
    }
}
