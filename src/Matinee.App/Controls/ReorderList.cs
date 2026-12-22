using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Focusing;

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
public sealed class ReorderList : ItemsControl, INavItems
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
    private RenderTargetBitmap? _picture; // of the dragged row, until it has glided into place
    private object? _landed; // the row gliding into place, hidden under its picture
    private readonly HashSet<Control> _new = []; // rows made since the landing place was last worked out
    private bool _moving; // the list changes because a drop says so

    private readonly DispatcherTimer _glide = new();

    /// <summary>How far the mouse may shift, as a hand on it does, before Alt+↑/↓ picks a new row or a press on the grip
    /// becomes a drag.</summary>
    private const double Nudge = 4;

    private TopLevel? _window;
    private Point? _mouse; // in the window's coordinates; null: not over the window, or the keyboard was used since
    private object? _held; // the row Alt+↑/↓ is moving, until the mouse moves

    public ReorderList()
    {
        AddHandler(PointerPressedEvent, OnGripPressed, RoutingStrategies.Bubble);
        ItemsView.CollectionChanged += (_, _) =>
        {
            if (!_moving) StopAtOnce(); // the places a drag was measured by are gone
        };
        AddHandler(GotFocusEvent, (_, e) =>
        {
            if (!_refocusing && e.NavigationMethod is (NavigationMethod.Tab or NavigationMethod.Directional)) PointAt(null);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnTabKey, RoutingStrategies.Bubble);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        _scroll.Tick += (_, _) => ScrollStep();
        _glide.Tick += (_, _) => StopAtOnce();
    }

    /// <summary>How the rows move; null: they can't, and no grip shows.</summary>
    public IReorderSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Where the dragged row would land now; null when none is dragged.</summary>
    internal int? Landing => _drag?.Landing;

    /// <summary>How long a row takes to make way, and a dropped one to glide into place. (Tests stretch it to look at a
    /// row on its way, however slow the machine is.)</summary>
    internal TimeSpan SlideTime { get; set; } = TimeSpan.FromMilliseconds(160);

    /// <summary>Whether a row that was let go is still on its way to its place.</summary>
    internal bool IsGliding => _landed is not null;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        StopAtOnce();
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
        if (_drag is not null) _new.Add(container);
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        _new.Remove(container);
        SetShift(container, 0, slide: false);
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
        StopAtOnce();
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
        StopAtOnce();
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

    /// <param name="slide">Whether a row that has to make way slides there; one that has just come into being is there
    /// already.</param>
    private void Show(Control container, int index, bool slide = false)
    {
        // Tab leaves the list from its last row as shown: the panel keeps moved rows in the order it made them.
        KeyboardNavigation.SetTabNavigation(container, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(container, index);
        var lifted = index == _drag?.From || (_landed is not null && index >= 0 && index < ItemCount && ItemsView[index] == _landed);
        (container as ReorderRow)?.Show(Source is not null, dragged: lifted);
        SetShift(container, _drag?.Slots.Shift(index, _drag.Landing) ?? 0, slide);
    }

    private void ShowAll(bool slide = false)
    {
        foreach (var container in GetRealizedContainers()) Show(container, IndexFromContainer(container), slide && !_new.Contains(container));
        _new.Clear();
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
        StopAtOnce(); // the last one may still be gliding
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
            LetGo(drop: true); // let go while another button is down: no release arrives until that one is up too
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
        if (e.Pointer == _press?.Pointer) LetGo(drop: true);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer == _press?.Pointer) LetGo(drop: false);
    }

    private void OnDeactivated(object? sender, EventArgs e) => LetGo(drop: false);

    private bool StartDrag(Press press, Point pointer)
    {
        if (ContainerFromItem(press.Row) is not { Bounds: { Width: > 0, Height: > 0 } bounds } container || _layer is null) return false;
        // One picture for both: the row itself may be scrolled out of existence.
        var scaling = _window!.RenderScaling;
        _picture = new RenderTargetBitmap(PixelSize.FromSize(bounds.Size, scaling), new Vector(96 * scaling, 96 * scaling));
        _picture.Render(container);
        foreach (var image in new[] { _ghost!, _liftedImage! })
        {
            (image.Width, image.Height) = (bounds.Width, bounds.Height);
            image.Source = _picture;
        }
        Canvas.SetTop(_ghost!, TopAtRest(container));
        _ghost!.Transitions = [new DoubleTransition { Property = Canvas.TopProperty, Duration = SlideTime, Easing = new CubicEaseOut() }];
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
        ShowAll(slide: true);
    }

    /// <summary>Where the rows that exist would be if none had slid.</summary>
    private List<ReorderSlot> RowsAtRest() =>
        [.. GetRealizedContainers().Select(c => new ReorderSlot(IndexFromContainer(c), TopAtRest(c), c.Bounds.Height))
            .Where(r => r.Index >= 0).OrderBy(r => r.Index)];

    /// <summary>The top of the row's own place in the list: Bounds leaves the slide out.</summary>
    private double TopAtRest(Control container) => (ItemsPanelRoot?.TranslatePoint(default, this)?.Y ?? 0) + container.Bounds.Top;

    /// <summary>Gives up the mouse; the drag that was under way, if one was.</summary>
    private Drag? Release()
    {
        if (_press is not { } press) return null;
        var drag = _drag;
        (_press, _drag) = (null, null); // first: giving up the mouse comes back here
        press.Pointer.Capture(null);
        _scroll.Stop();
        LayoutUpdated -= OnLayoutUpdated;
        ClearValue(CursorProperty);
        return drag;
    }

    /// <summary>Ends a drag, making its move at once on a <paramref name="drop"/>. What's on screen then slides from where
    /// it is to where it belongs: the rows, and the picture of the dragged one.</summary>
    private void LetGo(bool drop)
    {
        if (Release() is not { } drag) return;
        var seen = new Dictionary<object, double>(ReferenceEqualityComparer.Instance);
        foreach (var container in GetRealizedContainers())
            if (ItemFromContainer(container) is { } row) seen[row] = TopAtRest(container) + (container.RenderTransform?.Value.M32 ?? 0);
        if (drop)
        {
            _moving = true;
            try
            {
                if (drag.Landing != drag.From) Source?.MoveTo(drag.Row, drag.Landing);
            }
            catch
            {
                StopAtOnce();
                throw;
            }
            finally
            {
                _moving = false;
            }
            _held = drag.Row; // it needn't be right under the pointer
            UpdateLayout(); // the rows' new places
        }
        if (_picture is null) return; // the move took the list away
        if (ContainerFromItem(drag.Row) is not { } landed)
        {
            StopAtOnce();
            return;
        }
        _landed = drag.Row;
        foreach (var container in GetRealizedContainers())
        {
            if (container != landed && ItemFromContainer(container) is { } row && seen.TryGetValue(row, out var top))
                SetShift(container, top - TopAtRest(container), slide: false);
            else SetShift(container, 0, slide: false);
        }
        ShowAll(slide: true);
        _ghost!.IsVisible = false;
        _lifted!.Transitions = [new DoubleTransition { Property = Canvas.TopProperty, Duration = SlideTime, Easing = new CubicEaseOut() }];
        Canvas.SetTop(_lifted, TopAtRest(landed));
        _glide.Interval = SlideTime + TimeSpan.FromMilliseconds(16);
        _glide.Start();
    }

    /// <summary>Ends a press, a drag or a glide with nothing left to see of it, and every row in its place.</summary>
    private void StopAtOnce()
    {
        Release();
        _glide.Stop();
        if (_picture is null) return;
        _landed = null;
        _layer!.IsVisible = false;
        _ghost!.IsVisible = true;
        _ghost.Transitions = _lifted!.Transitions = null;
        _ghost.Source = _liftedImage!.Source = null;
        _picture.Dispose();
        _picture = null;
        ShowAll();
    }

    private void SetShift(Control container, double shift, bool slide)
    {
        if (!slide) container.Transitions = null; // also stops a slide under way
        if (ShiftOf(container) == shift) return;
        if (slide)
        {
            container.RenderTransform ??= Slide(0);
            container.Transitions ??= [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = SlideTime, Easing = new CubicEaseOut() }];
        }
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
            if (e.Key == Key.Escape) LetGo(drop: false);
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

    // ---- The page's keyboard navigation, where the list is one of its groups ----

    /// <summary>Tells a row apart after a reload has made it anew.</summary>
    public Func<object, string?>? IdOf { get; set; }

    int INavItems.Count => ItemCount;
    int INavItems.Columns => 1;

    int INavItems.LinesPerPage =>
        GetRealizedContainers().Select(c => c.Bounds.Height).FirstOrDefault(h => h > 0) is > 0 and var height
        && this.FindAncestorOfType<ScrollViewer>() is { } scroller
            ? Math.Max(1, (int)(scroller.Viewport.Height / height))
            : 1;

    IEnumerable<(int Index, InputElement Control)> INavItems.InView => GetRealizedContainers()
        .Where(c => this.FindAncestorOfType<ScrollViewer>() is not { } scroller
            || (c.TranslatePoint(default, scroller) is { } at && at.Y >= -1 && at.Y < scroller.Viewport.Height))
        .Select(c => (Index: IndexFromContainer(c), Control: Focusables(c).FirstOrDefault()))
        .Where(c => c.Control is not null)
        .OrderBy(c => c.Index)
        .Select(c => (c.Index, c.Control!));

    int INavItems.IndexOf(Visual control) => RowOf(control) is { } row ? IndexFromContainer(row) : -1;

    string? INavItems.IdAt(int index) => ItemsView[index] is { } row ? IdOf?.Invoke(row) : null;

    int INavItems.IndexOfId(string id) => ItemsView.ToList().FindIndex(r => r is not null && IdOf?.Invoke(r) == id);

    InputElement? INavItems.Build(int index)
    {
        ScrollIntoView(index);
        return ContainerFromIndex(index) is { } row ? Focusables(row).FirstOrDefault() : null;
    }
}
