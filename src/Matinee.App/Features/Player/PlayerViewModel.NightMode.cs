using CommunityToolkit.Mvvm.ComponentModel;

namespace Matinee.App.Features.Player;

/// <summary>Night mode: the <c>N</c> key and the switch in the audio and subtitle menu. The profile's setting
/// turns it on when the player starts; a toggle lasts for every video played in a row (mpv keeps the filter) and is
/// saved, with the volume, when the player closes.</summary>
public sealed partial class PlayerViewModel
{
    /// <summary>Also the menu button's highlight.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NightModeSwitch))]
    public partial bool IsNightMode { get; private set; }

    /// <summary>The menu's switch, bound both ways, like the video menu's.</summary>
    public bool NightModeSwitch
    {
        get => IsNightMode;
        set
        {
            if (value != IsNightMode) ToggleNightMode();
        }
    }

    // IsNightMode, for the info overlay's timer thread.
    private bool _nightModeForInfo;

    private void ToggleNightMode()
    {
        if (_player is null) return;
        ApplyNightMode(!IsNightMode);
        ShowNotice(IsNightMode ? "Night mode on" : "Night mode off");
    }

    private void ApplyNightMode(bool on)
    {
        _player?.SetNightMode(on);
        IsNightMode = on;
        Volatile.Write(ref _nightModeForInfo, on);
    }
}
