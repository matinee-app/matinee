using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Matinee.App.Focusing;

/// <summary>
/// Moves the keyboard focus. What can have it is found in the visual tree at each press: the groups declared with
/// <see cref="NavGroup"/>, and every other control that takes focus, which counts as a group of one. Tab goes from group to
/// group, the arrows go within one and on to the next. A group remembers where the focus was in it.
/// </summary>
public sealed class FocusNavigator
{
    /// <summary>How much shows past the focused item, so there's always a hint of the next; more than the 24 between
    /// lines.</summary>
    private const double Peek = 48;

    private const double ScrollStep = 120;

    private readonly Control _root;
    private readonly Control? _rail;
    private readonly ContentControl? _pageHost;

    // An item the focus is on its way to: it's still loading. Moves go on from here.
    private (Control Group, int Index)? _wanted;
    private bool _building;

    /// <param name="root">Everything the focus may go to is in here.</param>
    /// <param name="rail">The part of <paramref name="root"/> that arrows never enter by themselves.</param>
    /// <param name="pageHost">Shows the page, which must be marked <see cref="NavGroup.IsPageProperty"/> to take part.</param>
    public FocusNavigator(Control root, Control? rail = null, ContentControl? pageHost = null)
    {
        (_root, _rail, _pageHost) = (root, rail, pageHost);
        root.LayoutUpdated += (_, _) => FocusWanted();
        root.AddHandler(InputElement.PointerPressedEvent, (_, _) => _wanted = null, RoutingStrategies.Tunnel, true);
        root.AddHandler(InputElement.GotFocusEvent, (_, e) => Remember(e.Source as Control), RoutingStrategies.Bubble, true);
    }

    /// <summary>A fresh press of Left with nothing further left on the page.</summary>
    public event Action? LeavingLeft;

    /// <summary>Right in the rail.</summary>
    public event Action? LeavingRail;

    /// <summary>Drawn over the end of the page, outside the root (the button of a notice): the last stop of Tab, and where
    /// Down goes from the page's end.</summary>
    public Control? Below { get; set; }

    /// <summary>An arrow other than Down, on <see cref="Below"/>.</summary>
    public event Action? LeavingBelow;

    /// <summary>Whether the focused control needs an action itself.</summary>
    public Func<Control, NavAction, bool> Keeps { get; init; } = KeepsFor;

    /// <summary>What asks for the move doesn't move the caret of a text box (a gamepad).</summary>
    internal bool LeavesTextBoxes { get; set; }

    private bool PageTakesPart => _pageHost is null || (_pageHost.Presenter?.Child is { } page && NavGroup.GetIsPage(page));

    internal Control? Focused => TopLevel.GetTopLevel(_root)?.FocusManager?.GetFocusedElement() as Control;

    /// <param name="isRepeat">The key is being held down.</param>
    /// <returns>True when the key has done its work, also when there was nowhere to go: a control must not scroll the
    /// focused item away with it.</returns>
    public bool Handle(NavAction action, bool isRepeat)
    {
        if (action is NavAction.Select or NavAction.Back or NavAction.Menu) return false;
        var focused = Focused;
        if (_wanted is null && (focused is null || (!_root.IsVisualAncestorOf(focused) && focused != Below))) return false;
        if (focused is not null && !(LeavesTextBoxes && focused is TextBox) && Keeps(focused, action)) return false;
        var stops = Stops();
        var from = stops.FindIndex(s => s.Element == _wanted?.Group);
        if (from < 0 && focused is not null) from = stops.FindIndex(s => s.Element == focused || s.Element.IsVisualAncestorOf(focused));
        // Something for the mouse only, with a stop in it: sign-in's locked address.
        if (from < 0 && focused is not null) from = stops.FindIndex(s => focused.IsVisualAncestorOf(s.Element));
        if (from < 0) return false;
        var stop = stops[from];
        if (!PageTakesPart && !stop.IsRail) return false;

        if (action is NavAction.NextGroup or NavAction.PreviousGroup)
        {
            var step = action == NavAction.NextGroup ? 1 : stops.Count - 1;
            for (var i = (from + step) % stops.Count; i != from; i = (i + step) % stops.Count)
                if (Enter(stops[i], null, action)) break;
            return true;
        }
        if (stop.Element == Below)
        {
            if (action is not (NavAction.Down or NavAction.PageDown or NavAction.Last)) LeavingBelow?.Invoke();
            return true;
        }

        // What Page Up and Down, or an arrow, does where there is no such move: go on in that direction.
        var place = focused is null ? BoundsOf(stop.Element) : BoundsOf(focused);
        if (MoveWithin(stop, focused, action)) return true;
        var direction = action switch
        {
            NavAction.PageUp => NavAction.Up,
            NavAction.PageDown => NavAction.Down,
            _ => action,
        };
        if (stop.IsRail && direction == NavAction.Right) LeavingRail?.Invoke();
        if (direction is NavAction.First or NavAction.Last || stop.IsRail) return true;
        if (Leave(stops, stop, place, direction)) return true;
        if (direction == NavAction.Left && !isRepeat) LeavingLeft?.Invoke();
        else if (direction is NavAction.Up or NavAction.Down && !ScrollOn(stop.Element, direction)
            && direction == NavAction.Down && stops[^1] is var last && last.Element == Below) Enter(last, null, direction);
        // A click left the focus here out of sight, and there's nowhere to go: show at least where it is.
        if (Focused is { } still && still == focused && !((IPseudoClasses)still.Classes).Contains(":focus-visible"))
            ShowGivenFocus(still, NavigationMethod.Unspecified);
        return true;
    }

    /// <summary>Puts the focus on an item of a group that has <see cref="INavItems"/>; as soon as it has loaded, when it
    /// hasn't yet.</summary>
    public bool FocusItem(Control group, int index)
    {
        if (ItemsOf(group) is not { } items || index < 0 || index >= items.Count) return false;
        _wanted = (group, index);
        FocusWanted();
        return true;
    }

    /// <summary>The focus is on its way to an item that is still loading.</summary>
    internal bool IsWaiting => _wanted is not null;

    /// <summary>The focus goes nowhere after all.</summary>
    internal void Forget() => _wanted = null;

    internal bool Contains(Control control) => _root.IsVisualAncestorOf(control);

    private void FocusWanted()
    {
        if (_wanted is not { } wanted || _building) return; // building an item lays out, and that comes here again
        if (!wanted.Group.IsAttachedToVisualTree() || !wanted.Group.IsEffectivelyVisible || ItemsOf(wanted.Group) is not { } items || wanted.Index >= items.Count)
        {
            _wanted = null;
            return;
        }
        _building = true;
        InputElement? control;
        try
        {
            control = items.Build(wanted.Index);
        }
        finally
        {
            _building = false;
        }
        if (control is null) return;
        _wanted = null;
        Focus((Control)control);
    }

    /// <summary>A group and a region remember their last item, however the focus got there.</summary>
    private void Remember(Control? focused)
    {
        var inGroup = false;
        for (var c = focused; c is not null && c != _root; c = c.GetVisualParent() as Control)
        {
            if (NavGroup.GetIsRegion(c)) NavGroup.SetLastMember(c, new WeakReference<Control>(focused!));
            if (inGroup || NavGroup.GetKind(c) is not (var kind and not NavGroupKind.None)) continue;
            inGroup = true;
            if (kind != NavGroupKind.Items) NavGroup.SetLastMember(c, new WeakReference<Control>(focused!));
            else if (ItemsOf(c)?.IndexOf(focused!) is >= 0 and var index) NavGroup.SetLastIndex(c, index);
        }
    }

    internal static bool Focus(Control control)
    {
        if (!control.Focus(NavigationMethod.Directional)) return false;
        control.BringIntoView(new Rect(control.Bounds.Size).Inflate(
            new Thickness(Peek, Math.Max(Peek, NavGroup.GetCoveredTop(control)), Peek, Peek)));
        return true;
    }

    /// <summary>For someone using the keyboard: code that focuses something, or a menu that gives the focus back, doesn't say
    /// how, and the focus would be out of sight.</summary>
    internal static void ShowGivenFocus(Control focused, NavigationMethod method)
    {
        if (method != NavigationMethod.Unspecified || focused is not (Button or ComboBox)) return;
        TopLevel.GetTopLevel(focused)?.FocusManager?.Focus(null); // what already has the focus can't be given it again
        focused.Focus(NavigationMethod.Directional);
    }

    /// <summary>Keys the focused control needs itself.</summary>
    private static bool KeepsFor(Control focused, NavAction action) => focused switch
    {
        TextBox => action is NavAction.Left or NavAction.Right or NavAction.First or NavAction.Last,
        Slider => action is NavAction.Left or NavAction.Right,
        _ => false,
    };

    // ---- What can have the focus ----

    internal sealed record Stop(Control Element, NavGroupKind Kind, bool IsRail);

    internal List<Stop> Stops()
    {
        var stops = new List<Stop>();
        Collect(_root, false);
        if (Below is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }) stops.Add(new(Below, NavGroupKind.None, false));
        return stops;

        void Collect(Visual visual, bool inRail)
        {
            if (!visual.IsVisible || visual is ScrollBar) return;
            inRail |= visual == _rail;
            if (visual is Control control && control.IsEnabled)
            {
                if (NavGroup.GetKind(control) is var kind && kind != NavGroupKind.None)
                {
                    if (kind == NavGroupKind.Items ? ItemsOf(control)?.Count > 0 : Members(control).Count > 0) stops.Add(new(control, kind, inRail));
                    return;
                }
                if (TakesFocus(control))
                {
                    stops.Add(new(control, NavGroupKind.None, inRail));
                    return;
                }
            }
            else if (visual is Control)
            {
                return;
            }
            // The order on screen, except where a control says otherwise (Back is drawn over the page, but comes first).
            foreach (var child in visual.GetVisualChildren().OrderBy(TabIndex)) Collect(child, inRail);
        }

        static int TabIndex(Visual v) => v is InputElement e ? KeyboardNavigation.GetTabIndex(e) : int.MaxValue;
    }

    private static bool TakesFocus(Control control) => control.Focusable && KeyboardNavigation.GetIsTabStop(control);

    internal static INavItems? ItemsOf(Control group) => group as INavItems ?? NavGroup.GetItems(group);

    /// <summary>What can have the focus in a group whose controls all exist.</summary>
    internal static List<Control> Members(Control group)
    {
        // A column goes by what is above what, not by the tree: a docked bottom comes first there. Level by level, so what
        // is scrolled out of sight keeps its place too.
        var byPlace = NavGroup.GetKind(group) == NavGroupKind.List;
        var members = new List<Control>();
        Collect(group);
        return members;

        void Collect(Visual visual)
        {
            foreach (var child in byPlace ? visual.GetVisualChildren().OrderBy(c => c.Bounds.Y) : visual.GetVisualChildren())
            {
                if (!child.IsVisible || child is Control { IsEnabled: false } or ScrollBar) continue;
                if (child is Control control && TakesFocus(control)) members.Add(control);
                else Collect(child);
            }
        }
    }

    // ---- Moving ----

    private bool MoveWithin(Stop stop, Control? focused, NavAction action)
    {
        switch (stop.Kind)
        {
            case NavGroupKind.Items when ItemsOf(stop.Element) is { } items:
                var at = _wanted?.Index ?? (focused is null ? -1 : items.IndexOf(focused));
                return at >= 0 && NavMath.Next(action, at, items.Count, items.Columns, items.LinesPerPage) is { } next
                    && FocusItem(stop.Element, next);

            case NavGroupKind.List or NavGroupKind.Cluster when focused is not null:
                var members = Members(stop.Element);
                var index = members.FindIndex(m => m == focused || m.IsVisualAncestorOf(focused));
                if (index < 0) return false;
                int? to;
                if (action is NavAction.First or NavAction.Last || stop.Kind == NavGroupKind.List)
                {
                    to = NavMath.Next(action, index, members.Count, 1, linesPerPage: 10);
                }
                else
                {
                    if (action is NavAction.PageUp or NavAction.PageDown) return false;
                    var others = members.Where((_, i) => i != index).ToList();
                    to = NavMath.Nearest(BoundsOf(focused), [.. others.Select(BoundsOf)], action) is { } nearest
                        ? members.IndexOf(others[nearest])
                        : null;
                }
                return to is { } t && Focus(members[t]);

            default:
                return false;
        }
    }

    private bool Leave(List<Stop> stops, Stop from, Rect place, NavAction direction)
    {
        var wished = direction switch
        {
            NavAction.Down => NavGroup.GetDown(from.Element),
            NavAction.Up => NavGroup.GetUp(from.Element),
            NavAction.Right => NavGroup.GetRight(from.Element),
            _ => null,
        };
        if (wished is not null && EnterChosen(wished)) return true;

        var vertical = direction is NavAction.Up or NavAction.Down;
        // Over a page that has scrolled, Back is above or beside whatever happens to be there: Up goes to the page's top first.
        var scrolled = IsScrolled(from.Element);
        var (region, beside) = (RegionOf(from.Element), NavGroup.GetLeft(from.Element));
        var others = stops.Where(s => s != from && !s.IsRail && s.Element != Below && (!scrolled || _pageHost?.IsVisualAncestorOf(s.Element) != false)
            && (!vertical || (s.Element != beside && (RegionOf(s.Element) is not { } other || other == region)))).Select(s => (Stop: s, Bounds: ShownBoundsOf(s.Element, from.Element))).ToList();
        // And from Back, what shows under and beside it is all further down.
        if (direction == NavAction.Down && _pageHost?.IsVisualAncestorOf(from.Element) == false
            && others.Any(o => NavGroup.GetCoveredTop(o.Stop.Element) > 0 && IsScrolled(o.Stop.Element)))
            place = new Rect(place.X, BoundsOf(_pageHost).Y, place.Width, 0);
        // To the side only what is beside it; up and down the next thing on the page, wherever it is on its line.
        while (others.Count > 0)
        {
            var next = vertical ? NextLine(place, others, direction) : NavMath.Nearest(place, [.. others.Select(o => o.Bounds)], direction);
            if (next is not { } i) break;
            var other = others[i];
            if (!vertical && (other.Bounds.Bottom <= place.Top || other.Bounds.Top >= place.Bottom)) break;
            if (Enter(other.Stop, place, direction)) return true;
            others.RemoveAt(i);
        }
        return direction == NavAction.Left && beside is not null && EnterChosen(beside);

        bool EnterChosen(Control chosen) => NavGroup.GetIsRegion(chosen)
            ? EnterRegion(chosen, atStart: false)
            : stops.Find(s => s.Element == chosen) is { } target && Enter(target, place, direction);
    }

    private static Control? RegionOf(Control control) =>
        control.GetVisualAncestors().OfType<Control>().FirstOrDefault(NavGroup.GetIsRegion);

    /// <summary>Goes to a region: to where the focus was in it, else (or with <paramref name="atStart"/>) to the first.</summary>
    /// <returns>False while nothing in it can have the focus.</returns>
    internal bool EnterRegion(Control region, bool atStart)
    {
        var stops = Stops().FindAll(s => region.IsVisualAncestorOf(s.Element));
        if (!atStart && NavGroup.GetLastMember(region) is { } weak && weak.TryGetTarget(out var member)
            && stops.Find(s => s.Element == member || s.Element.IsVisualAncestorOf(member)) is { } last)
            return last.Element == member ? Focus(member) : Enter(last, null, NavAction.Down);
        return stops.Count > 0 && Enter(stops[0], null, NavAction.Down);
    }

    /// <summary>The nearest group above or below; of those side by side on that line, the one straight ahead.</summary>
    private static int? NextLine(Rect place, List<(Stop Stop, Rect Bounds)> others, NavAction direction)
    {
        var ahead = others.Select((o, i) => (Index: i, o.Bounds,
                Gap: direction == NavAction.Down ? o.Bounds.Top - place.Bottom : place.Top - o.Bounds.Bottom))
            .Where(o => o.Gap >= -1).ToList();
        if (ahead.Count == 0) return null;
        var first = ahead.MinBy(o => o.Gap);
        var line = ahead.Where(o => o.Bounds.Top < first.Bounds.Bottom && o.Bounds.Bottom > first.Bounds.Top).ToList();
        return NavMath.Nearest(place, [.. line.Select(o => o.Bounds)], direction) is { } i ? line[i].Index : first.Index;
    }

    /// <summary>Goes to a group: to where the focus was in it, else to what is nearest to <paramref name="from"/>.</summary>
    internal bool Enter(Stop stop, Rect? from, NavAction action)
    {
        _wanted = null;
        switch (stop.Kind)
        {
            case NavGroupKind.Items when ItemsOf(stop.Element) is { } items:
                if (NavGroup.GetLastIndex(stop.Element) is >= 0 and var last) return FocusItem(stop.Element, Math.Min(last, items.Count - 1));
                var shown = items.InView.ToList();
                var near = Near([.. shown.Select(s => BoundsOf((Control)s.Control))]);
                return FocusItem(stop.Element, shown.Count == 0 ? 0 : shown[near].Index);

            case NavGroupKind.List or NavGroupKind.Cluster:
                var members = Members(stop.Element);
                if (members.Find(NavGroup.GetIsStart) is { } start) return Focus(start);
                if (NavGroup.GetLastMember(stop.Element) is { } weak && weak.TryGetTarget(out var member) && members.Contains(member))
                    return Focus(member);
                return members.Count > 0 && Focus(members[Near([.. members.Select(BoundsOf)])]);

            default:
                return Focus(stop.Element);
        }

        int Near(IReadOnlyList<Rect> places) => from is { } f ? NavMath.Nearest(f, places, action) ?? 0 : 0;
    }

    /// <returns>False at the end.</returns>
    private static bool ScrollOn(Control from, NavAction direction)
    {
        var scroller = from.GetSelfAndVisualDescendants().Concat(from.GetVisualAncestors()).OfType<ScrollViewer>()
            .FirstOrDefault(s => s.Extent.Height > s.Viewport.Height + 1);
        if (scroller is null) return false;
        var before = scroller.Offset.Y;
        var y = Math.Clamp(before + (direction == NavAction.Down ? ScrollStep : -ScrollStep), 0, scroller.Extent.Height - scroller.Viewport.Height);
        scroller.Offset = new Vector(scroller.Offset.X, y);
        return Math.Abs(y - before) > 0.5;
    }

    private static bool IsScrolled(Control control) => control.GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.Offset.Y > 0);

    /// <summary>Of something that scrolls, seen from outside: the part that shows. A long grid begins far above its window
    /// once it has scrolled, but it is still below the toolbar.</summary>
    private Rect ShownBoundsOf(Control control, Control from)
    {
        var bounds = BoundsOf(control);
        foreach (var scroller in control.GetVisualAncestors().OfType<ScrollViewer>())
        {
            if (scroller.IsVisualAncestorOf(from)) break;
            if (bounds.Intersect(BoundsOf(scroller)) is { Height: > 0 } shown) bounds = shown;
        }
        return bounds;
    }

    private Rect BoundsOf(Control control) =>
        control.TranslatePoint(default, _root) is { } at ? new Rect(at, control.Bounds.Size) : default;
}
