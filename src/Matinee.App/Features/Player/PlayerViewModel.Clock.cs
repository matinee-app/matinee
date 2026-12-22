using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Formatting;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>The clock in the bar: "42:10 / 1:30:00", or after a click "42:10 / −47:50 · Ends at 22:35". The choice is a setting,
/// saved when the player closes.</summary>
public sealed partial class PlayerViewModel
{
    /// <summary>How often the end time is worked out while nothing plays: it moves on by itself then.</summary>
    private static readonly TimeSpan EndTimeEvery = TimeSpan.FromSeconds(10);

    // The end time wavers by a little from one report to the next: a change below this isn't one, or the minute would flicker.
    private static readonly TimeSpan EndTimeTolerance = TimeSpan.FromSeconds(3);

    private ITimer? _endTimer;
    private DateTimeOffset _endsAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTimeLeft), nameof(ClockTotal), nameof(ClockTip))]
    public partial bool IsTimeLeftPicked { get; private set; }

    /// <summary>"−47:50"; null while the duration isn't known.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsTimeLeft), nameof(ClockTotal))]
    public partial string? TimeLeftLabel { get; private set; }

    /// <summary>"Ends at 22:35", at the current speed.</summary>
    [ObservableProperty] public partial string EndsAtLabel { get; private set; } = "";

    public bool ShowsTimeLeft => IsTimeLeftPicked && TimeLeftLabel is not null;

    /// <summary>What stands after the position: the duration, or the time left.</summary>
    public string ClockTotal => ShowsTimeLeft ? TimeLeftLabel! : DurationLabel;

    public string ClockTip => IsTimeLeftPicked ? "Show the duration" : "Show the time left";

    [RelayCommand]
    private void ToggleClock() => PickTimeLeft(!IsTimeLeftPicked);

    private void PickTimeLeft(bool timeLeft)
    {
        IsTimeLeftPicked = timeLeft;
        _endTimer?.Dispose();
        _endTimer = timeLeft ? _time.CreateTimer(_ => _post(UpdateTimeLeft), null, EndTimeEvery, EndTimeEvery) : null;
        UpdateTimeLeft();
    }

    private void UpdateTimeLeft()
    {
        if (_player is { } p) UpdateTimeLeft(p.State);
    }

    private void UpdateTimeLeft(PlayerState state)
    {
        if (!IsTimeLeftPicked) return;
        if (Duration(state) is not { } duration)
        {
            TimeLeftLabel = null;
            EndsAtLabel = "";
            return;
        }
        var left = duration > state.Position ? duration - state.Position : TimeSpan.Zero;
        TimeLeftLabel = "−" + Labels.Position(left);
        var now = _time.GetLocalNow();
        var end = now + left / state.Speed;
        if ((end - _endsAt).Duration() > EndTimeTolerance) _endsAt = end;
        EndsAtLabel = Labels.EndsAt(now, _endsAt - now);
    }
}
