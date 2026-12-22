using Avalonia.Controls;

namespace Matinee.App.Features.Player;

/// <summary>The key help over the video (issue #36). A click anywhere on it closes it; the scroll wheel scrolls it.</summary>
public partial class KeyHelpView : UserControl
{
    /// <summary>Down (1) or up (-1) a little, with a key.</summary>
    internal void Scroll(int direction) => Scroller.Offset += new Avalonia.Vector(0, direction * 120);

    public KeyHelpView()
    {
        InitializeComponent();
        PointerPressed += (_, e) =>
        {
            if (DataContext is PlayerViewModel { IsKeyHelpOpen: true } player) player.IsKeyHelpOpen = false;
            e.Handled = true;
        };
    }
}
