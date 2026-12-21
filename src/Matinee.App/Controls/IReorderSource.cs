namespace Matinee.App.Controls;

/// <summary>What a <see cref="ReorderList"/> needs from the list it shows; everything else about reordering is the
/// control's.</summary>
public interface IReorderSource
{
    /// <summary>The row's identity in this list, unique even when two rows show the same title.</summary>
    string KeyOf(object row);

    /// <summary>Moves <paramref name="row"/> so it ends up at <paramref name="index"/>; false when it didn't move.</summary>
    bool MoveTo(object row, int index);
}
