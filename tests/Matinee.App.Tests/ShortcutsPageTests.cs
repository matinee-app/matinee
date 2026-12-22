using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Details;
using Matinee.App.Features.Player;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.App.Shortcuts;

namespace Matinee.App.Tests;

/// <summary>Settings › Shortcuts in the main window: real key presses and clicks.</summary>
public sealed class ShortcutsPageTests : IDisposable
{
    private sealed class Login : ObservableObject;

    private readonly ShellFixture _f = new();
    private readonly RootViewModel _root;
    private ShellViewModel _shell = null!;
    private SettingsViewModel _settings = null!;

    public ShortcutsPageTests() =>
        _root = new RootViewModel(_ => new Login(),
            () => _shell = new ShellViewModel(_f.Context with { Confirm = (title, message, button) => _root!.ConfirmAsync(title, message, button) }),
            TimeProvider.System) { Shortcuts = _f.Shortcuts };

    public void Dispose() => _f.Dispose();

    private async Task<MainWindow> ShowPage()
    {
        _root.ShowShell();
        var window = new MainWindow { DataContext = _root, Width = 1200, Height = 900 };
        window.Show();
        await _shell.StartAsync();
        _shell.Open(PlayerFixture.Movie); // a page to go back to
        _settings = new SettingsViewModel(_shell.Context) { Category = SettingsCategory.Shortcuts };
        _shell.Pages.Push(_settings);
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Button Button(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible);

    private static void Click(Window window, Control control)
    {
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Down(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Up(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private IReadOnlyList<KeyChord> KeysOf(PlayerCommand command) => _f.Shortcuts.Set.KeysOf(ShortcutCatalog.Of(command));

    private static string? Focused(Window window) =>
        window.FocusManager!.GetFocusedElement() is Control control ? AutomationProperties.GetName(control) : null;

    [AvaloniaFact]
    public async Task ClickThenKeyChangesIt()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Change M for Mute"));
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Press a key…" && t.IsEffectivelyVisible);

        Down(window, PhysicalKey.U);
        Up(window, PhysicalKey.U);

        Assert.Equal("U", Button(window, "Change U for Mute").Content);
        Assert.Equal("Add a key for Mute", Focused(window));
        await _settings.PendingSave!;
        Assert.Equal(["U"], _f.Settings.Load().Shortcuts["ToggleMute"]);
        Assert.False(_f.Shortcuts.IsRecording);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EscCancelsAndStaysOnThePage()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));

        Down(window, PhysicalKey.Escape);
        Assert.Null(_settings.Shortcuts.Recording);
        Down(window, PhysicalKey.Escape); // still held
        Assert.Same(_settings, _shell.Pages.Current);
        Up(window, PhysicalKey.Escape);
        Assert.False(_f.Shortcuts.IsRecording);
        Assert.Equal([new KeyChord(PhysicalKey.M)], KeysOf(PlayerCommand.ToggleMute));

        Down(window, PhysicalKey.Escape); // a new press goes back, as ever
        Assert.IsType<DetailsViewModel>(_shell.Pages.Current);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AltLeftIsRecordedNotFollowed()
    {
        var window = await ShowPage();
        Button(window, "Remove Alt+Left from Close the player").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Click(window, Button(window, "Add a key for Close the player"));

        Down(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Assert.Equal([new KeyChord(PhysicalKey.ArrowLeft, KeyModifiers.Alt)], KeysOf(PlayerCommand.Back));
        Down(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt); // still held

        Assert.Same(_settings, _shell.Pages.Current);
        Up(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HeldKeyIsRecordedOnce()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));

        for (var i = 0; i < 3; i++) Down(window, PhysicalKey.Space);
        var question = _root.Dialog;
        Assert.Equal("Space is already used by Play / pause", question?.Title);
        Up(window, PhysicalKey.Space);

        Assert.Same(question, _root.Dialog); // open, not answered by the key's release
        Assert.Equal([new KeyChord(PhysicalKey.M)], KeysOf(PlayerCommand.ToggleMute));
        question!.CancelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(_root.Dialog);
        Assert.Null(_settings.Shortcuts.Recording);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AHeldFreeKeyPressesNothing()
    {
        var window = await ShowPage();
        Button(window, "Remove Space from Play / pause").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Click(window, Button(window, "Add a key for Mute"));

        for (var i = 0; i < 3; i++) Down(window, PhysicalKey.Space); // focus is on Mute's + by now
        Up(window, PhysicalKey.Space);

        Assert.Null(_settings.Shortcuts.Recording);
        Assert.Equal([new KeyChord(PhysicalKey.M), new KeyChord(PhysicalKey.Space)], KeysOf(PlayerCommand.ToggleMute));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingElsewhereCancels()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));
        Click(window, window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Night mode" && t.IsEffectivelyVisible));
        Assert.Null(_settings.Shortcuts.Recording);
        Assert.False(_f.Shortcuts.IsRecording);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ShortcutsWorkRightAfterAClickCancels()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));
        Click(window, window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Night mode" && t.IsEffectivelyVisible));
        Assert.Equal("Add a key for Mute", Focused(window));

        Down(window, PhysicalKey.F, RawInputModifiers.Control);

        Assert.IsType<Matinee.App.Features.Search.SearchViewModel>(_shell.Pages.Current);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ResetAllKeepsTheFocusOnThePage()
    {
        var window = await ShowPage();
        Button(window, "Remove M from Mute").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Click(window, window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Reset all shortcuts"));
        _root.Dialog!.ConfirmCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(_f.Shortcuts.Set.HasChanges);
        Assert.Equal("Add a key for Fullscreen", Focused(window)); // the row above the button, which is now disabled
        window.Close();
    }

    [AvaloniaFact]
    public async Task ShellShortcutsNeedNoFocusedControl()
    {
        var window = await ShowPage();
        window.FocusManager!.Focus(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Focused(window));

        Down(window, PhysicalKey.F, RawInputModifiers.Control);

        Assert.IsType<Matinee.App.Features.Search.SearchViewModel>(_shell.Pages.Current);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingAnotherRowsButtonRecordsThere()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));
        Click(window, Button(window, "Add a key for Night mode"));
        Assert.Equal("Night mode", _settings.Shortcuts.Recording?.Label);
        window.Close();
    }

    [AvaloniaFact]
    public async Task LeavingThePageCancels()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));
        _settings.Category = SettingsCategory.About;
        Dispatcher.UIThread.RunJobs();
        Assert.False(_f.Shortcuts.IsRecording);

        _settings.Category = SettingsCategory.Shortcuts;
        Dispatcher.UIThread.RunJobs();
        Click(window, Button(window, "Add a key for Mute"));
        Assert.True(_f.Shortcuts.IsRecording);
        _shell.TryGoBack();
        Dispatcher.UIThread.RunJobs();
        Assert.False(_f.Shortcuts.IsRecording);
        window.Close();
    }

    [AvaloniaFact]
    public async Task LosingTheWindowCancels()
    {
        var window = await ShowPage();
        Click(window, Button(window, "Add a key for Mute"));
        Assert.True(_f.Shortcuts.IsRecording);

        window.PlatformImpl!.GetType().GetProperty("Deactivated")!.GetValue(window.PlatformImpl).As<Action>()!.Invoke();
        Dispatcher.UIThread.RunJobs();

        Assert.False(_f.Shortcuts.IsRecording);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EveryButtonHasAName()
    {
        var window = await ShowPage();
        var page = window.GetVisualDescendants().OfType<ShortcutsPage>().Single();
        var buttons = page.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
        Assert.True(buttons.Count > 80, $"{buttons.Count} buttons");
        Assert.All(buttons, b => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b) ?? b.Content as string)));
        window.Close();
    }
}

file static class Cast
{
    public static T? As<T>(this object? value) where T : class => value as T;
}
