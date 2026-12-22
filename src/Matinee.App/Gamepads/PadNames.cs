using CommunityToolkit.Mvvm.ComponentModel;

namespace Matinee.App.Gamepads;

/// <summary>What is printed on a controller's buttons, by position (see <see cref="PadButton"/>). PlayStation's shapes are
/// words here; <see cref="PadButtonName"/> draws them.</summary>
/// <param name="MenuInWords">With the word for it where only a sign is printed.</param>
public sealed record PadNames(string A, string B, string X, string Y, string LB, string RB, string LT, string RT,
    string Menu, string MenuInWords)
{
    public const string Cross = "Cross", Circle = "Circle", Square = "Square", Triangle = "Triangle";

    public static readonly PadNames Xbox = new("A", "B", "X", "Y", "LB", "RB", "LT", "RT", "≡", "Menu (≡)");
    public static readonly PadNames Switch = new("B", "A", "Y", "X", "L", "R", "ZL", "ZR", "+", "+");
    public static readonly PadNames PlayStation5 = new(Cross, Circle, Square, Triangle, "L1", "R1", "L2", "R2", "≡", "Options (≡)");
    public static readonly PadNames PlayStation4 = PlayStation5 with { Menu = "Options", MenuInWords = "Options" };
    public static readonly PadNames PlayStation3 = PlayStation5 with { Menu = "Start", MenuInWords = "Start" };

    public string Shoulders => $"{LB}, {RB}";
    public string Triggers => $"{LT}, {RT}";

    public string Of(PadButton button) => button switch
    {
        PadButton.A => A,
        PadButton.B => B,
        PadButton.X => X,
        PadButton.Y => Y,
        PadButton.LB => LB,
        PadButton.RB => RB,
        PadButton.LT => LT,
        PadButton.RT => RT,
        PadButton.Menu => Menu,
        _ => button.ToString(),
    };
}

/// <summary>The names to show now: those of the controller used last. On the UI thread.</summary>
public sealed partial class PadNamesInUse : ObservableObject
{
    [ObservableProperty] public partial PadNames Current { get; set; } = PadNames.Xbox;
}
