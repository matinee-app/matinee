using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Features.Player;

/// <summary>One "− value +" row of the audio and subtitles menu; a click on the value resets it.</summary>
public sealed partial class StepSetting(Action<int> step, Action reset) : ObservableObject
{
    public required string Name { get; init; }
    public required string DownTip { get; init; }
    public required string UpTip { get; init; }
    public required string ResetTip { get; init; }

    /// <summary>The shortcut actions that do the same, by id, for the tooltips; null when no key does.</summary>
    public string? DownAction { get; init; }
    public string? UpAction { get; init; }

    [ObservableProperty] public partial string Value { get; set; } = "";

    [RelayCommand] private void Down() => step(-1);
    [RelayCommand] private void Up() => step(1);
    [RelayCommand] private void Reset() => reset();
}
