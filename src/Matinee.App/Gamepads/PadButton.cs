namespace Matinee.App.Gamepads;

/// <summary>A gamepad's buttons by position: A is the bottom one on every brand. A direction may be the D-pad or the left
/// stick; the volume is the right stick, up and down.</summary>
public enum PadButton { Up, Down, Left, Right, A, B, X, Y, LB, RB, LT, RT, Menu, VolumeUp, VolumeDown }

/// <summary>What gives a value and not just "down". Right and down are positive.</summary>
public enum PadAxis { LeftX, LeftY, RightY, LT, RT }
