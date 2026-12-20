using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Playback speed in the player view model: the keys, the menu and what it shows.</summary>
public sealed class PlayerSpeedTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly TrackMemoryStore _memory;
    private readonly SettingsStore _settings;

    private static readonly MediaItem E1 =
        new("ep1", "Episode 1", MediaItemKind.Episode, "series-1", "Show", 1, 1, TimeSpan.FromMinutes(24), null, false);

    public PlayerSpeedTests()
    {
        _memory = new TrackMemoryStore(_dir.Path);
        _settings = new SettingsStore(_dir.Path);
        _server.Sources = Source;
        _server.Episodes = _ => [E1];
    }

    public void Dispose() => _dir.Dispose();

    private static PlaybackSource Source(string id) => new(
        id, "ms", new Uri($"http://fake/Videos/{id}/stream?static=true"), new Dictionary<string, string>(), null,
        TimeSpan.FromMinutes(24), [new AudioTrack(1, "jpn", null, true)], [], []);

    private async Task<PlayerViewModel> Started()
    {
        var request = new PlayRequest(E1, Source(E1.Id), new TrackSelection(1, null), TimeSpan.Zero);
        var vm = new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a());
        await vm.StartAsync(_player);
        return vm;
    }

    private void AtSpeed(double speed) => _player.Emit(_player.State with { Speed = speed });

    [Fact]
    public async Task RightBracketSpeedsUp()
    {
        var vm = await Started();

        vm.HandleKey(Key.OemCloseBrackets, KeyModifiers.None, "]");

        Assert.Equal(1.25, _player.State.Speed);
        Assert.Equal("Speed 1.25×", vm.Notice);
        Assert.Equal("1.25×", vm.SpeedLabel);
    }

    [Fact]
    public async Task LeftBracketSlowsDown()
    {
        var vm = await Started();

        vm.HandleKey(Key.OemOpenBrackets, KeyModifiers.None, "[");

        Assert.Equal(0.75, _player.State.Speed);
        Assert.Equal("Speed 0.75×", vm.Notice);
    }

    [Fact]
    public async Task TheKeysWhereUsBracketsSitDoNothingOnAHungarianLayout()
    {
        var vm = await Started();

        Assert.False(vm.HandleKey(Key.OemOpenBrackets, KeyModifiers.None, "ő"));
        Assert.False(vm.HandleKey(Key.OemCloseBrackets, KeyModifiers.None, "ú"));
        Assert.True(vm.HandleKey(Key.G, KeyModifiers.Control | KeyModifiers.Alt, "]")); // AltGr+G

        Assert.Equal(1.25, _player.State.Speed);
    }

    [Fact]
    public async Task BackspaceResets()
    {
        var vm = await Started();
        AtSpeed(1.5);

        vm.HandleKey(Key.Back, KeyModifiers.None);

        Assert.Equal(1, _player.State.Speed);
        Assert.Equal("Speed 1×", vm.Notice);
    }

    [Fact]
    public async Task AtTheEndsItStaysAndSaysSo()
    {
        var vm = await Started();
        AtSpeed(2);
        vm.HandleKey(Key.OemCloseBrackets, KeyModifiers.None, "]");
        Assert.Equal(2, _player.State.Speed);
        Assert.Equal("Speed 2×", vm.Notice);

        AtSpeed(0.5);
        vm.HandleKey(Key.OemOpenBrackets, KeyModifiers.None, "[");
        Assert.Equal(0.5, _player.State.Speed);
        Assert.Equal("Speed 0.5×", vm.Notice);
    }

    [Fact]
    public async Task PickingFromTheMenuSetsTheSpeed()
    {
        var vm = await Started();

        vm.SelectedSpeed = PlayerViewModel.SpeedOptions[4];

        Assert.Equal(1.5, _player.State.Speed);
        Assert.Equal("Speed 1.5×", vm.Notice);
    }

    [Fact]
    public async Task MenuFollowsThePlayer()
    {
        var vm = await Started();
        Assert.Equal(1, vm.SelectedSpeed?.Value);

        AtSpeed(1.75);
        Assert.Equal(1.75, vm.SelectedSpeed?.Value);

        AtSpeed(1.1);
        Assert.Null(vm.SelectedSpeed);
        Assert.Equal("1.1×", vm.SpeedLabel);
        Assert.Equal(1.1, _player.State.Speed);
        Assert.Null(vm.Notice);
    }

    [Fact]
    public async Task UncheckingTheSpeedInTheMenuKeepsItChecked()
    {
        // Ctrl+click deselects in a ListBox; the speed doesn't change, so the menu must still show it.
        var vm = await Started();
        AtSpeed(1.5);

        vm.SelectedSpeed = null;

        Assert.Equal(1.5, vm.SelectedSpeed?.Value);
        Assert.Equal(1.5, _player.State.Speed);
        Assert.Null(vm.Notice);
    }

    [Fact]
    public async Task OffGridStepsOntoTheGrid()
    {
        var vm = await Started();
        AtSpeed(1.1);

        vm.HandleKey(Key.OemCloseBrackets, KeyModifiers.None, "]");

        Assert.Equal(1.25, _player.State.Speed);
    }

    [Fact]
    public void OptionsAreTheSteps() =>
        Assert.Equal(["0.5×", "0.75×", "1×", "1.25×", "1.5×", "1.75×", "2×"], PlayerViewModel.SpeedOptions.Select(o => o.Label));
}
