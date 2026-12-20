using System.ComponentModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Profiles;

namespace Matinee.App.Features.Shell;

/// <summary>The rail's profile button and its flyout: who is watching, switching to another profile, and Manage
/// profiles. Follows <see cref="IProfiles"/>; every command waits while a change runs.</summary>
public sealed partial class ProfileSwitcherViewModel : ObservableObject
{
    private readonly IProfiles _profiles;

    public ProfileSwitcherViewModel(IProfiles profiles)
    {
        _profiles = profiles;
        Refresh();
        profiles.PropertyChanged += OnProfilesChanged;
    }

    /// <summary>One row per profile in file order, the current one marked.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ProfileTileViewModel> Rows { get; private set; } = [];

    /// <summary>The current profile's name, the button's caption ("" while there is none).</summary>
    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string? ColorKey { get; private set; }

    [ObservableProperty]
    public partial Bitmap? Picture { get; private set; }

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = "Profiles";

    /// <summary>Stops following the profiles (the service lives for the whole app; this shell does not).</summary>
    public void Close() => _profiles.PropertyChanged -= OnProfilesChanged;

    private bool CanAct => !_profiles.IsBusy;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task PickAsync(ProfileTileViewModel? row)
    {
        if (row is null || row.IsCurrent) return;
        await _profiles.SwitchToAsync(row.Entry.Id);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void Manage() => _profiles.ShowPicker();

    private void OnProfilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IProfiles.All) or nameof(IProfiles.Current):
                Refresh();
                break;
            case nameof(IProfiles.IsBusy):
                PickCommand.NotifyCanExecuteChanged();
                ManageCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    private void Refresh()
    {
        Rows = [.. _profiles.All.Select(p => new ProfileTileViewModel(p, _profiles.PictureOf(p)))];
        var current = _profiles.Current;
        Name = current?.Name ?? "";
        ColorKey = current?.Color;
        Picture = current is null ? null : _profiles.PictureOf(current);
        ToolTip = current is null ? "Profiles" : $"Profile: {current.Name}";
    }
}
