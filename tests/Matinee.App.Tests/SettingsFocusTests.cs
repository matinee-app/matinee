using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Settings with the keyboard: the categories, the values beside them and the lists.</summary>
public sealed class SettingsFocusTests : IDisposable
{
    private readonly NavWindow _nav = new();

    public SettingsFocusTests() => _nav.Server.Libraries = [new MediaLibrary("m", "Movies", LibraryKind.Movies)];

    public void Dispose() => _nav.Dispose();

    private SettingsViewModel Settings => (SettingsViewModel)_nav.Page;

    /// <summary>Opens Settings by keyboard: the focus is on the open category.</summary>
    private async Task OpenAsync(SettingsCategory category = SettingsCategory.Playback, double width = 1280, double height = 800)
    {
        await _nav.StartAsync(width, height);
        _nav.Fixture.ShellVm.SelectCommand.Execute(_nav.Fixture.ShellVm.SettingsItem);
        await _nav.SettleAsync();
        Settings.Category = category;
        await _nav.SettleAsync();
        _nav.Press(Key.Down);
        await _nav.SettleAsync();
        Assert.Equal(Settings.Categories.Single(c => c.IsSelected).Label, Focused);
    }

    /// <summary>What has the focus, by the words beside or on it.</summary>
    private string? Focused => _nav.Focused switch
    {
        null => null,
        { DataContext: SettingsCategoryItem category } => category.Label,
        { DataContext: RailItem entry } => "rail: " + entry.Label,
        Button { Classes: var c } button when c.Contains("key") || c.Contains("removeKey") || c.Contains("addKey") => AutomationProperties.GetName(button),
        ContentControl { Content: string text } and not ToggleSwitch => text,
        var control => control.GetVisualAncestors().OfType<Grid>().FirstOrDefault(g => g.Classes.Contains("settingRow"))
            ?.GetVisualDescendants().OfType<TextBlock>().First().Text ?? control.Name,
    };

    private bool HasRing => _nav.Focused!.Classes.Contains(":focus-visible");

    private T Named<T>(string name) where T : Control => _nav.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [AvaloniaFact]
    public async Task TheCategoriesAreWalkedWithoutOpeningAndEnterGoesIntoTheOne()
    {
        await OpenAsync();
        _nav.Press(Key.Down);
        _nav.Press(Key.Down);
        Assert.Equal("Shortcuts", Focused);
        Assert.Equal(SettingsCategory.Playback, Settings.Category);
        _nav.Press(Key.Up);

        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.Equal(SettingsCategory.AudioAndSubtitles, Settings.Category);
        Assert.Equal("Audio", Focused);
        Assert.True(HasRing);
    }

    [AvaloniaFact]
    public async Task ACategoryThatIsStillLoadingGetsTheFocusOnceItsRowsAreThere()
    {
        await OpenAsync(SettingsCategory.Shortcuts);
        var libraries = new TaskCompletionSource();
        _nav.Server.BeforeCall = (member, _) => member == "GetLibrariesAsync" ? libraries.Task : Task.CompletedTask;
        _nav.Fixture.ShellVm.ReloadAllCommand.Execute(null); // the list is asked for again, and held
        _nav.Press(Key.Down);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.Equal("Home", Focused);

        libraries.SetResult();
        await Settings.HomeLayout.LoadCommand.ExecutionTask!;
        await _nav.SettleAsync();
        Assert.Equal("Next Up", Focused);
    }

    [AvaloniaFact]
    public async Task LeftAndRightGoBetweenTheListAndTheValues()
    {
        await OpenAsync(width: 720, height: 480);
        _nav.Press(Key.Right);
        Assert.Equal("Seek step", Focused);
        for (var i = 0; i < 8; i++) _nav.Press(Key.Down);
        await _nav.SettleAsync();
        Assert.Equal("Skip automatically", Focused); // scrolled to, and lower than the list is long

        _nav.Press(Key.Left);
        Assert.Equal("Playback", Focused);
        _nav.Press(Key.Right);
        Assert.Equal("Skip automatically", Focused);
        _nav.Press(Key.Left);
        _nav.Press(Key.Left);
        Assert.Equal("rail: Settings", Focused);
        _nav.Press(Key.Right);
        Assert.Equal("Playback", Focused);
    }

    [AvaloniaFact]
    public async Task UpAndDownStayInTheListOrOnThePage()
    {
        await OpenAsync(SettingsCategory.About);
        for (var i = 0; i < 3; i++) _nav.Press(Key.Down);
        Assert.Equal("About", Focused);
        Settings.Category = SettingsCategory.Playback;
        await _nav.SettleAsync();
        _nav.Press(Key.Right);
        for (var i = 0; i < 3; i++) _nav.Press(Key.Up);
        Assert.Equal("Seek step", Focused);
    }

    [AvaloniaFact]
    public async Task PassingTheValuesChangesNoneAndASliderKeepsLeftAndRight()
    {
        await OpenAsync(SettingsCategory.AudioAndSubtitles);
        _nav.Press(Key.Right);
        var seen = new List<string?> { Focused };
        for (var i = 0; i < 12; i++)
        {
            _nav.Press(Key.Down);
            await _nav.SettleAsync();
            seen.Add(Focused);
        }
        Assert.Equal(["Audio", "Subtitles", "Subtitle language", "Reset", "Size", "Font", "Text colour", "Outline colour", "Outline", "Shadow",
            "Background box", "Vertical position", "Override styled subtitles"], seen);
        Assert.Null(Settings.PendingSave);

        for (var i = 0; i < 8; i++) _nav.Press(Key.Up);
        Assert.Equal("Size", Focused);
        var size = Settings.SubtitleSizePercent;
        _nav.Press(Key.Right);
        Assert.Equal(size + 10, Settings.SubtitleSizePercent);
        _nav.Press(Key.Left);
        Assert.Equal((size, "Size"), (Settings.SubtitleSizePercent, Focused));
        await Settings.PendingSave!;
    }

    [AvaloniaFact]
    public async Task ADropdownIsOpenedAndPickedFromWithEnter()
    {
        await OpenAsync(SettingsCategory.AudioAndSubtitles);
        _nav.Press(Key.Right);
        var dropdown = Assert.IsType<ComboBox>(_nav.Focused);
        var before = dropdown.SelectedIndex;

        foreach (var key in new[] { Key.Enter, Key.Down, Key.Enter })
        {
            _nav.Press(key);
            await _nav.SettleAsync();
        }

        Assert.Equal((false, before + 1), (dropdown.IsDropDownOpen, dropdown.SelectedIndex));
        if (Settings.PendingSave is { } save) await save;
    }

    [AvaloniaFact]
    public async Task SeveralButtonsInARowAreASideStepEach()
    {
        await OpenAsync(SettingsCategory.Shortcuts);
        _nav.Press(Key.Right);
        _nav.Press(Key.Down); // past the gamepad's switch, to the end of a row
        var last = Focused;
        _nav.Press(Key.Left);
        Assert.NotEqual(last, Focused);
        _nav.Press(Key.Right);
        Assert.Equal(last, Focused);
        for (var i = 0; i < 5; i++) _nav.Press(Key.Left); // two keys, each with its remove button
        Assert.Equal("Shortcuts", Focused);
    }

    [AvaloniaFact]
    public async Task TheArrowsGoOnFromWhatWasClickedAndTheWheelStays()
    {
        await OpenAsync(height: 480);
        _nav.Press(Key.Right);
        var page = Named<ScrollViewer>("PlaybackPage");
        var toggle = page.GetVisualDescendants().OfType<ToggleSwitch>().First();
        var middle = toggle.TranslatePoint(new Rect(toggle.Bounds.Size).Center, _nav.Window)!.Value;
        _nav.Window.MouseDown(middle, MouseButton.Left);
        _nav.Window.MouseUp(middle, MouseButton.Left);
        Assert.Equal("Play the next episode automatically", Focused);
        Assert.False(HasRing);
        await _nav.SettleAsync();
        _nav.Press(Key.Down);
        Assert.Equal("Highest resolution", Focused);
        Assert.True(HasRing);

        await _nav.WheelAsync(4);
        Assert.True(page.Offset.Y > 100);
        Assert.Equal(page.Extent.Height - page.Viewport.Height, page.Offset.Y, 1.0);
        await Settings.PendingSave!;
    }

    [AvaloniaFact]
    public async Task ARowListIsWalkedWithTheArrowsAndPassedWithTab()
    {
        await OpenAsync(SettingsCategory.Home);
        _nav.Press(Key.Right);
        Assert.Equal("Next Up", Focused);
        _nav.Press(Key.Down, RawInputModifiers.Alt);
        await _nav.SettleAsync();
        Assert.Equal(("Next Up", 1), (Focused, Settings.HomeLayout.Rows.ToList().FindIndex(r => r.Title == "Next Up")));
        _nav.Press(Key.Up);
        Assert.Equal("Continue Watching", Focused);

        _nav.Press(Key.Tab);
        Assert.Equal("Reset to default", Focused);
        _nav.Press(Key.Up);
        for (var i = 0; i < Settings.HomeLayout.Rows.Count; i++) _nav.Press(Key.Down);
        Assert.Equal("Reset to default", Focused);
    }

    /// <summary>The button that began it is hidden then, and the focus must not go to another.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileAShortcutIsRecordedNothingElseGetsTheFocus(bool keyboard)
    {
        await OpenAsync(SettingsCategory.Shortcuts);
        var row = Settings.Shortcuts.Sections[0].Rows[0];
        var key = _nav.Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("key") && b.IsEffectivelyVisible);
        key.Focus(NavigationMethod.Directional);
        if (keyboard) _nav.Press(Key.Enter);
        else _nav.Click(key);
        await _nav.SettleAsync();
        Assert.True(row.IsRecording);
        Assert.Null(_nav.Focused);

        _nav.Window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        _nav.Window.KeyReleaseQwerty(PhysicalKey.End, RawInputModifiers.None);
        await _nav.SettleAsync();
        Assert.False(row.IsRecording);
        Assert.Equal((row.AddLabel, keyboard), (Focused, HasRing));
        if (Settings.PendingSave is { } save) await save;
    }

    [AvaloniaFact]
    public async Task TheWheelScrollsOverAFocusedDropdownInsteadOfChangingIt()
    {
        await OpenAsync(height: 480);
        _nav.Press(Key.Right);
        var step = Settings.SeekStepSeconds;
        var over = _nav.Focused!.TranslatePoint(new Point(10, 10), _nav.Window)!.Value;
        _nav.Window.MouseWheel(over, new Vector(0, -1));
        await _nav.SettleAsync();
        Assert.Equal(step, Settings.SeekStepSeconds);
        Assert.True(Named<ScrollViewer>("PlaybackPage").Offset.Y > 0);
        if (Settings.PendingSave is { } save) await save;
    }

    /// <summary>The category opens on a dropdown, and the Enter that opened it, still held, opened and closed that.</summary>
    [AvaloniaFact]
    public async Task EnterHeldOnACategoryDoesNothingToItsFirstControl()
    {
        await OpenAsync();
        _nav.Down(Key.Enter);
        await _nav.SettleAsync();
        var dropdown = Assert.IsType<ComboBox>(_nav.Focused);
        for (var i = 0; i < 3; i++)
        {
            _nav.Down(Key.Enter);
            await _nav.SettleAsync();
            Assert.False(dropdown.IsDropDownOpen);
        }
        _nav.Up(Key.Enter);
        _nav.Press(Key.Enter);
        await _nav.SettleAsync();
        Assert.True(dropdown.IsDropDownOpen);
    }
}
