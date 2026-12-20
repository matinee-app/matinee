using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Mpv.Tests.Support;

namespace Matinee.Mpv.Tests;

/// <summary>Aspect override, fill screen, deinterlace and save frame on a real libmpv (no video output).</summary>
public sealed class MpvVideoOptionsTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly LocalMediaServer _server = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", $"frames-{Guid.NewGuid():N}");

    public void Dispose()
    {
        _server.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static MpvPlayer CreatePlayer() =>
        MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(false, 1.0, 64, NullAudio: true), a => a());

    private PlayerMedia Media(bool video, TimeSpan start = default)
    {
        _server.Add("/Videos/v1/stream",
            video ? TestVideo.Bytes ?? throw new InvalidOperationException(TestVideo.LastError) : TestMedia.Wav(6),
            video ? "video/x-matroska" : "audio/wav");
        return new PlayerMedia(_server.Url("/Videos/v1/stream?static=true"), new Dictionary<string, string>(),
            [new AudioTrack(0, "und", null, true)], [], new TrackSelection(0, null), start);
    }

    [Fact]
    public async Task VideoOptionsSetAndSurviveTheNextLoad()
    {
        await using var player = CreatePlayer();
        var initialAspect = player.Handle.GetString("video-aspect-override");
        player.SetAspectOverride("2.35:1"); // before the first file, as the player applies the saved fill screen
        player.SetFillScreen(true);
        player.SetDeinterlace(true);
        await player.LoadAsync(Media(video: true), CancellationToken.None).WaitAsync(Timeout);
        await player.LoadAsync(Media(video: true, TimeSpan.FromSeconds(1)), CancellationToken.None).WaitAsync(Timeout);

        Assert.InRange(player.Handle.GetDouble("video-aspect-override") ?? 0, 2.34, 2.36);
        Assert.Equal(1.0, player.Handle.GetDouble("panscan"));
        Assert.Equal("yes", player.Handle.GetString("deinterlace"));

        player.SetAspectOverride(null);
        player.SetFillScreen(false);
        player.SetDeinterlace(false);

        Assert.Equal(initialAspect, player.Handle.GetString("video-aspect-override")); // auto is mpv's own default, not the deprecated -1
        Assert.Equal(0.0, player.Handle.GetDouble("panscan"));
        Assert.Equal("no", player.Handle.GetString("deinterlace"));
    }

    [Fact]
    public async Task SaveFrameWritesAPng()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(video: true), CancellationToken.None).WaitAsync(Timeout);
        // video-params arrive before the first frame reaches the output; a frame rate estimate needs two shown frames.
        await Wait.Until(() => player.ReadStats() is { Width: not null, Fps: not null }, "frames on the output");
        var path = Path.Combine(_dir, "frame.png");

        await player.SaveFrameAsync(path).WaitAsync(Timeout);

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], bytes[..4]);
    }

    [Fact]
    public async Task SaveFrameWithoutVideoThrows()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(video: false), CancellationToken.None).WaitAsync(Timeout);

        await Assert.ThrowsAsync<PlayerException>(() => player.SaveFrameAsync(Path.Combine(_dir, "none.png")).WaitAsync(Timeout));
    }
}
