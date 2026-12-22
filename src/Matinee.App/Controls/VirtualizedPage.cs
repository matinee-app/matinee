using Avalonia.Controls;

namespace Matinee.App.Controls;

/// <summary>What a page needs when its list is virtualized (only what's on screen exists as controls, and those are
/// reused) and the page's view is shown again on going back.</summary>
public static class VirtualizedPage
{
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
}
