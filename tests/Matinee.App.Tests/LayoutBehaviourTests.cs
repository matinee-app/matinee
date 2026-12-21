using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Home;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Headless checks of look-and-feel behaviour the user reported.</summary>
[Collection(nameof(StartupTraceTests))] // renders Home, which raises StartupTrace.HomeInteractive
public sealed class LayoutBehaviourTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static Window Show(Control content, double width = 1280, double height = 800)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>The shell in the real window, which handles its shortcuts.</summary>
    private static MainWindow ShowInMainWindow(ShellViewModel shell)
    {
        var root = new Matinee.App.Navigation.RootViewModel(_ => throw new InvalidOperationException("No login here."), () => shell, TimeProvider.System);
        root.ShowShell();
        var window = new MainWindow { DataContext = root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static MediaItem Movie(int i) => new($"m{i}", $"Movie {i}", MediaItemKind.Movie, null, null, null, null, null, null, false);

    private static MediaItem Episode(int n) =>
        new($"e{n}", $"Episode {n}", MediaItemKind.Episode, "s", "Show", 1, n, TimeSpan.FromMinutes(24), null, false);

    [AvaloniaFact]
    public void HoveringACardHighlightsItsArtwork()
    {
        var shell = new ShellViewModel(_f.Context);
        var card = new PosterCard { DataContext = new MediaCardViewModel(Movie(1), CardShape.Poster, shell) };
        Show(card);
        var button = card.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("card"));
        var art = card.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("card"));
        var restBrush = art.BorderBrush;

        ((IPseudoClasses)button.Classes).Set(":pointerover", true);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(((ISolidColorBrush)Application.Current!.FindResource("AccentBrush")!).Color, ((ISolidColorBrush)art.BorderBrush!).Color);
        Assert.NotEqual(restBrush, art.BorderBrush);
        Assert.Equal(new Thickness(0, 0, 0, 3), art.BorderThickness); // a bar along the bottom edge only
    }

    [AvaloniaFact]
    public async Task HomeRowScrollBarsStayBelowCardTitles()
    {
        _f.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _f.Server.Latest = _ => Enumerable.Range(0, 16).Select(Movie).ToList(); // wider than the window
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        await home.OnNavigatedToAsync(CancellationToken.None);
        var view = new HomeView { DataContext = home };
        Show(view);

        var bar = view.GetVisualDescendants().OfType<ScrollBar>().First(b => b.Orientation == Orientation.Horizontal);
        var barTop = bar.TranslatePoint(new Point(0, 0), view)!.Value.Y;
        var titles = view.GetVisualDescendants().OfType<PosterCard>().First().GetVisualDescendants().OfType<TextBlock>().ToList();
        var titleBottom = titles.Max(t => t.TranslatePoint(new Point(0, t.Bounds.Height), view)!.Value.Y);

        Assert.True(barTop >= titleBottom + 4, $"scroll bar top {barTop} is less than 4 px below title bottom {titleBottom}");
    }

    [AvaloniaFact]
    public async Task HomeRowScrollBarsDoNotThickenOnHover()
    {
        _f.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _f.Server.Latest = _ => Enumerable.Range(0, 16).Select(Movie).ToList();
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        await home.OnNavigatedToAsync(CancellationToken.None);
        var view = new HomeView { DataContext = home };
        Show(view);
        var bar = view.GetVisualDescendants().OfType<ScrollBar>().First(b => b.Orientation == Orientation.Horizontal);
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();
        var before = (bar.Bounds.Height, thumb.Bounds.Height);

        ((IPseudoClasses)bar.Classes).Set(":pointerover", true);
        bar.SetValue(ScrollBar.AllowAutoHideProperty, false); // what Fluent's expanded state reacts to as well
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, (bar.Bounds.Height, thumb.Bounds.Height));
        Assert.InRange(thumb.Bounds.Height, 1, 6);
    }

    [AvaloniaFact]
    public async Task PageScrollBarsAreThinAndDoNotThicken()
    {
        _f.Server.Episodes = _ => Enumerable.Range(1, 120).Select(Episode).ToList();
        var shell = new ShellViewModel(_f.Context);
        var season = new SeasonViewModel(
            new MediaItem("season-1", "Season 1", MediaItemKind.Season, "s", "Show", 1, null, null, null, false),
            _f.Context, shell, ct => _f.Server.GetEpisodesAsync("s", ct));
        await season.OnNavigatedToAsync(CancellationToken.None);
        var view = new SeasonView { DataContext = season };
        Show(view);
        var bar = view.GetVisualDescendants().OfType<ScrollBar>().First(b => b.Orientation == Orientation.Vertical && b.IsVisible);
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();
        var before = (bar.Bounds.Width, thumb.Bounds.Width);

        ((IPseudoClasses)bar.Classes).Set(":pointerover", true);
        bar.SetValue(ScrollBar.AllowAutoHideProperty, false);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, (bar.Bounds.Width, thumb.Bounds.Width));
        Assert.InRange(thumb.Bounds.Width, 1, 6);
        Assert.True(thumb.Bounds.Height > 10); // a real thumb, not collapsed
    }

    [AvaloniaFact]
    public async Task VerticalScrollBarThumbFollowsScrollDirection()
    {
        _f.Server.Episodes = _ => Enumerable.Range(1, 120).Select(Episode).ToList();
        var shell = new ShellViewModel(_f.Context);
        var season = new SeasonViewModel(
            new MediaItem("season-1", "Season 1", MediaItemKind.Season, "s", "Show", 1, null, null, null, false),
            _f.Context, shell, ct => _f.Server.GetEpisodesAsync("s", ct));
        await season.OnNavigatedToAsync(CancellationToken.None);
        var view = new SeasonView { DataContext = season };
        Show(view);
        var scroller = view.GetVisualDescendants().OfType<ScrollViewer>().First();
        var bar = view.GetVisualDescendants().OfType<ScrollBar>().First(b => b.Orientation == Orientation.Vertical && b.IsVisible);
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();

        Assert.True(thumb.Bounds.Y < bar.Bounds.Height / 2); // at the top: thumb at the top

        scroller.Offset = new Vector(0, scroller.Extent.Height - scroller.Viewport.Height);
        Dispatcher.UIThread.RunJobs();

        Assert.True(thumb.Bounds.Y > bar.Bounds.Height / 2); // scrolled to the end: thumb at the bottom
    }

    [AvaloniaFact]
    public async Task GoingBackToASeasonKeepsItsScrollPosition()
    {
        _f.Server.Episodes = _ => Enumerable.Range(1, 120).Select(Episode).ToList();
        _f.Server.Details = id => new MediaItemDetails(Episode(1), null, null, [], null, null);
        var shell = new ShellViewModel(_f.Context);
        var season = new SeasonViewModel(
            new MediaItem("season-1", "Season 1", MediaItemKind.Season, "s", "Show", 1, null, null, null, false),
            _f.Context, shell, ct => _f.Server.GetEpisodesAsync("s", ct));
        var host = new ContentControl();
        host.Bind(ContentControl.ContentProperty, new Avalonia.Data.Binding(nameof(Navigator.Current)) { Source = shell.Pages });
        Show(host);
        shell.Pages.Push(season);
        await season.CurrentLoad!;
        Dispatcher.UIThread.RunJobs();

        var scroller = host.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.Offset = new Vector(0, 3000);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3000, scroller.Offset.Y, 1);

        season.Episodes[40].OpenCommand.Execute(null); // opens the episode's details
        Dispatcher.UIThread.RunJobs();
        shell.TryGoBack();
        Dispatcher.UIThread.RunJobs();

        var after = host.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.Equal(3000, after.Offset.Y, 1);
    }

    [AvaloniaFact]
    public void WatchedTickFitsInsideItsBadge()
    {
        var shell = new ShellViewModel(_f.Context);
        var watched = Movie(1) with { Played = true };
        foreach (Control card in new Control[]
                 {
                     new PosterCard { DataContext = new MediaCardViewModel(watched, CardShape.Poster, shell) },
                     new LandscapeCard { DataContext = new MediaCardViewModel(watched, CardShape.Landscape, shell) },
                 })
        {
            Show(card);
            var badge = card.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("watched"));
            var tick = badge.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();

            // Drawn in the badge's own coordinates: no stretching, and the stroke stays inside the circle.
            Assert.Equal(Stretch.None, tick.Stretch);
            var ink = tick.Data!.Bounds.Inflate(tick.StrokeThickness / 2);
            var radius = badge.Bounds.Width / 2;
            foreach (var corner in new[] { ink.TopLeft, ink.TopRight, ink.BottomLeft, ink.BottomRight })
                Assert.True(Point.Distance(corner, new Point(radius, radius)) <= radius, $"{corner} is outside the badge");
        }
    }

    [AvaloniaFact]
    public async Task LoadingPageShowsTheProgressLine()
    {
        var release = new TaskCompletionSource();
        _f.Server.BeforeCall = (member, _) => member == nameof(IMediaServer.GetNextUpAsync) ? release.Task : Task.CompletedTask;
        var shell = new ShellViewModel(_f.Context);
        var window = Show(new ShellView { DataContext = shell });
        _ = shell.StartAsync();
        Dispatcher.UIThread.RunJobs();
        var line = window.GetVisualDescendants().OfType<ProgressBar>().First(p => p.Name == "PageLoading");

        Assert.True(line.IsVisible);

        release.SetResult();
        await shell.Pages.Current!.CurrentLoad!;
        Dispatcher.UIThread.RunJobs();
        Assert.False(line.IsVisible);
    }

    [AvaloniaFact]
    public async Task CtrlFOnSearchRefocusesTheBox()
    {
        var shell = new ShellViewModel(_f.Context);
        var window = ShowInMainWindow(shell);
        await shell.StartAsync();
        shell.SelectCommand.Execute(shell.Search);
        Dispatcher.UIThread.RunJobs();
        var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "QueryBox");
        box.Text = "blade";
        window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("rail")).Focus();
        Assert.False(box.IsFocused);

        window.KeyPress(Avalonia.Input.Key.F, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.F, "f");
        Dispatcher.UIThread.RunJobs();

        Assert.True(box.IsFocused);
        Assert.Equal((0, 5), (Math.Min(box.SelectionStart, box.SelectionEnd), Math.Max(box.SelectionStart, box.SelectionEnd)));
    }

    [AvaloniaFact]
    public async Task CtrlLOnSearchFocusesTheBoxWithTextSelected()
    {
        var shell = new ShellViewModel(_f.Context);
        var window = ShowInMainWindow(shell);
        await shell.StartAsync();
        shell.SelectCommand.Execute(shell.Search);
        Dispatcher.UIThread.RunJobs();
        var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "QueryBox");
        box.Text = "blade";
        window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("rail")).Focus();
        Assert.False(box.IsFocused);

        window.KeyPress(Avalonia.Input.Key.L, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.L, "l");
        Dispatcher.UIThread.RunJobs();

        Assert.True(box.IsFocused);
        Assert.Equal((0, 5), (Math.Min(box.SelectionStart, box.SelectionEnd), Math.Max(box.SelectionStart, box.SelectionEnd)));
        Assert.Same(shell.Search, shell.Selected);
    }

    [AvaloniaFact]
    public async Task CtrlLElsewhereDoesNothing()
    {
        var shell = new ShellViewModel(_f.Context);
        var window = Show(new ShellView { DataContext = shell });
        await shell.StartAsync();
        var home = shell.Pages.Current;

        window.KeyPress(Avalonia.Input.Key.L, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.L, "l");
        Dispatcher.UIThread.RunJobs();

        Assert.Same(home, shell.Pages.Current);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "QueryBox");
    }

    [AvaloniaFact]
    public async Task ScalingChangeReloadsPostersAtTheNewSize()
    {
        var http = new Matinee.Jellyfin.Tests.StubHttpHandler();
        for (var i = 0; i < 4; i++) http.Enqueue(System.Net.HttpStatusCode.NotFound);
        var loader = new Matinee.App.Images.ImageLoader(() => new Matinee.App.Images.ImageSource(_f.Server, "k1"),
            new Matinee.App.Images.DiskImageCache(Path.Combine(_f.DataDirectory, "images"), new HttpClient(http)),
            new Matinee.App.Images.DisplayTrackedCache<string, Avalonia.Media.Imaging.Bitmap>(1 << 20, _ => 1));
        var previous = Matinee.App.Images.RemoteImage.Loader;
        Matinee.App.Images.RemoteImage.Loader = loader;
        try
        {
            var image = new Image();
            Matinee.App.Images.RemoteImage.SetDecodeWidth(image, 150);
            Matinee.App.Images.RemoteImage.SetSource(image, new ImageRef("m1", ImageKind.Primary, "t"));
            var window = Show(image, 400, 400);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return http.Requests.Count >= 1; }, "the first request");
            Assert.Contains("maxWidth=160", http.Requests[0].Query);

            window.SetRenderScaling(1.5);
            await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return http.Requests.Count >= 2; }, "the request at the new size");

            Assert.Contains(http.Requests, r => r.Query.Contains("maxWidth=240"));
        }
        finally
        {
            Matinee.App.Images.RemoteImage.Loader = previous;
        }
    }

    [AvaloniaFact]
    public void ToolbarIconsDrawInPlainButtons()
    {
        // Play all, Shuffle and Filter are plain Buttons; their icons took their stroke from a ToggleButton ancestor
        // and drew nothing.
        var icon = new Avalonia.Controls.Shapes.Path { Classes = { "toolbar" }, Data = (Geometry)Application.Current!.FindResource("IconShuffle")! };
        var button = new Button { Classes = { "quiet" }, Content = icon };
        Show(button, 200, 100);

        Assert.NotNull(icon.Stroke);
        Assert.Equal(button.Foreground, icon.Stroke);
    }

    private async Task<SettingsView> ShowSettings(double width)
    {
        // With an update service, so the About card's update rows are laid out too.
        var page = new SettingsViewModel(_f.Context with { Updates = SettingsViewModelTests.UpdatesOver("0.6.0", online: false) });
        await page.OnNavigatedToAsync(CancellationToken.None);
        var view = new SettingsView { DataContext = page };
        Show(view, width, 3000);
        return view;
    }

    /// <summary>The setting rows of every category's page, each page shown in turn (a hidden page isn't laid out).</summary>
    private static IEnumerable<Grid> EverySettingRow(SettingsView view)
    {
        var page = (SettingsViewModel)view.DataContext!;
        foreach (var category in Enum.GetValues<SettingsCategory>())
        {
            page.Category = category;
            Dispatcher.UIThread.RunJobs();
            var rows = view.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("settingRow") && g.IsEffectivelyVisible).ToList();
            if (category is not (SettingsCategory.Accounts or SettingsCategory.Home)) Assert.NotEmpty(rows); // lists, not setting rows
            foreach (var row in rows) yield return row;
        }
    }

    /// <summary>The right edge of what the user sees of a row's control, in the row's coordinates.</summary>
    private static double VisibleRight(Grid row, Control control)
    {
        // A ToggleSwitch keeps an empty strip for its (unused) on/off text to the right of the switch itself.
        var seen = control is ToggleSwitch
            ? control.GetVisualDescendants().OfType<Border>().First(b => b.Name == "OuterBorder")
            : control is StackPanel panel ? panel.Children[^1] : control;
        return seen.TranslatePoint(new Point(seen.Bounds.Width, 0), row)!.Value.X;
    }

    [AvaloniaTheory]
    [InlineData(1100)]
    [InlineData(640)]
    public async Task SettingsControlsLineUpOnTheRight(double width)
    {
        var view = await ShowSettings(width);
        foreach (var row in EverySettingRow(view))
        {
            var control = row.Children.OfType<Control>().Single(c => Grid.GetColumn(c) == 1);
            Assert.Equal(row.Bounds.Width, VisibleRight(row, control), 0.5);
            // A value beside a slider sits flush right, like the end of a dropdown.
            if (control is StackPanel { Children: [.., TextBlock value] }) Assert.Equal(TextAlignment.Right, value.TextAlignment);
        }

        // In the subtitle style card, sliders start where the dropdowns start.
        ((SettingsViewModel)view.DataContext!).Category = SettingsCategory.AudioAndSubtitles;
        Dispatcher.UIThread.RunJobs();
        var style = view.FindControl<Border>("SubtitleStyleCard")!;
        var lefts = style.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("settingRow") && g.IsEffectivelyVisible)
            .Select(r => (Row: r, Control: r.Children.OfType<Control>().Single(c => Grid.GetColumn(c) == 1)))
            .Where(x => x.Control is ComboBox or StackPanel)
            .Select(x => x.Control.TranslatePoint(default, x.Row)!.Value.X)
            .Distinct().ToList();
        Assert.Single(lefts);
    }

    [AvaloniaTheory]
    [InlineData(1100)]
    [InlineData(640)]
    public async Task SettingsCaptionsStayLeftAndClearOfTheirControl(double width)
    {
        var view = await ShowSettings(width);
        foreach (var row in EverySettingRow(view))
        {
            var label = row.Children.OfType<Control>().Single(c => Grid.GetColumn(c) == 0);
            var control = row.Children.OfType<Control>().Single(c => Grid.GetColumn(c) == 1);
            var controlLeft = control.TranslatePoint(default, row)!.Value.X;
            foreach (var text in label.GetSelfAndVisualDescendants().OfType<TextBlock>().Where(t => t.IsVisible))
            {
                var at = text.TranslatePoint(default, row)!.Value.X;
                Assert.Equal(0, at, 0.5); // left-aligned under the label
                // The text fits its box (no run past it into the control), with a gap before the control.
                Assert.True(text.TextLayout.Width <= text.Bounds.Width + 0.5,
                    $"'{text.Text}' is {text.TextLayout.Width:0} wide in a {text.Bounds.Width:0} box");
                Assert.True(at + text.TextLayout.Width <= controlLeft - 16,
                    $"'{text.Text}' comes within 16px of its control");
            }
        }
    }
}
