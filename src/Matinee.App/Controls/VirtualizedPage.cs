using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Matinee.App.Controls;

/// <summary>What a page needs when its list is virtualized (only what's on screen exists as controls, and those are
/// reused) and the page's view is shown again on going back.</summary>
public static class VirtualizedPage
{
    /// <summary>How much of the next line shows past a card the keyboard is on; more than the 24 between lines.</summary>
    private const double NextLinePeek = 48;

    /// <summary>Going back shows the same view again, scrolled as it was. Its first layout builds the lines anew from
    /// reused controls, and the scroll viewer follows one of them to another line's place: this puts the offset back
    /// before anything is drawn.</summary>
    public static void KeepScrollWhenShownAgain(Control view, ScrollViewer scroller) =>
        view.AttachedToVisualTree += (_, _) =>
        {
            var offset = scroller.Offset;
            if (offset.Y <= 0) return;
            scroller.LayoutUpdated += Restore;

            void Restore(object? sender, EventArgs e)
            {
                scroller.LayoutUpdated -= Restore;
                scroller.Offset = offset;
            }
        };

    /// <summary>Lets Tab and Shift+Tab go through every <typeparamref name="TCard"/> of a list of lines, in order.</summary>
    public static void TabThroughLines<TCard>(ItemsControl lines) where TCard : Control
    {
        // Tab goes by the controls' order, which reused lines aren't in: number them.
        KeyboardNavigation.SetTabNavigation(lines, KeyboardNavigationMode.Local);
        lines.ContainerPrepared += (_, e) =>
        {
            KeyboardNavigation.SetTabNavigation(e.Container, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabIndex(e.Container, e.Index);
        };
        // And it only finds controls that exist: keep the lines next to the focused card on screen, so they're built.
        lines.GotFocus += (_, e) =>
        {
            if (e.NavigationMethod is not (NavigationMethod.Tab or NavigationMethod.Directional)) return;
            if ((e.Source as Visual)?.FindAncestorOfType<TCard>(includeSelf: true) is { } card)
                card.BringIntoView(new Rect(card.Bounds.Size).Inflate(new Thickness(0, NextLinePeek)));
        };
    }
}
