#if DEBUG
using System.Collections.Concurrent;
using Avalonia.Controls;
using Matinee.App.Platform.Windows;
using SDL;
using static SDL.SDL3;

namespace Matinee.App.Gamepads;

/// <summary>A controller that isn't there, for the skill <c>drive-with-fake-server</c>: window messages press its buttons, and from
/// SDL on everything is as with a real one. Never in a Release build.</summary>
public sealed partial class SdlGamepads
{
    private const uint Message = 0x8000 + 77; // WM_APP + 77: the button, and whether it is down
    private const int Axes = 100, Negative = 200; // 103 is axis 3 pushed right or down, 203 the other way

    private readonly ConcurrentQueue<(int Code, bool IsDown)> _madeUp = new();
    private SDL_JoystickID _madeUpPad;

    public void TakeMadeUpPresses(TopLevel window)
    {
        if (!OperatingSystem.IsWindows()) return;
        WndProcHookChain.Add(window, (nint _, uint msg, nint wParam, nint lParam, ref bool handled) =>
        {
            if (msg == Message) _madeUp.Enqueue(((int)wParam, lParam != 0));
            return 0;
        });
    }

    private unsafe void PressMadeUp(ICollection<SDL_JoystickID> open)
    {
        if (_madeUp.IsEmpty) return;
        if (_madeUpPad == 0)
        {
            SDL_VirtualJoystickDesc description = default;
            description.version = (uint)sizeof(SDL_VirtualJoystickDesc);
            description.type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD;
            (description.naxes, description.nbuttons) = (6, 15);
            // Another brand's, by its USB numbers: 054c:0ce6 is a PlayStation 5 controller, 057e:2009 a Switch Pro one.
            if (Environment.GetEnvironmentVariable("MATINEE_MADE_UP_PAD")?.Split(':') is [var vendor, var product])
                (description.vendor_id, description.product_id) = (Convert.ToUInt16(vendor, 16), Convert.ToUInt16(product, 16));
            _madeUpPad = SDL_AttachVirtualJoystick(&description);
            return;
        }
        if (!open.Contains(_madeUpPad) || !_madeUp.TryDequeue(out var press)) return;
        var pad = SDL_GetJoystickFromID(_madeUpPad);
        if (press.Code < Axes) SDL_SetJoystickVirtualButton(pad, press.Code, press.IsDown);
        else SDL_SetJoystickVirtualAxis(pad, press.Code % 100, !press.IsDown ? RestOf(press.Code) : press.Code >= Negative ? short.MinValue : short.MaxValue);

        static short RestOf(int code) => code % 100 >= 4 ? short.MinValue : (short)0; // a trigger rests at the low end
    }
}
#endif
