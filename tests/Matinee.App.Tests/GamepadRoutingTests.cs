using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Matinee.App.Features.Details;
using Matinee.App.Features.Home;
using Matinee.App.Features.Library;
using Matinee.App.Features.Search;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Shell;
using Matinee.App.Gamepads;
using Matinee.App.Platform;
using Matinee.App.Shortcuts;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>What a gamepad's presses do in the app's window outside the player. What each key does there is proved for the
/// keyboard; here, that the presses arrive as those keys, and where they differ.</summary>
public sealed class GamepadRoutingTests : IDisposable
{
    private readonly NavWindow _nav = new();

    public GamepadRoutingTests()
    {
        _nav.Server.Libraries = [new MediaLibrary("lib", "Movies", LibraryKind.Movies)];
        _nav.Server.Resume = NavWindow.Movies(0, 12);
        _nav.Server.LibraryPage = (_, _, start, count) => new(NavWindow.Movies(start, Math.Min(count, 60 - start)), 60);
    }

    public void Dispose() => _nav.Dispose();

    private async Task PressAsync(params PadButton[] buttons)
    {
        foreach (var button in buttons)
        {
            _nav.Window.OnPad(button, isRepeat: false);
            _nav.Window.OnPadReleased(button);
            await _nav.SettleAsync();
        }
    }

    private bool HasRing => _nav.Focused?.Classes.Contains(":focus-visible") == true;

    private T Named<T>(string name) where T : Control => _nav.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private async Task OpenAsync(object? railItem)
    {
        await _nav.StartAsync();
        _nav.Fixture.ShellVm.SelectCommand.Execute(railItem ?? _nav.Fixture.ShellVm.Libraries[0]);
        await _nav.SettleAsync();
    }

    [AvaloniaFact]
    public async Task MovesOnThePageAndIntoTheRailAndOpensATitle()
    {
        await _nav.StartAsync();
        await PressAsync(PadButton.A); // nothing has the focus: only shows where the user is
        Assert.Equal(("m0", true), (_nav.FocusedId, HasRing));
        Assert.IsType<HomeViewModel>(_nav.Page);
        await PressAsync(PadButton.Right, PadButton.Right);
        Assert.Equal("m2", _nav.FocusedId);

        _nav.Window.OnPad(PadButton.Left, isRepeat: false);
        for (var i = 0; i < 5; i++) _nav.Window.OnPad(PadButton.Left, isRepeat: true);
        Assert.Equal("m0", _nav.FocusedId); // held, it stops at the page's edge
        _nav.Window.OnPadReleased(PadButton.Left);
        await PressAsync(PadButton.Left);
        Assert.IsType<RailItem>(_nav.Focused!.DataContext);
        await PressAsync(PadButton.Right, PadButton.A);
        Assert.IsType<DetailsViewModel>(_nav.Page);
        await PressAsync(PadButton.B);
        Assert.Equal(("m0", true), (_nav.FocusedId, HasRing));

        _nav.Click(_nav.Card("m0"));
        await _nav.SettleAsync();
        Assert.False(HasRing);
    }

    [AvaloniaFact]
    public async Task ATitlesMenuIsOpenedUsedAndClosed()
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        var menu = _nav.Card("m1").ContextMenu!;

        await PressAsync(PadButton.Menu);
        Assert.True(menu.IsOpen);
        await PressAsync(PadButton.Y); // no search from in here
        Assert.True(menu.IsOpen);
        await PressAsync(PadButton.B);
        Assert.Equal((false, "m1"), (menu.IsOpen, _nav.FocusedId));

        await PressAsync(PadButton.Menu, PadButton.Down, PadButton.Down, PadButton.A);
        Assert.False(menu.IsOpen);
        Assert.Contains(_nav.Server.Calls, c => c.Contains("m1", StringComparison.Ordinal) && c.StartsWith("SetPlayed", StringComparison.Ordinal));

        // A submenu is a menu within a menu, and its entries arrive after it has opened. The menu goes on from the entry used last.
        var answer = new TaskCompletionSource();
        _nav.Server.BeforeCall = (member, _) => member == nameof(IMediaServer.GetPlaylistsAsync) ? answer.Task : Task.CompletedTask;
        await PressAsync(PadButton.Menu, PadButton.Down, PadButton.Down, PadButton.Right);
        answer.SetResult();
        await _nav.SettleAsync();
        Assert.Equal("New playlist…", (_nav.Focused as MenuItem)?.Header);
        await PressAsync(PadButton.A);
        Assert.Equal(["New playlist"], _nav.Fixture.Shell.Prompts);
    }

    /// <summary>The press goes to the page then, and not to what is gone.</summary>
    [AvaloniaFact]
    public async Task AfterAMenuWasClosedWithTheMouseThePageGoesOn()
    {
        await _nav.StartAsync();
        _nav.Focus("m1");
        await PressAsync(PadButton.Menu, PadButton.Down);

        _nav.Card("m1").ContextMenu!.Close(); // as a click beside it does
        await _nav.SettleAsync();
        await PressAsync(PadButton.Right);

        Assert.Equal("m2", _nav.FocusedId);
    }

    [AvaloniaFact]
    public async Task ADropdownAndTheFilterPanelAreUsed()
    {
        _nav.Server.FilterOptions = _ => new LibraryFilterOptions(["Action", "Drama"], ["PG"], [2021]);
        await OpenAsync(null);
        var library = Assert.IsType<LibraryViewModel>(_nav.Page);
        var sort = _nav.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        sort.Focus(NavigationMethod.Directional);
        var before = sort.SelectedIndex;
        await PressAsync(PadButton.A);
        Assert.True(sort.IsDropDownOpen);
        await PressAsync(PadButton.Down, PadButton.A);
        Assert.Equal((false, before + 1), (sort.IsDropDownOpen, sort.SelectedIndex));

        var filter = Named<Button>("FilterButton");
        filter.Focus(NavigationMethod.Directional);
        await PressAsync(PadButton.A, PadButton.Down);
        Assert.Equal(("Drama", true), ((_nav.Focused?.DataContext as FilterChoice)?.Label, HasRing));
        await PressAsync(PadButton.Y);
        Assert.True(filter.Flyout!.IsOpen);
        await PressAsync(PadButton.B);
        Assert.Equal((false, filter), (filter.Flyout.IsOpen, _nav.Focused));
        Assert.Same(library, _nav.Page);
    }

    [AvaloniaTheory]
    [InlineData(PadButton.A, true)]
    [InlineData(PadButton.B, false)]
    public async Task ADialogIsAnswered(PadButton button, bool expected)
    {
        await _nav.StartAsync();
        _nav.Focus("m0");
        var answer = _nav.Fixture.Root.ConfirmAsync("Sure?", "", "Yes");
        await _nav.SettleAsync();

        await PressAsync(PadButton.Y);
        Assert.NotNull(_nav.Fixture.Root.Dialog);
        Assert.IsType<HomeViewModel>(_nav.Page);
        Named<Button>("ConfirmButton").Focus(NavigationMethod.Directional);
        await PressAsync(button);

        Assert.Null(_nav.Fixture.Root.Dialog);
        Assert.Equal(expected, await answer);
        Assert.Equal("m0", _nav.FocusedId);
    }

    /// <summary>Without the on-screen keyboard: Delete would eat a letter. What A does is in ScreenKeyboardTests.</summary>
    [AvaloniaFact]
    public async Task ATextBoxIsLeftAloneAndLeft()
    {
        await _nav.StartAsync();
        var answer = _nav.Fixture.Root.PromptAsync("New playlist", "Name", "Create", "Old");
        await _nav.SettleAsync();
        var box = Assert.IsType<TextBox>(_nav.Focused);
        box.CaretIndex = 0;

        await PressAsync(PadButton.X);
        Assert.Equal(("Old", box), (box.Text, _nav.Focused));
        Assert.False(answer.IsCompleted);

        await PressAsync(PadButton.B);
        Assert.True(answer.IsCompleted);
        Assert.Null(await answer);
        await PressAsync(PadButton.Y); // search starts in its box
        box = Assert.IsType<TextBox>(_nav.Focused);
        box.Text = "dune";
        box.CaretIndex = 4;
        await PressAsync(PadButton.Left);
        Assert.IsType<RailItem>(_nav.Focused?.DataContext);
    }

    /// <summary>Shift+F10 is the one key of a gamepad's that Settings lets a user give away outside the player.</summary>
    [AvaloniaFact]
    public async Task TheUsersShortcutsAreNotTheGamepads()
    {
        var shortcuts = _nav.Fixture.Root.Shortcuts;
        shortcuts.Use(shortcuts.Set.With(ShortcutCatalog.Of(AppCommand.Search), [new KeyChord(PhysicalKey.F10, KeyModifiers.Shift)]));
        await _nav.StartAsync();
        _nav.Focus("m1");

        await PressAsync(PadButton.Menu);

        Assert.IsType<HomeViewModel>(_nav.Page);
        Assert.True(_nav.Card("m1").ContextMenu!.IsOpen);
    }

    [AvaloniaFact]
    public async Task WhileAShortcutIsRecordedOnlyBActs()
    {
        await _nav.StartAsync();
        await OpenSettingsAsync(SettingsCategory.Shortcuts);
        var settings = (SettingsViewModel)_nav.Page;
        var row = settings.Shortcuts.Sections[0].Rows[0];
        var keys = row.Keys.ToList();
        _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("key") && b.IsEffectivelyVisible).Focus(NavigationMethod.Directional);
        await PressAsync(PadButton.A);
        Assert.True(row.IsRecording);

        await PressAsync(PadButton.RT, PadButton.X, PadButton.Down, PadButton.A, PadButton.Y);
        Assert.True(row.IsRecording);
        await PressAsync(PadButton.B);

        Assert.False(row.IsRecording);
        Assert.Equal(keys, row.Keys);
        Assert.Same(settings, _nav.Page);
    }

    private async Task OpenSettingsAsync(SettingsCategory category)
    {
        _nav.Fixture.ShellVm.SelectCommand.Execute(_nav.Fixture.ShellVm.SettingsItem);
        await _nav.SettleAsync();
        ((SettingsViewModel)_nav.Page).Category = category;
        await _nav.SettleAsync();
    }

    [AvaloniaFact]
    public async Task XHeldMovesARow()
    {
        await _nav.StartAsync();
        await OpenSettingsAsync(SettingsCategory.Home);
        await PressAsync(PadButton.Down, PadButton.Right);
        var rows = ((SettingsViewModel)_nav.Page).HomeLayout.Rows;
        var row = _nav.Focused!.DataContext;
        var at = rows.ToList().FindIndex(r => ReferenceEquals(r, row));

        _nav.Window.OnPad(PadButton.X, isRepeat: false);
        await PressAsync(PadButton.Down);
        _nav.Window.OnPad(PadButton.Down, isRepeat: false);
        await _nav.SettleAsync();
        _nav.Window.OnPadReleased(PadButton.X);
        _nav.Window.OnPad(PadButton.Down, isRepeat: true); // still what it began as
        await _nav.SettleAsync();
        _nav.Window.OnPadReleased(PadButton.Down);
        Assert.Equal((at + 3, row), (rows.ToList().FindIndex(r => ReferenceEquals(r, row)), _nav.Focused?.DataContext));

        await PressAsync(PadButton.Up);
        Assert.NotSame(row, _nav.Focused?.DataContext);
    }

    [AvaloniaFact]
    public async Task XRemovesARecentSearch()
    {
        _nav.Fixture.Shell.Context.RecentSearches!.Add("alien");
        _nav.Fixture.Shell.Context.RecentSearches!.Add("heat");
        await _nav.StartAsync();
        await PressAsync(PadButton.Y, PadButton.Down);
        Assert.Equal("heat", (_nav.Focused?.DataContext as RecentSearchViewModel)?.Text);

        await PressAsync(PadButton.X);

        Assert.Equal(["alien"], ((SearchViewModel)_nav.Page).RecentSearches.Select(r => r.Text));
    }

    [AvaloniaFact]
    public async Task TheProfileMenuEndsWithFullscreenAndClosingMatinee()
    {
        _nav.Fixture.Shell.Context = _nav.Fixture.Shell.Context with { Profiles = new FakeProfiles() };
        await _nav.StartAsync();
        var closed = false;
        _nav.Window.Closed += (_, _) => closed = true;
        var profile = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ProfileButton");
        profile.Focus(NavigationMethod.Directional);

        await PressAsync(PadButton.A);
        for (var i = 0; i < 6; i++) await PressAsync(PadButton.Down);
        await PressAsync(PadButton.Up);
        Assert.Equal("FullscreenButton", _nav.Focused?.Name);
        await PressAsync(PadButton.A);
        Assert.Equal(WindowState.FullScreen, _nav.Window.WindowState);
        Assert.Equal("ProfileButton", _nav.Focused?.Name);

        await PressAsync(PadButton.A);
        for (var i = 0; i < 6; i++) await PressAsync(PadButton.Down);
        Assert.Equal("CloseAppButton", _nav.Focused?.Name);
        _nav.Window.OnPad(PadButton.A, isRepeat: false);

        Assert.True(closed);
    }

    private sealed class Awake : IKeepAwake
    {
        public int Touches { get; private set; }
        public void Set(bool awake) { }
        public void Touch() => Touches++;
    }

    /// <summary>From the controller on. The headless platform deactivates a window only when it hides.</summary>
    [AvaloniaFact]
    public async Task OnlyWhileMatineeIsInFrontIsItUsedAndTheScreenKeptOn()
    {
        await _nav.StartAsync();
        var (pads, awake) = (new FakeGamepads(), new Awake());
        _nav.Window.UseGamepads(pads, awake);
        pads.Down(PadButton.Down);
        pads.Up(PadButton.Down);
        Assert.Equal(("m0", 1), (_nav.FocusedId, awake.Touches));

        _nav.Window.Hide();
        await _nav.SettleAsync();
        pads.Down(PadButton.Right);
        _nav.Window.Show();
        await _nav.SettleAsync();
        _nav.Focus("m0");
        pads.Up(PadButton.Right);
        Assert.Equal(("m0", 1), (_nav.FocusedId, awake.Touches));

        pads.Down(PadButton.Right);
        pads.Up(PadButton.Right);
        Assert.Equal(("m1", 2), (_nav.FocusedId, awake.Touches));
    }
}
