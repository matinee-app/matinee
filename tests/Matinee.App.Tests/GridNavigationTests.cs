using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Library;
using Matinee.App.Focusing;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Moving over long grids with the keyboard. Only the lines on screen exist, and a title may still be
/// loading.</summary>
public sealed class GridNavigationTests : IDisposable
{
    private const int Titles = 600;
    private readonly NavWindow _nav = new();

    public GridNavigationTests()
    {
        _nav.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _nav.Server.LibraryPage = (_, query, start, count) => query.NameLessThan is null
            ? new(NavWindow.Movies(start, Math.Min(count, Titles - start)), Titles)
            : new([], 300); // A–Z: half the titles sort before any letter
        _nav.Server.Episodes = _ => [.. Enumerable.Range(0, 200).Select(n =>
            new MediaItem($"m{n}", $"Episode {n}", MediaItemKind.Episode, "s", "Show", 1, n + 1, TimeSpan.FromMinutes(24), null, false))];
    }

    public void Dispose() => _nav.Dispose();

    private async Task OpenLibraryAsync(double height = 800)
    {
        await _nav.StartAsync(height: height);
        _nav.Fixture.ShellVm.SelectCommand.Execute(_nav.Fixture.ShellVm.Libraries[0]);
        await _nav.SettleAsync();
    }

    private int Columns => ((LibraryViewModel)_nav.Page).Rows[0].Row.Count;

    [AvaloniaTheory]
    [InlineData(480)] // the window's smallest
    [InlineData(800)]
    public async Task DownAndUpReachEveryLineOfALibrary(double height)
    {
        await OpenLibraryAsync(height);
        var columns = Columns;
        await DownAndUp(columns, lines: Titles / columns);
    }

    [AvaloniaTheory]
    [InlineData(480)]
    [InlineData(800)]
    public async Task DownAndUpReachEveryLineOfASeason(double height)
    {
        await _nav.StartAsync(height: height);
        _nav.Fixture.ShellVm.Open(new MediaItem("season-1", "Season 1", MediaItemKind.Season, "s", "Show", 1, null, null, null, false));
        await _nav.SettleAsync();
        _nav.Focus("m1");
        _nav.Press(Key.Down);
        var columns = int.Parse(_nav.FocusedId![1..], System.Globalization.CultureInfo.InvariantCulture) - 1;
        await DownAndUp(columns, lines: 200 / columns);
    }

    private async Task DownAndUp(int columns, int lines)
    {
        _nav.Focus("m1");
        for (var line = 1; line < lines; line++)
        {
            _nav.Press(Key.Down);
            if (line % 5 == 0) await _nav.SettleAsync(); // sometimes laid out in between, sometimes not
            Assert.Equal($"m{line * columns + 1}", _nav.FocusedId);
        }
        for (var line = lines - 2; line >= 0; line--)
        {
            _nav.Press(Key.Up);
            Assert.Equal($"m{line * columns + 1}", _nav.FocusedId);
        }
    }

    /// <summary>Faster than the server: the focus used to jump to the sort box above the grid.</summary>
    [AvaloniaFact]
    public async Task DownPastWhatHasLoadedLandsOnTheTitleOnceItIsThere()
    {
        await OpenLibraryAsync();
        var columns = Columns;
        _nav.Focus("m1");
        var server = new TaskCompletionSource();
        _nav.Server.BeforeCall = (_, _) => server.Task;

        for (var i = 0; i < 70; i++) _nav.Press(Key.Down);
        await _nav.SettleAsync();
        Assert.NotEqual($"m{70 * columns + 1}", _nav.FocusedId);
        server.SetResult();

        await _nav.UntilFocusedAsync($"m{70 * columns + 1}");
    }

    [AvaloniaFact]
    public async Task TabPassesTheGridInOnePressAndALetterLeadsBackIntoIt()
    {
        await OpenLibraryAsync();
        _nav.Focus("m1");

        _nav.Press(Key.Tab);
        Assert.Equal("#", (_nav.Focused as Button)?.Content);
        _nav.Press(Key.Down);
        var server = new TaskCompletionSource(); // the letter's button is off, and without focus, until the server answers
        _nav.Server.BeforeCall = (_, _) => server.Task;
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        server.SetResult();

        await _nav.UntilFocusedAsync("m300");
    }

    private ItemsControl Rows => _nav.Window.GetVisualDescendants().OfType<ItemsControl>()
        .First(c => c.Name == "RowsList" && c.IsEffectivelyVisible);

    private ScrollViewer Scroller => _nav.Window.GetVisualDescendants().OfType<ScrollViewer>()
        .First(s => s.Name == "Scroller" && s.IsEffectivelyVisible);

    /// <summary>The focused card is gone once it is scrolled away, and must not pull the page back to it.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)] // the focus is still on its way to a title that is loading
    public async Task TheWheelScrollsAwayFromTheFocusAndAnArrowGoesOnFromWhatIsOnScreen(bool loading)
    {
        await OpenLibraryAsync();
        _nav.Focus("m1");
        var server = new TaskCompletionSource();
        if (loading) _nav.Server.BeforeCall = (_, _) => server.Task;
        for (var i = 0; i < (loading ? 60 : 1); i++) _nav.Press(Key.Down);
        await _nav.SettleAsync();
        var from = Scroller.Offset.Y;

        await _nav.WheelAsync(20, loading ? 1 : -1);
        var to = Scroller.Offset.Y;
        Assert.True(Math.Abs(to - from) > 2000, $"from {from} to {to}");

        server.SetResult();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return NavGroup.GetItems(Rows)!.InView.Any(); }, "titles on screen");
        _nav.Press(Key.Down);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return _nav.FocusedId is not null; }, "focus on a card");
        Assert.InRange(Scroller.Offset.Y, to - 300, to + 300);
    }

    [AvaloniaFact]
    public async Task DownFromTheToolbarGoesIntoAScrolledGrid()
    {
        await OpenLibraryAsync();
        _nav.Focus("m1");
        for (var i = 0; i < 20; i++) _nav.Press(Key.Down);
        await _nav.SettleAsync();
        var left = _nav.FocusedId;
        Assert.NotNull(left);
        _nav.Press(Key.Tab, RawInputModifiers.Shift);
        Assert.Null(_nav.FocusedId);

        _nav.Press(Key.Down);
        await _nav.SettleAsync();

        Assert.Equal(left, _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task AfterAnotherOrderDownStartsAtTheFirstTitle()
    {
        await OpenLibraryAsync();
        _nav.Focus("m1");
        for (var i = 0; i < 20; i++) _nav.Press(Key.Down);
        await _nav.SettleAsync();
        var sort = _nav.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        sort.Focus(NavigationMethod.Directional);

        var server = new TaskCompletionSource();
        _nav.Server.BeforeCall = (_, _) => server.Task;
        sort.SelectedItem = sort.Items[2];
        Dispatcher.UIThread.RunJobs();
        server.SetResult();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Scroller.Offset.Y == 0 && ((LibraryViewModel)_nav.Page).Rows.Count > 0; }, "the new order");
        _nav.Press(Key.Down);

        await _nav.UntilFocusedAsync("m0");
    }

    /// <summary>The key that opened a menu is released in the menu, and must not count as held.</summary>
    [AvaloniaFact]
    public async Task EnterOpensTheFilterAgainAfterItWasClosed()
    {
        _nav.Server.FilterOptions = _ => new(["Drama"], [], []);
        await OpenLibraryAsync();
        var filter = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "FilterButton");
        filter.Focus(NavigationMethod.Directional);

        for (var i = 0; i < 2; i++)
        {
            _nav.Down(Key.Enter);
            await _nav.SettleAsync();
            Assert.True(filter.Flyout!.IsOpen);
            _nav.Up(Key.Enter);
            _nav.Press(Key.Escape);
            await _nav.SettleAsync();
            Assert.Same(filter, _nav.Focused);
        }
    }

    /// <summary>The arrows only pass over a closed dropdown: they used to change the order.</summary>
    [AvaloniaFact]
    public async Task DownLeavesTheSortBoxAsItIs()
    {
        await OpenLibraryAsync();
        var sort = _nav.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        var chosen = sort.SelectedItem;
        sort.Focus(NavigationMethod.Directional);

        _nav.Press(Key.Down);

        Assert.Same(chosen, sort.SelectedItem);
        Assert.NotNull(_nav.FocusedId);
    }
}
