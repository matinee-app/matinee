using System.ComponentModel;
using Avalonia.Controls;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Cards;

public partial class PosterCard : UserControl
{
    public PosterCard() => InitializeComponent();

    private void OnMenuOpening(object? sender, CancelEventArgs e) =>
        (DataContext as MediaCardViewModel)?.LoadPlaylistAccessAsync().Forget();
}
