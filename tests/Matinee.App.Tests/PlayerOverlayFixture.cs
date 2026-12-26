using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

/// <summary>The player's controls in their real window, over a fake player, with episodes: actions, keys and the mouse.</summary>
public sealed class PlayerOverlayFixture : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly TrackMemoryStore _memory;

    public PlayerOverlayFixture()
    {
        _memory = new TrackMemoryStore(_dir.Path);
        Server.Episodes = _ => [.. Episodes];
        Server.Sources = Source;
    }

    public FakeMediaServer Server { get; } = new();
    public FakePlayer Player { get; } = new();
    public FakeTimeProvider Time { get; } = new();
    public ShortcutService Shortcuts { get; } = new();
    public PlayerViewModel Vm { get; private set; } = null!;
    public PlayerOverlayWindow Window { get; private set; } = null!;
    public PlayerOverlayView View => (PlayerOverlayView)Window.Content!;
    public List<MediaItem> Episodes { get; } = [Ep(1, 1), Ep(1, 2), Ep(1, 3), Ep(2, 1), Ep(2, 2)];

    public static MediaItem Ep(int season, int n) => new($"s{season}e{n}", $"Episode {season}.{n}", MediaItemKind.Episode, "series-1", "Show",
        season, n, TimeSpan.FromMinutes(24), null, false);

    public static PlaybackSource Source(string id) => new(id, "ms", new Uri($"http://fake/{id}"), new Dictionary<string, string>(), null,
        TimeSpan.FromMinutes(24), [new AudioTrack(1, "jpn", "Japanese", true), new AudioTrack(2, "eng", "English", false)],
        [.. Enumerable.Range(3, 20).Select(i => new SubtitleTrack(i, "eng", $"Track {i}", false, false, false, null))],
        [new Chapter("One", TimeSpan.Zero), new Chapter("Two", TimeSpan.FromMinutes(10))]);

    public async Task StartAsync(double width = 1280, double height = 720, string episode = "s1e2", IReadOnlyList<Chapter>? chapters = null)
    {
        var settings = new SettingsStore(_dir.Path);
        var source = Source(episode);
        if (chapters is not null) source = source with { Chapters = chapters };
        Vm = new PlayerViewModel(new PlayRequest(Episodes.Single(e => e.Id == episode), source, new TrackSelection(1, 3), TimeSpan.Zero),
            p => new PlaybackSession(p, Server, new PlaybackPlanner(Server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, settings.Load, Time, a => a()),
            settings, Time, a => a(), Shortcuts) { FramesFolder = Path.Combine(_dir.Path, "frames") };
        await Vm.StartAsync(Player);
        At(TimeSpan.FromMinutes(5));
        await Wait.Until(() => Vm.EpisodeMenu.Count > 0, "the episodes");
        Window = new PlayerOverlayWindow { Width = width, Height = height, DataContext = Vm };
        Window.Show();
        Pump();
    }

    public void At(TimeSpan position) => Player.Emit(Player.State with { Position = position, Duration = TimeSpan.FromMinutes(24) });

    /// <summary>What has the focus, by its name for a screen reader or its text.</summary>
    public string? Focused => FocusedControl switch
    {
        null => null,
        ContentControl { DataContext: EpisodeEntry entry } => entry.Name,
        ContentControl { DataContext: SeasonGroup season } => season.Title,
        ListBoxItem { DataContext: { } data } => (string?)data.GetType().GetProperty("Label")!.GetValue(data),
        var c => AutomationProperties.GetName(c) ?? (c as ContentControl)?.Content as string
            ?? c.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? c.Name,
    };

    public Control? FocusedControl => Window.FocusManager!.GetFocusedElement() as Control;

    public bool ShowsRing => FocusedControl!.Classes.Contains(":focus-visible");

    /// <summary>What a gamepad would send.</summary>
    public void Act(params NavAction[] actions)
    {
        foreach (var action in actions)
        {
            Vm.Input.Handle(action);
            Pump();
        }
    }

    /// <summary>Moves until <paramref name="name"/> has the focus.</summary>
    public void ActUntil(NavAction action, string name)
    {
        for (var i = 0; i < 40 && Focused != name; i++) Act(action);
        Assert.Equal(name, Focused);
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, modifiers);
        Window.KeyReleaseQwerty(key, modifiers);
        Pump();
    }

    public void Click(Control control)
    {
        var at = control.TranslatePoint(new Rect(control.Bounds.Size).Center, Window)!.Value;
        Window.MouseMove(at);
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
        Pump();
    }

    /// <summary>By name, tip or text, in the window or a menu.</summary>
    public Control Find(string name) => Window.GetVisualDescendants().OfType<Control>()
        .First(c => c.IsEffectivelyVisible && c is Button or RangeBase or SeekBar
            && (c.Name == name || AutomationProperties.GetName(c) == name || (c as ContentControl)?.Content as string == name));

    public static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    public void Dispose()
    {
        Vm?.CloseAsync().Wait(Wait.DefaultTimeout);
        if (Window is not null)
        {
            Window.AllowClose = true;
            Window.Close();
        }
        _memory.Drain();
        _dir.Dispose();
    }
}
