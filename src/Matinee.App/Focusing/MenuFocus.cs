using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Matinee.App.Focusing;

/// <summary>A flyout that is a menu of buttons: it opens on the current choice (<see cref="NavGroup.IsStartProperty"/>), and
/// the arrows and Tab go up and down. Set on what is in the flyout.</summary>
public static class MenuFocus
{
    public static readonly AttachedProperty<bool> IsMenuProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsMenu", typeof(MenuFocus));

    static MenuFocus() => IsMenuProperty.Changed.AddClassHandler<Control>((menu, e) =>
    {
        if (e.NewValue is true) Attach(menu);
    });

    /// <summary>Shift+F10 opens a context menu when it is pressed. Avalonia knows the shortcut too, and would close the menu
    /// when it is released.</summary>
    public static void KeepOpenOnRelease() => InputElement.KeyUpEvent.AddClassHandler<ContextMenu>((_, e) =>
    {
        if (NavKeys.ActionOf(e.Key, e.KeyModifiers) == NavAction.Menu) e.Handled = true;
    }, RoutingStrategies.Tunnel);

    public static bool GetIsMenu(Control control) => control.GetValue(IsMenuProperty);
    public static void SetIsMenu(Control control, bool value) => control.SetValue(IsMenuProperty, value);

    private static void Attach(Control menu)
    {
        NavGroup.SetKind(menu, NavGroupKind.List);
        var navigator = new FocusNavigator(menu);
        var (opening, withKeys) = (false, false);
        menu.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (NavKeys.ActionOf(e.Key, e.KeyModifiers) is not { } action) return;
            action = action switch { NavAction.NextGroup => NavAction.Down, NavAction.PreviousGroup => NavAction.Up, _ => action };
            if (navigator.Handle(action, isRepeat: false)) e.Handled = true;
        }, RoutingStrategies.Tunnel);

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
            var window = TopLevel.GetTopLevel(menu);
            if (window is PopupRoot { ParentTopLevel: var parent }) window = parent;
            withKeys = window?.FocusManager?.GetFocusedElement() is Control opener && opener.Classes.Contains(":focus-visible");
        };
    }
}
