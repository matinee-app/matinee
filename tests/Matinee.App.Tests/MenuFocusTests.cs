using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Matinee.App.Focusing;

namespace Matinee.App.Tests;

/// <summary>A button's menu of choices (profiles, servers) with the keyboard.</summary>
public sealed class MenuFocusTests
{
    [AvaloniaFact]
    public void OpensOnTheCurrentChoiceMovesWithTheArrowsAndGivesTheFocusBack()
    {
        Button Choice(string name) => new() { Name = name, Content = name };
        var (a, b, c) = (Choice("a"), Choice("b"), Choice("c"));
        NavGroup.SetIsStart(b, true);
        var choices = new StackPanel { Children = { a, b, c } };
        var button = new Button { Content = "Menu", Flyout = new Flyout { Content = choices } };
        MenuFocus.SetIsMenu(choices, true);
        var window = new Window { Content = button, Width = 400, Height = 300 };
        window.Show();
        button.Focus(NavigationMethod.Tab);

        Press(Key.Enter);
        Assert.Same(b, Focused());
        Assert.Contains(":focus-visible", b.Classes);
        Press(Key.Down);
        Assert.Same(c, Focused());
        Press(Key.Down);
        Assert.Same(c, Focused());
        Press(Key.Up);
        Press(Key.Up);
        Assert.Same(a, Focused());
        Press(Key.Escape);
        Assert.False(button.Flyout.IsOpen);
        Assert.Same(button, Focused());

        var middle = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.Flyout.IsOpen);
        Assert.DoesNotContain(":focus-visible", b.Classes);

        object? Focused() => window.FocusManager!.GetFocusedElement();

        void Press(Key key)
        {
            var top = TopLevel.GetTopLevel(Focused() as Control) ?? window;
            top.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            top.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
