using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Profiles;
using Matinee.App.Navigation;

namespace Matinee.App.Tests;

/// <summary>The keyboard where there is no rail and no page: dialogs, "Who's watching?", the profile editor, sign-in.</summary>
public sealed class ScreenFocusTests : IDisposable
{
    private sealed class Screen : ObservableObject;

    private readonly FakeProfiles _profiles = new();
    private readonly RootViewModel _root;
    private MainWindow _window = null!;
    private ObservableObject _login = new Screen();

    public ScreenFocusTests() =>
        _root = new RootViewModel(_ => _login, () => new Screen(), TimeProvider.System, request => new ProfilePickerViewModel(_profiles, request));

    public void Dispose() => _window.Close();

    private void Show()
    {
        _window = new MainWindow { DataContext = _root, Width = 1000, Height = 800 };
        _window.Show();
        Dispatcher.UIThread.RunJobs();
    }

    private ProfilePickerViewModel ShowPicker()
    {
        _root.ShowProfiles(new ProfilesRequest(false, null));
        Show();
        return (ProfilePickerViewModel)_root.Current!;
    }

    private void Down(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        _window.KeyPress(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private void Press(params Key[] keys)
    {
        foreach (var key in keys)
        {
            Down(key);
            _window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private void ClickEmptySpace()
    {
        _window.MouseDown(new Point(990, 790), MouseButton.Left);
        _window.MouseUp(new Point(990, 790), MouseButton.Left);
    }

    private Control? FocusedControl => _window.FocusManager!.GetFocusedElement() as Control;

    private bool HasRing => FocusedControl!.Classes.Contains(":focus-visible");

    /// <summary>What has the focus: the words on it, the profile of a tile, or its name.</summary>
    private string? Focused => FocusedControl switch
    {
        null => null,
        { DataContext: ProfileTileViewModel tile } => tile.Name,
        { DataContext: ColorSwatchViewModel swatch } => "colour " + swatch.Key,
        Button { Content: string text } => text,
        Button button when button.Name is null => button.GetVisualDescendants().OfType<TextBlock>().First().Text,
        var control => control.Name ?? (control as TextBox)?.PlaceholderText,
    };

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADialogKeepsTheKeysAndGivesTheFocusBack(bool keyboard)
    {
        ShowPicker();
        Press(Key.Right);
        Assert.Equal("Jill", Focused);
        if (!keyboard) ClickEmptySpace();

        var answer = _root.PromptAsync("New playlist", "Name", "Create", "Old");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("InputBox", Focused);
        Press(Key.Down);
        Assert.Equal("CancelButton", FocusedControl!.Name);
        Press(Key.Right);
        Assert.Equal("ConfirmButton", FocusedControl!.Name);
        Assert.True(HasRing);
        Press(Key.Right, Key.Down);
        Assert.Equal("ConfirmButton", FocusedControl!.Name);
        Press(Key.Tab);
        Assert.Equal("InputBox", Focused);
        Press(Key.Down, Key.Up, Key.Escape);
        Assert.Null(await answer);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Jill", Focused);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADialogStartsWithARingOnlyForTheKeyboard(bool keyboard)
    {
        ShowPicker();
        Press(Key.Right);
        if (!keyboard) ClickEmptySpace();
        var answer = _root.ConfirmAsync("Remove?", "Really", "Remove");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("CancelButton", keyboard), (FocusedControl!.Name, HasRing));
        Press(Key.Escape);
        Assert.False(await answer);
    }

    [AvaloniaFact]
    public async Task EnterHeldFromTheScreenBeforePressesNothingInADialog()
    {
        ShowPicker();
        Down(Key.Enter);
        var answer = _root.ConfirmAsync("Remove?", "Really", "Remove");
        Dispatcher.UIThread.RunJobs();
        Down(Key.Enter);
        Down(Key.Enter);
        Assert.NotNull(_root.Dialog);
        _window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        Press(Key.Enter);
        Assert.False(await answer);
    }
}
