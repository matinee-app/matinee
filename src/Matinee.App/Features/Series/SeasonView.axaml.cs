using Avalonia.Controls;
using Matinee.App.Controls;
using Matinee.App.Focusing;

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
        NavGroup.SetItems(EpisodeLines, new LineItems(EpisodeLines, Scroller, line => ((EpisodeRow)line).Cards.Count,
            (line, i) => ((EpisodeRow)line).Cards[i].Item.Id,
            id => (DataContext as SeasonViewModel)?.EpisodeRows.SelectMany(r => r.Cards).ToList().FindIndex(c => c.Item.Id == id) ?? -1));
    }
}
