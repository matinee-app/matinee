using Matinee.Core.Tracks;

namespace Matinee.Core.Playback;

/// <summary>
/// Turns "play this item" into a <see cref="PlayRequest"/>: episodes use their series' remembered tracks, movies only
/// the global defaults; the version follows <paramref name="versions"/> (both read each time, so a settings change applies
/// to the next play).
/// </summary>
public sealed class PlaybackPlanner(IMediaServer server, TrackMemoryStore memory, Func<TrackPreference> defaults,
    Func<VersionPreference>? versions = null)
{
    private readonly Func<VersionPreference> _versions = versions ?? (() => VersionPreference.None);

    /// <summary>Fetches the item's versions and plays the preferred one, or with <paramref name="like"/> (the version
    /// playing before, e.g. the previous episode) the one most like it.</summary>
    public async Task<PlayRequest> PlanAsync(MediaItem item, ResumeChoice resume, CancellationToken ct, PlaybackSource? like = null)
    {
        var sources = await server.GetPlaybackSourcesAsync(item.Id, ct).ConfigureAwait(false);
        return Plan(item, MediaVersions.Closest(sources, like, _versions()), resume);
    }

    /// <summary>The version the user's preference picks among <paramref name="sources"/> (the details page's default).</summary>
    public PlaybackSource Preferred(IReadOnlyList<PlaybackSource> sources) => MediaVersions.Preferred(sources, _versions());

    /// <summary>For callers that already have the source (the details page). <paramref name="keep"/>, when given, is a
    /// pick to carry over (by language) ahead of the series' memory, e.g. when the user switches version.</summary>
    public PlayRequest Plan(MediaItem item, PlaybackSource source, ResumeChoice resume, TrackPreference? keep = null)
    {
        var remembered = keep ?? (item.SeriesKey() is { } seriesId ? memory.Get(seriesId) : null);
        var tracks = TrackSelector.Select(source.AudioTracks, source.SubtitleTracks, remembered, defaults());
        var start = resume == ResumeChoice.Resume ? item.ResumePosition ?? TimeSpan.Zero : TimeSpan.Zero;
        return new PlayRequest(item, source, tracks, start);
    }
}
