using System.Globalization;
using Matinee.App.Formatting;
using Matinee.Core;

namespace Matinee.App.Tests;

public class LabelsTests
{
    private static MediaItem Ep(int? season, int? episode, double? runtimeMin, double? resumeMin) =>
        new("e", "The Trial", MediaItemKind.Episode, "s", "Show", season, episode,
            runtimeMin is { } r ? TimeSpan.FromMinutes(r) : null, resumeMin is { } p ? TimeSpan.FromMinutes(p) : null, false);

    private static MediaItem Named(string? series, int? season, int? episode, MediaItemKind kind = MediaItemKind.Episode) =>
        new("e", "The Trial", kind, "s", series, season, episode, null, null, false);

    [Theory]
    [InlineData("Show", 2, 5, "S2 E5")]
    [InlineData("Show", null, 5, null)]
    [InlineData("Show", 2, null, null)]
    public void EpisodeCodeNeedsBothNumbers(string? series, int? season, int? episode, string? expected) =>
        Assert.Equal(expected, Labels.EpisodeCode(Named(series, season, episode)));

    [Theory]
    [InlineData("Show", 2, 5, "Show · S2 E5")]
    [InlineData("Show", null, 5, "Show")]
    [InlineData(null, 2, 5, "S2 E5")]
    [InlineData(null, null, null, "")]
    public void SeriesAndCodeDropsMissingParts(string? series, int? season, int? episode, string expected) =>
        Assert.Equal(expected, Labels.SeriesAndCode(Named(series, season, episode)));

    [Theory]
    [InlineData(2, 5, "S2 E5 · The Trial")]
    [InlineData(null, 5, "The Trial")]
    public void CodeAndNameFallsBackToTheName(int? season, int? episode, string expected) =>
        Assert.Equal(expected, Labels.CodeAndName(Named("Show", season, episode)));

    [Theory]
    [InlineData(5, "E5 · The Trial")]
    [InlineData(null, "The Trial")]
    public void NumberAndNameFallsBackToTheName(int? episode, string expected) =>
        Assert.Equal(expected, Labels.NumberAndName(Named("Show", 1, episode)));

    [Theory]
    [InlineData(2, 5, 44.0, 22.0, "S2 E5 · The Trial · 22 min left")]
    [InlineData(2, 5, 44.0, 42.5, "S2 E5 · The Trial · 2 min left")] // rounded up
    [InlineData(1, 1, 44.0, null, "S1 E1 · The Trial · 44 min")]
    [InlineData(null, 5, 44.0, null, "The Trial · 44 min")]
    [InlineData(2, 5, null, 10.0, "S2 E5 · The Trial")]
    [InlineData(null, null, null, null, "The Trial")]
    public void NextUpShowsCodeNameAndTimeLeftDroppingWhatIsMissing(int? season, int? episode, double? runtimeMin, double? resumeMin, string expected) =>
        Assert.Equal(expected, Labels.NextUp(Ep(season, episode, runtimeMin, resumeMin)));

    /// <summary>A movie's card already shows its name as the title.</summary>
    [Fact]
    public void NextUpOfAMovieIsOnlyTheTimeLeft() =>
        Assert.Equal("60 min left", Labels.NextUp(new MediaItem(
            "m", "Film", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), TimeSpan.FromMinutes(30), false)));

    [Theory]
    [InlineData("01:42:00", "1 h 42 min")]
    [InlineData("02:00:00", "2 h")]
    [InlineData("00:22:00", "22 min")]
    [InlineData("00:00:20", "1 min")]
    [InlineData(null, "")]
    public void RuntimeIsHoursAndMinutes(string? runtime, string expected) =>
        Assert.Equal(expected, Labels.Runtime(runtime is null ? null : TimeSpan.Parse(runtime, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("00:18:40", "18:40")]
    [InlineData("00:00:05", "0:05")]
    [InlineData("01:02:03", "1:02:03")]
    public void PositionShowsHoursOnlyWhenThereAreAny(string position, string expected) =>
        Assert.Equal(expected, Labels.Position(TimeSpan.Parse(position, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(12_400_000, "12.4 Mbps")]
    [InlineData(850_000, "850 kbps")]
    [InlineData(null, "")]
    public void BitrateIsInMbpsOrKbps(int? bitrate, string expected) => Assert.Equal(expected, Labels.Bitrate(bitrate));

    [Fact]
    public void VersionLabelNamesResolutionRangeCodecAndSize()
    {
        Assert.Equal("Remux · 4K · Dolby Vision · HEVC · 58.2 GB",
            Labels.Version(new MediaVersion("Remux", 3840, 2160, "hevc", "DOVIWithHDR10", 58_200_000_000, "mkv")));
        // Scope (1920x800) is still 1080p; SDR isn't worth saying.
        Assert.Equal("1080p · H.264 · 9.8 GB", Labels.Version(new MediaVersion(null, 1920, 800, "h264", "SDR", 9_800_000_000, "mp4")));
        Assert.Equal("720p · HDR10+ · AV1 · 850 MB", Labels.Version(new MediaVersion(" ", 1280, 720, "av1", "HDR10Plus", 850_000_000, null)));
        Assert.Equal("576p · HDR · MPEG-2", Labels.Version(new MediaVersion(null, 720, 576, "mpeg2video", "HDR", null, null)));
        Assert.Equal("HLG · VC1", Labels.Version(new MediaVersion(null, null, null, "vc1", "HLG", null, null)));
        Assert.Equal("", Labels.Version(new MediaVersion(null, null, null, null, null, null, null)));
    }

    [Theory]
    [InlineData(44.0, 22.0, 0.5)]
    [InlineData(44.0, null, null)]
    [InlineData(null, 10.0, null)]
    [InlineData(44.0, 60.0, 1.0)]
    public void ProgressIsResumeOverRuntimeOrNull(double? runtimeMin, double? resumeMin, double? expected) =>
        Assert.Equal(expected, Labels.Progress(Ep(1, 1, runtimeMin, resumeMin)));

    [Fact]
    public void BufferingLabel()
    {
        Assert.Equal("Buffering · 12 s buffered · 3.4 MB/s", Labels.Buffering(true, TimeSpan.FromSeconds(12.4), 3_400_000));
        Assert.Equal("Buffering · 850 kB/s", Labels.Buffering(true, null, 850_000));
        Assert.Equal("Buffering", Labels.Buffering(true, null, null));
        Assert.Null(Labels.Buffering(false, TimeSpan.FromSeconds(12), 3_400_000));
    }

    [Theory]
    [InlineData(0, "0 episodes")]
    [InlineData(1, "1 episode")]
    [InlineData(12, "12 episodes")]
    public void EpisodeCountWords(int count, string expected) => Assert.Equal(expected, Labels.EpisodeCount(count));

    [Theory]
    [InlineData(7.354, "★ 7.4")]
    [InlineData(8.0, "★ 8.0")]
    [InlineData(10.0, "★ 10")]
    [InlineData(0.0, "")]
    public void CommunityRatingIsAStarAndOneDecimal(double rating, string expected) =>
        Assert.Equal(expected, Labels.CommunityRating(rating));

    [Fact]
    public void CriticRatingIsAPercentage()
    {
        Assert.Equal("Critics 96%", Labels.CriticRating(96));
        Assert.Equal("", Labels.CriticRating(null));
    }

    [Fact]
    public void EndsAtIsNowPlusTimeLeftInLocalShortTime()
    {
        var now = new DateTimeOffset(2026, 11, 23, 20, 12, 30, TimeSpan.FromHours(1));
        var expected = new DateTimeOffset(2026, 11, 23, 21, 43, 30, TimeSpan.FromHours(1)).ToString("t", CultureInfo.CurrentCulture);

        Assert.Equal($"Ends at {expected}", Labels.EndsAt(now, TimeSpan.FromMinutes(91)));
        Assert.Equal("", Labels.EndsAt(now, null));
        Assert.Equal("", Labels.EndsAt(now, TimeSpan.Zero));
    }

    [Fact]
    public void TimeLeftForEndsAtSubtractsTheResumePoint()
    {
        Assert.Equal(TimeSpan.FromMinutes(22), Labels.Remaining(Ep(1, 1, 44, 22)));
        Assert.Equal(TimeSpan.FromMinutes(44), Labels.Remaining(Ep(1, 1, 44, null)));
        Assert.Null(Labels.Remaining(Ep(1, 1, null, null)));
    }
}
