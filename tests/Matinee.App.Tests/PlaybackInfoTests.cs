using Matinee.App.Features.Player;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Tests;

public class PlaybackInfoTests
{
    private static PlaybackSource Source(MediaVersion? version = null, long? bitrate = null) => new(
        "i", "ms", new Uri("http://fake/Videos/i/stream"), new Dictionary<string, string>(), bitrate, TimeSpan.FromMinutes(24),
        [], [], [], Version: version);

    private static readonly PlaybackStats Hevc4K = new()
    {
        Container = "mkv", VideoCodec = "hevc", Width = 3840, Height = 2160, Gamma = "pq", Primaries = "bt.2020", Fps = 23.976,
        HardwareDecoder = "d3d11va", DroppedFrames = 3, DecoderDroppedFrames = 1, DelayedFrames = 7,
        AudioCodec = "eac3", AudioChannels = 6, AudioLayout = "5.1", VideoBitrate = 18_200_000, AudioBitrate = 640_000,
    };

    private static Dictionary<string, string> Lines(PlaybackStats stats, PlayerState? state = null, PlaybackSource? source = null,
        bool nightMode = false, VideoOptions? video = null) =>
        PlaybackInfo.Lines(stats, state ?? PlayerState.Initial, source ?? Source(), nightMode, video).ToDictionary(l => l.Label, l => l.Value);

    [Fact]
    public void VideoOptionRowsOnlyWhenSet()
    {
        Assert.DoesNotContain("Aspect", Lines(Hevc4K).Keys);
        Assert.DoesNotContain("Fill screen", Lines(Hevc4K, video: VideoOptions.Default).Keys);

        var lines = Lines(Hevc4K, video: new VideoOptions("2.35:1", FillScreen: true, Deinterlace: true));

        Assert.Equal("2.35:1 (override)", lines["Aspect"]);
        Assert.Equal("On", lines["Fill screen"]);
        Assert.Equal("On", lines["Deinterlace"]);
        Assert.Equal(["Video", "Aspect", "Fill screen", "Deinterlace", "HDR"], lines.Keys.SkipWhile(k => k != "Video").Take(5));
    }

    [Fact]
    public void AudioFilterRowOnlyWhileNightModeIsOn()
    {
        Assert.DoesNotContain("Audio filter", Lines(Hevc4K).Keys);

        var lines = Lines(Hevc4K, nightMode: true);

        Assert.Equal("Night mode", lines["Audio filter"]);
        Assert.Equal(["Audio", "Audio filter", "Bitrate"], lines.Keys.SkipWhile(k => k != "Audio").Take(3));
    }

    [Theory]
    [InlineData("stereo", "5.1 → stereo")]
    [InlineData("5.1", "5.1")] // surround sent as it is: the driver or the cable does any mixing
    public void AudioOutputShowsWhatReachesTheDevice(string output, string expected)
    {
        Assert.DoesNotContain("Audio output", Lines(Hevc4K).Keys); // no device open

        Assert.Equal(expected, Lines(Hevc4K with { AudioOutputLayout = output })["Audio output"]);
    }

    [Fact]
    public void FullStatsReadAsLines()
    {
        var lines = Lines(Hevc4K);

        Assert.Equal(["Source", "Container", "Video", "HDR", "Decoder", "Frames", "Audio", "Bitrate", "Cache", "Speed"], lines.Keys);
        Assert.Equal("MKV", lines["Container"]);
        Assert.Equal("HEVC · 3840×2160 · 23.976 fps", lines["Video"]);
        Assert.Equal("HDR (PQ)", lines["HDR"]);
        Assert.Equal("Hardware (d3d11va)", lines["Decoder"]);
        Assert.Equal("3 dropped · 1 dropped by decoder · 7 delayed", lines["Frames"]);
        Assert.Equal("E-AC-3 · 5.1 · 6 ch", lines["Audio"]);
        Assert.Equal("Video 18.2 Mbps · Audio 640 kbps", lines["Bitrate"]);
    }

    [Fact]
    public void SpeedRowShowsTheLabel()
    {
        Assert.Equal("1×", Lines(Hevc4K)["Speed"]);
        Assert.Equal("1.5×", Lines(Hevc4K, PlayerState.Initial with { Speed = 1.5 })["Speed"]);
    }

    [Theory]
    [InlineData("no", "Software")]
    [InlineData("", "Software")]
    [InlineData(null, "Software")]
    [InlineData("nvdec", "Hardware (nvdec)")]
    public void DecoderSaysHardwareOrSoftware(string? hwdec, string expected) =>
        Assert.Equal(expected, Lines(Hevc4K with { HardwareDecoder = hwdec })["Decoder"]);

    [Fact]
    public void NoVideoMeansNoDecoderOrHdr()
    {
        var lines = Lines(PlaybackStats.Empty);

        Assert.Equal(("—", "—", "—"), (lines["Decoder"], lines["HDR"], lines["Video"]));
    }

    [Fact]
    public void ServersDynamicRangeWinsOverMpvsGamma()
    {
        var dv = Source(new MediaVersion(null, 3840, 2160, "hevc", "DOVIWithHDR10", null, "mkv"));

        Assert.Equal("Dolby Vision", Lines(Hevc4K, source: dv)["HDR"]);
    }

    [Theory]
    [InlineData("pq", "HDR (PQ)")]
    [InlineData("hlg", "HLG")]
    [InlineData("bt.1886", "SDR")]
    [InlineData(null, "SDR")]
    public void HdrFromGammaWhenServerSaysSdrOrNothing(string? gamma, string expected)
    {
        var sdr = Source(new MediaVersion(null, 3840, 2160, "hevc", "SDR", null, "mkv"));

        Assert.Equal(expected, Lines(Hevc4K with { Gamma = gamma }, source: sdr)["HDR"]);
        Assert.Equal(expected, Lines(Hevc4K with { Gamma = gamma })["HDR"]);
    }

    [Fact]
    public void SourceIsTheVersionInUse()
    {
        var remux = Source(new MediaVersion("Remux", 3840, 2160, "hevc", "HDR10", 58_200_000_000, "mkv"));

        Assert.Equal("Remux · 4K · HDR10 · HEVC · 58.2 GB", Lines(Hevc4K, source: remux)["Source"]);
        Assert.Equal("—", Lines(Hevc4K)["Source"]);
    }

    [Fact]
    public void ContainerFallsBackToTheServers()
    {
        var mp4 = Source(new MediaVersion(null, null, null, null, null, null, "mp4"));

        Assert.Equal("MP4", Lines(Hevc4K with { Container = null }, source: mp4)["Container"]);
    }

    [Fact]
    public void FramesWithSomeCountsUnknownShowZero() =>
        Assert.Equal("2 dropped · 0 dropped by decoder · 0 delayed",
            Lines(PlaybackStats.Empty with { DroppedFrames = 2 })["Frames"]);

    [Fact]
    public void NoFrameCountsIsADash() => Assert.Equal("—", Lines(PlaybackStats.Empty)["Frames"]);

    [Theory]
    [InlineData("aac", "AAC")]
    [InlineData("ac3", "AC-3")]
    [InlineData("truehd", "TrueHD")]
    [InlineData("dts", "DTS")]
    [InlineData("pcm_s16le", "PCM")]
    [InlineData("opus", "Opus")]
    [InlineData("flac", "FLAC")]
    [InlineData("vorbis", "VORBIS")]
    public void AudioCodecNames(string codec, string expected) =>
        Assert.StartsWith(expected + " ·", Lines(Hevc4K with { AudioCodec = codec })["Audio"]);

    [Fact]
    public void AudioWithoutLayoutShowsChannels() =>
        Assert.Equal("AAC · 2 ch", Lines(Hevc4K with { AudioCodec = "aac", AudioLayout = null, AudioChannels = 2 })["Audio"]);

    [Fact]
    public void BitrateFallsBackToTheFilesThenDash()
    {
        var noBitrates = Hevc4K with { VideoBitrate = null, AudioBitrate = null };

        Assert.Equal("25 Mbps (file)", Lines(noBitrates, source: Source(bitrate: 25_000_000))["Bitrate"]);
        Assert.Equal("—", Lines(noBitrates)["Bitrate"]);
        Assert.Equal("Video 18.2 Mbps", Lines(Hevc4K with { AudioBitrate = null })["Bitrate"]);
    }

    [Fact]
    public void CacheShowsAheadSpeedAndBuffering()
    {
        var playing = PlayerState.Initial with { BufferedAhead = TimeSpan.FromSeconds(42.4), DownloadSpeed = 3_100_000 };

        Assert.Equal("42 s ahead · 3.1 MB/s", Lines(Hevc4K, playing)["Cache"]);
        Assert.Equal("Buffering · 42 s ahead · 3.1 MB/s", Lines(Hevc4K, playing with { IsBuffering = true })["Cache"]);
        Assert.Equal("—", Lines(Hevc4K)["Cache"]);
    }
}
