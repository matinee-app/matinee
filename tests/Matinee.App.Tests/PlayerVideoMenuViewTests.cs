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

/// <summary>The top bar's Video menu in the real view: the aspect list, the two switches and the save button.</summary>
public sealed class PlayerVideoMenuViewTests : IDisposable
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
            settings, time, a => a()) { FramesFolder = Path.Combine(_dir.Path, "frames") };
        await vm.StartAsync(_player);
        var view = new PlayerOverlayView { DataContext = vm };
        new Window { Width = 1280, Height = 720, Content = view }.Show();
        vm.OnPointerMoved();
        Pump();
        return (vm, view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoButton"));
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static T Named<T>(Flyout flyout, string name) where T : Control =>
        ((Control)flyout.Content!).GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task VideoButtonSitsBesideTheTracksMenu()
    {
        var (_, button) = await ShowButton();
        var bar = (StackPanel)button.Parent!;
        var tracks = bar.Children.OfType<Button>().Single(b => b.Name == "TracksButton");

        Assert.Equal(bar.Children.IndexOf(tracks) - 1, bar.Children.IndexOf(button));
        Assert.Equal("Video (C / W / D / P)", ToolTip.GetTip(button));
    }

    [AvaloniaFact]
    public async Task TheMenuDrivesTheOptions()
    {
        var (vm, button) = await ShowButton();
        var flyout = (Flyout)button.Flyout!;
        flyout.ShowAt(button);
        Pump();

        var aspects = Named<ListBox>(flyout, "AspectList");
        Assert.Equal(6, aspects.ItemCount);
        Assert.Equal("Auto", (aspects.SelectedItem as AspectOption)?.Label);
        aspects.SelectedIndex = 4;
        Pump();
        Assert.Equal("2.35:1", _player.AspectOverride);

        // Set as a click or a drag of the knob would: the switch's value drives the option.
        Named<ToggleSwitch>(flyout, "FillScreenSwitch").IsChecked = true;
        Named<ToggleSwitch>(flyout, "DeinterlaceSwitch").IsChecked = true;
        Pump();
        Assert.True(_player.FillScreen);
        Assert.True(_player.Deinterlace);
        Assert.Equal("Deinterlace on", vm.Notice);

        vm.HandleKey(Avalonia.Input.Key.W, Avalonia.Input.KeyModifiers.None); // and the key moves the switch
        Pump();
        Assert.False(Named<ToggleSwitch>(flyout, "FillScreenSwitch").IsChecked);

        await vm.SaveFrameCommand.ExecuteAsync(null);
        Assert.NotNull(Named<Button>(flyout, "SaveFrameButton").Command);
        Assert.Single(_player.SavedFrames);
    }
}
