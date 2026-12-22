using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Matinee.App.Focusing;

/// <summary>A flyout that is a menu of buttons: it opens on the current choice (<see cref="NavGroup.IsStartProperty"/>), and
/// the arrows and Tab go up and down. Or a panel with groups of its own (<see cref="IsPanelProperty"/>). Set on what is in the
/// flyout.</summary>
public static class MenuFocus
{
    public static readonly AttachedProperty<bool> IsMenuProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsMenu", typeof(MenuFocus));

    /// <summary>The arrows and Tab move over the groups declared in it, as on a page. What there is to choose may arrive after it
    /// has opened, or not at all; Esc closes it then too.</summary>
    public static readonly AttachedProperty<bool> IsPanelProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsPanel", typeof(MenuFocus));

    static MenuFocus()
    {
        IsMenuProperty.Changed.AddClassHandler<Control>((menu, e) =>
        {
            if (e.NewValue is true) Attach(menu);
        });
        IsPanelProperty.Changed.AddClassHandler<Control>((panel, e) =>
        {
            if (e.NewValue is true) AttachPanel(panel);
        });
    }

    /// <summary>Shift+F10 opens a context menu when it is pressed. Avalonia knows the shortcut too, and would close the menu
    /// when it is released.</summary>
    public static void KeepOpenOnRelease() => InputElement.KeyUpEvent.AddClassHandler<ContextMenu>((_, e) =>
    {
        if (NavKeys.ActionOf(e.Key, e.KeyModifiers) == NavAction.Menu) e.Handled = true;
    }, RoutingStrategies.Tunnel);

    private static readonly AttachedProperty<Func<NavAction, bool>?> MovesProperty =
        AvaloniaProperty.RegisterAttached<Control, Func<NavAction, bool>?>("Moves", typeof(MenuFocus));

    /// <summary>Moves in the open menu or panel <paramref name="content"/>, whatever asked for it.</summary>
    /// <returns>False for what isn't a move: Select, Back and Menu.</returns>
    public static bool Handle(Control content, NavAction action) =>
        action is not (NavAction.Select or NavAction.Back or NavAction.Menu) && content.GetValue(MovesProperty)?.Invoke(action) == true;

    public static bool GetIsMenu(Control control) => control.GetValue(IsMenuProperty);
    public static void SetIsMenu(Control control, bool value) => control.SetValue(IsMenuProperty, value);
    public static bool GetIsPanel(Control control) => control.GetValue(IsPanelProperty);
    public static void SetIsPanel(Control control, bool value) => control.SetValue(IsPanelProperty, value);

    private static void Attach(Control menu)
    {
        NavGroup.SetKind(menu, NavGroupKind.List);
        var navigator = new FocusNavigator(menu);
        var (opening, withKeys) = (false, false);
        menu.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (NavKeys.ActionOf(e.Key, e.KeyModifiers) is { } action && Handle(menu, action)) e.Handled = true;
        }, RoutingStrategies.Tunnel);
        menu.SetValue(MovesProperty, action =>
        {
            // What had it is gone: the list was built anew.
            if (navigator.Focused is not { } focused || !navigator.Contains(focused))
                return navigator.Stops() is [var all, ..] && navigator.Enter(all, null, NavAction.Down);
            return navigator.Handle(action switch { NavAction.NextGroup => NavAction.Down, NavAction.PreviousGroup => NavAction.Up, _ => action }, isRepeat: false);
        });

        // Avalonia focuses the first button: the current one is the place to start. Only the keyboard's focus is seen.
        menu.AddHandler(InputElement.GotFocusEvent, (_, e) =>
        {
            if (!opening || e.Source is not Control { IsFocused: true } first) return;
            opening = false;
            var start = menu.GetVisualDescendants().OfType<Control>().FirstOrDefault(NavGroup.GetIsStart) ?? first;
            if (withKeys) TopLevel.GetTopLevel(menu)?.FocusManager?.Focus(null); // the first may have it already, but out of sight
            start.Focus(withKeys ? NavigationMethod.Directional : NavigationMethod.Unspecified);
        });
        menu.AttachedToVisualTree += (_, _) =>
        {
            opening = true;
            withKeys = OpenedWithKeys(menu);
        };
    }

    /// <summary>On a window that knows it: whether the user used the keyboard last. A click on a button that has the focus
    /// already leaves its ring as it is, so that alone doesn't tell.</summary>
    public static readonly AttachedProperty<bool?> UsesKeyboardProperty =
        AvaloniaProperty.RegisterAttached<TopLevel, bool?>("UsesKeyboard", typeof(MenuFocus));

    /// <summary>On a window: a panel is open over it and looks after the focus, so the page under it must not.</summary>
    public static readonly AttachedProperty<bool> HasPanelProperty =
        AvaloniaProperty.RegisterAttached<TopLevel, bool>("HasPanel", typeof(MenuFocus));

    private static TopLevel? WindowOf(Control content)
    {
        var window = TopLevel.GetTopLevel(content);
        while (window is PopupRoot { ParentTopLevel: var parent }) window = parent;
        return window;
    }

    internal static bool OpenedWithKeys(Control content)
    {
        var window = WindowOf(content);
        return window?.GetValue(UsesKeyboardProperty)
            ?? (window?.FocusManager?.GetFocusedElement() is Control opener && opener.Classes.Contains(":focus-visible"));
    }

    private static void AttachPanel(Control panel)
    {
        // With nothing in it to focus it has the focus itself, or no key would reach it. Never a stop.
        panel.Focusable = true;
        KeyboardNavigation.SetIsTabStop(panel, false);
        var navigator = new FocusNavigator(panel);
        var (waiting, withKeys, settling) = (false, false, false);
        TopLevel? window = null;
        Control? opener = null;

        panel.AttachedToVisualTree += (_, _) =>
        {
            (waiting, withKeys, window) = (true, OpenedWithKeys(panel), WindowOf(panel));
            opener = window?.FocusManager?.GetFocusedElement() as Control;
            window?.SetValue(HasPanelProperty, true);
        };
        panel.DetachedFromVisualTree += (_, _) => window?.SetValue(HasPanelProperty, false);
        panel.AddHandler(InputElement.PointerPressedEvent, (_, _) => (waiting, withKeys) = (false, false), RoutingStrategies.Tunnel, handledEventsToo: true);
        panel.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            // Taken away with the focus on itself, it would leave that to the first control of the window.
            if (e.Key == Key.Escape && panel.IsFocused) opener?.Focus(NavigationMethod.Directional);
            if (NavKeys.ActionOf(e.Key, e.KeyModifiers) is { } action && Handle(panel, action)) e.Handled = true;
        }, RoutingStrategies.Tunnel);
        panel.SetValue(MovesProperty, action =>
        {
            (waiting, withKeys) = (false, true);
            if (panel.IsFocused) FocusFirst();
            else navigator.Handle(action, isRepeat: false);
            return true;
        });

        panel.LayoutUpdated += (_, _) =>
        {
            if (settling || !panel.IsAttachedToVisualTree() || !panel.IsEffectivelyVisible) return;
            settling = true; // scrolling to what gets the focus lays out, and that comes here again
            try
            {
                if (waiting)
                {
                    if (FocusFirst()) waiting = false;
                    else if (!panel.IsFocused) panel.Focus();
                }
                else if (!panel.IsFocused && (navigator.Focused is not { } focused || !navigator.Contains(focused)) && !FocusFirst())
                {
                    panel.Focus(); // what had the focus went off (Clear filters, once they are)
                }
            }
            finally
            {
                settling = false;
            }
        };

        bool FocusFirst()
        {
            if (navigator.Stops() is not [var first, ..]) return false;
            if (withKeys) return navigator.Enter(first, null, NavAction.Down);
            if (first.Kind == NavGroupKind.None) return first.Element.Focus();
            var members = FocusNavigator.Members(first.Element);
            return (members.Find(NavGroup.GetIsStart) ?? members[0]).Focus();
        }
    }
}
