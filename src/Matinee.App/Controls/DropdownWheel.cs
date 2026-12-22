using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Matinee.App.Controls;

/// <summary>The wheel over a closed dropdown scrolls the page. Avalonia lets it change the value of one that has the focus,
/// which with the keyboard is any that was passed on the way.</summary>
public static class DropdownWheel
{
    public static void ScrollsThePage() => InputElement.PointerWheelChangedEvent.AddClassHandler<ComboBox>((box, e) =>
    {
        if (box.IsDropDownOpen || box.Parent is not InputElement parent || TopLevel.GetTopLevel(box) is not { } window) return;
        e.Handled = true;
        parent.RaiseEvent(new PointerWheelEventArgs(parent, e.Pointer, window, e.GetPosition(window), e.Timestamp,
            e.GetCurrentPoint(window).Properties, e.KeyModifiers, e.Delta));
    }, RoutingStrategies.Tunnel);
}
