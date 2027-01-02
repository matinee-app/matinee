using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Formatting;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>The audio and subtitle menu's Speakers row: the same setting as in Settings. A pick applies at once, lasts for
/// every video played in a row, and is saved, with the volume, when the player closes.</summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeakersLabel), nameof(SpeakersSwitch))]
    public partial SpeakerMode Speakers { get; private set; }

    public string SpeakersLabel => Labels.SpeakerMode(Speakers);

    // The mode picked in this player, or null to leave the saved one alone.
    private SpeakerMode? _pickedSpeakers;

    /// <summary>The menu's switch, bound both ways, like night mode's: on is Stereo.</summary>
    public bool SpeakersSwitch
    {
        get => Speakers == SpeakerMode.Stereo;
        set
        {
            if (value != SpeakersSwitch) PickSpeakers(value ? SpeakerMode.Stereo : SpeakerMode.Automatic);
        }
    }

    private void PickSpeakers(SpeakerMode picked)
    {
        if (_player is null) return;
        _pickedSpeakers = picked;
        ApplySpeakers(picked);
        ShowNotice($"Speakers: {SpeakersLabel}");
    }

    private void ApplySpeakers(SpeakerMode speakers)
    {
        _player?.SetSpeakers(speakers);
        Speakers = speakers;
    }
}
