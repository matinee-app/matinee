using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Cards;
using Matinee.App.Navigation;
using Matinee.Core;
using Matinee.Tests.Fakes;

namespace Matinee.App.Tests;

/// <summary>The app's own window over a fake server, driven with the keyboard.</summary>
public sealed class NavWindow : IDisposable
{
    public PlayerFixture Fixture { get; } = new();
    public FakeMediaServer Server => Fixture.Shell.Server;
    public MainWindow Window { get; private set; } = null!;
    public PageViewModel Page => Fixture.ShellVm.Pages.Current!;

    public static MediaItem Movie(int i) => new($"m{i}", $"Movie {i}", MediaItemKind.Movie, null, null, null, null, null, null, false);

    public static List<MediaItem> Movies(int from, int count) => [.. Enumerable.Range(from, count).Select(Movie)];

    /// <summary>Shows the shell on Home.</summary>
    public async Task StartAsync(double width = 1280, double height = 800)
    {
        Fixture.Root.ShowShell();
        Window = new MainWindow { DataContext = Fixture.Root, Width = width, Height = height };
        Window.Show();
        await Fixture.ShellVm.StartAsync();
        await SettleAsync();
    }

    /// <summary>Lets the current page finish loading and lays it out.</summary>
    public async Task SettleAsync()
    {
        Dispatcher.UIThread.RunJobs();
        if (Page.CurrentLoad is { } load) await load;
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>One press. Nothing is laid out after it: two in a row are as fast as a user can be.</summary>
    public void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var window = KeyWindow; // the press may close a menu
        Down(key, modifiers);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }

    public void Down(Key key, RawInputModifiers modifiers = RawInputModifiers.None) =>
        KeyWindow.KeyPress(key, modifiers, PhysicalKey.None, null);

    public void Up(Key key) => KeyWindow.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);

    /// <summary>What gets the keys: an open menu is a window of its own.</summary>
    private TopLevel KeyWindow => (Focused is { } focused ? TopLevel.GetTopLevel(focused) : null) ?? Window;

    /// <summary>Clicks near the control's corner: a card has its play button in the middle.</summary>
    public void Click(Control control)
    {
        var at = control.TranslatePoint(new Point(12, 12), Window)!.Value;
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
    }

    /// <summary>Turns the wheel over the page, down by default, and lays out after each step.</summary>
    public async Task WheelAsync(int steps, int direction = -1)
    {
        for (var i = 0; i < steps; i++)
        {
            Window.MouseWheel(new Point(600, 400), new Vector(0, 3 * direction));
            await SettleAsync();
        }
    }

    public Control? Focused => Window.FocusManager!.GetFocusedElement() as Control;

    /// <summary>The id of the title whose card has focus.</summary>
    public string? FocusedId => (Focused?.DataContext as MediaCardViewModel)?.Item.Id;

    public void Focus(string id) => Card(id).Focus(NavigationMethod.Directional);

    public Task UntilFocusedAsync(string id) => Wait.Until(() =>
    {
        Dispatcher.UIThread.RunJobs();
        return FocusedId == id;
    }, $"focus on {id}");

    public Button Card(string id) => Window.GetVisualDescendants().OfType<Button>()
        .First(b => b.Classes.Contains("card") && b.IsEffectivelyVisible && (b.DataContext as MediaCardViewModel)?.Item.Id == id);

    public void Dispose() => Fixture.Dispose();
}
