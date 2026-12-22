using Avalonia;
using Avalonia.Controls;

namespace Matinee.App.Controls;

/// <summary>The top of a page: its first child (the title) on the left and its second (a toolbar) on the right, or the
/// toolbar on a row of its own under the title when both don't fit.</summary>
public sealed class PageHeader : Panel
{
    private const double ColumnGap = 16, RowGap = 12;

    private bool _oneRow;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (title, tools) = (Children[0], Children[1]);
        title.Measure(Size.Infinity);
        tools.Measure(Size.Infinity);
        var width = title.DesiredSize.Width + ColumnGap + tools.DesiredSize.Width;
        _oneRow = width <= availableSize.Width;
        if (_oneRow) return new Size(width, Math.Max(title.DesiredSize.Height, tools.DesiredSize.Height));
        title.Measure(availableSize.WithHeight(double.PositiveInfinity)); // a long title gets its "…"
        tools.Measure(availableSize.WithHeight(double.PositiveInfinity));
        return new Size(Math.Max(title.DesiredSize.Width, tools.DesiredSize.Width),
            title.DesiredSize.Height + RowGap + tools.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (title, tools) = (Children[0], Children[1]);
        var (first, second) = (title.DesiredSize, tools.DesiredSize);
        if (_oneRow)
        {
            title.Arrange(new Rect(0, 0, first.Width, finalSize.Height));
            tools.Arrange(new Rect(finalSize.Width - second.Width, 0, second.Width, finalSize.Height));
        }
        else
        {
            title.Arrange(new Rect(0, 0, first.Width, first.Height));
            tools.Arrange(new Rect(0, first.Height + RowGap, second.Width, second.Height));
        }
        return finalSize;
    }
}
