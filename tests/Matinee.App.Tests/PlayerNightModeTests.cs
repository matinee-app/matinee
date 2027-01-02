using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>The sound settings of the player view model: night mode (the key, the profile's setting) and the speakers.</summary>
public sealed class PlayerNightModeTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly TrackMemoryStore _memory;
    private readonly SettingsStore _settings;

    private static readonly MediaItem E1 =
        new("ep1", "Episode 1", MediaItemKind.Episode, "series-1", "Show", 1, 1, TimeSpan.FromMinutes(24), null, false);

    public PlayerNightModeTests()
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

    [Fact]
    public async Task StartAppliesTheProfilesNightMode()
    {
        await _settings.SaveAsync(AppSettings.Default with { NightMode = true }, CancellationToken.None);

        var vm = await Started();

        Assert.True(vm.IsNightMode);
        Assert.True(_player.NightMode);
        Assert.Null(vm.Notice); // applied quietly: no toggle happened
    }

    [Fact]
    public async Task NKeyTogglesWithANotice()
    {
        var vm = await Started();

        Assert.True(vm.HandleKey(Key.N, KeyModifiers.None));
        Assert.True(vm.IsNightMode);
        Assert.True(_player.NightMode);
        Assert.Equal("Night mode on", vm.Notice);

        vm.HandleKeyUp(Key.N);
        vm.HandleKey(Key.N, KeyModifiers.None);
        Assert.False(vm.IsNightMode);
        Assert.False(_player.NightMode);
        Assert.Equal("Night mode off", vm.Notice);
    }

    [Fact]
    public async Task CloseSavesNightModeAndKeepsOtherSettings()
    {
        var vm = await Started();
        vm.HandleKey(Key.N, KeyModifiers.None);
        // Changed elsewhere (another window's Settings) while the player is open.
        await _settings.UpdateAsync(s => s with { SeekStepSeconds = 30 }, CancellationToken.None);

        await vm.CloseAsync();

        Assert.True(_settings.Load().NightMode);
        Assert.Equal(30, _settings.Load().SeekStepSeconds);
    }

    [Fact]
    public async Task CloseTurnedOffSavesOff()
    {
        await _settings.SaveAsync(AppSettings.Default with { NightMode = true }, CancellationToken.None);
        var vm = await Started();
        vm.HandleKey(Key.N, KeyModifiers.None);

        await vm.CloseAsync();

        Assert.False(_settings.Load().NightMode);
    }

    [Fact]
    public async Task SpeakersStartAsSavedAndAPickAppliesAtOnceAndIsSaved()
    {
        await _settings.SaveAsync(AppSettings.Default with { Speakers = SpeakerMode.Stereo }, CancellationToken.None);
        var vm = await Started();
        Assert.Equal((SpeakerMode.Stereo, "Stereo"), (_player.Speakers, vm.SpeakersLabel));

        vm.SpeakersSwitch = false;
        Assert.Equal((SpeakerMode.Automatic, "Automatic"), (_player.Speakers, vm.SpeakersLabel));

        await vm.CloseAsync();
        Assert.Equal(SpeakerMode.Automatic, _settings.Load().Speakers);
    }

    [Fact]
    public async Task ClosingKeepsSpeakersChangedElsewhereUnlessPickedHere()
    {
        var vm = await Started();
        await _settings.UpdateAsync(s => s with { Speakers = SpeakerMode.Stereo }, CancellationToken.None);
        vm.HandleKey(Key.N, KeyModifiers.None); // something to save

        await vm.CloseAsync();

        Assert.Equal((SpeakerMode.Stereo, true), (_settings.Load().Speakers, _settings.Load().NightMode));
    }
}
