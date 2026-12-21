using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Diagnostics;

namespace Matinee.App.Controls;

/// <summary>
/// Matinee's only drag-to-reorder list: drag a row by its grip (a line marks the gap it would land in, and the list
/// scrolls near an edge), or Alt+↑/↓ on the row under the mouse or the focused one, whichever was used last. The keys
/// keep moving the same row, which gets the focus, although another has slid under the pointer.
/// Works over a virtualizing panel too. There are no per-row arrow buttons: a second click on one landed on the row that
/// had just slid under the pointer.
/// </summary>
public sealed class ReorderList : ItemsControl
{
    /// <summary>What a dragged row carries: its key. In-process, so nothing outside Matinee can drop one.</summary>
    private static readonly DataFormat<string> RowFormat = DataFormat.CreateInProcessFormat<string>("matinee-reorder-row");

    /// <summary>How close to the scroll viewer's top or bottom a drag starts scrolling, and how far per tick at most.</summary>
    private const double EdgeSize = 48, MaxStep = 14;

    public static readonly StyledProperty<IReorderSource?> SourceProperty =
        AvaloniaProperty.Register<ReorderList, IReorderSource?>(nameof(Source));

    private readonly DispatcherTimer _scroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private ScrollViewer? _scroller;
    private Point _pointer; // the drag, in the scroll viewer's coordinates (which don't move as it scrolls)
    private int? _gap;

    /// <summary>How far the mouse may shift, as a hand on it does, before Alt+↑/↓ picks a new row.</summary>
    private const double Nudge = 4;

    private TopLevel? _window;
    private Point? _mouse; // in the window's coordinates; null: not over the window, or the keyboard was used since
    private object? _held; // the row Alt+↑/↓ is moving, until the mouse moves

    public ReorderList()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(PointerPressedEvent, (_, e) => StartDragAsync(e).Forget(), RoutingStrategies.Bubble);
        DragDrop.AddDragOverHandler(this, OnDragOver);
        DragDrop.AddDragLeaveHandler(this, (_, _) =>
        {
            EndDrag();
            PointAt(null);
        });
        DragDrop.AddDropHandler(this, OnDrop);
        AddHandler(GotFocusEvent, (_, e) =>
        {
            if (!_refocusing && e.NavigationMethod is (NavigationMethod.Tab or NavigationMethod.Directional)) PointAt(null);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnTabKey, RoutingStrategies.Bubble);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        _scroll.Tick += (_, _) => ScrollStep();
    }

    protected override Type StyleKeyOverride => typeof(ItemsControl);

    /// <summary>How the rows move; null: they can't, and no grip shows.</summary>
    public IReorderSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>What a drag of <paramref name="row"/> carries.</summary>
    public IDataTransfer DataFor(object row)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(RowFormat, Source!.KeyOf(row)));
        return data;
    }

    // ---- Rows ----

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<ReorderRow>(item, out recycleKey);

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) => new ReorderRow();

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        Show(container, index);
    }

    protected override void ContainerIndexChangedOverride(Control container, int oldIndex, int newIndex)
    {
        base.ContainerIndexChangedOverride(container, oldIndex, newIndex);
        Show(container, newIndex);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        EndDrag();
        ShowAll();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // On the window: the row under the mouse needn't have the focus. Tunnel: before a scroll viewer or a control
        // takes the arrow keys.
        _window = TopLevel.GetTopLevel(this);
        _window?.AddHandler(KeyDownEvent, OnReorderKey, RoutingStrategies.Tunnel);
        _window?.AddHandler(PointerMovedEvent, OnMouseMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _window?.AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel, handledEventsToo: true);
        _window?.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _window?.AddHandler(PointerExitedEvent, OnMouseLeft, RoutingStrategies.Direct);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        EndDrag();
        PointAt(null);
        _window?.RemoveHandler(KeyDownEvent, OnReorderKey);
        _window?.RemoveHandler(PointerMovedEvent, OnMouseMoved);
        _window?.RemoveHandler(PointerWheelChangedEvent, OnWheel);
        _window?.RemoveHandler(PointerPressedEvent, OnPressed);
        _window?.RemoveHandler(PointerExitedEvent, OnMouseLeft);
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Show(Control container, int index)
    {
        // Tab leaves the list from its last row as shown: the panel keeps moved rows in the order it made them.
        KeyboardNavigation.SetTabNavigation(container, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(container, index);
        (container as ReorderRow)?.Show(Source is not null, above: _gap == index, below: _gap == ItemCount && index == ItemCount - 1);
    }

    private void ShowAll()
    {
        foreach (var container in GetRealizedContainers()) Show(container, IndexFromContainer(container));
    }

    private void ShowGap(int? gap)
    {
        if (_gap == gap) return;
        _gap = gap;
        ShowAll();
    }

    /// <summary>The row an event came from; null from outside one.</summary>
    private ReorderRow? RowOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<ReorderRow>().FirstOrDefault(r => IndexFromContainer(r) >= 0);

    // ---- Dragging ----

    /// <summary>Runs a drag until it ends (tests replace it: headless has no drag source).</summary>
    internal Func<PointerPressedEventArgs, IDataTransfer, DragDropEffects, Task<DragDropEffects>> StartDrag { get; set; } =
        (e, data, effects) => DragDrop.DoDragDropAsync(e, data, effects);

    private async Task StartDragAsync(PointerPressedEventArgs e)
    {
        if (Source is null || e.Source is not Visual pressed || !e.GetCurrentPoint(pressed).Properties.IsLeftButtonPressed) return;
        if (!pressed.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.Classes.Contains(ReorderRow.GripClass))) return;
        if (RowOf(pressed) is not { } container || ItemFromContainer(container) is not { } row) return;
        e.Handled = true;
        try
        {
            await StartDrag(e, DataFor(row), DragDropEffects.Move);
        }
        finally
        {
            EndDrag(); // a drag cancelled outside the list leaves no mark
        }
    }

    /// <summary>The index of the row <paramref name="e"/> carries; -1 when it isn't one of this list's.</summary>
    private int Dragged(DragEventArgs e)
    {
        if (Source is not { } source || e.DataTransfer.TryGetValue(RowFormat) is not { } key) return -1;
        for (var i = 0; i < ItemCount; i++)
            if (ItemsView[i] is { } row && source.KeyOf(row) == key) return i;
        return -1;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (Dragged(e) < 0)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
        ShowGap(GapAt(e.GetPosition(this)));
        if (_window is not null) PointAt(e.GetPosition(_window)); // no mouse moves arrive during a drag
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller is null) return;
        _pointer = e.GetPosition(_scroller);
        _scroll.IsEnabled = Step() != 0;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var at = Dragged(e);
        if (at < 0) return;
        e.Handled = true;
        var gap = GapAt(e.GetPosition(this));
        EndDrag();
        var to = gap > at ? gap - 1 : gap;
        var row = ItemsView[at]!;
        if (to != at) Source!.MoveTo(row, to);
        _held = row; // it needn't be right under the pointer
    }

    private void EndDrag()
    {
        _scroll.Stop();
        ShowGap(null);
    }

    /// <summary>The gap at <paramref name="point"/> (in the list's coordinates): before the first row whose middle is
    /// below it, or after the last. Rows a virtualizing panel hasn't made are off screen, so the pointer is never on
    /// them: the answer is always next to one that exists.</summary>
    private int GapAt(Point point)
    {
        var last = -1;
        foreach (var (row, index) in GetRealizedContainers().Select(c => (c, IndexFromContainer(c))).Where(r => r.Item2 >= 0).OrderBy(r => r.Item2))
        {
            if (row.TranslatePoint(new Point(0, row.Bounds.Height / 2), this) is not { } middle) continue;
            if (point.Y < middle.Y) return index;
            last = index;
        }
        return last < 0 ? ItemCount : last + 1;
    }

    /// <summary>How far to scroll now: more the closer the pointer is to the edge; 0 away from both.</summary>
    private double Step()
    {
        if (_scroller is not { } scroller) return 0;
        var height = scroller.Bounds.Height;
        var edge = Math.Min(EdgeSize, height / 4);
        if (_pointer.Y < edge) return -MaxStep * Math.Clamp((edge - _pointer.Y) / edge, 0.1, 1);
        if (_pointer.Y > height - edge) return MaxStep * Math.Clamp((_pointer.Y - height + edge) / edge, 0.1, 1);
        return 0;
    }

    private void ScrollStep()
    {
        if (_scroller is not { } scroller) return;
        var end = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
        scroller.Offset = scroller.Offset.WithY(Math.Clamp(scroller.Offset.Y + Step(), 0, end));
        scroller.UpdateLayout(); // the rows now under the pointer
        if (scroller.TranslatePoint(_pointer, this) is { } point) ShowGap(GapAt(point));
    }

    // ---- Alt+↑/↓ ----

    private bool _refocusing;

    private void PointAt(Point? mouse)
    {
        _mouse = mouse;
        _held = null;
    }

    private void OnMouseMoved(object? sender, PointerEventArgs e)
    {
        var now = e.GetPosition(_window);
        if (_held is not null && _mouse is { } was && Point.Distance(was, now) <= Nudge) return;
        PointAt(now);
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e) => PointAt(e.GetPosition(_window));

    /// <summary>A click on empty space takes the highlight off the row Alt+↑/↓ moved: Avalonia leaves the focus alone
    /// when what's clicked can't have it.</summary>
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        PointAt(e.GetPosition(_window));
        if (!IsKeyboardFocusWithin || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<InputElement>()
            .Any(c => c != _window && c.Focusable) == true) return;
        _window?.FocusManager?.Focus(null);
    }

    private void OnMouseLeft(object? sender, PointerEventArgs e) => PointAt(null);

    /// <summary>The row Alt+↑/↓ is about: the one they're moving already, else the one under the mouse, else the focused.</summary>
    private object? RowFor(KeyEventArgs e)
    {
        if (_mouse is { } mouse && IsEffectivelyVisible && _window?.InputHitTest(mouse) is { } under)
        {
            if (_held is not null && ItemsView.Contains(_held) && (under as Visual)?.FindAncestorOfType<ReorderList>(true) == this) return _held;
            if (RowOf(under) is { } hovered) return ItemFromContainer(hovered);
        }
        return RowOf(e.Source) is { } focused ? ItemFromContainer(focused) : null;
    }

    private void OnReorderKey(object? sender, KeyEventArgs e)
    {
        if (Source is not { } source || e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down)) return;
        if (RowFor(e) is not { } row) return;
        e.Handled = true; // at the end of the list too: Alt+arrow never scrolls the page instead
        var at = ItemsView.IndexOf(row);
        var to = at + (e.Key == Key.Up ? -1 : 1);
        if (to < 0 || to >= ItemCount) return;
        var part = ContainerFromIndex(at) is { } container ? Focusables(container).IndexOf((e.Source as InputElement)!) : -1;
        if (!source.MoveTo(row, to)) return;
        _held = row;
        // The moved row's container may be a new one: give focus to the row, not to the place it left.
        Dispatcher.UIThread.Post(() =>
        {
            if (ItemsView.IndexOf(row) is >= 0 and var index) FocusRow(index, part, NavigationMethod.Directional);
        });
    }

    /// <summary>Tab past a row's last control goes to the next row as shown, also when it's off screen and a
    /// virtualizing panel hasn't made it yet. Within a row, and out of the list, Tab does what it always does.</summary>
    private void OnTabKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Tab || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        if (RowOf(e.Source) is not { } container) return;
        var back = e.KeyModifiers == KeyModifiers.Shift;
        var parts = Focusables(container);
        if (!ReferenceEquals(back ? parts.FirstOrDefault() : parts.LastOrDefault(), e.Source)) return;
        var to = IndexFromContainer(container) + (back ? -1 : 1);
        if (to >= 0 && to < ItemCount) e.Handled = FocusRow(to, back ? int.MaxValue : 0, NavigationMethod.Tab);
    }

    /// <summary>Focuses the row's control number <paramref name="part"/>, or the nearest it has.</summary>
    private bool FocusRow(int index, int part, NavigationMethod method)
    {
        ScrollIntoView(index);
        if (ContainerFromIndex(index) is not { } row || Focusables(row) is not { Count: > 0 } parts) return false;
        _refocusing = method == NavigationMethod.Directional;
        try
        {
            return parts[Math.Clamp(part, 0, parts.Count - 1)].Focus(method);
        }
        finally
        {
            _refocusing = false;
        }
    }

    private static List<InputElement> Focusables(Visual row) =>
        [.. row.GetVisualDescendants().OfType<InputElement>().Where(c => c.Focusable && c.IsEffectivelyEnabled && c.IsEffectivelyVisible)];
}
