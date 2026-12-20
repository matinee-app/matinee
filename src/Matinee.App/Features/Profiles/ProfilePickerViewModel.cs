using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Navigation;

namespace Matinee.App.Features.Profiles;

/// <summary>
/// "Who's watching?": one tile per profile and Add profile. Picking a tile switches to that profile; in manage mode it
/// opens the editor instead, which is a state of this screen (<see cref="Editor"/>), so closing it comes back to the
/// same tiles. Over the shell, Back (and picking the profile in use) returns to it.
/// </summary>
public sealed partial class ProfilePickerViewModel : ObservableObject, IBackNavigable, IClosable
{
    private readonly IProfiles _profiles;
    private readonly ProfilesRequest _request;

    public ProfilePickerViewModel(IProfiles profiles, ProfilesRequest request)
    {
        _profiles = profiles;
        _request = request;
        IsManaging = request.Manage;
        Refresh();
        profiles.PropertyChanged += OnProfilesChanged;
    }

    [ObservableProperty]
    public partial IReadOnlyList<ProfileTileViewModel> Tiles { get; private set; } = [];

    /// <summary>The tile focus starts on: the profile in use, else the first.</summary>
    [ObservableProperty]
    public partial ProfileTileViewModel? FocusedTile { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ManageLabel))]
    public partial bool IsManaging { get; private set; }

    public string ManageLabel => IsManaging ? "Done" : "Manage profiles";

    /// <summary>The open editor; null while the tiles show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    public partial ProfileEditorViewModel? Editor { get; private set; }

    /// <summary>Over the shell, or with the editor open.</summary>
    public bool CanGoBack => Editor is not null || _request.Back is not null;

    public bool TryGoBack()
    {
        if (Editor is not null)
        {
            Editor = null;
            return true;
        }
        if (_request.Back is not { } back) return false;
        back();
        return true;
    }

    private bool CanAct => !_profiles.IsBusy;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task PickAsync(ProfileTileViewModel? tile)
    {
        if (tile is null) return;
        if (IsManaging) Editor = new ProfileEditorViewModel(_profiles, tile.Entry, CloseEditor);
        else if (tile.IsCurrent && _request.Back is { } back) back();
        else await _profiles.SwitchToAsync(tile.Entry.Id);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void Add() => Editor = new ProfileEditorViewModel(_profiles, null, CloseEditor);

    [RelayCommand]
    private void ToggleManage() => IsManaging = !IsManaging;

    [RelayCommand]
    private void Back() => TryGoBack();

    private void CloseEditor() => Editor = null;

    public void Close() => _profiles.PropertyChanged -= OnProfilesChanged;

    private void OnProfilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IProfiles.All) or nameof(IProfiles.Current):
                Refresh();
                break;
            case nameof(IProfiles.IsBusy):
                PickCommand.NotifyCanExecuteChanged();
                AddCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    private void Refresh()
    {
        Tiles = [.. _profiles.All.Select(p => new ProfileTileViewModel(p, _profiles.PictureOf(p)))];
        FocusedTile = Tiles.FirstOrDefault(t => t.IsCurrent)
            ?? Tiles.FirstOrDefault(t => t.Entry.Id == _profiles.LastUsedId)
            ?? (Tiles.Count > 0 ? Tiles[0] : null);
    }
}
