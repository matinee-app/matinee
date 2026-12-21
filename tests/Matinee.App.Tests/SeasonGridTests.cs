using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>A season page's episode grid, laid out headless.</summary>
public sealed class SeasonGridTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private int _episodes = 500;

    public void Dispose() => _f.Dispose();

    private static MediaItem Episode(int n) =>
        new($"e{n}", $"Episode {n}", MediaItemKind.Episode, "s", "Show", 1, n, TimeSpan.FromMinutes(24), null, false);

    private async Task<(SeasonViewModel Season, SeasonView View, Window Window)> Shown(double width = 1280)
    {
        _f.Server.Episodes = _ => Enumerable.Range(1, _episodes).Select(Episode).ToList();
        var season = new SeasonViewModel(
            new MediaItem("season-1", "Season 1", MediaItemKind.Season, "s", "Show", 1, null, null, null, false),
            _f.Context, new ShellViewModel(_f.Context), ct => _f.Server.GetEpisodesAsync("s", ct));
        var view = new SeasonView { DataContext = season };
        var window = new Window { Width = width, Height = 800, Content = view };
        window.Show();
        await season.OnNavigatedToAsync(CancellationToken.None);
        Dispatcher.UIThread.RunJobs();
        return (season, view, window);
    }

    private static ScrollViewer Scroller(SeasonView view) => view.GetVisualDescendants().OfType<ScrollViewer>().First();

    private static void ScrollToEnd(SeasonView view)
    {
        var scroller = Scroller(view);
        // More than once: the height of rows not built yet is an estimate until they are.
        for (var i = 0; i < 5; i++)
        {
            scroller.Offset = new Vector(0, scroller.Extent.Height);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>The cards on the page with their place inside its margins, in reading order.</summary>
    private static List<(string Id, Point At)> Cards(SeasonView view)
    {
        var page = (Visual)Scroller(view).Content!;
        return [.. view.GetVisualDescendants().OfType<LandscapeCard>().Where(c => c.IsEffectivelyVisible)
            .Select(c => (((MediaCardViewModel)c.DataContext!).Item.Id, c.TranslatePoint(default, page)!.Value))
            .OrderBy(c => c.Value.Y).ThenBy(c => c.Value.X)];
    }

    /// <summary>Every card holds a decoded image, so a long season must not have them all.</summary>
    [AvaloniaFact]
    public async Task OnlyTheEpisodesNearTheScreenAreBuilt()
    {
        var (_, view, _) = await Shown();

        Assert.InRange(view.GetVisualDescendants().OfType<LandscapeCard>().Count(), 6, 40);

        ScrollToEnd(view);
        Assert.InRange(view.GetVisualDescendants().OfType<LandscapeCard>().Count(), 6, 40);
    }

    [AvaloniaFact]
    public async Task TheLastEpisodeIsAtTheEnd()
    {
        var (_, view, _) = await Shown();

        ScrollToEnd(view);

        var last = Cards(view)[^1];
        Assert.Equal("e500", last.Id);
        var card = view.GetVisualDescendants().OfType<LandscapeCard>().Single(c => ((MediaCardViewModel)c.DataContext!).Item.Id == "e500");
        var bottom = card.TranslatePoint(new Point(0, card.Bounds.Height), view)!.Value.Y;
        Assert.Equal(view.Bounds.Height - 40, bottom, 1); // the page's bottom margin
    }

    [AvaloniaTheory]
    [InlineData(1280, 3)]
    [InlineData(1100, 3)] // three cards fit exactly up to 40 + 992 + 40
    [InlineData(1000, 2)]
    [InlineData(420, 1)]
    public async Task CardsFillEachLineInOrder(double width, int columns)
    {
        var (_, view, _) = await Shown(width);

        var cards = Cards(view);
        Assert.Equal(Enumerable.Range(1, columns * 2).Select(n => $"e{n}"), cards.Take(columns * 2).Select(c => c.Id));
        for (var i = 0; i < columns; i++)
        {
            Assert.Equal(i * 336, cards[i].At.X, 1);
            Assert.Equal(cards[0].At.Y, cards[i].At.Y, 1);
        }
        var card = view.GetVisualDescendants().OfType<LandscapeCard>().First();
        Assert.Equal(card.Bounds.Height + 24, cards[columns].At.Y - cards[0].At.Y, 1);
    }

    [AvaloniaFact]
    public async Task ResizingTheWindowReflowsTheCards()
    {
        var (_, view, window) = await Shown();

        window.Width = 1000;
        Dispatcher.UIThread.RunJobs();

        var cards = Cards(view);
        Assert.Equal(cards[0].At.Y, cards[1].At.Y, 1);
        Assert.True(cards[2].At.Y > cards[1].At.Y);
    }

    /// <summary>The page reloads after playback.</summary>
    [AvaloniaFact]
    public async Task AReloadKeepsTheScrollPosition()
    {
        var (season, view, _) = await Shown();
        Scroller(view).Offset = new Vector(0, 9000);
        Dispatcher.UIThread.RunJobs();
        var before = Cards(view);

        await season.RetryCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(9000, Scroller(view).Offset.Y, 1);
        Assert.Equal(before[0], Cards(view)[0]);
    }

    [AvaloniaFact]
    public async Task AReloadShowsTheNewEpisodes()
    {
        _episodes = 4;
        var (season, view, _) = await Shown();
        Assert.Equal(["e1", "e2", "e3", "e4"], Cards(view).Select(c => c.Id));

        _episodes = 5;
        await season.RetryCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["e1", "e2", "e3", "e4", "e5"], Cards(view).Select(c => c.Id));
    }

    /// <summary>Tab only finds controls that exist, so the next line must be built before the focus gets to it.</summary>
    [AvaloniaTheory]
    [InlineData(480)] // the window's smallest
    [InlineData(700)]
    [InlineData(800)]
    [InlineData(900)]
    [InlineData(1000)]
    public async Task TabReachesEpisodesBeyondTheScreen(double height)
    {
        var (_, view, window) = await Shown();
        window.Height = height;
        Dispatcher.UIThread.RunJobs();
        view.GetVisualDescendants().OfType<LandscapeCard>().Single(c => ((MediaCardViewModel)c.DataContext!).Item.Id == "e1")
            .GetVisualDescendants().OfType<Button>().First().Focus();

        Assert.Equal(Enumerable.Range(1, 40).Select(n => $"e{n}"), Walk(RawInputModifiers.None));
        Assert.Equal(Enumerable.Range(1, 40).Reverse().Select(n => $"e{n}"), Walk(RawInputModifiers.Shift));

        // The 40 cards the focus goes over, from the one it's on; it ends on the last of them.
        List<string> Walk(RawInputModifiers modifiers)
        {
            var focused = new List<string>();
            for (var i = 0; i < 200; i++)
            {
                var id = ((window.FocusManager!.GetFocusedElement() as Control)?.DataContext as MediaCardViewModel)?.Item.Id;
                if (id is not null && (focused.Count == 0 || focused[^1] != id)) focused.Add(id);
                if (focused.Count == 40) break;
                window.KeyPress(Key.Tab, modifiers, PhysicalKey.Tab, null);
                Dispatcher.UIThread.RunJobs();
            }
            return focused;
        }
    }
}
