using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Player;
using Matinee.App.Features.Shell;
using Matinee.App.Focusing;
using Matinee.App.Gamepads;
using Matinee.App.Navigation;
using Matinee.App.Platform;
using Matinee.App.Shortcuts;

namespace Matinee.App;

/// <summary>
/// Where a gamepad's presses go. Outside the player a press is the press of the key that does the same, given to whatever has
/// the focus: dialogs, dropdowns, menus and forms then do exactly what they do for the keyboard. It isn't quite a key: the
/// user's own shortcuts don't hear of it.
/// </summary>
public partial class MainWindow
{
    private GamepadInput? _gamepad;
    private PadNamesInUse _padNames = new();
    private readonly Dictionary<PadButton, (Key Key, KeyModifiers Modifiers)> _padKeys = []; // down now
    private IKeepAwake? _keepAwake;
    private bool _xIsHeld;

    private ScreenKeyboard? _screenKeyboard;

    private bool _gamepadWasLast; // of all that Matinee can be used with
    private ConfirmDialogViewModel? _typedIn; // the popup whose box had the focus already

    private bool TypesOnScreen => _screenKeyboard is { IsOpen: true };

    public void UseGamepads(IGamepadSource source, IKeepAwake? keepAwake = null, TimeProvider? time = null, PadNamesInUse? names = null)
    {
        _padNames = names ?? _padNames;
        _keepAwake = keepAwake;
        _gamepad = new GamepadInput(time ?? TimeProvider.System, work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input), _padNames)
        {
            Repeats = button => TypesOnScreen ? ScreenKeyboard.Repeats(button) : GamepadInput.RepeatsOnAPage(button),
        };
        _gamepad.Attach(source);
        _gamepad.Pressed += OnPad;
        _gamepad.Released += OnPadReleased;
        ListenWhenInFront();
    }

    /// <summary>Only while Matinee is in front, whichever of its windows that is.</summary>
    private void ListenWhenInFront()
    {
        if (_gamepad is not null) _gamepad.IsListening = IsActive || OwnedWindows.Any(w => w.IsActive);
    }

    // Once the change is over: one of the player's windows is deactivated before the other is activated.
    private static void WatchActivation() => IsActiveProperty.Changed.AddClassHandler<Window>((window, _) =>
        Dispatcher.UIThread.Post(() => ((window as MainWindow) ?? window.Owner as MainWindow)?.ListenWhenInFront()));

    /// <summary>A button was pressed, or is still held: the way in for everything a gamepad does.</summary>
    internal void OnPad(PadButton button, bool isRepeat)
    {
        if (Root is not { } root) return;
        _keepAwake?.Touch();
        _gamepadWasLast = true;
        if (button == PadButton.X) _xIsHeld = true;
        if (root is { Player: { } player, Dialog: null })
        {
            PressInPlayer(player, button, isRepeat);
            return;
        }
        if (TypesOnScreen)
        {
            _screenKeyboard!.Handle(button);
            return;
        }
        if (root.Shortcuts.IsRecording)
        {
            if (button == PadButton.B) PressKey(button); // Esc: no key after all
            return;
        }
        var focused = FocusManager?.GetFocusedElement() as Control;
        switch (button)
        {
            case PadButton.Y:
                if (root is { Dialog: null, Current: ShellViewModel shell } && !IsInMenu(focused))
                {
                    InputWas(keyboard: true);
                    shell.Run(AppCommand.Search);
                }
                break;
            case PadButton.A when focused is null:
                PressKey(PadButton.Down); // shows where the user is
                ReleaseKey(PadButton.Down);
                break;
            case PadButton.A when focused is TextBox { IsReadOnly: false } box:
                TypeOnScreen(box);
                break;
            case PadButton.A or PadButton.X when focused is TextBox:
                break; // Enter would send the form, and Delete a letter
            default:
                PressKey(button, isRepeat);
                break;
        }
    }

    /// <summary>A popup that asks for a name is there to be typed in: opened with the gamepad, it brings the keyboard along.
    /// Once: closed again, the keyboard waits for A as anywhere.</summary>
    private void OnBoxFocused(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not TextBox box || Root?.Dialog is not { HasInput: true } dialog || dialog == _typedIn) return;
        _typedIn = dialog;
        if (!_gamepadWasLast) return;
        Dispatcher.UIThread.Post(() => // the popup selects its text first
        {
            if (Root?.Dialog == dialog && box.IsFocused && !TypesOnScreen) TypeOnScreen(box);
        });
    }

    private void TypeOnScreen(TextBox box)
    {
        if (_screenKeyboard is null)
        {
            _screenKeyboard = new ScreenKeyboard(_padNames);
            Grid.SetRowSpan(_screenKeyboard, 2);
            Layers.Children.Add(_screenKeyboard);
            // What is held as it opens or closes was pressed for the other: B held to close it mustn't leave the page too.
            _screenKeyboard.IsOpenChanged += () => _gamepad?.LetGo();
        }
        InputWas(keyboard: true);
        _screenKeyboard.Open(box);
    }

    private static void PressInPlayer(PlayerViewModel player, PadButton button, bool isRepeat)
    {
        switch (button)
        {
            case PadButton.Y:
                player.Execute(PlayerCommand.ToggleFullscreen);
                break;
            case PadButton.VolumeUp or PadButton.VolumeDown:
                player.StepVolume(button == PadButton.VolumeUp ? 1 : -1);
                break;
            case var _ when PadKeys.ActionOf(button) is { } action:
                player.Input.Handle(action, isRepeat);
                break;
        }
    }

    internal void OnPadReleased(PadButton button)
    {
        if (button == PadButton.X) _xIsHeld = false;
        ReleaseKey(button);
    }

    private bool IsInMenu(Control? focused) => GetValue(MenuFocus.HasPanelProperty)
        || (focused is not null && (TopLevel.GetTopLevel(focused) is PopupRoot || focused.FindAncestorOfType<OverlayPopupHost>() is not null));

    private void PressKey(PadButton button, bool isRepeat = false)
    {
        // Held on, it stays what it was: X let go first, Down doesn't start to walk away from the row.
        if (!isRepeat || !_padKeys.TryGetValue(button, out var key))
        {
            if (PadKeys.KeyOf(button, _xIsHeld) is not { } now) return;
            _padKeys[button] = key = now;
        }
        Raise(KeyDownEvent, key);
    }

    private void ReleaseKey(PadButton button)
    {
        if (_padKeys.Remove(button, out var key)) Raise(KeyUpEvent, key);
    }

    /// <summary>To what has the focus, as Avalonia gives it a real key: in an open menu too, which is a window of its own.</summary>
    private void Raise(RoutedEvent<KeyEventArgs> what, (Key Key, KeyModifiers Modifiers) key)
    {
        var target = FocusManager?.GetFocusedElement() as InputElement ?? this;
        target.RaiseEvent(new PadKeyEventArgs { RoutedEvent = what, Source = target, Key = key.Key, KeyModifiers = key.Modifiers });
    }
}
