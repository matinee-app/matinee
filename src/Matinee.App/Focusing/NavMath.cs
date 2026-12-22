using Avalonia;

namespace Matinee.App.Focusing;

/// <summary>Where the focus goes, worked out from places and numbers alone.</summary>
public static class NavMath
{
    /// <summary>The item an action goes to from item <paramref name="index"/> of a grid; null: out of the group. A row is a
    /// grid with one line, a list one with a single column.</summary>
    public static int? Next(NavAction action, int index, int count, int columns, int linesPerPage)
    {
        var (line, column) = (index / columns, index % columns);
        var lastLine = (count - 1) / columns;
        int At(int l) => Math.Min(l * columns + column, count - 1); // the last line may be shorter
        return action switch
        {
            NavAction.Left when column > 0 => index - 1,
            NavAction.Right when column < columns - 1 && index < count - 1 => index + 1,
            NavAction.Up when line > 0 => At(line - 1),
            NavAction.Down when line < lastLine => At(line + 1),
            NavAction.PageUp when lastLine > 0 => At(Math.Max(line - linesPerPage, 0)),
            NavAction.PageDown when lastLine > 0 => At(Math.Min(line + linesPerPage, lastLine)),
            NavAction.First => 0,
            NavAction.Last => count - 1,
            _ => null,
        };
    }

    /// <summary>The place nearest to <paramref name="from"/> in a direction: straight ahead before anything to the side, then
    /// the closest. Null when nothing lies that way.</summary>
    public static int? Nearest(Rect from, IReadOnlyList<Rect> to, NavAction direction)
    {
        const double touching = 1; // neighbours may overlap by a rounding error
        int? best = null;
        var bestScore = (Aside: double.MaxValue, Gap: double.MaxValue, Off: double.MaxValue);
        for (var i = 0; i < to.Count; i++)
        {
            var r = to[i];
            var gap = direction switch
            {
                NavAction.Up => from.Top - r.Bottom,
                NavAction.Down => r.Top - from.Bottom,
                NavAction.Left => from.Left - r.Right,
                NavAction.Right => r.Left - from.Right,
                _ => throw new ArgumentOutOfRangeException(nameof(direction)),
            };
            if (gap < -touching) continue;
            var vertical = direction is NavAction.Up or NavAction.Down;
            // By their left edges, not their middles: under a wide box comes the first of what is below it.
            var (aside, off) = vertical
                ? (Between(from.Left, from.Right, r.Left, r.Right), Math.Abs(from.Left - r.Left))
                : (Between(from.Top, from.Bottom, r.Top, r.Bottom), Math.Abs(from.Center.Y - r.Center.Y));
            var score = (aside, Math.Max(gap, 0), off);
            if (score.CompareTo(bestScore) >= 0) continue;
            (best, bestScore) = (i, score);
        }
        return best;
    }

    /// <summary>The space between two spans; 0 when they overlap.</summary>
    private static double Between(double a1, double a2, double b1, double b2) => Math.Max(0, Math.Max(a1 - b2, b1 - a2));
}
