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
    /// <summary>Jump to 0 %, 10 %, … 90 % (the number keys). Kept in order: see <see cref="PlayerCommands.PercentOf"/>.</summary>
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

public static class PlayerCommands
{
    /// <summary>0–90 for the number keys' commands, else null.</summary>
    public static int? PercentOf(PlayerCommand command) =>
        command is >= PlayerCommand.SeekPercent0 and <= PlayerCommand.SeekPercent90
            ? (command - PlayerCommand.SeekPercent0) * 10
            : null;
}
