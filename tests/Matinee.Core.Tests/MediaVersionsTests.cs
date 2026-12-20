using Matinee.Core.Playback;

namespace Matinee.Core.Tests;

public sealed class MediaVersionsTests
{
    private static PlaybackSource Source(string id, MediaVersion? version) => new(
        "item", id, new Uri($"http://fake/Videos/item/stream?static=true&mediaSourceId={id}"),
        new Dictionary<string, string>(), null, TimeSpan.FromMinutes(22), [], [], [], Version: version);

    private static MediaVersion V(string? name, int? height, string? range = "SDR") =>
        new(name, height is { } h ? h * 16 / 9 : null, height, "hevc", range, null, "mkv");

    [Fact]
    public void NoHintTakesTheFirst()
    {
        var sources = new[] { Source("a", V(null, 2160)), Source("b", V(null, 1080)) };

        Assert.Equal("a", MediaVersions.Closest(sources, null).MediaSourceId);
    }

    [Fact]
    public void SameServerNameWins()
    {
        var sources = new[] { Source("a", V("4K Remux", 2160)), Source("b", V("1080p", 1080)) };

        Assert.Equal("b", MediaVersions.Closest(sources, Source("x", V("1080P", 2160))).MediaSourceId);
    }

    [Fact]
    public void ThenSameHeightAndRange()
    {
        var sources = new[] { Source("a", V(null, 2160, "HDR10")), Source("b", V(null, 2160, "SDR")), Source("c", V(null, 1080)) };

        Assert.Equal("b", MediaVersions.Closest(sources, Source("x", V("Other", 2160, "SDR"))).MediaSourceId);
    }

    [Fact]
    public void ThenTheTallestNotTallerThanTheHint()
    {
        var sources = new[] { Source("a", V(null, 2160)), Source("b", V(null, 480)), Source("c", V(null, 720)) };

        Assert.Equal("c", MediaVersions.Closest(sources, Source("x", V(null, 1080))).MediaSourceId);
    }

    [Fact]
    public void ElseTheFirst()
    {
        var sources = new[] { Source("a", V(null, 2160)), Source("b", null) };

        Assert.Equal("a", MediaVersions.Closest(sources, Source("x", V(null, 720))).MediaSourceId);
        Assert.Equal("a", MediaVersions.Closest(sources, Source("x", null)).MediaSourceId);
    }

    [Fact]
    public void EmptyThrows() =>
        Assert.Throws<ArgumentException>(() => MediaVersions.Closest([], null));

    [Fact]
    public void DetailsWithoutVersionsListTheSourceAlone()
    {
        var item = new MediaItem("item", "Film", MediaItemKind.Movie, null, null, null, null, null, null, false);
        var source = Source("a", null);

        Assert.Equal([source], new MediaItemDetails(item, null, null, [], null, source).Playable);
        Assert.Empty(new MediaItemDetails(item, null, null, [], null, null).Playable);
    }

    private static MediaVersion W(int? width, int? height, string? range = "SDR") => new(null, width, height, "hevc", range, null, "mkv");

    private static readonly VersionPreference Cap1080 = new(MaxResolution.FullHd, false);
    private static readonly VersionPreference Sdr = new(MaxResolution.Any, true);

    [Fact]
    public void PreferredWithNoPreferenceTakesTheFirst()
    {
        var sources = new[] { Source("a", V(null, 1080)), Source("b", V(null, 2160)) };

        Assert.Equal("a", MediaVersions.Preferred(sources, VersionPreference.None).MediaSourceId);
    }

    [Fact]
    public void CapTakesTheTallestThatFits()
    {
        var sources = new[] { Source("a", V(null, 2160)), Source("b", V(null, 720)), Source("c", V(null, 1080)) };

        Assert.Equal("c", MediaVersions.Preferred(sources, Cap1080).MediaSourceId);
    }

    [Fact]
    public void ScopeFrameCountsByWidth()
    {
        var sources = new[] { Source("a", W(3840, 1600)), Source("b", W(1920, 800)) };

        Assert.Equal("b", MediaVersions.Preferred(sources, Cap1080).MediaSourceId);
    }

    [Fact]
    public void NothingFitsTakesTheSmallestOverTheCap()
    {
        var sources = new[] { Source("a", V(null, 2160)), Source("b", W(2560, 1440)) };

        Assert.Equal("b", MediaVersions.Preferred(sources, new VersionPreference(MaxResolution.Hd, false)).MediaSourceId);
    }

    [Fact]
    public void UnknownHeightFitsButAfterKnownOnes()
    {
        Assert.Equal("b", MediaVersions.Preferred([Source("a", W(null, null)), Source("b", V(null, 1080))], Cap1080).MediaSourceId);
        Assert.Equal("a", MediaVersions.Preferred([Source("a", W(null, null)), Source("b", V(null, 2160))], Cap1080).MediaSourceId);
    }

    [Fact]
    public void PreferSdrPutsSdrFirst()
    {
        Assert.Equal("b", MediaVersions.Preferred([Source("a", V(null, 2160, "HDR10")), Source("b", V(null, 2160, "SDR"))], Sdr).MediaSourceId);
        Assert.Equal("b", MediaVersions.Preferred([Source("a", V(null, 2160, "DOVI")), Source("b", V(null, 1080, null))], Sdr).MediaSourceId);
    }

    [Fact]
    public void PreferSdrStillPlaysHdrWhenThereIsNoSdr()
    {
        var sources = new[] { Source("a", V(null, 2160, "HDR10")), Source("b", V(null, 1080, "HLG")) };

        Assert.Equal("a", MediaVersions.Preferred(sources, Sdr).MediaSourceId);
    }

    [Fact]
    public void CapComesBeforeSdr()
    {
        var sources = new[] { Source("a", V(null, 2160, "SDR")), Source("b", V(null, 1080, "HDR10")) };

        Assert.Equal("b", MediaVersions.Preferred(sources, new VersionPreference(MaxResolution.FullHd, true)).MediaSourceId);
    }

    [Fact]
    public void ClosestFallsBackToThePreference()
    {
        var sources = new[] { Source("a", V(null, 2160)), Source("b", V(null, 1080)) };

        Assert.Equal("b", MediaVersions.Closest(sources, null, Cap1080).MediaSourceId);
        Assert.Equal("b", MediaVersions.Closest(sources, Source("x", V(null, null)), Cap1080).MediaSourceId);
        Assert.Equal("b", MediaVersions.Closest(sources, Source("x", V(null, 480)), Cap1080).MediaSourceId);
    }

    [Fact]
    public void ClosestHintStillBeatsThePreference()
    {
        var sources = new[] { Source("a", V("4K Remux", 2160)), Source("b", V(null, 1080)) };

        Assert.Equal("a", MediaVersions.Closest(sources, Source("x", V("4K Remux", 2160)), Cap1080).MediaSourceId);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("SDR", false)]
    [InlineData("sdr", false)]
    [InlineData("Unknown", false)]
    [InlineData("HDR10", true)]
    [InlineData("HDR10Plus", true)]
    [InlineData("DOVIWithHDR10", true)]
    [InlineData("HLG", true)]
    public void IsHdrReadsTheRange(string? range, bool hdr) => Assert.Equal(hdr, MediaVersions.IsHdr(range));

    [Fact]
    public void A1440pFileIsOverA1080pCap()
    {
        var sources = new[] { Source("a", W(2560, 1440)), Source("b", W(1920, 1080)) };

        Assert.Equal("b", MediaVersions.Preferred(sources, Cap1080).MediaSourceId);
        Assert.Equal(1440, MediaVersions.NominalHeight(2560, 1440));
        Assert.Equal(1080, MediaVersions.NominalHeight(1440, 1080));
    }

    [Fact]
    public void CarryOverAtTheSameHeightTakesSdrWhenPreferred()
    {
        var sources = new[] { Source("a", V(null, 2160, "DOVI")), Source("b", V(null, 2160, "SDR")) };

        Assert.Equal("b", MediaVersions.Closest(sources, Source("x", V(null, 2160, "HDR10")), Sdr).MediaSourceId);
    }
}
