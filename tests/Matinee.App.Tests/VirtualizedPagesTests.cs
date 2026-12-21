using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Library;
using Matinee.App.Features.Playlists;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Lists that build only what's on screen: going back to one shows it where it was, and Tab gets past the
/// part that's built.</summary>
public sealed class VirtualizedPagesTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly ShellViewModel _shell;

    public VirtualizedPagesTests()
    {
        _f.Server.LibraryPage = (_, _, start, count) =>
            new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 600 - start)).Select(Movie).ToList(), 600);
        _f.Server.PlaylistItems = _ => [.. Enumerable.Range(0, 200).Select(Movie)];
        _f.Server.Details = _ => new MediaItemDetails(Movie(0), null, null, [], null, null);
        _shell = new ShellViewModel(_f.Context);
    }

    public void Dispose() => _f.Dispose();

    private static MediaItem Movie(int i) => new($"m{i}", $"Movie {i}", MediaItemKind.Movie, null, null, null, null, null, null, false);

    private async Task<Window> Shown(PageViewModel page, double height = 800)
    {
        var host = new ContentControl();
        host.Bind(ContentControl.ContentProperty, new Binding(nameof(Navigator.Current)) { Source = _shell.Pages });
        var window = new Window { Width = 1280, Height = height, Content = host };
        window.Show();
        _shell.Pages.Push(page);
        await page.CurrentLoad!;
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private LibraryViewModel Library() => new(new MediaLibrary("lib", "Movies", LibraryKind.Movies), _f.Context, _shell);

    private void GoAwayAndBack()
    {
        _shell.Open(Movie(1));
        Dispatcher.UIThread.RunJobs();
        _shell.TryGoBack();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(3000)]
    [InlineData(5000)]
    public async Task GoingBackToALibraryKeepsItsScrollPosition(double y)
    {
        var window = await Shown(Library());
        var scroller = window.GetVisualDescendants().OfType<LibraryView>().Single().Scroller;
        scroller.Offset = new Vector(0, y);
        Dispatcher.UIThread.RunJobs();

        GoAwayAndBack();

        Assert.Equal(y, scroller.Offset.Y, 1);
    }

    [AvaloniaTheory]
    [InlineData(3000)]
    [InlineData(5000)]
    public async Task GoingBackToAPlaylistKeepsItsScrollPosition(double y)
    {
        var window = await Shown(new PlaylistViewModel(
            new MediaItem("p1", "Marathon", MediaItemKind.Playlist, null, null, null, null, null, null, false), _f.Context, _shell));
        var scroller = window.GetVisualDescendants().OfType<PlaylistView>().Single().GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.Offset = new Vector(0, y);
        Dispatcher.UIThread.RunJobs();

        GoAwayAndBack();

        Assert.Equal(y, scroller.Offset.Y, 1);
    }

    [AvaloniaTheory]
    [InlineData(2016)]
    [InlineData(5000)]
    public void ACardRowShownAgainKeepsItsScrollPosition(double x)
    {
        var row = new CardRow
        {
            ItemWidth = 320,
            ItemsSource = Enumerable.Range(0, 60).ToList(),
            ItemTemplate = new FuncDataTemplate<object>((_, _) => new Border { Width = 320, Height = 180 }),
        };
        var window = new Window { Width = 1200, Height = 600, Content = row };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        row.Scroller.Offset = new Vector(x, 0);
        Dispatcher.UIThread.RunJobs();

        window.Content = new Border();
        Dispatcher.UIThread.RunJobs();
        window.Content = row;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(x, row.Scroller.Offset.X, 1);
    }

    /// <summary>Tab only finds controls that exist, and the panel reuses rows out of order.</summary>
    [AvaloniaTheory]
    [InlineData(480)] // the window's smallest
    [InlineData(700)]
    [InlineData(800)]
    [InlineData(1000)]
    public async Task TabReachesLibraryCardsBeyondTheScreen(double height)
    {
        var window = await Shown(Library(), height);
        window.GetVisualDescendants().OfType<PosterCard>().Single(c => Id(c) == "m0")
            .GetVisualDescendants().OfType<Button>().First().Focus();

        Assert.Equal(Enumerable.Range(0, 60).Select(n => $"m{n}"), Walk(RawInputModifiers.None));
        Assert.Equal(Enumerable.Range(0, 60).Reverse().Select(n => $"m{n}"), Walk(RawInputModifiers.Shift));

        static string? Id(Control? c) => (c?.DataContext as MediaCardViewModel)?.Item.Id;

        // The 60 cards the focus goes over, from the one it's on; it ends on the last of them.
        List<string> Walk(RawInputModifiers modifiers)
        {
            var focused = new List<string>();
            for (var i = 0; i < 300; i++)
            {
                if (Id(window.FocusManager!.GetFocusedElement() as Control) is { } id && (focused.Count == 0 || focused[^1] != id)) focused.Add(id);
                if (focused.Count == 60) break;
                window.KeyPress(Key.Tab, modifiers, PhysicalKey.Tab, null);
                Dispatcher.UIThread.RunJobs();
            }
            return focused;
        }
    }
}
