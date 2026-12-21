using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Controls;
using Matinee.App.Features.Settings;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Settings › Home's reordering in the real view: Alt+↑/↓ on a row, and dropping a dragged row. (Headless has
/// no drag source, so a drag is started here by its drop events, with the data the grip puts on it.)</summary>
public sealed class HomeLayoutSettingsViewTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private async Task<(Window, SettingsViewModel, ReorderList)> Shown()
    {
        _f.Server.Libraries = [new MediaLibrary("m", "Movies", LibraryKind.Movies)];
        var page = new SettingsViewModel(_f.Context) { Category = SettingsCategory.Home };
        await page.HomeLayout.LoadCommand.ExecutionTask!;
        var window = new Window { Width = 1100, Height = 900, Content = new SettingsView { DataContext = page } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.GetVisualDescendants().OfType<ReorderList>().Single(c => c.Name == "HomeRowsList");
        return (window, page, list);
    }

    private static string[] Ids(SettingsViewModel page) => [.. page.HomeLayout.Rows.Select(r => r.Id)];

    private static CheckBox BoxOf(ItemsControl list, int index) =>
        list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<CheckBox>().Single();

    [AvaloniaFact]
    public async Task AltDownMovesTheFocusedRowAndFocusStaysOnIt()
    {
        var (window, page, list) = await Shown();
        BoxOf(list, 0).Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["continue-watching", "next-up", "latest:m", "favorites:m"], Ids(page));
        var focused = Assert.IsType<CheckBox>(window.FocusManager!.GetFocusedElement());
        Assert.Equal("next-up", ((HomeRowSetting)focused.DataContext!).Id);

        window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["continue-watching", "latest:m", "next-up", "favorites:m"], Ids(page));

        window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["continue-watching", "next-up", "latest:m", "favorites:m"], Ids(page));
        window.Close();
    }

    [AvaloniaFact]
    public async Task PlainArrowsDontMoveRows()
    {
        var (window, page, list) = await Shown();
        BoxOf(list, 0).Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], Ids(page));
        window.Close();
    }

    [AvaloniaFact]
    public async Task DroppingARowInTheLowerHalfOfAnotherPutsItAfter()
    {
        var (window, page, list) = await Shown();
        var target = list.ContainerFromIndex(2)!; // latest:m
        var lower = target.TranslatePoint(new Point(20, target.Bounds.Height * 0.75), window)!.Value;
        var data = list.DataFor(page.HomeLayout.Rows[0]); // next-up

        window.DragDrop(lower, RawDragEventType.DragEnter, data, DragDropEffects.Move);
        window.DragDrop(lower, RawDragEventType.DragOver, data, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(":dropabove", list.ContainerFromIndex(3)!.Classes); // the gap after latest:m is the one above favorites:m

        window.DragDrop(lower, RawDragEventType.Drop, data, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["continue-watching", "latest:m", "next-up", "favorites:m"], Ids(page));
        Assert.All(list.GetRealizedContainers(), r => Assert.DoesNotContain(":dropabove", r.Classes));
        Assert.Equal(Ids(page), _f.Context.HomeLayout!.Load().Select(c => c.Id));
        window.Close();
    }

    [AvaloniaFact]
    public async Task OtherDropsAreIgnored()
    {
        var (window, page, list) = await Shown();
        var target = list.ContainerFromIndex(0)!;
        var point = target.TranslatePoint(new Point(20, 4), window)!.Value;
        var text = new DataTransfer();
        text.Add(DataTransferItem.CreateText("next-up"));

        window.DragDrop(point, RawDragEventType.DragEnter, text, DragDropEffects.Move);
        window.DragDrop(point, RawDragEventType.DragOver, text, DragDropEffects.Move);
        window.DragDrop(point, RawDragEventType.Drop, text, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["next-up", "continue-watching", "latest:m", "favorites:m"], Ids(page));
        Assert.All(list.GetRealizedContainers(), r => Assert.DoesNotContain(":dropabove", r.Classes));
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheGripDraws()
    {
        // Path.toolbar takes its stroke from a parent Button; the grip has none, so it must bring its own.
        var (window, _, list) = await Shown();

        var grip = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("grip"));
        var path = grip.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        var stroke = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(path.Stroke);
        Assert.NotEqual(0, stroke.Color.A);
        Assert.True(path.StrokeThickness > 0);
        Assert.True(path.Bounds.Width > 0 && path.Bounds.Height > 0);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EveryRowHasAGripAndNoArrowButtons()
    {
        var (window, _, list) = await Shown();

        for (var i = 0; i < 4; i++)
        {
            var row = list.ContainerFromIndex(i)!;
            Assert.Single(row.GetVisualDescendants().OfType<Control>(), c => c.Classes.Contains("grip"));
            Assert.DoesNotContain(row.GetVisualDescendants().OfType<Button>(), b => b is not Avalonia.Controls.Primitives.ToggleButton);
        }
        window.Close();
    }
}
