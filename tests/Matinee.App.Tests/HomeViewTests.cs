using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Home;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class HomeViewTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    [AvaloniaFact]
    public async Task RowTitleMenuHidesTheRow()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s")];
        var home = new HomeViewModel(_f.Context, new ShellViewModel(_f.Context));
        await home.OnNavigatedToAsync(CancellationToken.None);
        var window = new Window { Width = 1200, Height = 900, Content = new HomeView { DataContext = home } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var title = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Next Up");
        var menu = Assert.IsType<ContextMenu>(title.ContextMenu);
        menu.Open(title);
        Dispatcher.UIThread.RunJobs();
        var hide = menu.Items.OfType<MenuItem>().Single(m => (string?)m.Header == "Hide this row");
        Assert.NotNull(hide.Command);
        hide.Command!.Execute(hide.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        menu.Close();
        window.Close();

        Assert.Empty(home.Rows);
        Assert.False(_f.Context.HomeLayout!.Load().Single(c => c.Id == "next-up").Visible);
    }
}
