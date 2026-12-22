using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Matinee.App.Focusing;

/// <summary>
/// The keyboard on what has no shell around it: sign-in, "Who's watching?", a dialog. The view chooses where the focus
/// starts; this moves it, shows it to someone using the keyboard, and brings it back when it got lost. What <see cref="PageFocus"/>
/// is for pages, without their memory.
/// </summary>
public sealed class ScreenFocus
{
    /// <summary>Where the focus was: the control, the stop it's in and that stop's number.</summary>
    private sealed record Place(Control Control, Control Stop, int Order);

    private readonly Control _root;
    private readonly Func<bool> _isActive;
    private Place? _place;
    private bool _keyboard, _settling;

    /// <param name="root">The focus never leaves this.</param>
    /// <param name="isActive">Whether the keys are for this now, and not for something over it.</param>
    public ScreenFocus(Control root, Func<bool> isActive)
    {
        (_root, _isActive) = (root, isActive);
        Navigator = new FocusNavigator(root);
        root.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        root.LayoutUpdated += (_, _) => Settle();
    }

    internal FocusNavigator Navigator { get; }

    public void InputWas(bool keyboard) => _keyboard = keyboard;

    /// <returns>True when the key has done its work.</returns>
    public bool HandleKey(NavAction action, bool isRepeat)
    {
        if (Navigator.Focused is not { } focused || IsUnder(focused))
        {
            // Nothing here has the focus: a key that moves it shows where the user is, and does nothing else.
            if (action is NavAction.Select or NavAction.Back or NavAction.Menu) return Navigator.Focused is not null;
            Return();
            return true;
        }
        // Held from the screen before, Space would press what the focus starts on here. MainWindow stops a held Enter.
        if (action == NavAction.Select && isRepeat && focused is Button) return true;
        return Navigator.Handle(action, isRepeat);
    }

    /// <summary>In what this is drawn over, not in a menu of its own.</summary>
    private bool IsUnder(Control focused) => focused != _root && !_root.IsVisualAncestorOf(focused)
        && TopLevel.GetTopLevel(focused) == TopLevel.GetTopLevel(_root) && focused.FindAncestorOfType<OverlayPopupHost>() is null;

    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!_isActive() || e.Source is not Control { IsFocused: true } focused) return;
        var stops = Navigator.Stops();
        var order = stops.FindIndex(s => s.Element == focused || s.Element.IsVisualAncestorOf(focused));
        if (order >= 0) _place = new Place(focused, stops[order].Element, order);
        if (_keyboard) FocusNavigator.ShowGivenFocus(focused, e.NavigationMethod);
    }

    /// <summary>What had the focus is off or gone. A button that is off while its command runs gets it back afterwards; a
    /// screen that was just replaced sees to its own.</summary>
    private void Settle()
    {
        if (_settling || !_keyboard || !_isActive() || Navigator.Focused is not null) return;
        if (_place is not { } place || !place.Control.IsAttachedToVisualTree()
            || (place.Control.IsEffectivelyVisible && !place.Control.IsEffectivelyEnabled)) return;
        _settling = true; // scrolling to it lays out, and that comes here again
        try
        {
            Return();
        }
        finally
        {
            _settling = false;
        }
    }

    private void Return()
    {
        var stops = Navigator.Stops();
        if (stops.Count == 0) return;
        if (_place is not { } place || !place.Control.IsAttachedToVisualTree())
        {
            Navigator.Enter(stops.Find(s => NavGroup.GetIsStart(s.Element)) ?? stops[0], null, NavAction.Down);
            return;
        }
        if (place.Control is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && FocusNavigator.Focus(place.Control)) return;
        Navigator.Enter(stops.Find(s => s.Element == place.Stop) ?? stops[Math.Min(place.Order, stops.Count - 1)], null, NavAction.Down);
    }
}
