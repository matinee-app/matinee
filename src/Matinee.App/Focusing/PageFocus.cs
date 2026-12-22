using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Matinee.App.Navigation;

namespace Matinee.App.Focusing;

/// <summary>
/// Where the focus starts on a page, and where it returns to: after going back, after the player, and when what had it goes
/// away. It shows only to someone using the keyboard; with the mouse the place is kept until a key asks for it.
/// </summary>
/// <remarks>Nothing here waits for a time: what is wanted is tried after each layout, until it exists or the user does
/// something else.</remarks>
public sealed class PageFocus
{
    private enum Want { Nothing, Return, Start }

    /// <summary>Where the focus was. A page that reloads, or is only shown again, makes some of its controls anew: an item
    /// is known by its id, another member of a group by its data and its number.</summary>
    private sealed record Place(Control Group, string? GroupId, string? ItemId, int Index, Control Control, object? Data, int Member, int Order);

    private readonly FocusNavigator _navigator;
    private readonly ContentControl _pageHost;
    private readonly Func<bool> _focusOutside, _returnOutside;
    private readonly ConditionalWeakTable<PageViewModel, Place> _places = [];

    private PageViewModel? _page;
    private Want _want;
    private Func<bool>? _goTo;
    private bool _keyboard, _settling;
    private bool _wasInPage; // where the focus was last: on the page or beside it

    /// <param name="focusOutside">Focuses something beside the page, for a page with nothing to focus.</param>
    /// <param name="returnOutside">Focuses again what had the focus beside the page, once it is gone from there.</param>
    public PageFocus(FocusNavigator navigator, ContentControl pageHost, Func<bool> focusOutside, Func<bool> returnOutside)
    {
        (_navigator, _pageHost, _focusOutside, _returnOutside) = (navigator, pageHost, focusOutside, returnOutside);
        pageHost.AddHandler(InputElement.GotFocusEvent, (_, e) => Remember(e.Source as Control), RoutingStrategies.Bubble, true);
        pageHost.LayoutUpdated += (_, _) => Settle();
    }

    /// <summary>The player or a dialog is over the page, and has the keyboard.</summary>
    public bool IsSuspended
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            _want = !value && _keyboard && _navigator.Focused is null ? Want.Return : Want.Nothing;
        }
    }

    private Control? View => _pageHost.Presenter?.Child is { } view && view.DataContext == _page ? view : null;

    private bool IsInPage(Control? control) => control is not null && View is { } view && (control == view || view.IsVisualAncestorOf(control));

    public bool IsKeyboard => _keyboard;

    /// <summary>The focus is beside the page now (in the rail).</summary>
    public void LeftPage() => _wasInPage = false;

    /// <summary>What the user last used. A click or the wheel also ends any wait: the focus must not jump, or pull the page
    /// back, afterwards.</summary>
    public void InputWas(bool keyboard)
    {
        _keyboard = keyboard;
        if (keyboard) return;
        Forget();
        _navigator.Forget();
    }

    /// <summary>The user moves on from what has the focus now.</summary>
    public void Forget() => (_want, _goTo) = (Want.Nothing, null);

    /// <summary>Moves the focus on the page as soon as <paramref name="focus"/> can: what it goes to may still be loading. Like
    /// every wait here, it ends when the user does something else.</summary>
    public void GoTo(Func<bool> focus) => _goTo = focus() ? null : focus;

    public void PageChanged(PageViewModel? page)
    {
        _page = page;
        _goTo = null;
        _navigator.Forget();
        _want = page is null || !_keyboard ? Want.Nothing : _places.TryGetValue(page, out _) ? Want.Return : Want.Start;
        // The arrows are about the page now, not about what was clicked, which may still be there (the rail).
        if (!_keyboard && _navigator.Focused is { } focused && _navigator.Contains(focused) && !IsInPage(focused))
            TopLevel.GetTopLevel(_pageHost)?.FocusManager?.Focus(null);
    }

    /// <summary>A key was pressed with nothing focused: shows where the user is, and does nothing else.</summary>
    public bool Reveal(NavAction action)
    {
        if (IsSuspended || _page is null || View is null) return false;
        var known = _places.TryGetValue(_page, out var place);
        _want = known ? Want.Return : Want.Start;
        // Scrolled away from with the mouse, the place isn't where the user is any more.
        if ((!(known && IsOnScreen(place!)) && FirstInView()) || (known ? Return(insist: true) : Start()))
        {
            _want = Want.Nothing;
        }
        else if (action is NavAction.Left or NavAction.NextGroup or NavAction.PreviousGroup)
        {
            _want = Want.Nothing; // the page is still loading, and the user would rather leave it
            _focusOutside();
        }
        return true;
    }

    /// <summary>From the rail to where the user was on the page; once it has loaded, when it hasn't yet.</summary>
    public void GoToPage() => Reveal(NavAction.Right);

    private void Remember(Control? focused)
    {
        if (focused is null || _page is null || !IsInPage(focused)) return;
        _wasInPage = true;
        var stops = PageStops();
        var order = stops.FindIndex(s => s.Element == focused || s.Element.IsVisualAncestorOf(focused));
        if (order < 0) return;
        var group = stops[order].Element;
        var items = stops[order].Kind == NavGroupKind.Items ? FocusNavigator.ItemsOf(group) : null;
        var index = items?.IndexOf(focused) ?? -1;
        _places.AddOrUpdate(_page, new Place(group, NavGroup.GetId(group), index >= 0 ? items!.IdAt(index) : null, index,
            focused, focused.DataContext, FocusNavigator.Members(group).IndexOf(focused), order));
    }

    private void Settle()
    {
        if (_settling || IsSuspended || _page is null || _navigator.IsWaiting || View is null) return;
        if (_goTo is { } goTo)
        {
            _settling = true;
            try
            {
                if (goTo()) _goTo = null;
            }
            finally
            {
                _settling = false;
            }
            return;
        }
        if (_want == Want.Nothing)
        {
            // What had the focus went away: hidden, removed, or replaced by a reload.
            if (!_keyboard || _navigator.Focused is not null || (!_wasInPage && _returnOutside()) || !_places.TryGetValue(_page, out _)) return;
            _want = Want.Return;
        }
        _settling = true; // scrolling to an item lays out, and that comes here again
        try
        {
            // A page may focus something itself (search).
            if (IsInPage(_navigator.Focused) || (_want == Want.Return ? Return(insist: false) : Start())) _want = Want.Nothing;
        }
        finally
        {
            _settling = false;
        }
    }

    private List<FocusNavigator.Stop> PageStops() => _navigator.Stops().FindAll(s => IsInPage(s.Element));

    /// <param name="insist">Settle for something near, also while the place itself may still come back.</param>
    private bool Return(bool insist)
    {
        if (!_places.TryGetValue(_page!, out var place)) return Start();
        var wait = _page!.IsLoading && !insist;
        var stops = PageStops();
        if (place.Index >= 0)
        {
            var group = (stops.Find(s => s.Element == place.Group) ?? stops.Find(s => place.GroupId is { } id && NavGroup.GetId(s.Element) == id))?.Element;
            if (group is not null && FocusNavigator.ItemsOf(group) is { } items)
            {
                var index = place.ItemId is { } id ? items.IndexOfId(id) : place.Index;
                if (index < 0 && wait) return false;
                return _navigator.FocusItem(group, index >= 0 ? index : Math.Min(place.Index, items.Count - 1));
            }
        }
        else if (IsInPage(place.Control) && place.Control.IsEffectivelyVisible)
        {
            if (place.Control.IsEffectivelyEnabled) return FocusNavigator.Focus(place.Control);
            if (!insist) return false; // a button is off while its command runs
        }
        if (wait) return false;
        if (_page.ErrorMessage is not null || stops.Count == 0) return Start();
        var near = stops.Find(s => s.Element == place.Group) ?? stops[Math.Min(place.Order, stops.Count - 1)];
        if (place.Member >= 0 && near.Kind is (NavGroupKind.List or NavGroupKind.Cluster))
        {
            var members = FocusNavigator.Members(near.Element);
            var at = members.ElementAtOrDefault(place.Member) ?? members[^1];
            return FocusNavigator.Focus(Equals(at.DataContext, place.Data) ? at : members.Find(m => Equals(m.DataContext, place.Data)) ?? at);
        }
        return _navigator.Enter(near, null, NavAction.Down);
    }

    private static bool IsOnScreen(Place place) => place.Index >= 0
        ? FocusNavigator.ItemsOf(place.Group)?.InView.Any(i => i.Index == place.Index && IsOnScreen((Control)i.Control)) == true
        : IsOnScreen(place.Control);

    private static bool IsOnScreen(Control control) =>
        control.IsAttachedToVisualTree() && control.IsEffectivelyVisible && control.GetVisualAncestors().OfType<ScrollViewer>().All(s =>
            control.TranslatePoint(default, s) is { } at && at.Y < s.Viewport.Height && at.Y + control.Bounds.Height > 0);

    private bool Start()
    {
        var controls = View!.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
        if (_page!.ErrorMessage is not null && controls.OfType<Button>().FirstOrDefault(b => b.Command == _page.RetryCommand) is { } retry)
            return FocusNavigator.Focus(retry);
        if (_page.IsLoading) return false;
        foreach (var start in controls.Where(NavGroup.GetIsStart))
            if (FocusNavigator.ItemsOf(start) is not null ? _navigator.FocusItem(start, 0) : FocusNavigator.Focus(start)) return true;
        return (PageStops().FirstOrDefault() is { } first && _navigator.Enter(first, null, NavAction.Down)) || _focusOutside();
    }

    /// <summary>On a page that was scrolled with the mouse: the first card on screen, instead of going back to the top.</summary>
    private bool FirstInView()
    {
        var scroller = View!.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Offset.Y > 0 && s.IsEffectivelyVisible);
        if (scroller is null) return false;
        foreach (var stop in PageStops().Where(s => s.Kind == NavGroupKind.Items))
            foreach (var (index, control) in FocusNavigator.ItemsOf(stop.Element)!.InView.ToList())
                if (control.TranslatePoint(default, scroller) is { Y: >= 0 } at && at.Y < scroller.Viewport.Height)
                    return _navigator.FocusItem(stop.Element, index);
        return false;
    }
}
