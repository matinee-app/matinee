using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Platform;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>What the player shows and which keys work while the connection is lost.</summary>
public sealed class PlayerReconnectTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly Awake _awake = new();

    private sealed class Awake : IKeepAwake
    {
        public bool Last { get; private set; }
        public void Set(bool awake) => Last = awake;
        public void Touch() { }
    }

    public PlayerReconnectTests() => _server.Sources = Source;

    public void Dispose() => _dir.Dispose();

    private static PlaybackSource Source(string id) => new(id, "ms", new Uri($"http://fake/{id}"), new Dictionary<string, string>(), null,
        TimeSpan.FromMinutes(90), [new AudioTrack(1, "eng", null, true)], [], []);

    private async Task<PlayerViewModel> Dropped(bool serverDown = true)
    {
        var movie = new MediaItem("m1", "Film", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);
        var memory = new TrackMemoryStore(_dir.Path);
        var settings = new SettingsStore(_dir.Path);
        var vm = new PlayerViewModel(new PlayRequest(movie, Source("m1"), new TrackSelection(1, null), TimeSpan.Zero),
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, memory, () => AppSettings.Default.DefaultTracks),
                memory, settings.Load, _time, a => a()),
            settings, _time, a => a()) { KeepAwake = _awake };
        await vm.StartAsync(_player);
        _player.Emit(_player.State with { Position = new TimeSpan(0, 42, 10), Duration = TimeSpan.FromMinutes(90) });
        vm.HandleKey(Key.X, KeyModifiers.None); // subtitles 100 ms later
        if (serverDown) _server.Throws[nameof(IMediaServer.GetPlaybackSourcesAsync)] = new HttpRequestException("down");
        _player.RaiseFailed("The stream stopped before the end.");
        return vm;
    }

    private Task GivenUp(PlayerViewModel vm) => Wait.Until(() =>
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        return vm.ConnectionError is not null;
    }, "the session to give up");

    [Fact]
    public async Task TheVideoCarriesOnWithItsDelay()
    {
        var vm = await Dropped(serverDown: false);

        Assert.False(vm.IsReconnecting);
        Assert.Null(vm.ConnectionError);
        Assert.Equal(2, _player.Loads.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(100), _player.SubtitleDelay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EscClosesAtOnceEvenWithTheInfoCardOpen(bool givenUp)
    {
        var vm = await Dropped();
        Assert.True(vm.IsReconnecting);
        if (givenUp) await GivenUp(vm);
        vm.ToggleInfoCommand.Execute(null);

        vm.HandleKey(Key.Escape, KeyModifiers.None);

        await vm.PendingClose!.WaitAsync(Wait.DefaultTimeout);
        Assert.Equal(1, _player.DisposeCount);
    }

    /// <summary>The Close and Back buttons, and the pointer to click them with.</summary>
    [Fact]
    public async Task TheControlsStayUpUntilItPlaysAgain()
    {
        var vm = await Dropped();
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(vm.ControlsVisible);
        vm.OnPointerExited();
        Assert.True(vm.ControlsVisible);

        await GivenUp(vm);
        Assert.True(vm.ControlsVisible);
    }

    [Fact]
    public async Task EnterTriesAgainOnceItGaveUp()
    {
        var vm = await Dropped();
        await GivenUp(vm);
        Assert.Equal(("Can't reach the server", "Stopped at 42:10"), (vm.ConnectionError, vm.StoppedAtLabel));
        Assert.False(_awake.Last); // the PC may sleep
        _server.Throws.Clear();

        Assert.True(vm.HandleKey(Key.Enter, KeyModifiers.None));

        Assert.Null(vm.ConnectionError);
        Assert.Equal(new TimeSpan(0, 42, 10), _player.Loads[^1].Start);
        Assert.True(_awake.Last);
    }

    [Fact]
    public async Task PauseAndSeekDoNothingMeanwhile()
    {
        var vm = await Dropped();

        vm.HandleKey(Key.Space, KeyModifiers.None);
        vm.HandleKey(Key.Right, KeyModifiers.None);
        vm.SeekToCommand.Execute(0.1);

        Assert.False(_player.State.IsPaused);
        Assert.Empty(_player.SeeksBy);
        Assert.Empty(_player.Seeks);
    }
}
