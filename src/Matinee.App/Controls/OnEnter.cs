using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Matinee.App.Controls;

/// <summary>What Enter does in a text box. Not a key binding: those run before the window sees the key, which then can't tell
/// a press from an Enter still held from the screen before.</summary>
public static class OnEnter
{
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<TextBox, ICommand?>("Command", typeof(OnEnter));

    /// <summary>The form's next box, where the on-screen keyboard's Done goes on to instead.</summary>
    public static readonly AttachedProperty<TextBox?> NextProperty =
        AvaloniaProperty.RegisterAttached<TextBox, TextBox?>("Next", typeof(OnEnter));

    static OnEnter() => InputElement.KeyDownEvent.AddClassHandler<TextBox>((box, e) =>
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || GetCommand(box) is not { } command || !command.CanExecute(null)) return;
        command.Execute(null);
        e.Handled = true;
    });

    public static ICommand? GetCommand(TextBox box) => box.GetValue(CommandProperty);
    public static void SetCommand(TextBox box, ICommand? value) => box.SetValue(CommandProperty, value);
    public static TextBox? GetNext(TextBox box) => box.GetValue(NextProperty);
    public static void SetNext(TextBox box, TextBox? value) => box.SetValue(NextProperty, value);
}
