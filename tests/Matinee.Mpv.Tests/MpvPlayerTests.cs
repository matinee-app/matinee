using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Mpv.Tests.Support;

namespace Matinee.Mpv.Tests;

public sealed class MpvPlayerTests : IDisposable
{
    private const string Token = "tok";
    private const string Header = "MediaBrowser Client=\"Matinee\", Device=\"d\", DeviceId=\"i\", Version=\"0.3.0\", Token=\"tok\"";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly LocalMediaServer _server = new();

    public MpvPlayerTests()
    {
        _server.Add("/Videos/v1/stream", TestMedia.Wav(6), "audio/wav");
        _server.Add("/Videos/v1/s.srt", TestMedia.Srt(), "application/x-subrip");
        _server.Add("/Videos/v1/my%20subs.srt", TestMedia.Srt(), "application/x-subrip");
    }

    public void Dispose() => _server.Dispose();

    private static MpvPlayer CreatePlayer() =>
        MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a());

    /// <summary>Holds a player's event thread in the post of a state change, outside mpv_wait_event, so mpv's events queue
    /// up. A trailing post from the throttle's timer still runs inline: no thread-pool thread ever blocks here.</summary>
    private sealed class HeldEvents : IDisposable
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _released = new();
        private bool _armed;

        public MpvPlayer CreatePlayer(TimeSpan? joinTimeout = null)
        {
            var options = new PlayerOptions(true, 1.0, 64, NullAudio: true);
            return joinTimeout is { } limit
                ? MpvPlayer.Create(new NullVideoSurface(), options, Post, limit)
                : MpvPlayer.Create(new NullVideoSurface(), options, Post);
        }

        private void Post(Action action)
        {
            if (Volatile.Read(ref _armed) && Thread.CurrentThread.Name == "mpv events")
            {
                _entered.TrySetResult();
                _released.Wait();
            }
            action();
        }

        /// <summary>Changes the speed (which needs no file), and returns once the event thread is held in a post.</summary>
        public async Task HoldAsync(MpvPlayer player)
        {
            Volatile.Write(ref _armed, true);
            player.SetSpeed(1.25);
            await _entered.Task.WaitAsync(Timeout);
        }

        public void Dispose()
        {
            Volatile.Write(ref _armed, false);
            _released.Set();
        }
    }

    private PlayerMedia Media(TimeSpan start = default, bool withSubtitle = false, Uri? stream = null)
    {
        var subs = withSubtitle
            ? new[] { new SubtitleTrack(1, "eng", "English", false, false, true, _server.Url("/Videos/v1/s.srt")) }
            : [];
        return new PlayerMedia(
            stream ?? _server.Url("/Videos/v1/stream?static=true&mediaSourceId=m1"),
            new Dictionary<string, string> { ["Authorization"] = Header },
            [new AudioTrack(0, "und", null, true)],
            subs,
            new TrackSelection(0, null),
            start);
    }


    [Fact]
    public async Task LoadStartsAtRequestedPositionAndKnowsDuration()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(TimeSpan.FromSeconds(2)), CancellationToken.None).WaitAsync(Timeout);

        await Wait.Until(() => player.State.Position >= TimeSpan.FromSeconds(2), "position >= 2 s");
        await Wait.Until(() => player.State.Duration is not null, "duration");
        Assert.InRange(player.State.Duration!.Value.TotalSeconds, 5.8, 6.2);
        // The load unpauses on file-loaded, but IsPaused follows mpv's "pause" property event, which can arrive after
        // LoadAsync returns (it raced on a CI runner). Playing means the event arrives, not that it already has.
        await Wait.Until(() => !player.State.IsPaused, "unpaused");
    }

    [Fact]
    public async Task StreamRequestCarriesHeaderIntactAndNoTokenInUrl()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        var requests = _server.Requests.ToList();
        Assert.NotEmpty(requests);
        Assert.All(requests, r =>
        {
            Assert.Equal(Header, r.Headers["Authorization"]);
            Assert.DoesNotContain(Token, r.Path);
            Assert.DoesNotContain("api_key", r.Path, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ApiKey", r.Path, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task ExternalSubtitleLoadsWithHeaderAndCanBeSelected()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(withSubtitle: true), CancellationToken.None).WaitAsync(Timeout);

        var subRequest = Assert.Single(_server.Requests, r => r.Path.StartsWith("/Videos/v1/s.srt", StringComparison.Ordinal));
        Assert.Equal(Header, subRequest.Headers["Authorization"]);

        player.SelectSubtitle(1);
        await Wait.Until(() => player.Handle.GetInt64("sid") == 1, "sid = 1");
        player.SelectSubtitle(null);
        await Wait.Until(() => player.Handle.GetString("sid") == "no", "sid = no");
    }

    [Fact]
    public async Task PauseAndSeekUpdateState()
    {
        await using var player = CreatePlayer();
        var paused = new TaskCompletionSource();
        player.StateChanged += s =>
        {
            if (s.IsPaused) paused.TrySetResult();
        };
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        player.SetPaused(true);
        await paused.Task.WaitAsync(Timeout);
        player.Seek(TimeSpan.FromSeconds(4));
        await Wait.Until(() => Math.Abs(player.State.Position.TotalSeconds - 4) < 0.2, "position near 4 s");
    }

    [Fact]
    public async Task BoostedVolumeSetBeforeLoadSticks()
    {
        // The player applies the saved volume before it loads the first file.
        await using var player = CreatePlayer();
        player.SetVolume(140);
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        await Wait.Until(() => player.State.Volume == 140, "volume 140");
    }

    [Fact]
    public async Task VolumeBoostsUpToMaxAndClampsAbove()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        player.SetVolume(150);
        await Wait.Until(() => player.State.Volume == 150, "volume 150");
        player.SetVolume(40);
        await Wait.Until(() => player.State.Volume == 40, "volume 40");
        player.SetVolume(400);
        await Wait.Until(() => player.State.Volume == 150, "volume 400 held at 150");
    }

    [Fact]
    public async Task SpeedSetBeforeTheNextLoadSticks()
    {
        // One player plays every episode in a row: the speed must survive loadfile.
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        player.SetSpeed(1.5);
        await Wait.Until(() => player.State.Speed == 1.5, "speed 1.5");

        await player.LoadAsync(Media(TimeSpan.FromSeconds(1)), CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal(1.5, player.Handle.GetDouble("speed"));
        Assert.Equal(1.5, player.State.Speed);
    }

    [Fact]
    public async Task NightModeSetsAndClearsTheFilter()
    {
        await using var player = CreatePlayer();
        player.SetNightMode(true); // before the first file: the filter is an option, so it waits for the audio
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        Assert.Contains("dynaudnorm", player.Handle.GetString("af"));
        Assert.Contains("acompressor", player.Handle.GetString("af"));

        player.SetNightMode(false);
        Assert.DoesNotContain("dynaudnorm", player.Handle.GetString("af") ?? "");
        Assert.DoesNotContain("acompressor", player.Handle.GetString("af") ?? "");
    }

    [Fact]
    public async Task NightModeSurvivesTheNextLoad()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        player.SetNightMode(true);

        await player.LoadAsync(Media(TimeSpan.FromSeconds(1)), CancellationToken.None).WaitAsync(Timeout);

        Assert.Contains("dynaudnorm", player.Handle.GetString("af"));
        await Wait.Until(() => !player.State.IsPaused, "playing through the filter");
    }

    [Fact]
    public async Task SpeedClampsToTheRange()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        player.SetSpeed(2);
        await Wait.Until(() => player.State.Speed == 2, "speed 2");
        player.SetSpeed(1);
        await Wait.Until(() => player.State.Speed == 1, "speed 1");
        player.SetSpeed(4);
        await Wait.Until(() => player.State.Speed == 2, "speed 4 held at 2");
    }

    [Fact]
    public async Task EndOfFileRaisesEndedOnce()
    {
        await using var player = CreatePlayer();
        var ended = 0;
        player.Ended += () => Interlocked.Increment(ref ended);
        await player.LoadAsync(Media(TimeSpan.FromSeconds(5)), CancellationToken.None).WaitAsync(Timeout);

        await Wait.Until(() => Volatile.Read(ref ended) > 0, "Ended");
        // mpv reports changed properties in the order they were observed, the speed after the end of file: once this
        // speed has arrived, so has everything the end brought.
        player.SetSpeed(1.5);
        await Wait.Until(() => player.State.Speed == 1.5, "speed 1.5");
        Assert.Equal(1, Volatile.Read(ref ended));
    }

    [Fact]
    public async Task StreamThatDiesMidFileFailsInsteadOfEnding()
    {
        // A 60 s file whose connection always drops after ~1 s of audio (8 kHz, 16-bit mono = 16 000 bytes/s).
        _server.Add("/Videos/v2/stream", TestMedia.Wav(60), "audio/wav");
        _server.TruncateAfter("/Videos/v2/stream", 44 + 16_000);
        await using var player = CreatePlayer();
        var ended = 0;
        string? failure = null;
        player.Ended += () => Interlocked.Increment(ref ended);
        player.Failed += m => failure = m;

        await player.LoadAsync(Media(stream: _server.Url("/Videos/v2/stream?static=true")), CancellationToken.None)
            .WaitAsync(Timeout);

        await Wait.Until(() => failure is not null || Volatile.Read(ref ended) > 0, "Failed or Ended");
        Assert.Equal(0, Volatile.Read(ref ended));
        Assert.DoesNotContain(Token, failure);
    }

    /// <summary>mpv answers a seek it gets no data for by jumping to the end: taken as the end, it would mark the item watched
    /// and start the next one.</summary>
    [Fact]
    public async Task ASeekOnADroppedStreamFailsWhereItWentAndTheFileLoadsAgain()
    {
        const string path = "/Videos/v2/stream";
        _server.Add(path, TestMedia.Wav(60), "audio/wav");
        _server.TruncateAfter(path, 44 + 5 * 16_000);
        await using var player = CreatePlayer();
        var ended = 0;
        PlayerState? failed = null;
        player.Ended += () => Interlocked.Increment(ref ended);
        player.Failed += _ => failed = player.State;
        var media = Media(stream: _server.Url(path + "?static=true"));
        await player.LoadAsync(media, CancellationToken.None).WaitAsync(Timeout);

        player.Seek(TimeSpan.FromSeconds(40));

        await Wait.Until(() => failed is not null || Volatile.Read(ref ended) > 0, "Failed or Ended");
        Assert.Equal(0, Volatile.Read(ref ended));
        Assert.Equal((TimeSpan.FromSeconds(40), false), (failed!.Position, failed.IsPaused));

        _server.Restore(path);
        await player.LoadAsync(media with { Start = failed.Position }, CancellationToken.None).WaitAsync(Timeout);
        await Wait.Until(() => player.State.Position > TimeSpan.FromSeconds(40.2), "playback to go on");
        Assert.False(player.State.IsPaused);
    }

    /// <summary>Closing the player while it reconnects must not wait for a server that never answers.</summary>
    [Fact]
    public async Task DisposeDuringALoadThatGetsNoAnswerEnds()
    {
        const string path = "/Videos/v3/stream";
        _server.Add(path, TestMedia.Wav(6), "audio/wav");
        _server.Silence(path);
        var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a(),
            joinTimeout: System.Threading.Timeout.InfiniteTimeSpan);
        var load = player.LoadAsync(Media(stream: _server.Url(path)), CancellationToken.None);
        await Wait.Until(() => _server.Requests.Any(r => r.Path.StartsWith(path, StringComparison.Ordinal)), "the request");

        await player.DisposeAsync().AsTask().WaitAsync(Wait.DefaultTimeout);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
    }

    [Fact]
    public async Task NewLoadResetsPositionAndDuration()
    {
        using var held = new HeldEvents();
        await using var player = held.CreatePlayer();
        await player.LoadAsync(Media(TimeSpan.FromSeconds(3)), CancellationToken.None).WaitAsync(Timeout);
        await Wait.Until(() => player.State.Duration is not null && player.State.Position >= TimeSpan.FromSeconds(3), "first file");
        await held.HoldAsync(player); // else the new file's own duration can arrive before it's checked

        var second = player.LoadAsync(Media(TimeSpan.FromSeconds(1)), CancellationToken.None);

        Assert.Null(player.State.Duration);
        Assert.Equal(TimeSpan.FromSeconds(1), player.State.Position);
        held.Dispose();
        await second.WaitAsync(Timeout);
    }

    [Fact]
    public async Task LastOfQuickSeeksWhilePausedReachesSubscribers()
    {
        await using var player = CreatePlayer();
        PlayerState? last = null;
        player.StateChanged += s => last = s;
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        player.SetPaused(true);
        await Wait.Until(() => last is { IsPaused: true }, "paused");

        player.Seek(TimeSpan.FromSeconds(2));
        await Wait.Until(() => last!.Position.TotalSeconds is >= 1.8 and <= 2.2, "the first seek's position");
        player.Seek(TimeSpan.FromSeconds(4));

        // The first position was posted just now, so this one lands within the throttle's interval: its trailing post brings it.
        await Wait.Until(() => last!.Position.TotalSeconds is >= 3.8 and <= 4.2, "the last seek's position");
    }

    [Fact]
    public async Task LoadAfterDisposeThrows()
    {
        var player = CreatePlayer();
        await player.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => player.LoadAsync(Media(), CancellationToken.None));
    }

    [Fact]
    public async Task UnreachableStreamFailsWithoutToken()
    {
        await using var player = CreatePlayer();
        var closedPort = new Uri("http://127.0.0.1:9/Videos/v1/stream?static=true");

        var error = await Assert.ThrowsAsync<PlayerException>(() => player.LoadAsync(Media(stream: closedPort), CancellationToken.None).WaitAsync(Timeout));
        Assert.DoesNotContain(Token, error.Message);
    }

    [Fact]
    public async Task IgnoresUserConfigAndWritesNoLog()
    {
        await using var player = CreatePlayer();
        Assert.Equal("no", player.Handle.GetString("options/config"));
        Assert.True(string.IsNullOrEmpty(player.Handle.GetString("options/log-file")));
    }

    [Fact]
    public async Task DisposeStopsTheEventThreadAndIsIdempotent()
    {
        // No join timeout: the dispose only ends if the event thread does.
        var player = MpvPlayer.Create(new NullVideoSurface(), new PlayerOptions(true, 1.0, 64, NullAudio: true), a => a(),
            joinTimeout: System.Threading.Timeout.InfiniteTimeSpan);
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        await player.DisposeAsync().AsTask().WaitAsync(Timeout);
        Assert.True(player.Destroyed);
        await player.DisposeAsync();
    }

    [Fact]
    public async Task EndedFiresAgainAfterSeekingBackFromTheEnd()
    {
        await using var player = CreatePlayer();
        var ended = 0;
        player.Ended += () => Interlocked.Increment(ref ended);
        await player.LoadAsync(Media(TimeSpan.FromSeconds(5)), CancellationToken.None).WaitAsync(Timeout);
        await Wait.Until(() => Volatile.Read(ref ended) == 1, "first Ended");

        player.Seek(TimeSpan.FromSeconds(4.5));
        player.SetPaused(false);

        await Wait.Until(() => Volatile.Read(ref ended) == 2, "second Ended");
    }

    [Fact]
    public async Task SubtitleWithSpaceInItsPathLoadsAndMaps()
    {
        await using var player = CreatePlayer();
        var media = Media() with
        {
            Subtitles = [new SubtitleTrack(1, "eng", "English", false, false, true, _server.Url("/Videos/v1/my subs.srt"))],
        };

        await player.LoadAsync(media, CancellationToken.None).WaitAsync(Timeout);

        var subRequest = Assert.Single(_server.Requests, r => r.Path == "/Videos/v1/my%20subs.srt");
        Assert.Equal(Header, subRequest.Headers["Authorization"]);
        player.SelectSubtitle(1);
        await Wait.Until(() => player.Handle.GetInt64("sid") == 1, "sid = 1");
    }

    [Fact]
    public async Task DisposeWaitsForTheEventThreadBeforeDestroying()
    {
        using var held = new HeldEvents();
        var player = held.CreatePlayer(joinTimeout: TimeSpan.FromMilliseconds(200));
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        await held.HoldAsync(player);

        await player.DisposeAsync().AsTask().WaitAsync(Timeout); // returns while the event thread is still held
        Assert.False(player.Destroyed);

        held.Dispose();
        await Wait.Until(() => player.Destroyed, "destroyed after the event thread stopped");
    }

    /// <summary>Switching episodes twice in a row: "file loaded" for the first one can still be queued when the second
    /// load starts, and says nothing about it.</summary>
    [Fact]
    public async Task ALateEventOfAReplacedFileDoesNotFinishTheNextLoad()
    {
        using var held = new HeldEvents();
        await using var player = held.CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        await held.HoldAsync(player);

        var first = player.LoadAsync(Media(TimeSpan.FromSeconds(3)), CancellationToken.None);
        await Wait.Until(() => player.Handle.GetDouble("time-pos") >= 2.5, "mpv to load the first file");
        var second = player.LoadAsync(Media(stream: _server.Url("/Videos/missing")), CancellationToken.None);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Timeout));
        held.Dispose();

        await Assert.ThrowsAsync<PlayerException>(() => second.WaitAsync(Timeout));
    }

    [Fact]
    public async Task LoadResetsDelays()
    {
        await using var player = CreatePlayer();
        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);
        player.SetSubtitleDelay(TimeSpan.FromMilliseconds(500));
        player.SetAudioDelay(TimeSpan.FromMilliseconds(-300));
        player.SetSubtitleScale(1.3);
        await Wait.Until(() => player.Handle.GetDouble("sub-delay") is 0.5, "sub-delay set");
        Assert.Equal(-0.3, player.Handle.GetDouble("audio-delay")!.Value, 3);

        await player.LoadAsync(Media(), CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal(0, player.Handle.GetDouble("sub-delay"));
        Assert.Equal(0, player.Handle.GetDouble("audio-delay"));
        Assert.Equal(1.3, player.Handle.GetDouble("sub-scale")!.Value, 3); // the size is the profile's, not the file's
    }
}
