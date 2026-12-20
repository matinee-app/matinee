using Avalonia.Controls;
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

/// <summary>The bar's speed button in the real view: it shows the speed and its menu lists the steps.</summary>
public sealed class PlayerSpeedViewTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();

    private static readonly MediaItem Movie =
        new("m1", "Movie", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);

    public void Dispose() => _dir.Dispose();

    private async Task<(PlayerViewModel Vm, Button Button)> Show()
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
        return (vm, view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SpeedButton"));
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static string? Text(Button button) =>
        button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text;

    [AvaloniaFact]
    public async Task SpeedButtonShowsTheSpeed()
    {
        var (_, button) = await Show();

        Assert.Equal("1×", Text(button));
        Assert.Equal("Playback speed ([ / ])", ToolTip.GetTip(button));

        _player.Emit(_player.State with { Speed = 1.5 });
        Pump();
        Assert.Equal("1.5×", Text(button));
    }

    [AvaloniaFact]
    public async Task SpeedMenuListsTheStepsAndPicksOne()
    {
        var (vm, button) = await Show();
        var flyout = (Flyout)button.Flyout!;

        flyout.ShowAt(button);
        Pump();
        var list = Assert.IsType<ListBox>(flyout.Content);
        Assert.Equal("SpeedList", list.Name);
        Assert.Equal(7, list.ItemCount);
        Assert.True(vm.IsMenuOpen);

        list.SelectedIndex = 4;
        Pump();

        Assert.Equal(1.5, _player.State.Speed);
        Assert.False(flyout.IsOpen);
    }
}
