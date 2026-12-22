using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Episodes;

namespace Matinee.App.Features.Player;

/// <summary>A season in the episode menu. <see cref="IsExpanded"/> starts true only for the season holding the episode
/// now playing; the view toggles it, and a rebuild (new episode or refreshed list) resets it.</summary>
public sealed partial class SeasonGroup(string title, IReadOnlyList<EpisodeEntry> episodes, bool isExpanded) : ObservableObject
{
    public string Title { get; } = title;
    public IReadOnlyList<EpisodeEntry> Episodes { get; } = episodes;

    /// <summary>The season the episode now playing is watched in.</summary>
    public bool IsCurrent { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rows))]
    public partial bool IsExpanded { get; set; } = isExpanded;

    /// <summary>What the view lists: the episodes while expanded, none while collapsed, so a collapsed season builds no
    /// rows and loads no thumbnails (a long series would otherwise fetch every one on the first open).</summary>
    public IReadOnlyList<EpisodeEntry> Rows => IsExpanded ? Episodes : [];
}

/// <summary>An episode row in the episode menu: thumbnail with watched/progress, "S2 E5", name and overview.
/// <paramref name="IsPlacedSpecial"/>: a special listed inside the numbered season it airs in.</summary>
public sealed record EpisodeEntry(MediaItem Episode, bool IsCurrent, bool IsPlacedSpecial = false)
{
    /// <summary>"S2 E5"; "E5" with no season (the "Other" group); "Special" for a special placed in a numbered season;
    /// null with no episode number (the line is then not shown).</summary>
    public string? Code { get; } = IsPlacedSpecial
        ? "Special"
        : Labels.EpisodeCode(Episode) ?? (Episode.EpisodeNumber is { } n ? $"E{n}" : null);
    public bool HasCode => Code is not null;
    public string Name => Episode.Name;
    public string? Overview => Episode.Overview;
    public bool HasOverview => !string.IsNullOrWhiteSpace(Overview);
    public ImageRef? Image => Episode.Landscape ?? Episode.Backdrop;
    /// <summary>None on the current row: its resume point is from when it started, and the seek bar shows where it is.</summary>
    public double? Progress { get; } = IsCurrent ? null : Labels.Progress(Episode);
    public bool HasProgress => Progress is not null;
    public bool Played => Episode.Played;
}

public static class EpisodeMenuBuilder
{
    /// <summary>Seasons in order (Specials first, numbered seasons ascending, "Other" for no season last), each in
    /// <see cref="AiredOrder"/>: by episode number with unnumbered episodes last, and specials placed in a numbered
    /// season listed there as well as under Specials. Only the current episode's season starts expanded (for a placed
    /// special, the season it airs in, not Specials), except that a
    /// season found in <paramref name="keepExpansionFrom"/> (the menu this one replaces, after a list refresh for the
    /// same episode) keeps whatever the user left it at.</summary>
    public static IReadOnlyList<SeasonGroup> Build(IReadOnlyList<MediaItem> episodes, string currentId,
        IReadOnlyList<SeasonGroup>? keepExpansionFrom = null)
    {
        var kept = keepExpansionFrom?.ToDictionary(g => g.Title, g => g.IsExpanded) ?? [];
        var seasons = episodes.Select(e => e.SeasonNumber).Distinct().OrderBy(s => s is null).ThenBy(s => s).ToList();
        var current = episodes.FirstOrDefault(e => e.Id == currentId);
        // A placed special opens the season it airs in, when that season is listed.
        var currentSeason = current is not null && AiredOrder.PlacedSeason(current) is { } placed && seasons.Contains(placed)
            ? placed
            : current?.SeasonNumber;
        return seasons
            .Select(season =>
            {
                var title = season switch { null => "Other", 0 => "Specials", { } n => $"Season {n}" };
                var isCurrent = current is not null && season == currentSeason;
                return new SeasonGroup(
                    title,
                    AiredOrder.Season(episodes, season)
                        .Select(e => new EpisodeEntry(e, e.Id == currentId, AiredOrder.IsPlacedIn(e, season)))
                        .ToList(),
                    kept.TryGetValue(title, out var expanded) ? expanded : isCurrent) { IsCurrent = isCurrent };
            })
            .ToList();
    }
}
