using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Focusing;
using Matinee.App.Features.Search;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class SearchViewTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly FakeTimeProvider _time = new();
    private ShellViewModel _shell = null!;
    private SearchViewModel _vm = null!;
    private Window _window = null!;

    public void Dispose() => _f.Dispose();

    /// <summary>The page in a window, with two movies, a show and a person found for <paramref name="query"/>
    /// (none when it's empty).</summary>
    private async Task Show(string query = "dune")
    {
        _f.Server.Search = _ =>
        [
            ShellFixture.Item("movie-1"), ShellFixture.Item("movie-2"), ShellFixture.Item("show-1", MediaItemKind.Series),
        ];
        _f.Server.SearchPeople = _ => [new Person("p-1", "Dune Person", PersonKind.Actor, null, null)];
        _shell = new ShellViewModel(_f.Context);
        _vm = new SearchViewModel(_f.Context with { Time = _time }, _shell);
        var view = new SearchView { DataContext = _vm };
        _window = new Window { Width = 1280, Height = 800, Content = view };
        var navigator = new FocusNavigator(view); // as the shell does
        _window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            e.Handled = NavKeys.ActionOf(e.Key, e.KeyModifiers) is { } action && navigator.Handle(action, isRepeat: false), RoutingStrategies.Tunnel);
        _window.Show();
        Dispatcher.UIThread.RunJobs();
        if (query.Length > 0)
        {
            Box.Text = query;
            _time.Advance(SearchViewModel.Debounce);
            await _vm.SearchSettled();
        }
        Dispatcher.UIThread.RunJobs();
    }

    private TextBox Box => _window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "QueryBox");
    private List<ToggleButton> Chips => [.. _window.GetVisualDescendants().OfType<ToggleButton>().Where(b => b.Classes.Contains("chip"))];
    private List<Button> Cards => [.. _window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("card") && b.IsEffectivelyVisible)];
    private List<Button> Recents => [.. _window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("recent"))];
    private Button Card(string id) => Cards.Single(b => b.DataContext is Features.Cards.MediaCardViewModel c && c.Item.Id == id);
    private Button PersonCard => Cards.Single(b => b.DataContext is Features.Cards.PersonCardViewModel);
    private IInputElement? Focused => _window.FocusManager?.GetFocusedElement();

    private void Press(PhysicalKey physical)
    {
        _window.KeyPressQwerty(physical, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static KeyEventArgs Raise(Control source, Key key)
    {
        var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = source };
        source.RaiseEvent(e);
        return e;
    }

    private static void Focus(Control control)
    {
        control.Focus(NavigationMethod.Directional);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task DownFromBoxGoesToChips()
    {
        await Show();
        Focus(Box);

        Press(PhysicalKey.ArrowDown);

        Assert.Same(Chips[0], Focused);
    }

    [AvaloniaFact]
    public async Task DownFromEmptyBoxGoesToFirstRecentAndUpComesBack()
    {
        _f.Context.RecentSearches!.Add("alien");
        _f.Context.RecentSearches!.Add("heat");
        await Show("");
        Focus(Box);

        Press(PhysicalKey.ArrowDown);
        Assert.Same(Recents[0], Focused);
        Assert.Equal("heat", ((RecentSearchViewModel)Recents[0].DataContext!).Text);

        Press(PhysicalKey.ArrowUp);
        Assert.Same(Box, Focused);
    }

    [AvaloniaFact]
    public async Task RightMovesAlongTheChips()
    {
        await Show();
        Focus(Chips[0]);

        Press(PhysicalKey.ArrowRight);

        Assert.Same(Chips[1], Focused);
    }

    [AvaloniaFact]
    public async Task DownFromChipsEntersResultsAndUpComesBack()
    {
        await Show();
        Focus(Chips[0]);

        Press(PhysicalKey.ArrowDown);
        Assert.Same(Card("movie-1"), Focused);

        Press(PhysicalKey.ArrowUp);
        Assert.IsType<ToggleButton>(Focused);
        Press(PhysicalKey.ArrowUp);
        Assert.Same(Box, Focused);
    }

    [AvaloniaFact]
    public async Task ArrowCrossesGroups()
    {
        await Show();
        Focus(Card("movie-1"));

        Press(PhysicalKey.ArrowDown);
        Assert.Same(Card("show-1"), Focused);

        Press(PhysicalKey.ArrowDown);
        Assert.Same(PersonCard, Focused);
    }

    [AvaloniaFact]
    public async Task EnterOpensFocusedCardAndSavesTheSearch()
    {
        await Show();
        Focus(Card("movie-2"));

        Press(PhysicalKey.Enter);

        var details = Assert.IsType<Features.Details.DetailsViewModel>(_shell.Pages.Current);
        Assert.Equal(["dune"], _f.Context.RecentSearches!.Load());
        Assert.NotNull(details);
    }

    [AvaloniaFact]
    public async Task EscFromCardFocusesBoxWithTextSelected()
    {
        await Show();
        Focus(Card("movie-1"));

        Press(PhysicalKey.Escape);

        Assert.Same(Box, Focused);
        Assert.Equal("dune", Box.Text);
        Assert.Equal((0, 4), (Math.Min(Box.SelectionStart, Box.SelectionEnd), Math.Max(Box.SelectionStart, Box.SelectionEnd)));
    }

    [AvaloniaFact]
    public async Task EscInBoxWithTextClearsAndIsHandled()
    {
        await Show();
        Focus(Box);

        var e = Raise(Box, Key.Escape);
        Dispatcher.UIThread.RunJobs();

        Assert.True(e.Handled); // so the window's Esc doesn't also go back
        Assert.Equal("", _vm.Query);
    }

    [AvaloniaFact]
    public async Task EscInEmptyBoxIsNotHandled()
    {
        await Show("");
        Focus(Box);

        Assert.False(Raise(Box, Key.Escape).Handled);
    }

    [AvaloniaFact]
    public async Task TypingOnCardGoesToBox()
    {
        await Show();
        Focus(Card("movie-1"));

        _window.KeyTextInput("x");
        Dispatcher.UIThread.RunJobs();

        Assert.Same(Box, Focused);
        Assert.Equal("dunex", _vm.Query);
        Assert.Equal(5, Box.CaretIndex);
    }

    [AvaloniaFact]
    public async Task TypingWhileThePageIsHiddenLeavesTheBoxAlone()
    {
        // The player hides the shell without moving focus: a letter it doesn't map still arrives at the hidden card.
        await Show();
        var card = Card("movie-1");
        Focus(card);
        ((Control)_window.Content!).IsVisible = false;

        var e = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "q", Source = card };
        card.RaiseEvent(e);
        Dispatcher.UIThread.RunJobs();

        Assert.False(e.Handled);
        Assert.Equal("dune", _vm.Query);
    }

    [AvaloniaFact]
    public async Task EnterOnRecentRunsIt()
    {
        _f.Context.RecentSearches!.Add("alien");
        await Show("");
        Focus(Recents[0]);

        Press(PhysicalKey.Enter);
        await _vm.SearchSettled();

        Assert.Equal("alien", _vm.Query);
        Assert.Contains("SearchAsync(alien, Movie, 24)", _f.Server.Calls);
    }

    [AvaloniaFact]
    public async Task DeleteOnRecentRemovesIt()
    {
        _f.Context.RecentSearches!.Add("alien");
        _f.Context.RecentSearches!.Add("heat");
        await Show("");
        Focus(Recents[0]);

        Press(PhysicalKey.Delete);

        Assert.Equal(["alien"], _vm.RecentSearches.Select(r => r.Text));
    }
}
