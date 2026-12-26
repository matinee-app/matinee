using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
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

/// <summary>The bottom bar and its menus at the window's smallest size, with every button and long lists.</summary>
public sealed class PlayerBarLayoutTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly TrackMemoryStore _memory;

    public PlayerBarLayoutTests()
    {
        _memory = new TrackMemoryStore(_dir.Path);
        _server.Episodes = _ => [.. Enumerable.Range(1, 20).Select(Ep)];
    }

    public void Dispose()
    {
        _memory.Drain(); // a track pick is saved in the background
        _dir.Dispose();
    }

    private static MediaItem Ep(int n) =>
        new($"e{n}", $"Episode {n}", MediaItemKind.Episode, "series-1", "Show", 1, n, TimeSpan.FromMinutes(90), null, false);

    private async Task<(Window Window, PlayerOverlayView View, PlayerViewModel Vm)> Show(double width, double height)
    {
        var settings = new SettingsStore(_dir.Path);
        var time = new FakeTimeProvider();
        var source = new PlaybackSource("e1", "ms", new Uri("http://fake/e1"), new Dictionary<string, string>(), null, TimeSpan.FromMinutes(90),
            [new AudioTrack(1, "eng", null, true)],
            [.. Enumerable.Range(2, 20).Select(i => new SubtitleTrack(i, "eng", $"Track {i}", false, false, false, null))],
            [.. Enumerable.Range(0, 20).Select(i => new Chapter($"Chapter {i}", TimeSpan.FromMinutes(4 * i)))]);
        var vm = new PlayerViewModel(new PlayRequest(Ep(1), source, new TrackSelection(1, 2), TimeSpan.Zero),
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, settings.Load, time, a => a()),
            settings, time, a => a());
        await vm.StartAsync(_player);
        _player.Emit(_player.State with { Position = TimeSpan.FromMinutes(75), Duration = TimeSpan.FromMinutes(90) });
        var view = new PlayerOverlayView { DataContext = vm };
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        vm.OnPointerMoved();
        Pump();
        return (window, view, vm);
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    [AvaloniaTheory]
    [InlineData(720, false, false, false)]
    [InlineData(739, false, false, false)]
    [InlineData(740, true, false, false)]
    [InlineData(859, true, false, false)]
    [InlineData(860, true, true, false)]
    [InlineData(720, false, false, true)]
    [InlineData(740, true, false, true)]
    [InlineData(860, true, true, true)]
    [InlineData(1000, true, true, true)]
    public async Task EveryButtonFitsAndTheRestMakesRoom(double width, bool chapterSteps, bool slider, bool timeLeft)
    {
        var (window, view, vm) = await Show(width, 480);
        if (timeLeft) vm.ToggleClockCommand.Execute(null);
        // Headless text is far wider than the app's font: "1:15:00 / 1:30:00" is really under 130 wide.
        view.FindControl<TextBlock>("Clock")!.Width = 130;
        view.FindControl<TextBlock>("EndsAt")!.Width = 140; // " · Ends at 10:35 PM"
        Pump();

        Assert.Equal(slider, view.FindControl<Slider>("VolumeSlider")!.IsVisible);
        var buttons = view.FindControl<Control>("BottomContent")!.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains("player") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(chapterSteps ? 14 : 12, buttons.Count);
        Assert.All(buttons, b =>
        {
            var left = b.TranslatePoint(default, view)!.Value.X;
            Assert.InRange(left, 24, width - 24 - b.Bounds.Width);
            Assert.True(b.Bounds.Inflate(b.Margin).Width >= b.DesiredSize.Width - 0.5); // the desired size includes the margin
        });
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("EpisodesButton")]
    [InlineData("TracksButton")]
    [InlineData("ChaptersButton")]
    public async Task TheMenusOpenUpwardsWithinASmallWindow(string name)
    {
        var (window, view, _) = await Show(720, 480);
        var button = view.FindControl<Button>(name)!;
        var flyout = (Flyout)button.Flyout!;

        flyout.ShowAt(button);
        Pump();

        var menu = ((Control)flyout.Content!).FindAncestorOfType<FlyoutPresenter>()!;
        var top = menu.PointToScreen(default).Y;
        Assert.True(top >= view.PointToScreen(default).Y, $"the menu starts {view.PointToScreen(default).Y - top} px above the window");
        Assert.True(menu.PointToScreen(new Point(0, menu.Bounds.Height)).Y <= button.PointToScreen(default).Y, "the menu covers its button");
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheSubtitleRowsWorkUnlessSubtitlesAreOff()
    {
        var (window, view, vm) = await Show(1280, 720);
        var button = view.FindControl<Button>("TracksButton")!;
        var flyout = (Flyout)button.Flyout!;
        flyout.ShowAt(button);
        Pump();
        var steps = ((Control)flyout.Content!).GetLogicalDescendants().OfType<StackPanel>().Single(c => c.Name == "SubtitleSteps");
        Button Larger() => steps.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, vm.SubtitleSize.UpCommand));

        Assert.True(Larger().IsEffectivelyEnabled);
        Assert.Equal("Subtitles later (X)", ToolTip.GetTip(steps.GetVisualDescendants().OfType<Button>()
            .Single(b => ReferenceEquals(b.Command, vm.SubtitleDelay.UpCommand))));

        vm.Tracks.SelectedSubtitle = vm.Tracks.SubtitleOptions[0]; // Off
        Pump();
        Assert.False(Larger().IsEffectivelyEnabled);
        window.Close();
    }
}
