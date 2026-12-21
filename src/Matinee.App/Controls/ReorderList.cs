using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Matinee.App.Controls;

/// <summary>
/// Matinee's only drag-to-reorder list: drag a row by its grip (the row follows the mouse, a ghost shows where it would
/// land, the others make way, and the list scrolls near an edge), or Alt+↑/↓ on the row under the mouse or the focused one, whichever was used last. The keys
/// keep moving the same row, which gets the focus, although another has slid under the pointer.
/// Works over a virtualizing panel too. There are no per-row arrow buttons: a second click on one landed on the row that
/// had just slid under the pointer.
/// </summary>
[TemplatePart("PART_DragLayer", typeof(Canvas))]
[TemplatePart("PART_Ghost", typeof(Image))]
[TemplatePart("PART_Lifted", typeof(Border))]
[TemplatePart("PART_LiftedImage", typeof(Image))]
public sealed class ReorderList : ItemsControl
{
    /// <summary>How close to the scroll viewer's top or bottom a drag starts scrolling, and how far per tick at most.</summary>
    private const double EdgeSize = 48, MaxStep = 14;

    public static readonly StyledProperty<IReorderSource?> SourceProperty =
        AvaloniaProperty.Register<ReorderList, IReorderSource?>(nameof(Source));

    private readonly DispatcherTimer _scroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Press? _press; // the grip is held; a drag once the mouse has moved a little
    private Drag? _drag;
    private Canvas? _layer;
    private Image? _ghost, _liftedImage;
    private Border? _lifted;

    /// <summary>How far the mouse may shift, as a hand on it does, before Alt+↑/↓ picks a new row or a press on the grip
    /// becomes a drag.</summary>
    private const double Nudge = 4;

    private TopLevel? _window;
    private Point? _mouse; // in the window's coordinates; null: not over the window, or the keyboard was used since
    private object? _held; // the row Alt+↑/↓ is moving, until the mouse moves

    public ReorderList()
    {
        AddHandler(PointerPressedEvent, OnGripPressed, RoutingStrategies.Bubble);
        ItemsView.CollectionChanged += (_, _) => EndDrag(); // the places it was measured by are gone
        AddHandler(GotFocusEvent, (_, e) =>
        {
            if (!_refocusing && e.NavigationMethod is (NavigationMethod.Tab or NavigationMethod.Directional)) PointAt(null);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnTabKey, RoutingStrategies.Bubble);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        _scroll.Tick += (_, _) => ScrollStep();
    }

    /// <summary>How the rows move; null: they can't, and no grip shows.</summary>
    public IReorderSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Where the dragged row would land now; null when none is dragged.</summary>
    internal int? Landing => _drag?.Landing;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        EndDrag();
        _layer = e.NameScope.Find<Canvas>("PART_DragLayer");
        _ghost = e.NameScope.Find<Image>("PART_Ghost");
        _lifted = e.NameScope.Find<Border>("PART_Lifted");
        _liftedImage = e.NameScope.Find<Image>("PART_LiftedImage");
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

    protected override void ClearContainerForItemOverride(Control container)
    {
        SetShift(container, 0);
        base.ClearContainerForItemOverride(container);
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
        if (_window is Window window) window.Deactivated += OnDeactivated;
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
        if (_window is Window window) window.Deactivated -= OnDeactivated;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Show(Control container, int index)
    {
        // Tab leaves the list from its last row as shown: the panel keeps moved rows in the order it made them.
        KeyboardNavigation.SetTabNavigation(container, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(container, index);
        (container as ReorderRow)?.Show(Source is not null, dragged: index == _drag?.From);
        SetShift(container, _drag?.Slots.Shift(index, _drag.Landing) ?? 0);
    }

    private void ShowAll()
    {
        foreach (var container in GetRealizedContainers()) Show(container, IndexFromContainer(container));
    }

    /// <summary>The row an event came from; null from outside one.</summary>
    private ReorderRow? RowOf(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<ReorderRow>().FirstOrDefault(r => IndexFromContainer(r) >= 0);

    // ---- Dragging ----

    /// <param name="At">Where the grip was pressed, in the window's coordinates.</param>
    /// <param name="Grab">How far below the row's top that is.</param>
    private sealed record Press(IPointer Pointer, object Row, Point At, double Grab);

    /// <summary>A drag under way. It keeps nothing of the row's container, which a virtualizing panel gives to another row
    /// once this one is scrolled away.</summary>
    private sealed class Drag(object row, int from, Size size, Point pointer)
    {
        public object Row { get; } = row;
        public int From { get; } = from;
        public Size Size { get; } = size;
        public Point Pointer { get; set; } = pointer; // in the window's coordinates, which don't move as the list scrolls
        public ReorderSlots Slots { get; set; } = new([], from, size.Height);
        public int Landing { get; set; } = from;
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Source is null || _window is null || _press is not null || e.Source is not Visual pressed) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (!pressed.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.Classes.Contains(ReorderRow.GripClass))) return;
        if (RowOf(pressed) is not { } container || ItemFromContainer(container) is not { } row) return;
        e.Handled = true;
        e.PreventGestureRecognition(); // a finger on the grip drags the row, not the page
        e.Pointer.Capture(this);
        _press = new Press(e.Pointer, row, e.GetPosition(_window), e.GetPosition(container).Y);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_press is not { } press || e.Pointer != press.Pointer) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            Drop(); // let go while another button is down: no release arrives until that one is up too
            return;
        }
        var now = e.GetPosition(_window);
        if (_drag is null && (Point.Distance(press.At, now) <= Nudge || !StartDrag(press, now))) return;
        _drag!.Pointer = now;
        UpdateDrag();
        _scroll.IsEnabled = Step() != 0;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer == _press?.Pointer) Drop();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer == _press?.Pointer) EndDrag();
    }

    private void OnDeactivated(object? sender, EventArgs e) => EndDrag();

    private bool StartDrag(Press press, Point pointer)
    {
        if (ContainerFromItem(press.Row) is not { Bounds: { Width: > 0, Height: > 0 } bounds } container || _layer is null) return false;
        // One picture for both: the row itself may be scrolled out of existence.
        var scaling = _window!.RenderScaling;
        var picture = new RenderTargetBitmap(PixelSize.FromSize(bounds.Size, scaling), new Vector(96 * scaling, 96 * scaling));
        picture.Render(container);
        foreach (var image in new[] { _ghost!, _liftedImage! })
        {
            (image.Width, image.Height) = (bounds.Width, bounds.Height);
            image.Source = picture;
        }
        _drag = new Drag(press.Row, IndexFromContainer(container), bounds.Size, pointer);
        _layer.IsVisible = true;
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        LayoutUpdated += OnLayoutUpdated;
        return true;
    }

    /// <summary>The rows may have scrolled under a mouse that stands still.</summary>
    private void OnLayoutUpdated(object? sender, EventArgs e) => UpdateDrag();

    private void UpdateDrag()
    {
        if (_drag is not { } drag || _press is not { } press || _window?.TranslatePoint(drag.Pointer, this) is not { } pointer) return;
        var rows = RowsAtRest();
        // The list may be stretched past its last row.
        var end = rows.Count > 0 && rows[^1].Index == ItemCount - 1 ? rows[^1].Bottom : Bounds.Height;
        var top = Math.Clamp(pointer.Y - press.Grab, 0, Math.Max(0, end - drag.Size.Height));
        drag.Slots = new ReorderSlots(rows, drag.From, drag.Size.Height);
        drag.Landing = drag.Slots.Landing(top);
        Canvas.SetTop(_lifted!, top);
        Canvas.SetTop(_ghost!, drag.Slots.TopAt(drag.Landing));
        ShowAll();
    }

    /// <summary>Where the rows that exist would be if none had slid: Bounds leaves the slide out.</summary>
    private List<ReorderSlot> RowsAtRest()
    {
        var panelTop = ItemsPanelRoot?.TranslatePoint(default, this)?.Y ?? 0;
        return [.. GetRealizedContainers().Select(c => new ReorderSlot(IndexFromContainer(c), panelTop + c.Bounds.Top, c.Bounds.Height))
            .Where(r => r.Index >= 0).OrderBy(r => r.Index)];
    }

    private void Drop()
    {
        var drag = _drag;
        EndDrag();
        if (drag is null) return;
        if (drag.Landing != drag.From) Source!.MoveTo(drag.Row, drag.Landing);
        _held = drag.Row; // it needn't be right under the pointer
    }

    /// <summary>Ends a press or a drag and puts every row back.</summary>
    private void EndDrag()
    {
        if (_press is not { } press) return;
        _press = null; // first: giving up the mouse comes back here
        press.Pointer.Capture(null);
        _scroll.Stop();
        if (_drag is null) return;
        _drag = null;
        LayoutUpdated -= OnLayoutUpdated;
        ClearValue(CursorProperty);
        _layer!.IsVisible = false;
        var picture = _ghost!.Source as RenderTargetBitmap;
        _ghost.Source = _liftedImage!.Source = null;
        picture?.Dispose();
        ShowAll();
    }

    private static void SetShift(Control container, double shift)
    {
        if (ShiftOf(container) == shift) return;
        container.RenderTransform = Slide(shift);
    }

    private static TransformOperations Slide(double y)
    {
        var slide = TransformOperations.CreateBuilder(1);
        slide.AppendTranslate(0, y);
        return slide.Build();
    }

    /// <summary>How far the row makes way, or is on its way to.</summary>
    internal static double ShiftOf(Control container) =>
        container.GetBaseValue(RenderTransformProperty).GetValueOrDefault()?.Value.M32 ?? 0;

    /// <summary>How far to scroll now: more the closer the pointer is to the edge; 0 away from both.</summary>
    private double Step()
    {
        if (_drag is null || this.FindAncestorOfType<ScrollViewer>() is not { } scroller) return 0;
        if (_window?.TranslatePoint(_drag.Pointer, scroller) is not { } pointer) return 0;
        var height = scroller.Bounds.Height;
        var edge = Math.Min(EdgeSize, height / 4);
        if (pointer.Y < edge) return -MaxStep * Math.Clamp((edge - pointer.Y) / edge, 0.1, 1);
        if (pointer.Y > height - edge) return MaxStep * Math.Clamp((pointer.Y - height + edge) / edge, 0.1, 1);
        return 0;
    }

    private void ScrollStep()
    {
        if (this.FindAncestorOfType<ScrollViewer>() is not { } scroller) return;
        var end = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
        scroller.Offset = scroller.Offset.WithY(Math.Clamp(scroller.Offset.Y + Step(), 0, end));
        scroller.UpdateLayout(); // the rows now under the pointer
        UpdateDrag();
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
        if (_drag is not null && (e.Key == Key.Escape || (e.KeyModifiers == KeyModifiers.Alt && e.Key is (Key.Up or Key.Down))))
        {
            e.Handled = true; // Esc puts the row back; it doesn't leave the page too
            if (e.Key == Key.Escape) EndDrag();
            return;
        }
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
