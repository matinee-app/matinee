using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class SeriesViewTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static readonly MediaItem Show = new("series-1", "Northern Lights", MediaItemKind.Series, null, null, null, null, null, null, false);

    private async Task<(Window Window, SeriesView View)> Render(MediaItemDetails details)
    {
        _f.Server.Details = _ => details;
        var page = new SeriesViewModel(Show, _f.Context, new ShellViewModel(_f.Context));
        await page.OnNavigatedToAsync(CancellationToken.None);
        await page.PendingSimilar!;
        var window = new Window { Width = 1200, Height = 900, Content = new SeriesView { DataContext = page } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, (SeriesView)window.Content!);
    }

    [AvaloniaFact]
    public async Task RichShowHasCastTrailerAndSimilar()
    {
        _f.Server.Similar = _ => [new MediaItem("series-2", "Southern Skies", MediaItemKind.Series, null, null, null, null, null, null, false)];
        var (window, view) = await Render(new MediaItemDetails(Show, "Two detectives.", 2020, ["Crime"], null, null)
        {
            People = [new Person("p-1", "Anna Friel", PersonKind.Actor, "Det. Hale", null)],
            RemoteTrailers = [new Uri("https://www.youtube.com/watch?v=x")],
        });

        Assert.True(view.FindControl<Control>("PeopleRow")!.IsVisible);
        Assert.True(view.FindControl<Control>("SimilarRow")!.IsVisible);
        Assert.True(view.FindControl<Control>("TrailerButton")!.IsVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<Matinee.App.Features.Cards.PersonCard>(), c => c.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task BareShowHidesTheExtras()
    {
        var (window, view) = await Render(new MediaItemDetails(Show, "Two detectives.", 2020, [], null, null));

        Assert.False(view.FindControl<Control>("PeopleRow")!.IsVisible);
        Assert.False(view.FindControl<Control>("SimilarRow")!.IsVisible);
        Assert.False(view.FindControl<Control>("TrailerButton")!.IsVisible);
        window.Close();
    }
}
