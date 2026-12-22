using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Player;
using Matinee.App.Navigation;

namespace Matinee.App.Tests;

/// <summary>The system draws the title bar: the window title says what's playing, back is over the page and in the player.</summary>
public sealed class SystemTitleBarTests
{
    private static (PlayerFixture Fixture, MainWindow Window) Open()
    {
        var f = new PlayerFixture();
        var window = new MainWindow { DataContext = f.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (f, window);
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Concat(root.GetLogicalDescendants().OfType<T>()).First(c => c.Name == name);

    [AvaloniaFact]
    public async Task SystemLayout()
    {
        var (f, window) = Open();
        using (f)
        {
            Assert.False(window.ExtendClientAreaToDecorationsHint);
            Assert.Equal("Matinee", window.Title);

            await f.OpenDetailsAsync();
            await f.PlayAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(f.Root.TitleText, window.Title);
            Assert.NotEqual("Matinee", window.Title);
        }
    }

    [AvaloniaFact]
    public async Task PageBackButtonShowsOnPushedPagesAndMovesNothingInTheRail()
    {
        var (f, window) = Open();
        using (f)
        {
            await f.OpenDetailsAsync();
            Dispatcher.UIThread.RunJobs();
            var back = Named<Button>(window, "PageBackButton");
            var toggle = Named<Button>(window, "RailToggle");
            var home = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is Features.Shell.RailItem { Label: "Home" });
            var rail = (toggle.TranslatePoint(default, window), home.TranslatePoint(default, window));
            Assert.True(back.IsVisible);
            back.Focus();
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            var next = Assert.IsType<Visual>(window.FocusManager!.GetFocusedElement(), exactMatch: false);
            Assert.True(Named<ContentControl>(window, "PageHost").IsVisualAncestorOf(next)); // Tab: Back, then the page
            Assert.False(Named<Button>(window, "WindowBackButton").IsVisible); // the shell has its own
            back.Command!.Execute(back.CommandParameter);
            Dispatcher.UIThread.RunJobs();

            Assert.False(f.Root.CanGoBack);
            Assert.False(back.IsVisible);
            Assert.Equal(rail, (toggle.TranslatePoint(default, window), home.TranslatePoint(default, window)));
        }
    }

    /// <summary>A screen without the rail (login, "Who's watching?") with a back of its own.</summary>
    private sealed class RailLessScreen(bool canGoBack) : ObservableObject, IBackNavigable
    {
        public int WentBack;
        public bool CanGoBack => canGoBack;
        public bool TryGoBack()
        {
            if (!canGoBack) return false;
            WentBack++;
            return true;
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScreensWithoutTheRailHaveABackButtonWhenTheyCanGoBack(bool canGoBack)
    {
        var screen = new RailLessScreen(canGoBack);
        var root = new RootViewModel(_ => screen, () => new RailLessScreen(false), TimeProvider.System, _ => screen);
        var window = new MainWindow { DataContext = root };
        window.Show();

        foreach (var show in new Action[]
        {
            () => root.ShowProfiles(new Features.Profiles.ProfilesRequest(Manage: true, Back: null)),
            () => root.ShowLogin(new Features.Login.LoginRequest(null, null)),
        })
        {
            show();
            Dispatcher.UIThread.RunJobs();

            var back = Named<Button>(window, "WindowBackButton");
            Assert.Equal(canGoBack, back.IsVisible);
            if (!canGoBack) continue;
            var before = screen.WentBack;
            back.Command!.Execute(back.CommandParameter);
            Assert.Equal(before + 1, screen.WentBack);
        }
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlayerBackButtonCloses(bool fullscreen)
    {
        using var f = new PlayerFixture();
        await f.OpenDetailsAsync();
        var player = await f.PlayAsync();
        if (fullscreen) player.ToggleFullscreenCommand.Execute(null);
        var controls = new PlayerOverlayView { DataContext = player };
        var window = new Window { Content = controls };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var back = Named<Button>(controls, "PlayerBackButton");
        Assert.True(back.IsVisible);
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)back.Command!).ExecuteAsync(null);

        Assert.Null(f.Root.Player);
        window.Close();
    }
}
