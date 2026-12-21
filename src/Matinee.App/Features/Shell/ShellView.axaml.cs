using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Matinee.App.Diagnostics;
using Matinee.App.Shortcuts;

namespace Matinee.App.Features.Shell;

public partial class ShellView : UserControl
{
    public ShellView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
    }

    /// <summary>The shell's shortcuts. Most wait until the focused control has passed on the key, so a text box keeps its
    /// editing keys; those that beat text editing go first (<see cref="KeyChord.BeatsTextEditing"/>).</summary>
    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not ShellViewModel shell || shell.Shortcuts.IsRecording || !IsEffectivelyVisible) return;
        var chord = KeyChord.From(e.Key, e.KeyModifiers, e.PhysicalKey);
        if (chord.BeatsTextEditing != (e.Route == RoutingStrategies.Tunnel)) return;
        if (shell.Shortcuts.Set.Find(ShortcutGroup.App, chord)?.App is { } command && shell.Run(command)) e.Handled = true;
    }

    /// <summary>Choosing a row or Add a server closes the flyout, once the click is done: a button raises Click before it
    /// reads its command, and hiding the flyout here would take the button out of the tree and its bound command with
    /// it, so the click would do nothing.</summary>
    private void OnServerFlyoutClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ServerButton.Flyout?.Hide());

    private void OnProfileFlyoutClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ProfileButton.Flyout?.Hide());

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // After the first frame: the window paints before any request goes to the server.
        if (DataContext is ShellViewModel shell)
            Dispatcher.UIThread.Post(() => shell.StartAsync().Forget(), DispatcherPriority.Background);
    }
}
