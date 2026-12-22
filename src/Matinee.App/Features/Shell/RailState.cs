using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.Core.Settings;

namespace Matinee.App.Features.Shell;

/// <summary>Whether the side rail is open (names beside the icons) or slim. Shared by the rail's button and Settings › Side
/// rail; the choice is the profile's (<see cref="AppSettings.RailOpen"/>) and saved at once. A window too narrow for an
/// open rail makes it slim without changing the choice.</summary>
public sealed partial class RailState : ObservableObject
{
    /// <summary>The narrowest shell with room for an open rail beside a page.</summary>
    public const double MinOpenWidth = 960;

    private readonly SettingsStore _settings;
    private readonly Action<string> _notify;
    private readonly bool _ready;

    public RailState(SettingsStore settings, Action<string> notify)
    {
        _settings = settings;
        _notify = notify;
        IsOpen = settings.Load().RailOpen;
        _ready = true;
    }

    /// <summary>The user's choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNames), nameof(ToggleTip))]
    public partial bool IsOpen { get; set; }

    /// <summary>The window has room for an open rail; the view says so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsNames), nameof(ToggleTip))]
    [NotifyCanExecuteChangedFor(nameof(ToggleCommand))]
    public partial bool IsWide { get; set; } = true;

    /// <summary>The rail is open right now.</summary>
    public bool ShowsNames => IsOpen && IsWide;

    public string ToggleTip => !IsWide ? "Make the window wider to open the side rail"
        : IsOpen ? "Close the side rail" : "Open the side rail";

    [RelayCommand(CanExecute = nameof(IsWide))]
    private void Toggle() => IsOpen = !IsOpen;

    /// <summary>The last save started by a change (tests await it).</summary>
    internal Task PendingSave { get; private set; } = Task.CompletedTask;

    partial void OnIsOpenChanged(bool value)
    {
        if (_ready) PendingSave = SaveAsync();
    }

    private async Task SaveAsync()
    {
        try
        {
            // The choice as it is when the write's turn comes, so quick changes end on the last one.
            await _settings.UpdateAsync(s => s with { RailOpen = IsOpen }, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _notify("Couldn't save the setting.");
        }
    }
}
