using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Details;
using Matinee.App.Features.Home;
using Matinee.App.Features.Search;
using Matinee.App.Features.Shell;
using Matinee.App.Updates;
using Matinee.Core;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Where the focus is when a page opens, and when it is shown again.</summary>
public sealed class PageFocusTests : IDisposable
{
    private readonly NavWindow _nav = new();

    public PageFocusTests()
    {
        _nav.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _nav.Server.Resume = NavWindow.Movies(0, 12);
        _nav.Server.Latest = _ => NavWindow.Movies(0, 16); // the same titles again, in another row
        _nav.Server.LibraryPage = (_, _, start, count) => new(NavWindow.Movies(start, Math.Min(count, 200 - start)), 200);
    }

    public void Dispose() => _nav.Dispose();

    private Button RailEntry(string label) => _nav.Window.GetVisualDescendants().OfType<Button>()
        .First(b => b.Classes.Contains("rail") && (b.DataContext as RailItem)?.Label == label);

    private bool IsInLibraryRow => _nav.Focused?.FindAncestorOfType<CardRow>()?.ItemWidth == 150;

    private async Task FocusInLibraryRowAsync(int index)
    {
        await _nav.StartAsync();
        _nav.Focus("m0"); // Continue Watching
        _nav.Press(Key.Down);
        _nav.Press(Key.Home);
        for (var i = 0; i < index; i++) _nav.Press(Key.Right);
        Assert.True(IsInLibraryRow);
    }

    /// <summary>The Back button stays where it is while the page scrolls under it.</summary>
    [AvaloniaFact]
    public async Task GoingUpAPageNeverPutsTheFocusUnderTheBackButton()
    {
        var details = _nav.Server.Details;
        _nav.Server.Details = id => details(id) with
        {
            Overview = string.Concat(Enumerable.Repeat("A long story about people and places. ", 30)),
            Genres = ["Drama", "Comedy"],
            People = [.. Enumerable.Range(0, 5).Select(i => new Person($"p{i}", $"Person {i}", PersonKind.Actor, null, null))],
        };
        await _nav.StartAsync(720, 480);
        _nav.Focus("m0");
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        var back = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PageBackButton");
        for (var i = 0; i < 10; i++) await PressAndLayOutAsync(Key.Down);
        Assert.IsType<PersonCardViewModel>(_nav.Focused!.DataContext);

        var play = ((DetailsViewModel)_nav.Page).PlayCommand;
        for (var i = 0; i < 10 && (_nav.Focused as Button)?.Command != play; i++)
        {
            await PressAndLayOutAsync(Key.Up);
            Assert.False(InWindow(_nav.Focused!).Intersects(InWindow(back)), $"{_nav.Focused} is under the Back button");
        }
        Assert.Same(play, (_nav.Focused as Button)?.Command);

        async Task PressAndLayOutAsync(Key key)
        {
            _nav.Press(key);
            await _nav.SettleAsync();
        }

        Rect InWindow(Control control) => new(control.TranslatePoint(default, _nav.Window)!.Value, control.Bounds.Size);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)] // something was marked as watched meanwhile, so Home builds its rows anew
    public async Task GoingBackReturnsToTheCardYouLeft(bool reloads)
    {
        await FocusInLibraryRowAsync(7);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        var details = Assert.IsType<DetailsViewModel>(_nav.Page);
        Assert.Same(details.PlayCommand, (_nav.Focused as Button)?.Command);
        if (reloads) await details.UserState.ToggleWatchedCommand.ExecuteAsync(null);

        _nav.Press(Key.Escape);
        await _nav.SettleAsync();

        Assert.IsType<HomeViewModel>(_nav.Page);
        Assert.Equal("m7", _nav.FocusedId);
        Assert.True(IsInLibraryRow);
    }

    [AvaloniaFact]
    public async Task ATitleThatIsGoneGivesItsPlaceToTheNext()
    {
        await _nav.StartAsync();
        _nav.Focus("m3");
        _nav.Press(Key.Right);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        _nav.Server.Resume = [.. NavWindow.Movies(0, 12).Where(m => m.Id != "m4")];
        await ((DetailsViewModel)_nav.Page).UserState.ToggleWatchedCommand.ExecuteAsync(null);

        _nav.Press(Key.Escape);
        await _nav.SettleAsync();

        Assert.Equal("m5", _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task ClosingThePlayerReturnsToTheButtonYouLeft()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        _nav.Press(Key.Tab); // from Play to something else
        var left = _nav.Focused;
        Assert.NotNull(left);

        var player = await _nav.Fixture.PlayAsync();
        await _nav.SettleAsync();
        await player.CloseAsync();
        await _nav.SettleAsync();

        Assert.Null(_nav.Fixture.Root.Player);
        Assert.Same(left, _nav.Focused);
    }

    /// <summary>The place shows as after going back: to someone who closed the player with a key. Volume and pausing say nothing
    /// about that.</summary>
    [AvaloniaTheory]
    [InlineData(false, new[] { Key.Escape }, true)]
    [InlineData(false, new[] { Key.Up, Key.Space }, false)]
    [InlineData(true, new[] { Key.Up, Key.Space }, true)]
    [InlineData(true, new Key[0], false, true)]
    public async Task HowThePlayerWasLeftDecidesWhetherThePlaceShows(bool startedWithKeys, Key[] pressed, bool shows, bool clicked = false)
    {
        await _nav.StartAsync();
        if (startedWithKeys)
        {
            _nav.Focus("m2");
            _nav.Press(Key.Enter);
        }
        else
        {
            _nav.Click(_nav.Card("m2"));
        }
        await _nav.SettleAsync();
        var player = await _nav.Fixture.PlayAsync();
        await _nav.SettleAsync();

        foreach (var key in pressed) _nav.Press(key);
        if (clicked) player.Input.PointerPressed();
        await player.CloseAsync();
        await _nav.SettleAsync();

        Assert.Null(_nav.Fixture.Root.Player);
        Assert.Equal(shows, _nav.Focused is not null);
    }

    /// <summary>The controls' window has the keyboard after a click on it, so a key can be pressed there and let go here, or the
    /// other way round.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKeyHeldWhileThePlayerClosesPressesNothingOnThePage(bool held)
    {
        await _nav.StartAsync();
        _nav.Press(Key.Down);
        var player = await _nav.Fixture.PlayAsync();
        await _nav.SettleAsync();
        if (held)
        {
            player.Input.HandleKey(Key.Enter, KeyModifiers.None);
        }
        else
        {
            _nav.Down(Key.Enter);
            player.Input.HandleKeyUp(Key.Enter);
        }
        await player.CloseAsync();
        await _nav.SettleAsync();

        _nav.Down(Key.Enter);
        await _nav.SettleAsync();

        Assert.Equal(held, _nav.Page is HomeViewModel);
    }

    /// <summary>With the mouse nothing is highlighted, until a key shows where you are. That key does nothing else.</summary>
    [AvaloniaFact]
    public async Task WithTheMouseThePlaceShowsOnlyOnceAKeyIsPressed()
    {
        await _nav.StartAsync();
        Assert.Null(_nav.Focused);
        _nav.Press(Key.Down);
        Assert.Equal("m0", _nav.FocusedId);

        _nav.Click(_nav.Card("m2"));
        await _nav.SettleAsync();
        Assert.IsType<DetailsViewModel>(_nav.Page);
        Assert.Null(_nav.Focused);
        _nav.Click(_nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PageBackButton"));
        await _nav.SettleAsync();
        Assert.Null(_nav.Focused);

        _nav.Press(Key.Right);
        Assert.IsType<HomeViewModel>(_nav.Page);
        Assert.Equal("m2", _nav.FocusedId);
    }

    /// <summary>Keys that don't move the focus say nothing about how someone finds their way: pausing is one of them, and a
    /// highlighted Play would start the video again at the next Space.</summary>
    [AvaloniaFact]
    public async Task WithTheMouseOtherKeysDontBringTheFocusBack()
    {
        await _nav.StartAsync();
        _nav.Click(_nav.Card("m2"));
        await _nav.SettleAsync();
        var play = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Command == ((DetailsViewModel)_nav.Page).PlayCommand);
        play.Focus(NavigationMethod.Pointer); // as a click does
        var player = await _nav.Fixture.PlayAsync();
        await _nav.SettleAsync();
        _nav.Press(Key.Space);
        await player.CloseAsync();
        await _nav.SettleAsync();
        Assert.DoesNotContain(":focus-visible", play.Classes);

        _nav.Click(_nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PageBackButton"));
        await _nav.SettleAsync();
        _nav.Press(Key.VolumeUp);
        await _nav.SettleAsync();
        _nav.Window.InvalidateMeasure();
        await _nav.SettleAsync();
        Assert.Null(_nav.Focused);
    }

    /// <summary>The clicked entry is still there, but the arrows are about the page it opened.</summary>
    [AvaloniaFact]
    public async Task AfterAClickInTheRailTheKeysAreAboutThePage()
    {
        await _nav.StartAsync();
        _nav.Click(RailEntry("Movies"));
        await _nav.SettleAsync();

        _nav.Press(Key.Down);

        Assert.Equal("m0", _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task ANarrowerWindowKeepsTheFocusOnTheSameTitle()
    {
        await _nav.StartAsync();
        _nav.Click(RailEntry("Movies"));
        await _nav.SettleAsync();
        _nav.Press(Key.Down);
        for (var i = 0; i < 6; i++) _nav.Press(Key.Down);
        _nav.Press(Key.Right);
        await _nav.SettleAsync();
        var title = _nav.FocusedId;
        Assert.NotNull(title);

        _nav.Window.Width = 800;
        await _nav.SettleAsync();

        Assert.Equal(title, _nav.FocusedId);
    }

    /// <summary>A page that can't be loaded offers Retry; its other buttons have nothing to act on.</summary>
    [AvaloniaFact]
    public async Task APageThatFailedStartsAtRetry()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Server.Details = _ => throw new HttpRequestException("no route");
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();

        Assert.Same(_nav.Page.RetryCommand, (_nav.Focused as Button)?.Command);
    }

    /// <summary>Held a moment too long, Enter must not go on to press Play on the page it opened.</summary>
    [AvaloniaFact]
    public async Task HoldingEnterOnlyOpensTheTitle()
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        _nav.Down(Key.Enter);
        await _nav.SettleAsync();
        var details = Assert.IsType<DetailsViewModel>(_nav.Page);
        Assert.Same(details.PlayCommand, (_nav.Focused as Button)?.Command);

        _nav.Down(Key.Enter);

        Assert.Null(details.PlayCommand.ExecutionTask);
    }

    /// <summary>The search box takes the focus when the page opens, but not when you come back to a result.</summary>
    [AvaloniaFact]
    public async Task GoingBackToTheSearchReturnsToTheResult()
    {
        await _nav.StartAsync();
        _nav.Server.Search = _ => NavWindow.Movies(20, 5);
        var time = new FakeTimeProvider();
        var search = new SearchViewModel(_nav.Fixture.Shell.Context with { Time = time }, _nav.Fixture.ShellVm);
        _nav.Fixture.ShellVm.Pages.Push(search);
        await _nav.SettleAsync();
        Assert.IsType<TextBox>(_nav.Focused);
        search.Query = "movie";
        time.Advance(SearchViewModel.Debounce);
        await search.SearchSettled();
        await _nav.SettleAsync();
        _nav.Press(Key.Down); // the filters
        _nav.Press(Key.Down);
        _nav.Press(Key.Right);
        Assert.Equal("m21", _nav.FocusedId);

        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.IsType<DetailsViewModel>(_nav.Page);
        _nav.Press(Key.Escape);
        await _nav.SettleAsync();

        Assert.Equal("m21", _nav.FocusedId);
    }

    /// <summary>What closes a menu or a dialog must not go on to leave the page; holding Esc on a page does go back on and on.</summary>
    [AvaloniaTheory]
    [InlineData("menu")]
    [InlineData("dialog")]
    [InlineData("page")]
    public async Task EscHeldGoesBackOnlyIfItBeganThat(string over)
    {
        await _nav.StartAsync();
        _nav.Fixture.ShellVm.Open(NavWindow.Movie(1));
        await _nav.SettleAsync();
        _nav.Press(Key.Down);
        _nav.Press(Key.Escape); // goes back, and is let go
        await _nav.SettleAsync();
        _nav.Fixture.ShellVm.Open(NavWindow.Movie(1));
        await _nav.SettleAsync();
        _nav.Fixture.ShellVm.Open(NavWindow.Movie(2));
        await _nav.SettleAsync();
        var page = _nav.Page;
        if (over == "dialog") _ = _nav.Fixture.Root.ConfirmAsync("Sure?", "", "Yes");
        if (over == "menu")
        {
            var button = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible);
            button.Flyout = new Flyout { Content = new Button { Content = "Choice" } };
            button.Flyout.ShowAt(button);
        }
        await _nav.SettleAsync();

        for (var i = 0; i < 3; i++)
        {
            _nav.Down(Key.Escape);
            await _nav.SettleAsync();
        }

        Assert.Equal(over != "page", _nav.Page == page);
        Assert.Equal(over != "page", _nav.Fixture.ShellVm.Pages.CanGoBack);
        Assert.Null(_nav.Fixture.Root.Dialog);
        _nav.Up(Key.Escape);
        _nav.Press(Key.Escape);
        Assert.NotSame(page, _nav.Page);
    }

    /// <summary>From "Who's watching?" or sign-in, to a new shell or the one that waited under it.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ComingFromAScreenWithoutTheRailOnlyTheKeyboardShowsTheFocus(bool keyboard)
    {
        await _nav.StartAsync();
        _nav.Fixture.Root.ShowLoginOverShell(new(null, null));
        Dispatcher.UIThread.RunJobs();
        _nav.Press(Key.Down);
        if (!keyboard) _nav.Window.MouseDown(new Avalonia.Point(5, 5), MouseButton.Left);
        _nav.Fixture.Root.RestoreShell();
        await _nav.SettleAsync();
        Assert.Equal(keyboard, _nav.FocusedId is not null);
    }

    private string? FocusedName => _nav.Focused is { } c ? c.Name ?? (c as Button)?.Content as string : null;

    private bool HasRing => _nav.Focused!.Classes.Contains(":focus-visible");

    /// <summary>The banner's buttons replace each other, and then all go: each time the focused one is gone.</summary>
    [AvaloniaFact]
    public async Task TheUpdateBannerIsReachedFromThePageAndKeepsTheFocusWhileItLasts()
    {
        await _nav.StartAsync();
        var banner = UpdateBannerViewTests.Banner(BannerState.Available);
        _nav.Fixture.Root.Update = banner;
        await _nav.SettleAsync();
        _nav.Press(Key.Down);
        await _nav.SettleAsync();
        var card = _nav.FocusedId;
        Assert.NotNull(card);

        _nav.Press(Key.Up);
        Assert.Equal("DownloadButton", FocusedName);
        _nav.Press(Key.Right);
        Assert.Equal("LaterButton", FocusedName);
        _nav.Press(Key.Down);
        await _nav.SettleAsync();
        Assert.Equal(card, _nav.FocusedId);

        _nav.Press(Key.Up);
        banner.Preview(BannerState.Downloading);
        await _nav.SettleAsync();
        Assert.Equal(("CancelButton", true), (FocusedName, HasRing));
        banner.Preview(BannerState.Hidden);
        await _nav.SettleAsync();
        Assert.Equal(card, _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task UndoIsReachedFromTheEndOfThePageAndGivesTheFocusBack()
    {
        await _nav.StartAsync();
        _nav.Press(Key.Down);
        await _nav.SettleAsync();
        var undone = 0;
        _nav.Fixture.Root.ShowNotice("Marked as watched.", "Undo", () => undone++);
        await _nav.SettleAsync();

        string? last = null;
        for (var i = 0; i < 40 && FocusedName != "NoticeButton"; i++)
        {
            last = _nav.FocusedId;
            _nav.Press(Key.Down);
            await _nav.SettleAsync();
        }
        Assert.Equal(("NoticeButton", true), (FocusedName, HasRing));
        Assert.NotNull(last);
        _nav.Press(Key.Up);
        await _nav.SettleAsync();
        Assert.Equal(last, _nav.FocusedId);

        _nav.Press(Key.Tab, RawInputModifiers.Shift); // from the page's end back to its start, and round to the last stop
        for (var i = 0; i < 40 && FocusedName != "NoticeButton"; i++) _nav.Press(Key.Tab, RawInputModifiers.Shift);
        Assert.Equal("NoticeButton", FocusedName);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.Equal(1, undone);
        Assert.NotNull(_nav.Focused);
        Assert.NotEqual("NoticeButton", FocusedName);
    }
}
