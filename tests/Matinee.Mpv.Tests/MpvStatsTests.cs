using System.Runtime.InteropServices;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Mpv.Tests.Support;

namespace Matinee.Mpv.Tests;

/// <summary>The playback info overlay's numbers, and the subtitle style reaching mpv.</summary>
public sealed class MpvStatsTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private readonly LocalMediaServer _server = new();

    public void Dispose() => _server.Dispose();

    private PlayerMedia Media() => new(
        _server.Url("/Videos/v1/stream?static=true"),
        new Dictionary<string, string>(),
        [new AudioTrack(0, "und", null, true)],
        [],
        new TrackSelection(0, null),
        TimeSpan.Zero);

    [Fact]
    public async Task StatsBeforeAnyFileAreEmptyNotAnError()
    {
        await using var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a());

        var stats = player.ReadStats();

        Assert.Null(stats.VideoCodec);
        Assert.Null(stats.Width);
    }

    [Fact]
    public async Task StatsDescribeThePlayingVideo()
    {
        _server.Add("/Videos/v1/stream", TestVideo.Bytes ?? throw new InvalidOperationException(TestVideo.LastError), "video/x-matroska");
        await using var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(false, 1.0, 64, NullAudio: true), a => a());
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        // The test video has no container frame rate, so Fps is mpv's estimate, which needs a second decoded frame:
        // it lags video-params by a few ms (more on a slow runner). Wait for both.
        await Wait.Until(() => player.ReadStats() is { Width: not null, Fps: not null }, "video-params and fps");
        var stats = player.ReadStats();

        Assert.Equal("h264", stats.VideoCodec);
        Assert.Equal((320, 180), (stats.Width, stats.Height));
        Assert.Equal("mkv", stats.Container);
        Assert.InRange(stats.Fps ?? 0, 24.9, 25.1);
        Assert.True(stats.HardwareDecoder is null or "no" or "", $"hwdec-current was {stats.HardwareDecoder}");
        Assert.NotNull(stats.DroppedFrames);
    }

    [Fact]
    public async Task StatsDescribeTheAudio()
    {
        _server.Add("/Videos/v1/stream", TestMedia.Wav(6), "audio/wav");
        await using var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a());
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        await Wait.Until(() => player.ReadStats().AudioChannels is not null, "audio-params");
        var stats = player.ReadStats();

        Assert.StartsWith("pcm", stats.AudioCodec);
        Assert.True(stats.AudioChannels >= 1);
    }

    /// <summary>The switch in the player's menu, while a 5.1 file plays, with night mode's filter in between.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StereoSpeakersMixSurroundDownAtOnceAndAutomaticUndoesIt(bool nightMode)
    {
        _server.Add("/Videos/v1/stream", TestMedia.Wav(60, channels: 6), "audio/wav");
        await using var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a());
        player.SetNightMode(nightMode);
        player.SetSpeakers(SpeakerMode.Stereo);
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        await Wait.Until(() => player.ReadStats() is { AudioOutputLayout: "stereo", AudioChannels: 6 }, "5.1 mixed down");

        player.SetSpeakers(SpeakerMode.Automatic);
        await Wait.Until(() => player.ReadStats().AudioOutputLayout == "5.1", "5.1 as it is");

        player.SetSpeakers(SpeakerMode.Stereo);
        await Wait.Until(() => player.ReadStats().AudioOutputLayout == "stereo", "mixed down again");
    }

    /// <summary>A loud 5.1 passage, written to a file instead of a device. Mixed down after night mode's levelling, the
    /// channels add up past full scale (1.0) and the sound distorts.</summary>
    [Fact]
    public async Task NightModeKeepsItsPeakWhenSurroundIsMixedDown()
    {
        var file = Path.Combine(Path.GetTempPath(), $"matinee-{Guid.NewGuid():N}.wav");
        try
        {
            _server.Add("/Videos/v1/stream", TestMedia.Wav(4, channels: 6, level: 0.9), "audio/wav");
            await using (var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a()))
            {
                foreach (var (name, value) in new[] { ("ao", "pcm"), ("ao-pcm-file", file), ("audio-format", "float") })
                    player.Handle.SetProperty(name, value);
                player.SetNightMode(true);
                player.SetSpeakers(SpeakerMode.Stereo);
                await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
                // Not Ended: a file takes the sound at once, so the end can come before the player has seen the start.
                await Wait.Until(() => player.Handle.GetFlag("eof-reached") == true, "the whole file written");
            }

            var bytes = await File.ReadAllBytesAsync(file);
            var data = bytes.AsSpan().IndexOf("data"u8) + 8;
            var samples = MemoryMarshal.Cast<byte, float>(bytes.AsSpan(data, (bytes.Length - data) / 4 * 4));
            var peak = 0f;
            foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
            Assert.InRange(peak, 0.3, 0.6);
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Automatic, on a device that takes stereo only (mpv's own option stands in for it).</summary>
    [Fact]
    public async Task NightModeMixesDownFirstWhenTheDeviceTakesFewerChannels()
    {
        _server.Add("/Videos/v1/stream", TestMedia.Wav(60, channels: 6), "audio/wav");
        await using var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a());
        player.Handle.SetProperty("audio-channels", "stereo");
        player.SetNightMode(true);
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        await Wait.Until(() => player.Handle.GetString("af") is { } af && af.Contains("format") && af.Contains("dynaudnorm"), "the mix before night mode");
        await Wait.Until(() => player.ReadStats() is { AudioOutputLayout: "stereo", AudioChannels: 6 }, "playing mixed down");
    }

    [Fact]
    public async Task SubtitleStyleReachesMpv()
    {
        var style = SubtitleStyle.Default with { Position = 80, BackgroundBox = true, TextColor = "#FFFF00", OverrideEmbedded = true };
        await using var player = MpvPlayer.Create(new NullVideoSurface(),
            new PlayerOptions(true, 1.5, 64, NullAudio: true, SubtitleStyle: style), a => a());

        Assert.Equal("80.000000", player.Handle.GetString("sub-pos"));
        Assert.Equal("background-box", player.Handle.GetString("sub-border-style"));
        Assert.Equal("#FFFFFF00", player.Handle.GetString("sub-color"));
        Assert.Equal("force", player.Handle.GetString("sub-ass-override"));
        Assert.Equal("1.500000", player.Handle.GetString("sub-scale"));
    }
}
