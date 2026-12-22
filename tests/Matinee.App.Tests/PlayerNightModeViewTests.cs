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

/// <summary>The bottom bar's moon button in the real view: it toggles night mode and is highlighted while
/// it's on.</summary>
public sealed class PlayerNightModeViewTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();

    private static readonly MediaItem Movie =
        new("m1", "Movie", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);

    public void Dispose() => _dir.Dispose();

    private async Task<(PlayerViewModel Vm, Button Button)> ShowButton()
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
        return (vm, view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "NightModeButton"));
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
    public async Task ClickTogglesAndHighlights()
    {
        var (vm, button) = await ShowButton();
        Assert.DoesNotContain("pinned", button.Classes);

        button.Command!.Execute(null);
        Pump();

        Assert.True(_player.NightMode);
        Assert.Contains("pinned", button.Classes);
        Assert.Equal("Night mode on", vm.Notice);
    }
}
