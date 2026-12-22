namespace Matinee.App.Gamepads;

/// <summary>Reads the controllers. Says what they do, on the UI thread, whether or not Matinee is in front.</summary>
public interface IGamepadSource : IDisposable
{
    /// <summary>A controller is there, with what is printed on its buttons. Comes before anything it does.</summary>
    event Action<uint, PadNames>? Found;

    /// <summary>The controller, the button, and whether it is down.</summary>
    event Action<uint, PadButton, bool>? ButtonChanged;

    /// <summary>The controller, the axis, and its value: -1 to 1, a trigger 0 to 1.</summary>
    event Action<uint, PadAxis, double>? AxisChanged;

    /// <summary>A controller was switched off or unplugged, perhaps with buttons down.</summary>
    event Action<uint>? Lost;
}
