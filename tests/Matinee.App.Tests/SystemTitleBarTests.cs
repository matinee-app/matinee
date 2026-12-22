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

    [AvaloniaTheory]
    [InlineData(Core.MediaItemKind.Season)]
    [InlineData(Core.MediaItemKind.Collection)]
    [InlineData(Core.MediaItemKind.Playlist)]
    public async Task BackLinesUpWithThePageAndCoversNothing(Core.MediaItemKind kind)
    {
        var (f, window) = Open();
        using (f)
        {
            await f.OpenDetailsAsync();
            f.ShellVm.Open(ShellFixture.Item("Title", kind, seriesId: "s1"));
            Dispatcher.UIThread.RunJobs();

            var back = BoundsIn(Named<Button>(window, "PageBackButton"));
            var page = Named<ContentControl>(window, "PageHost").GetVisualDescendants();
            var shown = page.Where(v => v is TextBlock { Text: not (null or "") } or Button or ComboBox && v.IsEffectivelyVisible).ToList();
            Assert.Contains(shown, v => v is TextBlock { Text: "Title" });
            Assert.DoesNotContain(shown, v => BoundsIn(v).Intersects(back));

            // Its left edge is that of what stands below it, and the title beside it (a season's has two lines) is centred on it.
            Assert.Equal(back.X, shown.Select(BoundsIn).Where(b => b.Y >= back.Bottom).Min(b => b.X));
            var title = shown.Where(v => v is TextBlock && v.GetVisualAncestors().Append(v).OfType<Control>().Any(c => c.Classes.Contains("pageTitle")))
                .Select(BoundsIn).Aggregate((a, b) => a.Union(b));
            Assert.Equal(back.Center.Y, title.Center.Y, tolerance: 1);

            Rect BoundsIn(Visual v) => new(v.TranslatePoint(default, window)!.Value, v.Bounds.Size);
        }
    }

    /// <summary>A collection has the fullest header: its title, buttons, sorting and filters once ran into each other when
    /// the rail opened.</summary>
    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(900)] // the slim rail; the tests' stand-in font is about twice as wide as the real one
    public async Task ACollectionsHeaderNeverOverlapsItself(double width)
    {
        var (f, window) = Open();
        using (f)
        {
            window.Width = width;
            await f.OpenDetailsAsync();
            f.ShellVm.Open(ShellFixture.Item("A collection with quite a long title", Core.MediaItemKind.Collection));
            Dispatcher.UIThread.RunJobs();

            var header = Named<ContentControl>(window, "PageHost").GetVisualDescendants().OfType<Control>()
                .Where(c => c is Button or ComboBox or TextBlock { Text: "A collection with quite a long title" } && c.IsEffectivelyVisible)
                .Where(c => c.FindAncestorOfType<Button>() is null && c.FindAncestorOfType<ComboBox>() is null)
                .Select(c => new Rect(c.TranslatePoint(default, window)!.Value, c.Bounds.Size)).ToList();
            Assert.True(header.Count > 5);
            Assert.All(header, (a, i) => Assert.DoesNotContain(header.Skip(i + 1), b => a.Intersects(b)));
            Assert.All(header, a => Assert.InRange(a.Right, 0, width));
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
