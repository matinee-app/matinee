using Avalonia.Input;
using Matinee.App.Features.Player;

namespace Matinee.App.Shortcuts;

/// <summary>What the shortcuts outside the player do.</summary>
public enum AppCommand { Search, FocusSearchBox, Refresh, Back, ToggleFullscreen }

/// <summary>Where a shortcut works. The player gets every key while a video is open, so the same key can be in both.</summary>
public enum ShortcutGroup { Player, App }

/// <summary>The Settings page's cards, in order.</summary>
public enum ShortcutSection { Playback, SoundAndSubtitles, Picture, Window, Jump, App }

/// <summary>Something a key can do. Exactly one of <paramref name="Player"/> and <paramref name="App"/> is set.</summary>
/// <param name="Id">Its name in the settings file: never change one.</param>
/// <param name="Defaults">The keys it has until the user changes them.</param>
/// <param name="Fixed">Keys it always has too: Esc, Enter and the media keys.</param>
public sealed record ShortcutAction(string Id, ShortcutSection Section, string Label,
    IReadOnlyList<KeyChord> Defaults, IReadOnlyList<KeyChord> Fixed, PlayerCommand? Player = null, AppCommand? App = null)
{
    public ShortcutGroup Group => App is null ? ShortcutGroup.Player : ShortcutGroup.App;

    /// <summary>False for Esc's action, which stays as it is so there's always a way out.</summary>
    public bool IsEditable => Player != PlayerCommand.Escape;

    public override string ToString() => Id;
}

/// <summary>Every shortcut, with its default keys: the one list that the key handling, the tooltips, the key help and the
/// Settings page are built from. To add a shortcut, add a row here.</summary>
public static class ShortcutCatalog
{
    public static IReadOnlyList<ShortcutAction> All { get; } = Build();

    private static readonly Dictionary<string, ShortcutAction> ByIds = All.ToDictionary(a => a.Id);
    private static readonly Dictionary<PlayerCommand, ShortcutAction> ByPlayer =
        All.Where(a => a.Player is not null).ToDictionary(a => a.Player!.Value);
    private static readonly Dictionary<AppCommand, ShortcutAction> ByApp =
        All.Where(a => a.App is not null).ToDictionary(a => a.App!.Value);

    public static ShortcutAction ById(string id) => ByIds[id];
    public static ShortcutAction Of(PlayerCommand command) => ByPlayer[command];
    public static ShortcutAction Of(AppCommand command) => ByApp[command];

    /// <summary>The section's heading, in Settings and in the key help.</summary>
    public static string Title(ShortcutSection section) => section switch
    {
        ShortcutSection.Playback => "Playback",
        ShortcutSection.SoundAndSubtitles => "Sound and subtitles",
        ShortcutSection.Picture => "Picture",
        ShortcutSection.Window => "Window",
        ShortcutSection.Jump => "Jump to a point",
        ShortcutSection.App => "Outside the player",
        _ => throw new ArgumentOutOfRangeException(nameof(section)),
    };

    private static KeyChord Ctrl(PhysicalKey key) => new(key, KeyModifiers.Control);
    private static KeyChord Alt(PhysicalKey key) => new(key, KeyModifiers.Alt);
    private static KeyChord Shift(PhysicalKey key) => new(key, KeyModifiers.Shift);
    private static KeyChord Key(PhysicalKey key) => new(key);

    private static List<ShortcutAction> Build()
    {
        var list = new List<ShortcutAction>();
        var section = ShortcutSection.Playback;

        void Add(PlayerCommand command, string label, params KeyChord[] keys) => AddFixed(command, label, [], keys);
        void AddFixed(PlayerCommand command, string label, KeyChord[] always, params KeyChord[] keys) =>
            list.Add(new(command.ToString(), section, label, keys, always, Player: command));
        void AddApp(AppCommand command, string label, params KeyChord[] keys) =>
            list.Add(new("App." + command, section, label, keys, [], App: command));

        AddFixed(PlayerCommand.TogglePause, "Play / pause", [Key(PhysicalKey.MediaPlayPause)], Key(PhysicalKey.Space), Key(PhysicalKey.K));
        Add(PlayerCommand.SeekBack, "Back one step", Key(PhysicalKey.ArrowLeft));
        Add(PlayerCommand.SeekForward, "Forward one step", Key(PhysicalKey.ArrowRight));
        Add(PlayerCommand.PreviousChapter, "Previous chapter", Key(PhysicalKey.PageUp));
        Add(PlayerCommand.NextChapter, "Next chapter", Key(PhysicalKey.PageDown));
        Add(PlayerCommand.SpeedDown, "Slower", Key(PhysicalKey.BracketLeft));
        Add(PlayerCommand.SpeedUp, "Faster", Key(PhysicalKey.BracketRight));
        Add(PlayerCommand.SpeedReset, "Normal speed", Key(PhysicalKey.Backspace));
        AddFixed(PlayerCommand.NextEpisode, "Next episode", [Key(PhysicalKey.MediaTrackNext)], Shift(PhysicalKey.N));
        AddFixed(PlayerCommand.Skip, "Skip intro or credits, or play what's next", [Key(PhysicalKey.Enter), Key(PhysicalKey.NumPadEnter)]);
        AddFixed(PlayerCommand.Restart, "Restart this video", [Key(PhysicalKey.MediaTrackPrevious)]);
        AddFixed(PlayerCommand.Stop, "Stop", [Key(PhysicalKey.MediaStop)]);

        section = ShortcutSection.SoundAndSubtitles;
        Add(PlayerCommand.VolumeUp, "Volume up", Key(PhysicalKey.ArrowUp));
        Add(PlayerCommand.VolumeDown, "Volume down", Key(PhysicalKey.ArrowDown));
        Add(PlayerCommand.ToggleMute, "Mute", Key(PhysicalKey.M));
        Add(PlayerCommand.ToggleNightMode, "Night mode", Key(PhysicalKey.N));
        Add(PlayerCommand.CycleSubtitles, "Next subtitle track", Key(PhysicalKey.S));
        Add(PlayerCommand.CycleAudio, "Next audio track", Key(PhysicalKey.A));
        Add(PlayerCommand.SubtitleDelayDown, "Subtitle delay −100 ms", Key(PhysicalKey.Z));
        Add(PlayerCommand.SubtitleDelayUp, "Subtitle delay +100 ms", Key(PhysicalKey.X));
        Add(PlayerCommand.AudioDelayDown, "Audio delay −100 ms", Ctrl(PhysicalKey.Z));
        Add(PlayerCommand.AudioDelayUp, "Audio delay +100 ms", Ctrl(PhysicalKey.X));

        section = ShortcutSection.Picture;
        Add(PlayerCommand.CycleAspect, "Next aspect ratio", Key(PhysicalKey.C));
        Add(PlayerCommand.ToggleFillScreen, "Fill screen", Key(PhysicalKey.W));
        Add(PlayerCommand.ToggleDeinterlace, "Deinterlace", Key(PhysicalKey.D));
        Add(PlayerCommand.SaveFrame, "Save the frame as a picture", Key(PhysicalKey.P));

        section = ShortcutSection.Window;
        Add(PlayerCommand.ToggleFullscreen, "Fullscreen", Key(PhysicalKey.F), Key(PhysicalKey.F11));
        Add(PlayerCommand.ToggleInfo, "Show / hide playback info", Key(PhysicalKey.I));
        Add(PlayerCommand.ShowKeyHelp, "Show these keys", Shift(PhysicalKey.Slash));
        AddFixed(PlayerCommand.Escape, "Close a menu, or close the player", [Key(PhysicalKey.Escape)]);
        Add(PlayerCommand.Back, "Close the player", Alt(PhysicalKey.ArrowLeft));

        section = ShortcutSection.Jump;
        for (var digit = 0; digit <= 9; digit++)
            Add(PlayerCommand.SeekPercent0 + digit, $"Jump to {digit * 10} %", Key(PhysicalKey.Digit0 + digit), Key(PhysicalKey.NumPad0 + digit));

        section = ShortcutSection.App;
        AddApp(AppCommand.Search, "Search", Ctrl(PhysicalKey.F));
        AddApp(AppCommand.FocusSearchBox, "Go to the search box", Ctrl(PhysicalKey.L));
        AddApp(AppCommand.Refresh, "Refresh", Key(PhysicalKey.F5));
        AddApp(AppCommand.Back, "Back", Alt(PhysicalKey.ArrowLeft));
        AddApp(AppCommand.ToggleFullscreen, "Fullscreen", Key(PhysicalKey.F11));
        return list;
    }
}
