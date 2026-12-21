using Avalonia.Controls;
using Avalonia.Controls.Metadata;

namespace Matinee.App.Controls;

/// <summary>One row of a <see cref="ReorderList"/>: the grip, the row's own content and the drop mark
/// (Theme/ReorderList.axaml).</summary>
[PseudoClasses(":movable", ":dropabove", ":dropbelow")]
public sealed class ReorderRow : ContentControl
{
    /// <summary>The class on the part of the row that starts a drag.</summary>
    internal const string GripClass = "grip";

    /// <param name="movable">Whether the grip shows.</param>
    /// <param name="above">The drop mark: a line in the gap above this row…</param>
    /// <param name="below">…or, on the last row, below it.</param>
    internal void Show(bool movable, bool above, bool below)
    {
        PseudoClasses.Set(":movable", movable);
        PseudoClasses.Set(":dropabove", above);
        PseudoClasses.Set(":dropbelow", below);
    }
}
