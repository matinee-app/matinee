namespace Matinee.App.Controls;

/// <summary>A row's place in a <see cref="ReorderList"/> at rest, before any row slides, in the list's coordinates.</summary>
internal readonly record struct ReorderSlot(int Index, double Top, double Height)
{
    public double Middle => Top + Height / 2;
    public double Bottom => Top + Height;
}

/// <summary>Where a dragged row lands, and how far the others slide to make way.</summary>
/// <param name="rows">The rows that exist, in order and without gaps. A virtualizing panel makes only those near the
/// screen, so the dragged one may be missing.</param>
/// <param name="from">The dragged row's index.</param>
/// <param name="height">The dragged row's height.</param>
internal sealed class ReorderSlots(IReadOnlyList<ReorderSlot> rows, int from, double height)
{
    /// <summary>The index the row lands at when it's held with its top at <paramref name="top"/>: past every row whose
    /// middle its leading edge has passed.</summary>
    public int Landing(double top)
    {
        if (rows.Count == 0) return from;
        // A dragged row beyond the ones that exist has already passed those in between.
        var to = Math.Clamp(from, rows[0].Index - 1, rows[^1].Index + 1);
        foreach (var row in rows)
        {
            if (row.Index < from && top < row.Middle) return row.Index;
            if (row.Index > from && top + height > row.Middle) to = row.Index;
        }
        return to;
    }

    /// <summary>The top of the row's place once it has landed at <paramref name="to"/>.</summary>
    public double TopAt(int to)
    {
        if (rows.Count == 0) return 0;
        if (to < rows[0].Index) return rows[0].Top - height;
        if (to > rows[^1].Index) return rows[^1].Bottom;
        var row = rows[to - rows[0].Index];
        return to > from ? row.Bottom - height : row.Top;
    }

    /// <summary>How far down (up when negative) the row at <paramref name="index"/> slides to make way.</summary>
    public double Shift(int index, int to)
    {
        if (index > from && index <= to) return -height;
        return index < from && index >= to ? height : 0;
    }
}
