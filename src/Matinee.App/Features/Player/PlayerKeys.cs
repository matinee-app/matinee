using System.Text;
using Avalonia.Input;

namespace Matinee.App.Features.Player;

public enum PlayerCommand
{
    TogglePause, SeekBack, SeekForward, VolumeUp, VolumeDown, ToggleMute, ToggleFullscreen, Escape, Back,
    SubtitleDelayDown, SubtitleDelayUp, AudioDelayDown, AudioDelayUp, NextEpisode,
    /// <summary>Stop playback and close the player (media stop key, the flyout's stop).</summary>
    Stop,
    /// <summary>Back to the start of this video (media previous key, the flyout's previous).</summary>
    Restart,
    /// <summary>Resume / pause outright, not toggled (the media flyout says which).</summary>
    Play, Pause,
    PreviousChapter, NextChapter,
    /// <summary>Jump to 0 %, 10 %, … 90 % (the number keys). Kept in order: see <see cref="PlayerKeys.PercentOf"/>.</summary>
    SeekPercent0, SeekPercent10, SeekPercent20, SeekPercent30, SeekPercent40,
    SeekPercent50, SeekPercent60, SeekPercent70, SeekPercent80, SeekPercent90,
    CycleSubtitles, CycleAudio, ShowKeyHelp,
    /// <summary>Show or hide the playback info overlay (codecs, decoder, dropped frames).</summary>
    ToggleInfo,
    /// <summary>A playback speed step down or up (<see cref="Core.Playback.PlaybackSpeed"/>), or back to normal.</summary>
    SpeedDown, SpeedUp, SpeedReset,
    /// <summary>Night mode on or off: a filter that levels loud and quiet passages.</summary>
    ToggleNightMode,
    /// <summary>The video options: the next aspect ratio override, crop to fill the screen, deinterlace, and save the frame
    /// as a picture.</summary>
    CycleAspect, ToggleFillScreen, ToggleDeinterlace, SaveFrame,
}

/// <summary>One key of the player's map: a key with modifiers, or, with <see cref="Symbol"/> (and <see cref="Key.None"/>),
/// the character typed, whichever key and modifiers type it.</summary>
public sealed record PlayerKeyBinding(Key Key, KeyModifiers Modifiers, PlayerCommand Command, string? Symbol = null)
{
    public static PlayerKeyBinding Typed(string symbol, PlayerCommand command) => new(Key.None, KeyModifiers.None, command, symbol);
}

/// <summary>One row of the key help: the keys ("Space / K") and what they do.</summary>
public sealed record PlayerKeyHelp(string Keys, string Action);

/// <summary>The player's keyboard map, as a table (<see cref="Bindings"/>) that <see cref="Map"/> looks keys up in and
/// <see cref="Help"/> describes. Keys with modifiers are left alone (Alt+Tab, Ctrl+…) unless the table lists them:
/// Alt+Left, which is "back" everywhere in the app and closes the player, Ctrl+Z / Ctrl+X, the audio delay, Shift+N, the
/// next episode, and Shift+/ (?), the key help. "?" also matches by the typed symbol, for layouts that type it with
/// another key. "[" and "]" (speed) match only by the typed symbol: on Hungarian the keys where a US keyboard has them type
/// ő and ú, and the brackets come from AltGr+F / AltGr+G (AltGr reports Ctrl+Alt). The media keys: play/pause, next track (next episode), stop, and
/// previous track (restart this video; the player has no previous episode).
/// To add a key, add a row here and, ideally, a line to <see cref="Descriptions"/>; the help picks it up either way.</summary>
public static class PlayerKeys
{
    public static IReadOnlyList<PlayerKeyBinding> Bindings { get; } = BuildBindings();

    private static List<PlayerKeyBinding> BuildBindings()
    {
        const KeyModifiers none = KeyModifiers.None;
        var list = new List<PlayerKeyBinding>
        {
            new(Key.Space, none, PlayerCommand.TogglePause),
            new(Key.K, none, PlayerCommand.TogglePause),
            new(Key.MediaPlayPause, none, PlayerCommand.TogglePause),
            new(Key.Left, none, PlayerCommand.SeekBack),
            new(Key.Right, none, PlayerCommand.SeekForward),
            new(Key.PageUp, none, PlayerCommand.PreviousChapter),
            new(Key.PageDown, none, PlayerCommand.NextChapter),
        };
        for (var digit = 0; digit <= 9; digit++)
        {
            list.Add(new(Key.D0 + digit, none, PlayerCommand.SeekPercent0 + digit));
            list.Add(new(Key.NumPad0 + digit, none, PlayerCommand.SeekPercent0 + digit));
        }
        list.AddRange(
        [
            new(Key.Up, none, PlayerCommand.VolumeUp),
            new(Key.Down, none, PlayerCommand.VolumeDown),
            new(Key.M, none, PlayerCommand.ToggleMute),
            PlayerKeyBinding.Typed("[", PlayerCommand.SpeedDown),
            PlayerKeyBinding.Typed("]", PlayerCommand.SpeedUp),
            new(Key.Back, none, PlayerCommand.SpeedReset),
            new(Key.N, none, PlayerCommand.ToggleNightMode),
            new(Key.S, none, PlayerCommand.CycleSubtitles),
            new(Key.A, none, PlayerCommand.CycleAudio),
            new(Key.Z, none, PlayerCommand.SubtitleDelayDown),
            new(Key.X, none, PlayerCommand.SubtitleDelayUp),
            new(Key.Z, KeyModifiers.Control, PlayerCommand.AudioDelayDown),
            new(Key.X, KeyModifiers.Control, PlayerCommand.AudioDelayUp),
            new(Key.C, none, PlayerCommand.CycleAspect),
            new(Key.W, none, PlayerCommand.ToggleFillScreen),
            new(Key.D, none, PlayerCommand.ToggleDeinterlace),
            new(Key.P, none, PlayerCommand.SaveFrame),
            new(Key.F, none, PlayerCommand.ToggleFullscreen),
            new(Key.F11, none, PlayerCommand.ToggleFullscreen),
            new(Key.N, KeyModifiers.Shift, PlayerCommand.NextEpisode),
            new(Key.MediaNextTrack, none, PlayerCommand.NextEpisode),
            new(Key.MediaPreviousTrack, none, PlayerCommand.Restart),
            new(Key.MediaStop, none, PlayerCommand.Stop),
            new(Key.I, none, PlayerCommand.ToggleInfo),
            new(Key.OemQuestion, KeyModifiers.Shift, PlayerCommand.ShowKeyHelp),
            new(Key.Escape, none, PlayerCommand.Escape),
            new(Key.Left, KeyModifiers.Alt, PlayerCommand.Back),
        ]);
        return list;
    }

    private static readonly Dictionary<(Key, KeyModifiers), PlayerCommand> ByKey =
        Bindings.Where(b => b.Symbol is null).ToDictionary(b => (b.Key, b.Modifiers), b => b.Command);

    private static readonly Dictionary<string, PlayerCommand> BySymbol =
        Bindings.Where(b => b.Symbol is not null).ToDictionary(b => b.Symbol!, b => b.Command, StringComparer.Ordinal);

    /// <param name="symbol">The text the key types, when known (<c>KeyEventArgs.KeySymbol</c>): "[" and "]" need it, and
    /// "?" works by it on layouts where it isn't Shift+/.</param>
    public static PlayerCommand? Map(Key key, KeyModifiers modifiers, string? symbol = null) =>
        ByKey.TryGetValue((key, modifiers), out var command) ? command
        : symbol is null ? null
        : BySymbol.TryGetValue(symbol, out command) ? command
        : symbol == "?" ? PlayerCommand.ShowKeyHelp
        : null;

    /// <summary>The keyboard's media keys, which Windows' media controls may also deliver (see <see cref="MediaCommandGate"/>).</summary>
    public static bool IsMediaKey(Key key) =>
        key is Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack or Key.MediaStop;

    /// <summary>0–90 for the number keys' commands, else null.</summary>
    public static int? PercentOf(PlayerCommand command) =>
        command is >= PlayerCommand.SeekPercent0 and <= PlayerCommand.SeekPercent90
            ? (command - PlayerCommand.SeekPercent0) * 10
            : null;

    // ---- Help ----

    private const string PercentAction = "Jump to 0–90 %";

    /// <summary>What a command does, for the key help. Commands missing here fall back to <see cref="Humanize"/>.</summary>
    private static readonly Dictionary<PlayerCommand, string> Descriptions = new()
    {
        [PlayerCommand.TogglePause] = "Play / pause",
        [PlayerCommand.SeekBack] = "Back one step",
        [PlayerCommand.SeekForward] = "Forward one step",
        [PlayerCommand.PreviousChapter] = "Previous chapter",
        [PlayerCommand.NextChapter] = "Next chapter",
        [PlayerCommand.VolumeUp] = "Volume up",
        [PlayerCommand.VolumeDown] = "Volume down",
        [PlayerCommand.ToggleMute] = "Mute",
        [PlayerCommand.SpeedDown] = "Slower",
        [PlayerCommand.SpeedUp] = "Faster",
        [PlayerCommand.SpeedReset] = "Normal speed",
        [PlayerCommand.ToggleNightMode] = "Night mode",
        [PlayerCommand.CycleSubtitles] = "Next subtitle track",
        [PlayerCommand.CycleAudio] = "Next audio track",
        [PlayerCommand.SubtitleDelayDown] = "Subtitle delay −100 ms",
        [PlayerCommand.SubtitleDelayUp] = "Subtitle delay +100 ms",
        [PlayerCommand.AudioDelayDown] = "Audio delay −100 ms",
        [PlayerCommand.AudioDelayUp] = "Audio delay +100 ms",
        [PlayerCommand.CycleAspect] = "Next aspect ratio",
        [PlayerCommand.ToggleFillScreen] = "Fill screen",
        [PlayerCommand.ToggleDeinterlace] = "Deinterlace",
        [PlayerCommand.SaveFrame] = "Save the frame as a picture",
        [PlayerCommand.ToggleFullscreen] = "Fullscreen",
        [PlayerCommand.NextEpisode] = "Next episode",
        [PlayerCommand.Restart] = "Restart this video",
        [PlayerCommand.Stop] = "Stop",
        [PlayerCommand.ToggleInfo] = "Show / hide playback info",
        [PlayerCommand.ShowKeyHelp] = "Show these keys",
        [PlayerCommand.Escape] = "Close a menu, leave fullscreen, or close the player",
        [PlayerCommand.Back] = "Close the player",
    };

    public static string Describe(PlayerCommand command) =>
        PercentOf(command) is not null ? PercentAction
        : Descriptions.TryGetValue(command, out var text) ? text
        : Humanize(command.ToString());

    /// <summary>"ToggleInfo" → "Toggle info": a readable fallback for a command nobody described.</summary>
    public static string Humanize(string name)
    {
        var text = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            var boundary = i > 0 && (char.IsUpper(c) || (char.IsDigit(c) && !char.IsDigit(name[i - 1])));
            if (boundary) text.Append(' ');
            text.Append(i > 0 ? char.ToLowerInvariant(c) : c);
        }
        return text.ToString();
    }

    /// <summary>The key help, one row per action in the table's order, its keys joined ("Space / K"). The number keys
    /// (main row and numpad) are one "0–9" row.</summary>
    public static IReadOnlyList<PlayerKeyHelp> Help()
    {
        var rows = new List<(string Action, List<string> Keys)>();
        foreach (var binding in Bindings)
        {
            var action = Describe(binding.Command);
            var row = rows.FindIndex(r => r.Action == action);
            if (row < 0)
            {
                rows.Add((action, []));
                row = rows.Count - 1;
            }
            var name = binding.Symbol ?? KeyName(binding.Key, binding.Modifiers);
            if (!rows[row].Keys.Contains(name)) rows[row].Keys.Add(name);
        }
        return [.. rows.Select(r => new PlayerKeyHelp(JoinKeys(r.Keys), r.Action))];
    }

    private static string JoinKeys(List<string> keys) =>
        keys.Count == 10 && keys.SequenceEqual(Enumerable.Range(0, 10).Select(d => d.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            ? "0–9"
            : string.Join(" / ", keys);

    /// <summary>"Ctrl+Z", "Page Up", "?" (Shift+/), "7" (main row or numpad).</summary>
    public static string KeyName(Key key, KeyModifiers modifiers)
    {
        if (key == Key.OemQuestion && modifiers == KeyModifiers.Shift) return "?";
        var name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Key.PageUp => "Page Up",
            Key.PageDown => "Page Down",
            Key.Escape => "Esc",
            Key.MediaPlayPause => "Media play/pause",
            Key.MediaNextTrack => "Media next",
            Key.MediaPreviousTrack => "Media previous",
            Key.MediaStop => "Media stop",
            Key.OemQuestion => "/",
            Key.Back => "Backspace",
            _ => key.ToString(),
        };
        var prefix = new StringBuilder();
        if (modifiers.HasFlag(KeyModifiers.Control)) prefix.Append("Ctrl+");
        if (modifiers.HasFlag(KeyModifiers.Alt)) prefix.Append("Alt+");
        if (modifiers.HasFlag(KeyModifiers.Shift)) prefix.Append("Shift+");
        return prefix + name;
    }
}
