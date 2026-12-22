using Avalonia;
using Avalonia.Input;

namespace Matinee.App.Focusing;

/// <summary>A list the keyboard moves through by number, because only the items on screen exist as controls.</summary>
public interface INavItems
{
    int Count { get; }

    /// <summary>Items on a line; a row of cards has them all on one.</summary>
    int Columns { get; }

    /// <summary>Lines that fit in the window: what Page Up and Page Down move by.</summary>
    int LinesPerPage { get; }

    /// <summary>The items that exist and aren't scrolled out of the list's own sight.</summary>
    IEnumerable<(int Index, InputElement Control)> InView { get; }

    /// <summary>Which item a control is in; -1: none.</summary>
    int IndexOf(Visual control);

    string? IdAt(int index);

    /// <summary>-1 when it's gone.</summary>
    int IndexOfId(string id);

    /// <summary>Scrolls to an item and gives what takes the focus in it; null while the item is still loading.</summary>
    InputElement? Build(int index);
}
