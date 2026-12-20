using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>One entry of the speed menu: 1.5 shown as "1.5×".</summary>
public sealed record SpeedOption(double Value, string Label);

/// <summary>Playback speed: the <c>[</c> / <c>]</c> / Backspace keys and the bar's speed menu. mpv holds the speed and
/// keeps it across files, so it lasts for every video played in a row and is back to normal in a new player; this only
/// mirrors <see cref="PlayerState.Speed"/>.</summary>
public sealed partial class PlayerViewModel
{
    public static IReadOnlyList<SpeedOption> SpeedOptions { get; } =
        [.. PlaybackSpeed.Steps.Select(s => new SpeedOption(s, PlaybackSpeed.Label(s)))];

    /// <summary>The player's speed, "1.5×", for the bar's button.</summary>
    [ObservableProperty] public partial string SpeedLabel { get; private set; } = PlaybackSpeed.Label(PlaybackSpeed.Normal);

    /// <summary>The menu's checked entry: the player's speed, or null when it's between steps. Picking one sets it.</summary>
    [ObservableProperty] public partial SpeedOption? SelectedSpeed { get; set; } = OptionFor(PlaybackSpeed.Normal);

    /// <summary>One step faster (<paramref name="direction"/> &gt; 0) or slower: the bracket keys.</summary>
    public void StepSpeed(int direction) =>
        ApplySpeed(PlaybackSpeed.Step(_player?.State.Speed ?? PlaybackSpeed.Normal, direction));

    /// <summary>Back to normal speed: Backspace.</summary>
    public void ResetSpeed() => ApplySpeed(PlaybackSpeed.Normal);

    partial void OnSelectedSpeedChanged(SpeedOption? value)
    {
        if (_syncing) return;
        if (value is not null) ApplySpeed(value.Value);
        // Ctrl+click unchecks in a list, but the speed stays: check it again (quietly, it's no pick), once the list is
        // done with the click.
        else if (_player is { } p) _post(() => SyncSpeed(p.State));
    }

    /// <summary>Tells the player and says so; the notice names the target at once (mpv reports back a moment later),
    /// also at the ends, where nothing changes.</summary>
    private void ApplySpeed(double speed)
    {
        if (_player is not { } p) return;
        p.SetSpeed(speed);
        ShowNotice($"Speed {PlaybackSpeed.Label(speed)}");
    }

    /// <summary>The label and the menu from the player's speed; never sets the speed back.</summary>
    private void SyncSpeed(PlayerState state)
    {
        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            SpeedLabel = PlaybackSpeed.Label(state.Speed);
            SelectedSpeed = OptionFor(state.Speed);
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    private static SpeedOption? OptionFor(double speed) =>
        SpeedOptions.FirstOrDefault(o => Math.Abs(o.Value - speed) < 1e-9);
}
