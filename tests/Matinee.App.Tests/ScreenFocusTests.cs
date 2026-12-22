using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Login;
using Matinee.App.Features.Profiles;
using Matinee.App.Navigation;
using Matinee.App.Updates;
using Matinee.Jellyfin;
using Matinee.Jellyfin.Tests;
using Microsoft.Extensions.Time.Testing;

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
        _root = new RootViewModel(_ => _login, () => new Screen(), new FakeTimeProvider(), request => new ProfilePickerViewModel(_profiles, request));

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

    [AvaloniaFact]
    public async Task F11SwitchesFullscreenWithoutTheRailAndOverADialog()
    {
        ShowPicker();
        PressF11(times: 2); // held
        Assert.Equal((true, WindowState.FullScreen), (_root.IsFullscreen, _window.WindowState));

        var answer = _root.PromptAsync("New playlist", "Name", "Create");
        Dispatcher.UIThread.RunJobs();
        PressF11();
        Assert.Equal((false, WindowState.Normal), (_root.IsFullscreen, _window.WindowState));
        Assert.NotNull(_root.Dialog);
        Press(Key.Escape);
        Assert.Null(await answer);

        void PressF11(int times = 1)
        {
            for (var i = 0; i < times; i++) _window.KeyPress(Key.F11, RawInputModifiers.None, PhysicalKey.F11, null);
            _window.KeyRelease(Key.F11, RawInputModifiers.None, PhysicalKey.F11, null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    // "Who's watching?"

    [AvaloniaFact]
    public void ThePickerIsWalkedWithTheArrowsAndRemembersTheTile()
    {
        ShowPicker();
        Press(Key.Right, Key.Right);
        Assert.Equal("AddTile", Focused);
        Press(Key.Left, Key.Down);
        Assert.Equal("ManageButton", FocusedControl!.Name);
        Press(Key.Up);
        Assert.Equal("Jill", Focused);
        Press(Key.Enter);
        Assert.Equal(["p-jill"], _profiles.Switched);
    }

    /// <summary>The arrows did nothing at all there: nothing showed where the focus was.</summary>
    [AvaloniaFact]
    public void AnArrowShowsTheFocusThatAClickLeftOnAButton()
    {
        ShowPicker();
        var manage = _window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ManageButton");
        var at = manage.TranslatePoint(new Point(10, 10), _window)!.Value;
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("ManageButton", false), (FocusedControl!.Name, HasRing));
        Press(Key.Left); // nothing is there
        Assert.Equal(("ManageButton", true), (FocusedControl!.Name, HasRing));
    }

    // The profile editor

    [AvaloniaFact]
    public async Task TheProfileEditorIsUsedWithTheArrowsAlone()
    {
        var picker = ShowPicker();
        Press(Key.Down, Key.Enter, Key.Up, Key.Right, Key.Enter); // Manage profiles, then Jill
        var editor = picker.Editor!;
        Assert.Equal("NameBox", Focused);
        var name = Assert.IsType<TextBox>(FocusedControl);
        name.SelectionStart = name.SelectionEnd = name.CaretIndex = 2;
        Press(Key.Left);
        Assert.Equal(("NameBox", 1), (Focused, name.CaretIndex));

        Press(Key.Up);
        Assert.Equal("Choose picture…", Focused);
        Press(Key.Down, Key.Down);
        Assert.Equal("colour " + editor.SelectedColor, Focused);
        var (before, picked) = (editor.SelectedColor, Focused);
        Press(Key.Right);
        Assert.NotEqual(picked, Focused);
        Assert.Equal(before, editor.SelectedColor);
        var next = Focused;
        Press(Key.Enter);
        Assert.Equal(next, "colour " + editor.SelectedColor);

        Press(Key.Down);
        Assert.Contains(Focused, new[] { "Cancel", "Save" });
        Press(Key.Right);
        Assert.Equal("Save", Focused);
        Press(Key.Left);
        Assert.Equal("Cancel", Focused);
        Press(Key.Down);
        Assert.Equal("Remove profile", Focused);
        Press(Key.Up, Key.Up);
        Assert.Equal(next, Focused);
        Press(Key.Down, Key.Right, Key.Enter);
        await Wait.Until(() => picker.Editor is null, "the editor closed");
        Dispatcher.UIThread.RunJobs();
        Assert.Single(_profiles.Updated);
        Assert.Equal(("Mate", true), (Focused, HasRing)); // the profile in use
    }

    // Sign-in

    private readonly StubHttpHandler _http = new();
    private int _cancelled;

    /// <summary>At the user name, of a server that has Quick Connect.</summary>
    private async Task<LoginViewModel> ShowLoginAsync()
    {
        var client = new HttpClient(_http);
        var info = new JellyfinClientInfo("PC", "device-1", "0.1.0");
        var login = new LoginViewModel(new ServerProbe(client, info),
            (_, _) => new LoginAttempt(new JellyfinAuthenticator(client, info), info.DeviceId),
            new FakeTimeProvider(), new LoginRequest(null, null, () => _cancelled++));
        _login = login;
        _root.ShowLogin(new LoginRequest(null, null));
        Show();
        _http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("true");
        login.ServerAddress = "jellyfin.example.com:8096";
        Press(Key.Enter);
        await Wait.Until(() => login.Step == LoginStep.Credentials && login.SignInCommand.CanExecute(null), "the server answered");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("UsernameBox", Focused);
        return login;
    }

    /// <summary>Enter signed in, whichever button had the focus.</summary>
    [AvaloniaFact]
    public async Task EnterOnASignInButtonDoesWhatTheButtonSays()
    {
        var login = await ShowLoginAsync();
        Press(Key.Down, Key.Down, Key.Down);
        Assert.Equal("Use Quick Connect", Focused);
        _http.EnqueueOk("""{"Secret":"s","Code":"123456","Authenticated":false}""");
        Press(Key.Enter);
        await Wait.Until(() => login.Step == LoginStep.QuickConnect, "the code came");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Cancel", true), (Focused, HasRing));
        Press(Key.Enter);
        Assert.Equal((LoginStep.Credentials, "UsernameBox"), (login.Step, Focused));

        Press(Key.Down, Key.Down, Key.Down, Key.Down, Key.Enter);
        Assert.Equal((1, null), (_cancelled, login.ErrorMessage));

        Press(Key.Up, Key.Up, Key.Up);
        Assert.Equal("PasswordBox", Focused);
        Press(Key.Enter);
        Assert.Equal("Enter your username.", login.ErrorMessage);
    }

    [AvaloniaFact]
    public async Task ChangeIsReachedWithTheArrows()
    {
        var login = await ShowLoginAsync();
        Press(Key.Up);
        Assert.Equal("Change", Focused);
        Press(Key.Enter);
        Assert.Equal((LoginStep.Server, "ServerBox"), (login.Step, Focused));
    }

    [AvaloniaFact]
    public void TheUpdateBannerAndTheNoticeAreReachedWithoutTheShellToo()
    {
        ShowPicker();
        var banner = UpdateBannerViewTests.Banner(BannerState.Available);
        _root.Update = banner;
        _root.ShowNotice("Removed.", "Undo", () => { });
        Dispatcher.UIThread.RunJobs();
        Press(Key.Up);
        Assert.Contains(FocusedControl!.Name, new[] { "DownloadButton", "LaterButton" });
        banner.Preview(BannerState.Downloading);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("CancelButton", true), (FocusedControl!.Name, HasRing));
        Press(Key.Right); // one stop, whatever is in it
        Press(Key.Tab, Key.Tab, Key.Tab);
        Assert.Equal("NoticeButton", FocusedControl!.Name);
        Press(Key.Tab);
        Assert.Equal("CancelButton", FocusedControl!.Name);
        banner.Preview(BannerState.Hidden);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Mate", true), (Focused, HasRing));
    }

    /// <summary>Sign-in and the profile editor are taller than the window at its smallest, and what was past its edge had the
    /// focus out of sight.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InTheSmallestWindowTheFocusStaysInView(bool login)
    {
        if (login)
        {
            await ShowLoginAsync();
        }
        else
        {
            ShowPicker();
            Press(Key.Down, Key.Enter, Key.Up, Key.Right, Key.Enter);
        }
        _root.Update = UpdateBannerViewTests.Banner(BannerState.Available); // takes a row of its own
        (_window.Width, _window.Height) = (720, 480);
        Dispatcher.UIThread.RunJobs();
        foreach (var key in (Key[])[.. Enumerable.Repeat(Key.Down, 8), .. Enumerable.Repeat(Key.Up, 8)])
        {
            Press(key);
            var focused = FocusedControl!;
            var top = focused.TranslatePoint(default, _window)!.Value.Y;
            Assert.True(top >= 0 && top + focused.Bounds.Height <= 480, $"{Focused} is at {top:0}");
        }
    }

    /// <summary>The Enter that opens the editor would save it, and the one that saves it would pick a profile.</summary>
    [AvaloniaFact]
    public void EnterHeldIntoOrOutOfTheProfileEditorDoesNothingThere()
    {
        var picker = ShowPicker();
        Press(Key.Down, Key.Enter, Key.Up);
        for (var i = 0; i < 4; i++) Down(Key.Enter);
        Assert.NotNull(picker.Editor);
        Assert.Empty(_profiles.Updated);
        _window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);

        for (var i = 0; i < 4; i++) Down(Key.Enter);
        Assert.Null(picker.Editor);
        Assert.Single(_profiles.Updated);
        Assert.Empty(_profiles.Switched);
    }

    /// <summary>The locked address can be selected with the mouse, and is no stop of the keyboard.</summary>
    [AvaloniaFact]
    public async Task TheArrowsGoOnFromTheLockedAddressAfterAClick()
    {
        await ShowLoginAsync();
        var box = _window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ServerBox");
        var at = box.TranslatePoint(new Point(20, 15), _window)!.Value;
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
        Assert.Equal("ServerBox", Focused);
        Press(Key.Down);
        Assert.Equal("UsernameBox", Focused);
    }

    /// <summary>A button is off while its command runs, and the focus must not settle on another meanwhile.</summary>
    [AvaloniaFact]
    public async Task AButtonThatWasOffWhileItWorkedKeepsTheFocus()
    {
        var login = await ShowLoginAsync();
        Press(Key.Up, Key.Enter); // Change
        var answer = new TaskCompletionSource();
        _http.EnqueueException(new HttpRequestException("refused"), answer.Task);
        login.ServerAddress = "other.example.com:8096";
        Press(Key.Down);
        Assert.Equal("Connect", Focused);
        Press(Key.Enter);
        Dispatcher.UIThread.RunJobs();
        Assert.True(login.IsBusy);
        _window.Width += 10; // any new layout is where the focus would be put elsewhere
        Dispatcher.UIThread.RunJobs();
        answer.SetResult();
        await Wait.Until(() => login.ErrorMessage is not null && login.ConnectCommand.CanExecute(null), "the server didn't answer");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Connect", true), (Focused, HasRing));
    }
}
