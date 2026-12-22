using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Matinee.App.Focusing;

/// <summary>The cards of a grid that is a virtualized list of lines, each an <see cref="ItemsControl"/> of its own.</summary>
/// <param name="lines">The list of lines; every line but the last has the same number of cards.</param>
/// <param name="scroller">What the lines scroll in.</param>
/// <param name="countIn">How many cards a line (an item of <paramref name="lines"/>) has.</param>
/// <param name="idIn">The id of a line's nth card, when it has loaded.</param>
/// <param name="indexOfId">Finds a card that has loaded; -1: none.</param>
public sealed class LineItems(ItemsControl lines, ScrollViewer scroller, Func<object, int> countIn,
    Func<object, int, string?> idIn, Func<string, int> indexOfId) : INavItems
{
    public int Count => lines.ItemCount == 0 ? 0 : (lines.ItemCount - 1) * Columns + countIn(lines.Items[^1]!);

    public int Columns => lines.ItemCount == 0 ? 1 : countIn(lines.Items[0]!);

    public int LinesPerPage =>
        lines.GetRealizedContainers().Select(c => c.Bounds.Height).FirstOrDefault(h => h > 0) is > 0 and var height
            ? Math.Max(1, (int)(scroller.Viewport.Height / height))
            : 1;

    public IEnumerable<(int Index, InputElement Control)> InView
    {
        get
        {
            foreach (var line in lines.GetRealizedContainers().OrderBy(lines.IndexFromContainer))
            {
                // The top of a line is enough: in a low window no line may fit whole.
                if (line.TranslatePoint(default, scroller) is not { } at || at.Y < -1 || at.Y >= scroller.Viewport.Height) continue;
                var start = lines.IndexFromContainer(line) * Columns;
                for (var i = 0; i < countIn(lines.Items[start / Columns]!); i++)
                    if (CardIn(line, i) is { } card) yield return (start + i, card);
            }
        }
    }

    public int IndexOf(Visual control)
    {
        foreach (var ancestor in control.GetSelfAndVisualAncestors().OfType<Control>())
        {
            if (ancestor == lines) return -1;
            if (lines.IndexFromContainer(ancestor) is not (>= 0 and var line)) continue;
            var cards = CardsOf(ancestor);
            var column = control.GetSelfAndVisualAncestors().OfType<Control>().Select(c => cards?.IndexFromContainer(c) ?? -1).FirstOrDefault(i => i >= 0, -1);
            return column < 0 ? -1 : line * Columns + column;
        }
        return -1;
    }

    public string? IdAt(int index) => index < Count ? idIn(lines.Items[index / Columns]!, index % Columns) : null;

    public int IndexOfId(string id) => indexOfId(id);

    public InputElement? Build(int index)
    {
        lines.ScrollIntoView(index / Columns);
        return lines.ContainerFromIndex(index / Columns) is { } line ? CardIn(line, index % Columns) : null;
    }

    private static ItemsControl? CardsOf(Control line) => line.GetVisualDescendants().OfType<ItemsControl>().FirstOrDefault();

    // Null while the card is a placeholder: nothing in that takes the focus.
    private static InputElement? CardIn(Control line, int column) =>
        CardsOf(line)?.ContainerFromIndex(column)?.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(c => c.Focusable && c.IsEffectivelyVisible);
}
