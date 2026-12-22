using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Matinee.App.Features.Library;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>A library's filters with the keyboard: columns of genres, years and ratings in a flyout.</summary>
public sealed class FilterPanelTests : IDisposable
{
    private readonly NavWindow _nav = new();
    private Button _filter = null!;

    public void Dispose() => _nav.Dispose();

    private LibraryViewModel Library => (LibraryViewModel)_nav.Page;

    private async Task ShowLibraryAsync()
    {
        _nav.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _nav.Server.LibraryPage = (_, _, start, count) => new(NavWindow.Movies(start, Math.Min(count, 60 - start)), 60);
        await _nav.StartAsync();
        _nav.Fixture.ShellVm.SelectCommand.Execute(_nav.Fixture.ShellVm.Libraries[0]);
        await _nav.SettleAsync();
        _filter = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "FilterButton");
        _filter.Focus(NavigationMethod.Directional);
    }

    private async Task PressAsync(params Key[] keys)
    {
        foreach (var key in keys)
        {
            _nav.Press(key);
            await _nav.SettleAsync();
        }
    }

    /// <summary>What the focused control says.</summary>
    private string? Focused => _nav.Focused switch
    {
        ContentControl { DataContext: FilterChoice choice } => choice.Label,
        ContentControl { DataContext: YearChoice choice } => choice.Label,
        Button { Content: string text } => text,
        var other => other?.Name,
    };

    private bool HasRing => _nav.Focused!.Classes.Contains(":focus-visible");

    private static LibraryFilterOptions Options => new(["Action", "Drama", "Horror"], ["PG", "R"], [2021, 2019, 1994]);

    [AvaloniaFact]
    public async Task TheColumnsAreWalkedWithTheArrowsAndOnlyEnterChooses()
    {
        _nav.Server.FilterOptions = _ => Options;
        await ShowLibraryAsync();
        await PressAsync(Key.Enter);
        Assert.Equal(("Action", true), (Focused, HasRing));
        await PressAsync(Key.Down, Key.Down, Key.Down); // the last; Clear filters is off
        Assert.Equal("Horror", Focused);

        await PressAsync(Key.Right);
        Assert.Equal("Any year", Focused);
        await PressAsync(Key.Down, Key.Down);
        var year = Focused;
        Assert.Equal(0, Library.FilterCount);
        await PressAsync(Key.Enter);
        Assert.Equal((1, year), (Library.FilterCount, Library.SelectedYearChoice!.Label));

        await PressAsync(Key.End, Key.Right); // the ratings are fewer: nothing is straight beside the last year
        Assert.Contains(Focused, new[] { "PG", "R" });
        await PressAsync(Key.Left);
        Assert.Equal(year, Focused);
        await PressAsync(Key.Left);
        Assert.Equal("Horror", Focused);
        await PressAsync(Key.Enter);
        Assert.Equal(2, Library.FilterCount);

        await PressAsync(Key.Tab, Key.Tab, Key.Tab);
        Assert.Equal("Clear filters", Focused);
        await PressAsync(Key.Enter); // and is off from now on
        Assert.Equal(0, Library.FilterCount);
        Assert.Equal(("Horror", true), (Focused, HasRing));

        await PressAsync(Key.Escape);
        Assert.False(_filter.Flyout!.IsOpen);
        Assert.Equal(("FilterButton", true), (Focused, HasRing));
    }

    [AvaloniaFact]
    public async Task OpenedWithTheMouseNoFocusShows()
    {
        _nav.Server.FilterOptions = _ => Options;
        await ShowLibraryAsync();
        _nav.Click(_filter);
        await _nav.SettleAsync();
        Assert.True(_filter.Flyout!.IsOpen);
        Assert.False(HasRing);
    }

    /// <summary>Esc never reached the panel, and it stayed open.</summary>
    [AvaloniaFact]
    public async Task APanelWithNothingToChooseIsClosedWithEsc()
    {
        await ShowLibraryAsync();
        await PressAsync(Key.Enter);
        Assert.True(_filter.Flyout!.IsOpen);
        await PressAsync(Key.Down);
        await PressAsync(Key.Escape);
        Assert.False(_filter.Flyout!.IsOpen);
        Assert.Equal(("FilterButton", true), (Focused, HasRing));
        Assert.IsType<LibraryViewModel>(_nav.Page);
    }

    [AvaloniaFact]
    public async Task ChoicesThatArriveLateGetTheFocus()
    {
        var options = new TaskCompletionSource();
        _nav.Server.FilterOptions = _ => Options;
        _nav.Server.BeforeCall = (call, _) => call == "GetFilterOptionsAsync" ? options.Task : Task.CompletedTask;
        await ShowLibraryAsync();
        await PressAsync(Key.Enter);
        options.SetResult();
        await Library.PendingFilterOptions!;
        await _nav.SettleAsync();
        Assert.Equal(("Action", true), (Focused, HasRing));
    }

    /// <summary>Held, the Enter that opened the panel would tick and untick the first genre.</summary>
    [AvaloniaFact]
    public async Task TheEnterThatOpenedThePanelChoosesNothingWhileHeld()
    {
        _nav.Server.FilterOptions = _ => Options;
        await ShowLibraryAsync();
        for (var i = 0; i < 4; i++)
        {
            _nav.Down(Key.Enter);
            await _nav.SettleAsync();
            Assert.Equal(0, Library.FilterCount);
        }
        Assert.Equal("Action", Focused);
        _nav.Up(Key.Enter);
        await PressAsync(Key.Enter);
        Assert.Equal(1, Library.FilterCount);
    }

    [AvaloniaFact]
    public async Task OpenedWithTheMouseAndLeftWithTheKeyboardTheFocusShows()
    {
        _nav.Server.FilterOptions = _ => Options;
        await ShowLibraryAsync();
        _nav.Click(_filter);
        await _nav.SettleAsync();
        await PressAsync(Key.Down, Key.Escape);
        Assert.Equal(("FilterButton", true), (Focused, HasRing));
    }
}
