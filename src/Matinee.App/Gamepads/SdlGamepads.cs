using Avalonia.Threading;
using SDL;
using static SDL.SDL3;

namespace Matinee.App.Gamepads;

/// <summary>Reads controllers through SDL3, which knows most of them and gives them all one layout. The only file that knows
/// SDL. Every SDL call is made on one thread of its own: finding controllers takes a while, and must never hold up a
/// frame.</summary>
/// <remarks>Without SDL (its library is missing, or it can't start) there are no gamepads, and that is all.</remarks>
public sealed partial class SdlGamepads(Action<string, Exception> log) : IGamepadSource
{
    private const int ReadEveryMs = 8, LookEveryMs = 250; // with a controller (Windows makes it about 16), and while there is none

    private static readonly Lock Sdl = new(); // one reader at a time: the last one may still be closing
    private ManualResetEventSlim? _stop; // of the reader that runs

    public event Action<uint, PadNames>? Found;
    public event Action<uint, PadButton, bool>? ButtonChanged;
    public event Action<uint, PadAxis, double>? AxisChanged;
    public event Action<uint>? Lost;

    /// <summary>On the UI thread, like <see cref="Stop"/>.</summary>
    public void Start()
    {
        if (_stop is not null) return;
        var stop = _stop = new ManualResetEventSlim();
        new Thread(() =>
        {
            lock (Sdl) Run(stop);
            stop.Dispose();
        }) { IsBackground = true, Name = "Gamepads" }.Start();
    }

    /// <summary>Lets go of every controller, soon: SDL may be busy looking for them.</summary>
    public void Stop()
    {
        _stop?.Set();
        _stop = null;
    }

    public void Dispose() => Stop();

    private void Run(ManualResetEventSlim stop)
    {
        try
        {
            if (stop.IsSet) return;
            // SDL has no window here to tell it whether Matinee is in front. GamepadInput sees to that.
            SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1"u8);
            // It would speed up Windows' timer for as long as Matinee runs, with no controller too, which costs battery.
            SDL_SetHint(SDL_HINT_TIMER_RESOLUTION, "0"u8);
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD)) throw new InvalidOperationException("SDL can't start: " + SDL_GetError());
            try
            {
                Read(stop);
            }
            finally
            {
                SDL_Quit();
            }
        }
        catch (Exception e)
        {
            log("gamepads", e);
        }
    }

    private unsafe void Read(ManualResetEventSlim stop)
    {
        var open = new Dictionary<SDL_JoystickID, nint>();
#if DEBUG
        _madeUpPad = 0; // it went with the last reader
        _madeUp.Clear();
#endif
        do
        {
#if DEBUG
            PressMadeUp(open.Keys);
#endif
            SDL_Event e;
            while (SDL_PollEvent(&e))
            {
                switch (e.Type)
                {
                    case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
                        if (open.ContainsKey(e.gdevice.which) || SDL_OpenGamepad(e.gdevice.which) is var pad && pad == null) break;
                        open[e.gdevice.which] = (nint)pad;
                        var (found, names) = ((uint)e.gdevice.which, NamesOf(SDL_GetGamepadType(pad)));
                        Dispatcher.UIThread.Post(() => Found?.Invoke(found, names), DispatcherPriority.Input);
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED:
                        if (open.Remove(e.gdevice.which, out var gone)) SDL_CloseGamepad((SDL_Gamepad*)gone);
                        Lose(e.gdevice.which);
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN or SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP:
                        if (ButtonOf(e.gbutton.Button) is not { } button) break;
                        var (from, isDown) = ((uint)e.gbutton.which, e.Type == SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN);
                        Dispatcher.UIThread.Post(() => ButtonChanged?.Invoke(from, button, isDown), DispatcherPriority.Input);
                        break;
                    case SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION:
                        if (AxisOf(e.gaxis.Axis) is not { } axis) break;
                        var (of, value) = ((uint)e.gaxis.which, Math.Max(-1, e.gaxis.value / (double)short.MaxValue));
                        Dispatcher.UIThread.Post(() => AxisChanged?.Invoke(of, axis, value), DispatcherPriority.Input);
                        break;
                }
            }
        }
        while (!stop.Wait(open.Count > 0 ? ReadEveryMs : LookEveryMs));

        foreach (var (id, pad) in open)
        {
            SDL_CloseGamepad((SDL_Gamepad*)pad);
            Lose(id);
        }

        void Lose(SDL_JoystickID id) => Dispatcher.UIThread.Post(() => Lost?.Invoke((uint)id), DispatcherPriority.Input);
    }

    /// <summary>SDL knows what is printed on the four buttons that differ most, and only on those.</summary>
    internal static PadNames NamesOf(SDL_GamepadType type)
    {
        var others = type switch
        {
            SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 => PadNames.PlayStation3,
            SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 => PadNames.PlayStation4,
            SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => PadNames.PlayStation5,
            SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT
                or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT
                or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR => PadNames.Switch,
            _ => PadNames.Xbox,
        };
        return others with
        {
            A = Printed(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH) ?? others.A,
            B = Printed(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST) ?? others.B,
            X = Printed(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST) ?? others.X,
            Y = Printed(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH) ?? others.Y,
        };

        string? Printed(SDL_GamepadButton button) => SDL_GetGamepadButtonLabelForType(type, button) switch
        {
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_A => "A",
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_B => "B",
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_X => "X",
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_Y => "Y",
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CROSS => PadNames.Cross,
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_CIRCLE => PadNames.Circle,
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_SQUARE => PadNames.Square,
            SDL_GamepadButtonLabel.SDL_GAMEPAD_BUTTON_LABEL_TRIANGLE => PadNames.Triangle,
            _ => null,
        };
    }

    private static PadButton? ButtonOf(SDL_GamepadButton button) => button switch
    {
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP => PadButton.Up,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN => PadButton.Down,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT => PadButton.Left,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT => PadButton.Right,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH => PadButton.A,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST => PadButton.B,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST => PadButton.X,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH => PadButton.Y,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER => PadButton.LB,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER => PadButton.RB,
        SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START => PadButton.Menu,
        _ => null,
    };

    private static PadAxis? AxisOf(SDL_GamepadAxis axis) => axis switch
    {
        SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX => PadAxis.LeftX,
        SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY => PadAxis.LeftY,
        SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY => PadAxis.RightY,
        SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER => PadAxis.LT,
        SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER => PadAxis.RT,
        _ => null,
    };
}
