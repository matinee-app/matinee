using Avalonia.Controls;
using Matinee.App.Controls;
using Matinee.App.Features.Cards;

namespace Matinee.App.Features.Series;

public partial class SeasonView : UserControl
{
    private const double HorizontalMargins = 80;

    public SeasonView()
    {
        InitializeComponent();
        Scroller.SizeChanged += (_, e) =>
        {
            if (DataContext is SeasonViewModel vm) vm.OnViewportWidthChanged(e.NewSize.Width - HorizontalMargins);
        };
        VirtualizedPage.KeepScrollWhenShownAgain(this, Scroller);
        VirtualizedPage.TabThroughLines<LandscapeCard>(EpisodeLines);
    }
}
