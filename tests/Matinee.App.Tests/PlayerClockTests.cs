using Matinee.App.Features.Player;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>The clock's other face: the time left and when the video ends.</summary>
public sealed class PlayerClockTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 20, 0, 0, TimeSpan.Zero));
    private readonly SettingsStore _settings;

    public PlayerClockTests() => _settings = new SettingsStore(_dir.Path);

    public void Dispose() => _dir.Dispose();

    private async Task<PlayerViewModel> Started()
    {
        var movie = new MediaItem("m1", "Film", MediaItemKind.Movie, null, null, null, null, null, null, false);
        var source = new PlaybackSource("m1", "ms", new Uri("http://fake/m1"), new Dictionary<string, string>(), null, TimeSpan.Zero,
            [new AudioTrack(1, "eng", null, true)], [], []);
        var memory = new TrackMemoryStore(_dir.Path);
        var vm = new PlayerViewModel(new PlayRequest(movie, source, new TrackSelection(1, null), TimeSpan.Zero),
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, memory, () => AppSettings.Default.DefaultTracks),
                memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a());
        await vm.StartAsync(_player);
        return vm;
    }

    private void At(double minutes, double speed = 1) => _player.Emit(_player.State with
    {
        Position = TimeSpan.FromMinutes(minutes), Duration = TimeSpan.FromMinutes(90), Speed = speed,
    });

    private string EndsIn(double minutes) => Labels.EndsAt(_time.GetLocalNow(), TimeSpan.FromMinutes(minutes));

    [Fact]
    public async Task AClickShowsTheTimeLeftAndTheEndAtTheCurrentSpeed()
    {
        var vm = await Started();
        vm.ToggleClockCommand.Execute(null);
        Assert.False(vm.ShowsTimeLeft); // nothing to count down from yet

        At(30);
        Assert.True(vm.ShowsTimeLeft);
        Assert.Equal(("30:00", "−1:00:00", EndsIn(60)), (vm.PositionLabel, vm.ClockTotal, vm.EndsAtLabel));

        At(30, speed: 2);
        Assert.Equal(("−1:00:00", EndsIn(30)), (vm.ClockTotal, vm.EndsAtLabel));

        vm.ToggleClockCommand.Execute(null);
        Assert.Equal((false, "1:30:00"), (vm.ShowsTimeLeft, vm.ClockTotal));
    }

    /// <summary>A paused player reports nothing, but the end moves on.</summary>
    [Fact]
    public async Task TheEndMovesOnWhilePaused()
    {
        var vm = await Started();
        At(30);
        vm.ToggleClockCommand.Execute(null);

        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(EndsIn(60), vm.EndsAtLabel);
    }

    /// <summary>Reports come a little early or late; near a full minute the shown end must not jump back and forth.</summary>
    [Fact]
    public async Task ReportsThatWaverDoNotMoveTheEnd()
    {
        var vm = await Started();
        vm.ToggleClockCommand.Execute(null);
        At(30);
        var end = vm.EndsAtLabel;

        At(30 + 1 / 60.0); // a second early: just before the full minute

        Assert.Equal(end, vm.EndsAtLabel);
        Assert.NotEqual(end, EndsIn(60 - 1 / 60.0));
    }

    [Fact]
    public async Task TheChoiceIsKeptForTheNextVideo()
    {
        var vm = await Started();
        vm.ToggleClockCommand.Execute(null);
        await vm.CloseAsync();

        var next = await Started();
        At(30);

        Assert.True(next.ShowsTimeLeft);
    }
}
