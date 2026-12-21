using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Navigation;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>A notice with a button (Undo).</summary>
public sealed class NoticeActionTests
{
    private sealed class Screen : ObservableObject;

    private readonly RootViewModel _root = new(_ => new Screen(), () => new Screen(), new FakeTimeProvider());
    private int _undone;

    [Fact]
    public void TheButtonRunsOnceAndTheNoticeGoes()
    {
        _root.ShowNotice("Removed Dune.", "Undo", () => _undone++);
        Assert.Equal(("Removed Dune.", "Undo"), (_root.Notice, _root.NoticeAction));

        _root.RunNoticeActionCommand.Execute(null);
        _root.RunNoticeActionCommand.Execute(null);

        Assert.Equal(1, _undone);
        Assert.Null(_root.Notice);
        Assert.Null(_root.NoticeAction);
    }

    [Fact]
    public void AnotherNoticeTakesTheButtonAway()
    {
        _root.ShowNotice("Removed Dune.", "Undo", () => _undone++);
        _root.ShowNotice("Saved.");

        _root.RunNoticeActionCommand.Execute(null);

        Assert.Equal(0, _undone);
        Assert.Null(_root.NoticeAction);
    }

    [Fact]
    public void AScreenChangeTakesTheButtonAwayButKeepsAPlainNotice()
    {
        _root.ShowNotice("Removed Dune.", "Undo", () => _undone++);
        _root.ShowShell();
        Assert.Null(_root.Notice);

        _root.ShowNotice("Saved.");
        _root.ShowShell();
        Assert.Equal("Saved.", _root.Notice);
    }

    [AvaloniaFact]
    public void TheButtonShowsOnlyWithAnAction()
    {
        var window = new MainWindow { DataContext = _root };
        window.Show();
        _root.ShowNotice("Saved.");
        Dispatcher.UIThread.RunJobs();
        var button = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Single(b => b.Name == "NoticeButton");
        Assert.False(button.IsVisible);

        _root.ShowNotice("Removed Dune.", "Undo", () => _undone++);
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.IsVisible);
        Assert.Equal("Undo", button.Content);
        window.Close();
    }

    [Fact]
    public async Task APromptCanStartFromText()
    {
        var answer = _root.PromptAsync("Rename playlist", "Name", "Rename", "Marathon");
        Assert.Equal("Marathon", _root.Dialog!.Text);
        _root.Dialog.ConfirmCommand.Execute(null);
        Assert.Equal("Marathon", await answer);
    }
}
