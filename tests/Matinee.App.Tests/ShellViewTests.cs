using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class ShellViewTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private Window? _window;

    public void Dispose()
    {
        _window?.Close();
        _f.Dispose();
    }

    private async Task<(ShellViewModel Shell, ShellView View)> ShowAsync(double width)
    {
        _f.Server.Libraries = [new MediaLibrary("m", "Movies", LibraryKind.Movies), new MediaLibrary("p", "Playlists", LibraryKind.Playlists)];
        var shell = new ShellViewModel(_f.Context);
        var view = new ShellView { DataContext = shell };
        _window = new Window { Width = width, Height = 800, Content = view };
        _window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();
        return (shell, view);
    }

    /// <summary>Where the icons in the rail are; the server's own mark moves, since the name under it goes.</summary>
    private static Point[] Icons(ShellView view) =>
        [.. view.FindControl<Border>("RailPanel")!.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
            .Where(p => p.IsEffectivelyVisible && p.FindAncestorOfType<Button>() is not { Name: "ServerButton" }).Select(p => p.TranslatePoint(default, view)!.Value)];

    [AvaloniaFact]
    public async Task OpeningTheRailMovesNoEntry()
    {
        var accounts = new FakeAccounts(new AccountEntry("b1", "Den", "bob", "http://b/", true));
        _f.Server.Libraries = [new MediaLibrary("m", "Movies", LibraryKind.Movies)];
        var shell = new ShellViewModel(_f.Context with { Accounts = accounts });
        var view = new ShellView { DataContext = shell };
        _window = new Window { Width = 1280, Height = 800, Content = view };
        _window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();
        view.FindControl<Border>("RailPanel")!.Classes.Remove("animated"); // each state at once, not on its way
        var open = Icons(view);
        var width = view.FindControl<Border>("RailPanel")!.Bounds.Width;

        shell.RailState.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.FindControl<Border>("RailPanel")!.Bounds.Width < width);
        Assert.Equal(open, Icons(view));
    }

    /// <summary>The profile and server buttons stood closer together than their neighbours, and nearer the line above them
    /// than the one below.</summary>
    [AvaloniaFact]
    public void TheOpenRailSpacesTheProfileAndServerLikeItsOtherEntries()
    {
        var accounts = new FakeAccounts(new AccountEntry("b1", "Den", "bob", "http://b/", true));
        var view = new ShellView { DataContext = new ShellViewModel(_f.Context with { Accounts = accounts, Profiles = new FakeProfiles() }) };
        _window = new Window { Width = 1280, Height = 800, Content = view };
        _window.Show();
        Dispatcher.UIThread.RunJobs();

        var names = view.FindControl<Border>("RailPanel")!.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains("railName")).ToDictionary(t => t.Text!, Middle);
        var (profile, server) = (Middle(view.FindControl<Button>("ProfileButton")!), Middle(view.FindControl<Button>("ServerButton")!));
        var lines = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("railDivider") && b.IsEffectivelyVisible)
            .Select(Middle).ToList();

        Assert.Equal(names["Settings"] - names["Refresh"], server - profile);
        Assert.Equal(profile - lines.Where(y => y < profile).Max(), lines.Where(y => y > server).Min() - server);
        Assert.Equal(server, names["Den"], tolerance: 1); // text of an odd height is centred to half a pixel

        double Middle(Visual v) => v.TranslatePoint(new Point(0, v.Bounds.Height / 2), view)!.Value.Y;
    }

    [AvaloniaFact]
    public async Task ANarrowWindowGetsASlimRailUntilItIsWideAgain()
    {
        var (shell, _) = await ShowAsync(900);
        Assert.False(shell.RailState.ShowsNames);

        _window!.Width = 1280;
        Dispatcher.UIThread.RunJobs();

        Assert.True(shell.RailState.ShowsNames);
    }

    /// <summary>With Home and Search fixed, the shortest window had no room left for a library.</summary>
    [AvaloniaFact]
    public async Task InAShortWindowHomeAndSearchScrollWithTheLibraries()
    {
        var (shell, view) = await ShowAsync(1280);
        var scroller = view.FindControl<ScrollViewer>("RailScroller")!;
        var home = Home();
        Assert.False(scroller.IsVisualAncestorOf(home));
        var place = home.TranslatePoint(default, view);

        _window!.Height = 480;
        Dispatcher.UIThread.RunJobs();
        Assert.True(scroller.IsVisualAncestorOf(Home()));
        Assert.Equal(place, Home().TranslatePoint(default, view));

        _window.Height = 800;
        Dispatcher.UIThread.RunJobs();
        Assert.False(scroller.IsVisualAncestorOf(Home()));
        Assert.Equal(place, Home().TranslatePoint(default, view));

        Button Home() => view.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == shell.Home && b.Classes.Contains("rail"));
    }

    [AvaloniaFact]
    public async Task AnOpenRailShowsATooltipOnlyForANameThatIsCutOff()
    {
        var (shell, view) = await ShowAsync(1280);
        _f.Server.Libraries = [new MediaLibrary("m", "Movies", LibraryKind.Movies), new MediaLibrary("a", "Anime with a very long library name", LibraryKind.Shows)];
        await shell.ReloadAllCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(ShowsTip(shell.Libraries[0]));
        Assert.True(ShowsTip(shell.Libraries[1]));

        shell.RailState.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ShowsTip(shell.Libraries[0]));

        bool ShowsTip(RailItem item)
        {
            var opening = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent);
            view.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == item && b.Classes.Contains("rail")).RaiseEvent(opening);
            return !opening.Cancel;
        }
    }

    [AvaloniaFact]
    public async Task OnlyLibrariesHaveAMenu()
    {
        var (shell, view) = await ShowAsync(1280);

        Assert.True(OpensMenu(shell.Libraries[0]));
        Assert.True(OpensMenu(shell.Collections[0]));
        Assert.False(OpensMenu(shell.Home));

        bool OpensMenu(RailItem item)
        {
            var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == item && b.Classes.Contains("rail"));
            button.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = InputElement.ContextRequestedEvent, Source = button });
            Dispatcher.UIThread.RunJobs();
            var opened = button.ContextMenu!.IsOpen;
            if (opened) Assert.All(button.ContextMenu.Items.OfType<MenuItem>(), m => Assert.NotNull(m.Command));
            button.ContextMenu.Close();
            return opened;
        }
    }
}
