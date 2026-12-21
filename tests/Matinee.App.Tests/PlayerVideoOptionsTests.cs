using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Shortcuts;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Aspect, fill screen, deinterlace and save frame in the player view model.</summary>
public sealed class PlayerVideoOptionsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly TrackMemoryStore _memory;
    private readonly SettingsStore _settings;

    private static readonly MediaItem E1 =
        new("ep1", "Episode 1", MediaItemKind.Episode, "series-1", "Show", 1, 1, TimeSpan.FromMinutes(24), null, false);

    public PlayerVideoOptionsTests()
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
            _settings, _time, a => a()) { FramesFolder = Path.Combine(_dir.Path, "frames") };
        await vm.StartAsync(_player);
        return vm;
    }

    [Theory]
    [InlineData(Key.C, PlayerCommand.CycleAspect)]
    [InlineData(Key.W, PlayerCommand.ToggleFillScreen)]
    [InlineData(Key.D, PlayerCommand.ToggleDeinterlace)]
    [InlineData(Key.P, PlayerCommand.SaveFrame)]
    public void PlainKeysMap(Key key, PlayerCommand command)
    {
        Assert.Equal(command, PlayerKeys.Map(key, KeyModifiers.None));
        Assert.Null(PlayerKeys.Map(key, KeyModifiers.Control));
        Assert.Null(PlayerKeys.Map(key, KeyModifiers.Control | KeyModifiers.Alt));
    }

    [Fact]
    public void KeyHelpListsThem()
    {
        var help = PlayerKeys.Help();
        Assert.Contains(new PlayerKeyHelp("C", "Next aspect ratio"), help);
        Assert.Contains(new PlayerKeyHelp("W", "Fill screen"), help);
        Assert.Contains(new PlayerKeyHelp("D", "Deinterlace"), help);
        Assert.Contains(new PlayerKeyHelp("P", "Save the frame as a picture"), help);
    }

    [Fact]
    public async Task StartsAtDefaults()
    {
        var vm = await Started();

        Assert.Equal("Auto", vm.SelectedAspect?.Label);
        Assert.False(vm.IsFillScreen);
        Assert.False(vm.IsDeinterlace);
        Assert.Null(_player.AspectOverride);
        Assert.False(_player.FillScreen);
    }

    [Fact]
    public void AspectOptionsInOrder() =>
        Assert.Equal(["Auto", "16:9", "4:3", "1.85:1", "2.35:1", "2.39:1"], PlayerViewModel.AspectOptions.Select(o => o.Label));

    [Fact]
    public async Task CKeyCyclesAndWrapsWithNotices()
    {
        var vm = await Started();

        vm.HandleKey(Key.C, KeyModifiers.None);
        Assert.Equal("16:9", _player.AspectOverride);
        Assert.Equal("Aspect 16:9", vm.Notice);
        Assert.Equal("16:9", vm.SelectedAspect?.Label);

        for (var i = 0; i < 4; i++) vm.HandleKey(Key.C, KeyModifiers.None);
        Assert.Equal("2.39:1", _player.AspectOverride);

        vm.HandleKey(Key.C, KeyModifiers.None);
        Assert.Null(_player.AspectOverride);
        Assert.Equal("Aspect auto", vm.Notice);
    }

    [Fact]
    public async Task PickingFromTheMenuSetsTheAspect()
    {
        var vm = await Started();

        vm.SelectedAspect = PlayerViewModel.AspectOptions[4];

        Assert.Equal("2.35:1", _player.AspectOverride);
        Assert.Equal("Aspect 2.35:1", vm.Notice);
    }

    [Fact]
    public async Task UncheckingTheMenuEntryKeepsTheAspect()
    {
        var vm = await Started();
        vm.SelectedAspect = PlayerViewModel.AspectOptions[2];

        vm.SelectedAspect = null; // Ctrl+click in the list

        Assert.Equal("4:3", _player.AspectOverride);
        Assert.Equal("4:3", vm.SelectedAspect?.Label);
    }

    [Fact]
    public async Task WKeyTogglesFillScreen()
    {
        var vm = await Started();

        vm.HandleKey(Key.W, KeyModifiers.None);
        Assert.True(vm.IsFillScreen);
        Assert.True(_player.FillScreen);
        Assert.Equal("Fill screen on", vm.Notice);

        vm.ToggleFillScreenCommand.Execute(null);
        Assert.False(_player.FillScreen);
        Assert.Equal("Fill screen off", vm.Notice);
    }

    [Fact]
    public async Task StartAppliesTheProfilesFillScreenQuietly()
    {
        await _settings.SaveAsync(AppSettings.Default with { FillScreen = true }, CancellationToken.None);

        var vm = await Started();

        Assert.True(vm.IsFillScreen);
        Assert.True(_player.FillScreen);
        Assert.Null(vm.Notice);
    }

    [Fact]
    public async Task CloseSavesFillScreenAndKeepsOtherSettings()
    {
        var vm = await Started();
        vm.HandleKey(Key.W, KeyModifiers.None);
        await _settings.UpdateAsync(s => s with { SeekStepSeconds = 30 }, CancellationToken.None);

        await vm.CloseAsync();

        Assert.True(_settings.Load().FillScreen);
        Assert.Equal(30, _settings.Load().SeekStepSeconds);
    }

    [Fact]
    public async Task DKeyTogglesDeinterlace()
    {
        var vm = await Started();

        vm.HandleKey(Key.D, KeyModifiers.None);
        Assert.True(_player.Deinterlace);
        Assert.Equal("Deinterlace on", vm.Notice);

        vm.ToggleDeinterlaceCommand.Execute(null);
        Assert.False(_player.Deinterlace);
        Assert.Equal("Deinterlace off", vm.Notice);
    }

    [Fact]
    public async Task PKeySavesTheFrameNamedByTitleAndPosition()
    {
        var vm = await Started();
        _player.Emit(_player.State with { Position = new TimeSpan(0, 12, 34) });

        vm.HandleKey(Key.P, KeyModifiers.None);
        await vm.PendingFrame!;

        var path = Assert.Single(_player.SavedFrames);
        Assert.Equal(Path.Combine(_dir.Path, "frames"), Path.GetDirectoryName(path));
        Assert.Equal($"{vm.Title} 00-12-34.png", Path.GetFileName(path));
        Assert.Equal($"Frame saved: {vm.Title} 00-12-34.png", vm.Notice);
    }

    [Fact]
    public async Task TwoSavesOfTheSameMomentGetTwoFiles()
    {
        var vm = await Started();
        var hold = new TaskCompletionSource();
        _player.HoldSaveFrame = hold.Task; // the first is still being written when the second starts

        vm.HandleKey(Key.P, KeyModifiers.None);
        var first = vm.PendingFrame!;
        vm.HandleKey(Key.P, KeyModifiers.None);
        hold.SetResult();
        await first;
        await vm.PendingFrame!;

        Assert.Equal(2, _player.SavedFrames.Distinct().Count());
    }

    [Fact]
    public async Task AFailedSaveSaysSo()
    {
        var vm = await Started();
        _player.FailSaveFrame = true;

        await vm.SaveFrameCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't save the frame", vm.Notice);
    }
}
