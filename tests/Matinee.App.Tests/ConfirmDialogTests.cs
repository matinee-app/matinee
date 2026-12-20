using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Navigation;

namespace Matinee.App.Tests;

public sealed class ConfirmDialogTests
{
    private sealed class Screen : ObservableObject;

    private static RootViewModel NewRoot() => new(_ => new Screen(), () => new Screen(), TimeProvider.System);

    [Fact]
    public async Task ConfirmAnswersTrueOnConfirmAndFalseOnCancel()
    {
        var root = NewRoot();

        var yes = root.ConfirmAsync("Sign out of Home?", "Message", "Sign out");
        Assert.Equal("Sign out of Home?", root.Dialog!.Title);
        Assert.Equal("Message", root.Dialog.Message);
        Assert.Equal("Sign out", root.Dialog.ConfirmLabel);
        root.Dialog.ConfirmCommand.Execute(null);
        Assert.True(await yes);
        Assert.Null(root.Dialog);

        var no = root.ConfirmAsync("t", "m", "c");
        root.Dialog!.CancelCommand.Execute(null);
        Assert.False(await no);
        Assert.Null(root.Dialog);
    }

    [Fact]
    public async Task PromptReturnsTrimmedText()
    {
        var root = NewRoot();

        var answer = root.PromptAsync("New playlist", "Name", "Create");
        var dialog = root.Dialog!;
        Assert.True(dialog.HasInput);
        Assert.Equal("Name", dialog.Placeholder);
        Assert.Equal("Create", dialog.ConfirmLabel);
        dialog.Text = "  Marathon ";
        dialog.ConfirmCommand.Execute(null);

        Assert.Equal("Marathon", await answer);
        Assert.Null(root.Dialog);
    }

    [Fact]
    public async Task PromptCancelReturnsNull()
    {
        var root = NewRoot();

        var answer = root.PromptAsync("New playlist", "Name", "Create");
        root.Dialog!.Text = "Marathon";
        root.Dialog.CancelCommand.Execute(null);

        Assert.Null(await answer);
    }

    [Fact]
    public void PromptConfirmDisabledWhileBlank()
    {
        var root = NewRoot();
        _ = root.PromptAsync("New playlist", "Name", "Create");
        var dialog = root.Dialog!;

        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        dialog.Text = "   ";
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        dialog.Text = "M";
        Assert.True(dialog.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task SecondPromptWhileOpenReturnsNull()
    {
        var root = NewRoot();
        _ = root.ConfirmAsync("one", "m", "c");

        Assert.Null(await root.PromptAsync("New playlist", "Name", "Create"));
    }

    [Fact]
    public void ConfirmHasNoInput()
    {
        var root = NewRoot();
        _ = root.ConfirmAsync("one", "m", "c");

        Assert.False(root.Dialog!.HasInput);
        Assert.True(root.Dialog.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task ASecondConfirmWhileOneIsOpenAnswersFalse()
    {
        var root = NewRoot();
        var first = root.ConfirmAsync("one", "m", "c");
        var open = root.Dialog;

        Assert.False(await root.ConfirmAsync("two", "m", "c"));
        Assert.Same(open, root.Dialog);
        Assert.False(first.IsCompleted);

        open!.ConfirmCommand.Execute(null);
        Assert.True(await first);
    }

    [Fact]
    public async Task ShowingLoginClosesAnOpenDialogWithFalse()
    {
        var root = NewRoot();
        root.ShowShell();
        var answer = root.ConfirmAsync("t", "m", "c");

        root.ShowLogin(new Matinee.App.Features.Login.LoginRequest(null, null));

        Assert.False(await answer);
        Assert.Null(root.Dialog);
    }

    [AvaloniaFact]
    public async Task OpeningThePlayerClosesAnOpenDialogWithFalse()
    {
        using var f = new PlayerFixture();
        await f.OpenDetailsAsync();
        var answer = f.Root.ConfirmAsync("t", "m", "c");
        Assert.NotNull(f.Root.Dialog);

        await f.PlayAsync();

        Assert.False(await answer);
        Assert.Null(f.Root.Dialog);
    }

    private static (MainWindow Window, RootViewModel Root, Task<bool> Answer) OpenDialog()
    {
        var root = NewRoot();
        root.ShowShell();
        var window = new MainWindow { DataContext = root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var answer = root.ConfirmAsync("Sign out of Home?", "m", "Sign out");
        Dispatcher.UIThread.RunJobs();
        return (window, root, answer);
    }

    [AvaloniaFact]
    public async Task EscapeCancelsTheDialog()
    {
        var (window, root, answer) = OpenDialog();

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.False(await answer);
        Assert.Null(root.Dialog);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingTheBackdropCancels()
    {
        var (window, root, answer) = OpenDialog();

        window.MouseDown(new Point(8, 8), MouseButton.Left);
        window.MouseUp(new Point(8, 8), MouseButton.Left);

        Assert.False(await answer);
        Assert.Null(root.Dialog);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ClickingTheCardDoesNotCancel()
    {
        var (window, root, answer) = OpenDialog();
        var card = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "Card");
        var at = card.TranslatePoint(new Point(10, 10), window)!.Value;

        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);

        Assert.False(answer.IsCompleted);
        Assert.NotNull(root.Dialog);
        root.Dialog!.CancelCommand.Execute(null);
        await answer;
        window.Close();
    }

    [AvaloniaFact]
    public async Task FocusStartsOnCancel()
    {
        var (window, root, answer) = OpenDialog();

        var focused = window.FocusManager!.GetFocusedElement();
        Assert.Equal("CancelButton", (focused as Control)?.Name);

        root.Dialog!.CancelCommand.Execute(null);
        await answer;
        window.Close();
    }

    [AvaloniaFact]
    public async Task EnterOnOpenDoesNotConfirm()
    {
        var (window, root, answer) = OpenDialog();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(await answer); // Enter pressed the focused Cancel
        Assert.Null(root.Dialog);
        window.Close();
    }
}
