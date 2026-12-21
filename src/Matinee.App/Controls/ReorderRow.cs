using Avalonia.Controls;
using Avalonia.Controls.Metadata;

namespace Matinee.App.Controls;

/// <summary>One row of a <see cref="ReorderList"/>: the grip and the row's own content (Theme/ReorderList.axaml).</summary>
[PseudoClasses(":movable", ":dragged")]
public sealed class ReorderRow : ContentControl
{
    /// <summary>The class on the part of the row that starts a drag.</summary>
    internal const string GripClass = "grip";

    /// <param name="movable">Whether the grip shows.</param>
    /// <param name="dragged">Whether this is the row being dragged: the list shows its picture, so the row itself only
    /// keeps its place.</param>
    internal void Show(bool movable, bool dragged)
    {
        PseudoClasses.Set(":movable", movable);
        PseudoClasses.Set(":dragged", dragged);
    }
}
