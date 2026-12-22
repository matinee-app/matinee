using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.App.Focusing;
using Matinee.App.Shortcuts;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>What keys, and actions that aren't keys, do in the player's two states.</summary>
public sealed class PlayerInputTests : IDisposable
{
    /// <summary>The controls without a view: they write down what they are asked.</summary>
    private sealed class Controls : IPlayerControls
    {
        public List<string> Asked { get; } = [];
        public bool IsActive { get; set; }

        public bool Enter(NavAction action)
        {
            Asked.Add($"enter {action}");
            return IsActive = true;
        }

        public bool Handle(NavAction action, bool isRepeat)
        {
            Asked.Add(action.ToString());
            if (action == NavAction.Back) IsActive = false;
            return true;
        }
    }

    private static readonly TimeSpan Start = TimeSpan.FromMinutes(6);

    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly Controls _controls = new();
    private readonly ShortcutService _shortcuts = new();

    public void Dispose() => _dir.Dispose();

    private async Task<PlayerViewModel> Started()
    {
        var memory = new TrackMemoryStore(_dir.Path);
        var settings = new SettingsStore(_dir.Path);
        var movie = new MediaItem("m1", "Movie", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(24), null, false);
        var source = new PlaybackSource("m1", "ms", new Uri("http://fake/m1"), new Dictionary<string, string>(), null,
            TimeSpan.FromMinutes(24), [new AudioTrack(1, "eng", null, true)], [],
            [new("One", TimeSpan.Zero), new("Two", TimeSpan.FromMinutes(5)), new("Three", TimeSpan.FromMinutes(12))]);
        var vm = new PlayerViewModel(new PlayRequest(movie, source, new TrackSelection(1, null), TimeSpan.Zero),
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, memory, () => AppSettings.Default.DefaultTracks),
                memory, settings.Load, _time, a => a()),
            settings, _time, a => a(), _shortcuts);
        await vm.StartAsync(_player);
        vm.Input.Controls = _controls;
        _player.Emit(_player.State with { Position = Start, Duration = TimeSpan.FromMinutes(24) });
        return vm;
    }

    /// <summary>What the page goes by once the player has closed. A gamepad finds its way as the keyboard does.</summary>
    [Fact]
    public async Task KnowsWhetherTheWayWasFoundWithTheMouse()
    {
        var vm = await Started();
        Press(vm, Key.Up);
        Press(vm, Key.Space);
        Assert.Null(vm.Input.UsedKeyboard);
        vm.Input.PointerPressed();
        Press(vm, Key.M);
        Assert.False(vm.Input.UsedKeyboard);
        vm.Input.Handle(NavAction.Left);
        Assert.True(vm.Input.UsedKeyboard);
        vm.Input.PointerPressed();
        Press(vm, Key.Tab);
        Assert.True(vm.Input.UsedKeyboard);
        vm.Input.PointerPressed();
        vm.Input.HandleKey(Key.Left, KeyModifiers.Alt); // closes it
        Assert.True(vm.Input.UsedKeyboard);
    }

    private static void Press(PlayerViewModel vm, Key key)
    {
        vm.Input.HandleKey(key, KeyModifiers.None);
        vm.Input.HandleKeyUp(key);
    }

    [Fact]
    public async Task WhileWatchingAnActionSeeksPausesChangesChapterAndGoesBack()
    {
        var vm = await Started();
        vm.IsFullscreen = true;

        vm.Input.Handle(NavAction.Left);
        vm.Input.Handle(NavAction.Right);
        Assert.Equal([TimeSpan.FromSeconds(-10), TimeSpan.FromSeconds(10)], _player.SeeksBy);
        vm.Input.Handle(NavAction.PageDown);
        Assert.Equal([TimeSpan.FromMinutes(12)], _player.Seeks);
        vm.Input.Handle(NavAction.Select);
        Assert.True(vm.IsPaused);
        vm.Input.Handle(NavAction.Back);
        Assert.False(vm.IsFullscreen);
        Assert.Null(vm.PendingClose);
        Assert.Empty(_controls.Asked);
    }

    [Fact]
    public async Task WhileWatchingSelectSkipsWhatCanBeSkipped()
    {
        _server.Segments = _ => [new SkipSegment(SegmentKind.Intro, Start - TimeSpan.FromSeconds(5), Start + TimeSpan.FromMinutes(1))];
        var vm = await Started();
        await Wait.Until(() => vm.SkipLabel is not null, "the skip button");

        vm.Input.Handle(NavAction.Select);

        Assert.False(vm.IsPaused);
        Assert.Equal([Start + TimeSpan.FromMinutes(1)], _player.Seeks);
    }

    [Fact]
    public async Task WhileWatchingUpAndDownEnterTheControlsUnlessTheyAreKeys()
    {
        var vm = await Started();

        Press(vm, Key.Up);
        Assert.Equal(105, _player.State.Volume);
        Press(vm, Key.Down);
        Assert.Equal(100, _player.State.Volume);
        Assert.Empty(_controls.Asked);

        vm.Input.Handle(NavAction.Up);
        _controls.IsActive = false;
        vm.Input.Handle(NavAction.Down);
        _controls.IsActive = false;
        Press(vm, Key.Tab);
        Assert.Equal(["enter Up", "enter Down", "enter NextGroup"], _controls.Asked);
        Assert.Equal(100, _player.State.Volume);
    }

    [Fact]
    public async Task InTheControlsOnlyArrowsTabEnterAndEscLoseTheirShortcuts()
    {
        _shortcuts.Use(_shortcuts.Set.With(ShortcutCatalog.Of(PlayerCommand.ToggleMute), [new KeyChord(PhysicalKey.ArrowUp), new KeyChord(PhysicalKey.U)]));
        var vm = await Started();
        _controls.IsActive = true;

        foreach (var key in new[] { Key.Up, Key.Down, Key.Left, Key.Right, Key.Tab, Key.Enter }) Press(vm, key);
        Assert.Equal(["Up", "Down", "Left", "Right", "NextGroup", "Select"], _controls.Asked);
        Assert.Equal((100, false), (_player.State.Volume, _player.State.IsMuted));

        Press(vm, Key.Space);
        Assert.True(vm.IsPaused);
        Press(vm, Key.U);
        Assert.True(_player.State.IsMuted);
        Press(vm, Key.PageDown);
        Assert.Equal([TimeSpan.FromMinutes(12)], _player.Seeks);
        Assert.Equal(6, _controls.Asked.Count);
    }

    [Theory]
    [InlineData(Key.Space, KeyModifiers.None)]
    [InlineData(Key.Down, KeyModifiers.Shift)] // a list would pick with it
    public async Task InTheControlsAKeyWithoutAShortcutPressesNothing(Key key, KeyModifiers modifiers)
    {
        _shortcuts.Use(_shortcuts.Set.With(ShortcutCatalog.Of(PlayerCommand.TogglePause), []));
        var vm = await Started();
        Assert.False(vm.Input.HandleKey(key, modifiers));
        vm.Input.HandleKeyUp(key);

        _controls.IsActive = true;

        Assert.True(vm.Input.HandleKey(key, modifiers));
        Assert.False(vm.IsPaused);
        Assert.Empty(_controls.Asked);
    }

    [Fact]
    public async Task HeldEscLeavesTheControlsAndNotThePlayer()
    {
        var vm = await Started();
        _controls.IsActive = true;

        vm.Input.HandleKey(Key.Escape, KeyModifiers.None);
        vm.Input.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.Null(vm.PendingClose);

        vm.Input.HandleKeyUp(Key.Escape);
        vm.Input.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.NotNull(vm.PendingClose);
        await vm.PendingClose;
    }
}
