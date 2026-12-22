using Matinee.Core.Settings;

namespace Matinee.App.Features.Player;

/// <summary>The audio and subtitles menu's rows: the delays (also on keys; for this video only) and the subtitle size,
/// which is the profile's setting: it applies at once and is saved, with the volume, when the player closes.</summary>
public sealed partial class PlayerViewModel
{
    private static readonly TimeSpan DelayStep = TimeSpan.FromMilliseconds(100);
    private const int SizeStep = 10;

    private TimeSpan _subtitleDelay, _audioDelay;
    private string? _delayItemId;
    private int _subtitleSize = 100;

    // The size picked in this player, or null to leave the saved one alone.
    private double? _pickedSubtitleScale;

    public StepSetting AudioDelay => field ??= new(ShiftAudioDelay, () => SetAudioDelay(TimeSpan.Zero))
    {
        Name = "Delay", Value = DelayLabel(_audioDelay), ResetTip = "Reset to 0 ms",
        DownTip = "Audio earlier", DownAction = "AudioDelayDown", UpTip = "Audio later", UpAction = "AudioDelayUp",
    };

    public StepSetting SubtitleDelay => field ??= new(ShiftSubtitleDelay, () => SetSubtitleDelay(TimeSpan.Zero))
    {
        Name = "Delay", Value = DelayLabel(_subtitleDelay), ResetTip = "Reset to 0 ms",
        DownTip = "Subtitles earlier", DownAction = "SubtitleDelayDown", UpTip = "Subtitles later", UpAction = "SubtitleDelayUp",
    };

    public StepSetting SubtitleSize => field ??= new(steps => PickSubtitleSize(_subtitleSize + SizeStep * steps), () => PickSubtitleSize(100))
    {
        Name = "Size", Value = $"{_subtitleSize}%", ResetTip = "Reset to 100%",
        DownTip = "Smaller subtitles", UpTip = "Larger subtitles",
    };

    private void ShiftSubtitleDelay(int steps) => SetSubtitleDelay(_subtitleDelay + DelayStep * steps);

    private void SetSubtitleDelay(TimeSpan delay)
    {
        _player?.SetSubtitleDelay(delay);
        _subtitleDelay = delay;
        SubtitleDelay.Value = DelayLabel(delay);
    }

    private void ShiftAudioDelay(int steps) => SetAudioDelay(_audioDelay + DelayStep * steps);

    private void SetAudioDelay(TimeSpan delay)
    {
        _player?.SetAudioDelay(delay);
        _audioDelay = delay;
        AudioDelay.Value = DelayLabel(delay);
    }

    /// <summary>"+200 ms", "0 ms", "−100 ms" (a real minus sign).</summary>
    private static string DelayLabel(TimeSpan delay)
    {
        var ms = (int)Math.Round(delay.TotalMilliseconds);
        return ms switch
        {
            > 0 => $"+{ms} ms",
            < 0 => $"−{-ms} ms",
            _ => "0 ms",
        };
    }

    private void PickSubtitleSize(int percent)
    {
        if (_player is null) return;
        percent = Math.Clamp(percent, (int)(SettingsLimits.MinSubtitleScale * 100), (int)(SettingsLimits.MaxSubtitleScale * 100));
        var scale = percent / 100.0;
        _pickedSubtitleScale = scale;
        _player.SetSubtitleScale(scale);
        ShowSubtitleSize(scale);
    }

    /// <summary>The player already has the saved size: it was made with it.</summary>
    private void ShowSubtitleSize(double scale)
    {
        _subtitleSize = (int)Math.Round(scale * 100);
        SubtitleSize.Value = $"{_subtitleSize}%";
    }
}
