using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Formatting;
using Matinee.Core;

namespace Matinee.App.Features.Player;

/// <summary>A chapter in the chapter menu. Only <see cref="IsCurrent"/> changes while a video plays, so the open menu keeps
/// its rows, and with them its scroll position and focus.</summary>
public sealed partial class ChapterRow(string name, TimeSpan start) : ObservableObject
{
    public string Name { get; } = name;
    public TimeSpan Start { get; } = start;
    public string Time { get; } = Labels.Position(start);

    [ObservableProperty] public partial bool IsCurrent { get; set; }

    /// <summary>The name of a chapter, or "Chapter 3" by its place when it has none.</summary>
    public static string NameOf(IReadOnlyList<Chapter> ordered, int index) =>
        string.IsNullOrWhiteSpace(ordered[index].Name) ? $"Chapter {index + 1}" : ordered[index].Name!;
}
