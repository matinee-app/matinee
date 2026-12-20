using System.Globalization;

namespace Matinee.Core.Playback;

/// <summary>The player's speed range: 0.5× to 2× in quarter steps. mpv corrects the pitch (its default), so voices
/// keep their pitch at any speed.</summary>
public static class PlaybackSpeed
{
    public const double Min = 0.5;
    public const double Max = 2;
    public const double Normal = 1;

    public static IReadOnlyList<double> Steps { get; } = [0.5, 0.75, 1, 1.25, 1.5, 1.75, 2];

    /// <summary>Tolerance for "on a step": mpv reports the double it was given, but a rounding wobble must not skip one.</summary>
    private const double Epsilon = 1e-9;

    /// <summary>The next step up (<paramref name="direction"/> &gt; 0) or down. A speed between steps goes to the
    /// nearest step in that direction (1.1 up is 1.25, down is 1); the ends stay where they are.</summary>
    public static double Step(double current, int direction)
    {
        if (direction > 0)
        {
            foreach (var step in Steps)
                if (step > current + Epsilon) return step;
            return Max;
        }
        for (var i = Steps.Count - 1; i >= 0; i--)
            if (Steps[i] < current - Epsilon) return Steps[i];
        return Min;
    }

    public static double Clamp(double speed) => Math.Clamp(speed, Min, Max);

    /// <summary>"1×", "1.5×", "0.75×".</summary>
    public static string Label(double speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";
}
