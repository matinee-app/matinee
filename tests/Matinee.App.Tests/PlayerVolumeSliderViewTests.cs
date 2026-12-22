using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Player;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>The overlay's volume slider in the real view: it reaches the boost ceiling, marks 100%, sticks to it on a
/// drag (not with Shift), resets to it on a double-click and steps by 5 on the wheel.</summary>
public sealed class PlayerVolumeSliderViewTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();

    private static readonly MediaItem Movie =
        new("m1", "Movie", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);

    public void Dispose() => _dir.Dispose();

    private async Task<Slider> ShowSlider()
    {
        var memory = new TrackMemoryStore(_dir.Path);
        var settings = new SettingsStore(_dir.Path);
        var time = new FakeTimeProvider();
        var source = new PlaybackSource("m1", "ms", new Uri("http://fake/m1"), new Dictionary<string, string>(), null,
            TimeSpan.FromMinutes(90), [new AudioTrack(1, "eng", null, true)], [], []);
        var vm = new PlayerViewModel(new PlayRequest(Movie, source, new TrackSelection(1, null), TimeSpan.Zero),
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, memory, () => AppSettings.Default.DefaultTracks),
                memory, settings.Load, time, a => a()),
            settings, time, a => a());
        await vm.StartAsync(_player);
        var view = new PlayerOverlayView { DataContext = vm };
        new Window { Width = 1280, Height = 720, Content = view }.Show();
        vm.OnPointerMoved();
        Pump();
        return view.GetVisualDescendants().OfType<Slider>().Single();
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    [AvaloniaFact]
    public async Task SliderEndsAtTheBoostCeilingAndMarksHundred()
    {
        var slider = await ShowSlider();
        Assert.Equal(PlayerVolume.Max, slider.Maximum);
        Assert.Equal([100.0], slider.Ticks!);
    }

    private static Window WindowOf(Slider slider) => (Window)TopLevel.GetTopLevel(slider)!;

    private static Point At(Slider slider, double x) =>
        slider.TranslatePoint(new Point(x, slider.Bounds.Height / 2), WindowOf(slider))!.Value;

    /// <summary>Presses at the slider's left end, drags right a pixel at a time to its right end and releases,
    /// returning every volume the slider showed on the way.</summary>
    private static List<int> DragAcross(Slider slider, RawInputModifiers modifiers)
    {
        var window = WindowOf(slider);
        var seen = new List<int>();
        window.MouseDown(At(slider, 1), MouseButton.Left, modifiers);
        Pump();
        for (var x = 1.0; x < slider.Bounds.Width; x++)
        {
            window.MouseMove(At(slider, x), modifiers | RawInputModifiers.LeftMouseButton);
            Pump();
            seen.Add((int)Math.Round(slider.Value));
        }
        window.MouseUp(At(slider, slider.Bounds.Width - 1), MouseButton.Left, modifiers);
        Pump();
        return seen;
    }

    [AvaloniaFact]
    public async Task DragSticksToHundredAndCarriesOnPastIt()
    {
        var slider = await ShowSlider();
        var seen = DragAcross(slider, RawInputModifiers.None);
        Assert.Contains(100, seen);
        Assert.DoesNotContain(seen, v => v != 100 && Math.Abs(v - 100) <= PlayerVolume.SnapRange);
        Assert.True(seen[^1] > 140, $"drag ended at {seen[^1]}");
        Assert.Equal(seen[^1], _player.State.Volume);
    }

    [AvaloniaFact]
    public async Task ShiftDragDoesNotSnap()
    {
        var slider = await ShowSlider();
        var seen = DragAcross(slider, RawInputModifiers.Shift);
        Assert.Contains(seen, v => v != 100 && Math.Abs(v - 100) <= PlayerVolume.SnapRange);
    }

    [AvaloniaTheory]
    [InlineData(98)] // near 100, but only a drag snaps
    [InlineData(150)]
    public async Task SliderShowsThePlayersVolumeAsItIs(int volume)
    {
        var slider = await ShowSlider();
        _player.Emit(_player.State with { Volume = volume });
        Pump();
        Assert.Equal(volume, slider.Value);
    }

    [AvaloniaFact]
    public async Task DoubleClickResetsToHundred()
    {
        var slider = await ShowSlider();
        _player.Emit(_player.State with { Volume = 140 });
        Pump();
        var window = WindowOf(slider);
        var point = At(slider, 10);
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
        Pump();
        Assert.Equal(100, _player.State.Volume);
        Assert.Equal(100, slider.Value);
    }

    [AvaloniaFact]
    public async Task WheelStepsOntoTheGrid()
    {
        var slider = await ShowSlider();
        _player.Emit(_player.State with { Volume = 97 });
        Pump();
        var window = WindowOf(slider);
        var point = At(slider, slider.Bounds.Width / 2);
        window.MouseWheel(point, new Vector(0, 1));
        Pump();
        Assert.Equal(100, _player.State.Volume);
        window.MouseWheel(point, new Vector(0, -1));
        window.MouseWheel(point, new Vector(0, -1));
        Pump();
        Assert.Equal(90, _player.State.Volume);
    }

    [AvaloniaFact]
    public async Task TheWheelOverTheVideoChangesTheVolume()
    {
        var window = WindowOf(await ShowSlider());
        var vm = (PlayerViewModel)((PlayerOverlayView)window.Content!).DataContext!;
        var middle = new Point(640, 360);

        window.MouseWheel(middle, new Vector(0, -1));
        Pump();
        Assert.Equal(95, _player.State.Volume);
        Assert.Equal("Volume 95%", vm.Notice);

        for (var i = 0; i < 4; i++) window.MouseWheel(middle, new Vector(0, 0.25)); // a touchpad: many small moves
        Pump();
        Assert.Equal(100, _player.State.Volume);

        vm.IsKeyHelpOpen = true; // it scrolls
        Pump();
        window.MouseWheel(middle, new Vector(0, 1));
        Pump();
        Assert.Equal(100, _player.State.Volume);
    }
}
