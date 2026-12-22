using Avalonia.Controls;
using Matinee.App.Controls;

namespace Matinee.App.Features.Playlists;

public partial class PlaylistView : UserControl
{
    public PlaylistView()
    {
        InitializeComponent();
        RowsList.IdOf = row => ((PlaylistRowViewModel)row).Key;
        VirtualizedPage.KeepScrollWhenShownAgain(this, Scroller);
    }
}
