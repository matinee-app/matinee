using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Login;
using Matinee.App.Features.Search;
using Matinee.App.Gamepads;
using Matinee.App.Navigation;
using Matinee.Jellyfin;
using Matinee.Jellyfin.Tests;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Typing with a gamepad, from its presses to what the form does with the text.</summary>
public sealed class ScreenKeyboardTests : IDisposable
{
    private sealed class Screen : ObservableObject;

    private ObservableObject _login = new Screen();
    private readonly RootViewModel _root;
    private MainWindow _window = null!;

    public ScreenKeyboardTests() => _root = new RootViewModel(_ => _login, () => new Screen(), new FakeTimeProvider());

    public void Dispose() => _window.Close();

    private void Show()
    {
        _root.ShowLogin(new LoginRequest(null, null));
        _window = new MainWindow { DataContext = _root, Width = 1000, Height = 800 };
        _window.Show();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A dialog that asks for a name, at its box.</summary>
    private Task<string?> Ask(string text, Action? before = null)
    {
        Show();
        before?.Invoke();
        var answer = _root.PromptAsync("Rename playlist", "Name", "Rename", text);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("InputBox", Box.Name);
        return answer;
    }

    private void Press(params PadButton[] buttons)
    {
        foreach (var button in buttons)
        {
            _window.OnPad(button, isRepeat: false);
            _window.OnPadReleased(button);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Goes to each letter and types it.</summary>
    private void Type(string text)
    {
        foreach (var letter in text)
        {
            for (var i = 0; i < 4 && !RowOf(Current).Any(k => Label(k) == letter.ToString()); i++) Press(PadButton.Down);
            for (var i = 0; i < 10 && Label(Current) != letter.ToString(); i++) Press(PadButton.Right);
            Assert.Equal(letter.ToString(), Label(Current));
            Press(PadButton.A);
        }
    }

    private ScreenKeyboard? Keyboard => _window.GetVisualDescendants().OfType<ScreenKeyboard>().SingleOrDefault();
    private bool IsOpen => Keyboard is { IsOpen: true, IsEffectivelyVisible: true };
    private List<Button> Keys => [.. Keyboard!.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("key"))];
    private Button Current => Keys.Single(k => k.Classes.Contains("current"));
    private IEnumerable<Button> RowOf(Button key) => Keys.Chunk(10).Single(row => row.Contains(key));
    private static string? Label(Button key) => (key.Content as TextBlock)?.Text;
    private TextBox Box => Assert.IsType<TextBox>(_window.FocusManager!.GetFocusedElement());

    /// <summary>The text as the keyboard shows it, with its caret or what is selected.</summary>
    private string Shown
    {
        get
        {
            string Part(string name) => Keyboard!.FindControl<TextBlock>(name)!.Text ?? "";
            var selected = Part("SelectedText");
            return $"{Part("Before")}{(selected == "" ? "|" : $"[{selected}]")}{Part("After")}".Replace('\u00A0', ' ');
        }
    }

    private void Click(Control control, Point at)
    {
        var point = control.TranslatePoint(at, _window)!.Value;
        _window.MouseDown(point, MouseButton.Left);
        _window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task SignsInFromTheFirstScreenOn()
    {
        var http = new StubHttpHandler();
        var (client, info) = (new HttpClient(http), new JellyfinClientInfo("PC", "device-1", "0.1.0"));
        var login = new LoginViewModel(new ServerProbe(client, info),
            (_, _) => new LoginAttempt(new JellyfinAuthenticator(client, info), info.DeviceId), new FakeTimeProvider(), new LoginRequest(null, null));
        _login = login;
        Show();
        Assert.Equal("ServerBox", Box.Name);
        Assert.False(IsOpen); // only when asked for
        Press(PadButton.A);
        Type("nas.home");
        Assert.Equal("nas.home", login.ServerAddress);
        http.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("false");
        var server = Box;
        Press(PadButton.Menu);
        await Wait.Until(() => login.Step == LoginStep.Credentials && login.SignInCommand.CanExecute(null), "the server answered");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("UsernameBox", false), (Box.Name, IsOpen));
        server.Focus(); // it can't be changed now
        Press(PadButton.A);
        Assert.False(IsOpen);
        _window.GetVisualDescendants().OfType<TextBox>().First(b => b.Name == "UsernameBox").Focus();

        Press(PadButton.A);
        Type("bo");
        Press(PadButton.Menu);
        Assert.Equal(("PasswordBox", true), (Box.Name, IsOpen));
        Type("x7");
        Assert.Equal(("••|", "x7"), (Shown, login.Password));
        var before = http.Requests.Count;
        http.Enqueue(System.Net.HttpStatusCode.Unauthorized);
        Press(PadButton.Menu);
        await Wait.Until(() => login.ErrorMessage is not null, "the server refused");
        Assert.Contains("\"bo\"", http.Requests[before].Body);
        Assert.False(IsOpen);
    }

    /// <summary>As with a keyboard: what is selected goes with the first letter, and the box's own rules hold.</summary>
    [AvaloniaFact]
    public async Task TypesAtTheCaretAndDoneConfirms()
    {
        var answer = Ask("Old");
        Press(PadButton.A);
        Assert.Equal("[Old]", Shown);
        Type("no");
        Press(PadButton.Y);
        Type("w");
        Assert.Equal("no w|", Shown);
        Press(PadButton.LB, PadButton.LB, PadButton.X);
        Assert.Equal("n| w", Shown);
        Press(PadButton.RB, PadButton.LT);
        Type("A");
        Type("b");
        Assert.Equal("n Ab|w", Shown);
        Assert.False(answer.IsCompleted);
        Press(PadButton.Menu);
        Assert.True(answer.IsCompleted);
        Assert.Equal("n Abw", await answer);
        Assert.False(IsOpen);

        // The box is gone with its dialog: Enter mustn't count as held from then on.
        var next = _root.ConfirmAsync("Sure?", "", "Yes");
        Dispatcher.UIThread.RunJobs();
        _window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ConfirmButton").Focus();
        Press(PadButton.A);
        Assert.True(next.IsCompleted);
    }

    /// <summary>A popup that asks for a name is there to be typed in.</summary>
    [AvaloniaTheory]
    [InlineData("gamepad", true)]
    [InlineData("keyboard", false)]
    [InlineData("mouse", false)]
    public void OpensWithAPopupThatTheGamepadOpened(string usedLast, bool opens)
    {
        var answer = Ask("Old", () =>
        {
            Press(PadButton.Down);
            if (usedLast == "keyboard") _window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
            if (usedLast == "mouse") Click(_window, new Point(5, 5));
        });
        Assert.Equal(opens, IsOpen);
        if (opens)
        {
            Assert.Equal("[Old]", Shown);
            Press(PadButton.B);
        }

        // Closed, or not wanted: back on the box it waits for A.
        Press(PadButton.Down, PadButton.Up);
        Assert.Equal(("InputBox", false, false), (Box.Name, IsOpen, answer.IsCompleted));
    }

    [AvaloniaFact]
    public void GoesOnAfterANameUpToItsLongestLength()
    {
        _ = Ask(new string('a', 200));
        Box.ClearSelection();
        Box.CaretIndex = 0; // as in a box nobody has been in
        Press(PadButton.A, PadButton.A);
        Assert.Equal(200, Box.Text!.Length);
        Press(PadButton.X, PadButton.A);
        Assert.Equal(new string('a', 199) + "f", Box.Text);
    }

    [AvaloniaTheory]
    [InlineData("B")]
    [InlineData("Esc")]
    [InlineData("a click beside it")]
    public void ClosingItKeepsTheTextAndDoesNothingElse(string how)
    {
        var answer = Ask("");
        var box = Box;
        Press(PadButton.A);
        Type("d");
        switch (how)
        {
            case "B":
                Press(PadButton.B);
                break;
            case "Esc":
                for (var i = 0; i < 3; i++) _window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null); // held
                _window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
                break;
            default:
                Click(Keyboard!, new Point(5, 5));
                break;
        }
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((false, "d", box, false), (IsOpen, box.Text, Box, answer.IsCompleted));
        Press(PadButton.B);
        Assert.True(answer.IsCompleted);
    }

    [AvaloniaFact]
    public void TheMouseAndAKeyboardTypeIntoTheSameBox()
    {
        _ = Ask("");
        var box = Box;
        Press(PadButton.A);
        Click(Keys.Single(k => Label(k) == "t"), new Point(10, 10));
        _window.KeyTextInput("v");
        Assert.Equal(("tv", "tv|", box, "t"), (box.Text, Shown, Box, Label(Current)));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosesWhenItsBoxIsLeftOrGone(bool isGone)
    {
        _ = Ask("");
        Press(PadButton.A);
        Assert.True(IsOpen);
        if (isGone) _root.Dialog!.CancelCommand.Execute(null);
        else _window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(IsOpen);
    }

    /// <summary>At once: with another window in front no box has the focus, so waiting for it to be lost would leave the
    /// keyboard over the dialog.</summary>
    [AvaloniaFact]
    public async Task ClosesForADialogThatOpens()
    {
        using var nav = new NavWindow();
        await nav.StartAsync();
        _window = nav.Window;
        Press(PadButton.Y, PadButton.A);
        Assert.True(IsOpen);
        _ = nav.Fixture.Root.ConfirmAsync("Sure?", "", "Yes");
        Assert.False(IsOpen);
    }

    [AvaloniaFact]
    public async Task SearchFindsWhileTyping()
    {
        using var nav = new NavWindow();
        await nav.StartAsync();
        _window = nav.Window;
        Press(PadButton.Y, PadButton.A);
        Type("du");
        Assert.Equal("du", Assert.IsType<SearchViewModel>(nav.Page).Query);
        Press(PadButton.Menu);
        Assert.Equal((false, "QueryBox"), (IsOpen, Box.Name));
    }

    /// <summary>Another controller is picked up while it is open.</summary>
    [AvaloniaFact]
    public void ItsHintsNameTheButtonsOfTheControllerInUse()
    {
        _ = Ask("");
        var pads = new FakeGamepads();
        _window.UseGamepads(pads);
        Press(PadButton.A);
        List<string?> Hints() => [.. Keyboard!.GetVisualDescendants().OfType<PadButtonName>().Select(n => n.Text)];
        Assert.Equal(["A", "X", "Y", "LB", "RB", "LT", "RT", "≡", "B"], Hints());
        pads.Find(PadNames.Switch);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["B", "Y", "X", "L", "R", "ZL", "ZR", "+", "A"], Hints());
    }

    /// <summary>From the controller on: what was held for the page isn't held for the keyboard, nor the other way round.</summary>
    [AvaloniaFact]
    public void HeldButtonsRepeatWhereThatHelps()
    {
        _ = Ask("abcdef");
        var (pads, time) = (new FakeGamepads(), new FakeTimeProvider());
        _window.UseGamepads(pads, null, time);
        Box.ClearSelection();
        Box.CaretIndex = 6;
        void Pass() // three repeats
        {
            for (var i = 0; i < 6; i++)
            {
                time.Advance(TimeSpan.FromMilliseconds(100));
                Dispatcher.UIThread.RunJobs();
            }
        }
        void Hold(PadButton button)
        {
            pads.Down(button);
            Pass();
            pads.Up(button);
        }

        Hold(PadButton.A); // opens it, and types nothing
        Assert.Equal("abcdef|", Shown);
        Hold(PadButton.X);
        Assert.Equal("ab|", Shown);
        Hold(PadButton.LT); // one capital, not capitals and back
        Assert.Equal("F", Label(Current));
        pads.Down(PadButton.RB);
        _window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        time.Advance(TimeSpan.FromMilliseconds(450));
        Dispatcher.UIThread.RunJobs(); // on the page it would walk on to the next button
        Assert.Equal((false, "InputBox"), (IsOpen, Box.Name));
        pads.Up(PadButton.RB);
        Press(PadButton.A);
    }
}
