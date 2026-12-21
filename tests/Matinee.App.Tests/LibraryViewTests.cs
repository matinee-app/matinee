using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class LibraryViewTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static MediaItem Item(int i) => new($"m{i}", $"Movie {i}", MediaItemKind.Movie, null, null, null, null, null, null, false);

    [Fact]
    public async Task WidthReportedBeforeLoadIsUsedAfterLoad()
    {
        // The view reports its size as soon as it appears, before the first page has arrived (real app order).
        _f.Server.LibraryPage = (_, _, start, count) =>
            new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        var vm = new LibraryViewModel(new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));

        vm.OnViewportWidthChanged(1840); // maximized 1920 px window minus rail and margins: 11 columns
        await vm.OnNavigatedToAsync(CancellationToken.None);

        Assert.Equal(11, vm.Rows[0].Row.Count);
        Assert.Equal(91, vm.Rows.Count);
    }

    [Fact]
    public async Task FailedPageRefillsVisibleSlotsAfterRetryDelay()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var failSecondPage = true;
        _f.Server.LibraryPage = (_, _, start, count) =>
        {
            if (start == 100 && failSecondPage) throw new HttpRequestException("blip");
            return new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        };
        var vm = new LibraryViewModel(new MediaLibrary("lib", "Movies", LibraryKind.Movies), _f.Context with { Time = time }, new ShellViewModel(_f.Context));
        await vm.OnNavigatedToAsync(CancellationToken.None);
        var failed = new TaskCompletionSource();
        vm.Items.PageFailed += (_, _) => failed.TrySetResult();

        var row = vm.Rows.First(r => r.Row.Start <= 100 && 100 < r.Row.Start + r.Row.Count);
        var slot = row.Slots.First(s => s.Index >= 100); // realizing the row asks for page 1, which fails
        await failed.Task;
        Assert.Null(slot.Card);

        failSecondPage = false;
        var loaded = new TaskCompletionSource();
        vm.Items.RangeLoaded += (_, _) => loaded.TrySetResult();
        time.Advance(TimeSpan.FromSeconds(2));
        await loaded.Task.WaitAsync(Wait.DefaultTimeout);

        Assert.NotNull(slot.Card);
    }

    [Fact]
    public async Task AuthExpiredOnPageFetchGoesToLogin()
    {
        _f.Server.LibraryPage = (_, _, start, count) => start == 100
            ? throw new Jellyfin.AuthExpiredException()
            : new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        var vm = new LibraryViewModel(new MediaLibrary("lib", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        await vm.OnNavigatedToAsync(CancellationToken.None);
        var failed = new TaskCompletionSource();
        vm.Items.PageFailed += (_, _) => failed.TrySetResult();

        _ = vm.Rows.First(r => r.Row.Start <= 100 && 100 < r.Row.Start + r.Row.Count).Slots;
        await failed.Task;

        Assert.Equal(1, _f.Root.LoginShown);
    }

    [Fact]
    public async Task AuthExpiredOnALetterJumpGoesToLogin()
    {
        _f.Server.LibraryPage = (_, query, start, count) => query.NameLessThan is not null
            ? throw new Jellyfin.AuthExpiredException()
            : new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        var vm = new LibraryViewModel(new MediaLibrary("lib", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        await vm.OnNavigatedToAsync(CancellationToken.None);
        var jumps = 0;
        vm.ScrollToIndex += _ => jumps++;

        await vm.JumpToCommand.ExecuteAsync("M");

        Assert.Equal(1, _f.Root.LoginShown);
        Assert.Equal(0, jumps);
    }

    [AvaloniaFact]
    public async Task GridRealizesOnlyVisibleRows()
    {
        _f.Server.LibraryPage = (_, _, start, count) =>
            new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        var vm = new LibraryViewModel(new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        await vm.OnNavigatedToAsync(CancellationToken.None);

        var view = new LibraryView { DataContext = vm };
        var window = new Window { Width = 1280, Height = 800, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1000, vm.Items.Count);
        Assert.True(vm.Rows.Count > 100);
        var realized = view.GetVisualDescendants().OfType<GridRowView>().ToList();
        Assert.InRange(realized.Count, 1, 11);

        view.GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
        Dispatcher.UIThread.RunJobs();

        var last = vm.Rows[^1];
        Assert.Contains(view.GetVisualDescendants().OfType<GridRowView>(), r => r.DataContext == last);
        Assert.InRange(view.GetVisualDescendants().OfType<GridRowView>().Count(), 1, 11);
    }

    [Fact]
    public void LibraryViewHasNoReflectionBindings()
    {
        // From this source file, not the build output: an --artifacts-path build lives outside the repo.
        var dir = new DirectoryInfo(Path.GetDirectoryName(SourcePath())!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Matinee.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);

        var xaml = File.ReadAllText(Path.Combine(dir.FullName, "src", "Matinee.App", "Features", "Library", "LibraryView.axaml"));
        Assert.DoesNotContain("ReflectionBinding", xaml);
    }

    [AvaloniaFact]
    public async Task SortDropdownShowsAndSetsTheSort()
    {
        _f.Server.LibraryPage = (_, _, start, count) =>
            new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 3 - start)).Select(Item).ToList(), 3);
        var vm = new LibraryViewModel(new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        vm.Sort = LibrarySort.Rating;
        await vm.CurrentLoad!;
        var window = new Window { Content = new LibraryView { DataContext = vm }, Width = 1200, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var combo = window.GetVisualDescendants().OfType<ComboBox>().Single();
        Assert.Equal(LibrarySort.Rating, Assert.IsType<SortOption>(combo.SelectedItem).Sort);

        combo.SelectedItem = LibraryViewModel.SortOptions.Single(o => o.Sort == LibrarySort.Runtime);
        Assert.Equal(LibrarySort.Runtime, vm.Sort);
        window.Close();
    }

    [AvaloniaFact]
    public async Task RefreshKeepsTheGridScrolledWhereItWas()
    {
        _f.Server.LibraryPage = (_, _, start, count) =>
            new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        var vm = new LibraryViewModel(new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        var view = new LibraryView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        await vm.OnNavigatedToAsync(CancellationToken.None);
        Dispatcher.UIThread.RunJobs();
        var scroller = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroller");
        scroller.Offset = new Avalonia.Vector(0, 3000);
        Dispatcher.UIThread.RunJobs();

        var hold = new TaskCompletionSource();
        _f.Server.BeforeCall = (_, _) => hold.Task;
        var reload = vm.RetryCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs(); // laid out while the grid is empty, as with a real server
        hold.SetResult();
        await reload;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3000, scroller.Offset.Y, 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task JumpBarScrollsTheLettersRowToTheTop()
    {
        _f.Server.LibraryPage = (_, query, start, count) => query.NameLessThan == "m"
            ? new PagedResult<MediaItem>([Item(0)], 500)
            : new PagedResult<MediaItem>(Enumerable.Range(start, Math.Min(count, 1000 - start)).Select(Item).ToList(), 1000);
        var vm = new LibraryViewModel(new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        var view = new LibraryView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 800 };
        window.Show();
        await vm.OnNavigatedToAsync(CancellationToken.None);
        Dispatcher.UIThread.RunJobs();

        var letters = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("jump")).ToList();
        Assert.Equal(27, letters.Count);
        Assert.True(letters[0].IsEffectivelyVisible);
        var m = letters.Single(b => (string?)b.Content == "M");
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)m.Command!).ExecuteAsync(m.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        var row = vm.Rows.ToList().FindIndex(r => r.Row.Start <= 500 && 500 < r.Row.Start + r.Row.Count);
        var scroller = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "Scroller");
        var top = view.GetVisualDescendants().OfType<GridRowView>().MinBy(r => Math.Abs(r.TranslatePoint(default, scroller)!.Value.Y))!;
        Assert.Equal(vm.Rows[row], top.DataContext);
        window.Close();
    }

    private static string SourcePath([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    [AvaloniaFact]
    public async Task FilterIconSitsCentredOnItsLabel()
    {
        _f.Server.LibraryPage = (_, _, _, _) => new PagedResult<MediaItem>([], 0);
        var vm = new LibraryViewModel(new MediaLibrary("lib-movies", "Movies", LibraryKind.Movies), _f.Context, new ShellViewModel(_f.Context));
        if (vm.CurrentLoad is { } load) await load;
        var window = new Window { Content = new LibraryView { DataContext = vm }, Width = 1200, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "FilterButton");
        var icon = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        var label = button.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Filter");
        // Where the lines are actually drawn, not the Path's box (a stretched Path pins its geometry top-left).
        var drawn = icon.RenderedGeometry!.Bounds;
        var iconMiddle = icon.TranslatePoint(new Point(0, drawn.Center.Y), button)!.Value.Y;
        var labelMiddle = label.TranslatePoint(new Point(0, label.Bounds.Height / 2), button)!.Value.Y;

        Assert.Equal(labelMiddle, iconMiddle, 1.0);
        Assert.True(drawn.Width <= 15, $"the icon draws {drawn.Width:0} wide");
        window.Close();
    }
}
