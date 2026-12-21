using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.Core.Account;

namespace Matinee.App.Features.Profiles;

/// <summary>One palette colour in the editor.</summary>
public sealed partial class ColorSwatchViewModel(ProfileColor color) : ObservableObject
{
    public string Key { get; } = color.Key;
    public string Hex { get; } = color.Hex;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>
/// Add profile or Edit profile: a name, a colour and an optional picture. Nothing is written until Save; Cancel discards.
/// The profile in use can't be removed here (Matinee doesn't remove the session it's running).
/// </summary>
public sealed partial class ProfileEditorViewModel : ObservableObject
{
    private readonly IProfiles _profiles;
    private readonly ProfileEntry? _editing;
    private readonly Action _close;
    private PictureChange _picture = new PictureChange.Keep();

    /// <param name="editing">The profile to edit; null for a new one.</param>
    /// <param name="close">Leaves the editor (after Save, Cancel or Remove).</param>
    public ProfileEditorViewModel(IProfiles profiles, ProfileEntry? editing, Action close)
    {
        _profiles = profiles;
        _editing = editing;
        _close = close;
        Colors = [.. ProfilePalette.Colors.Select(c => new ColorSwatchViewModel(c))];
        Name = editing?.Name ?? "";
        SelectColor(editing?.Color ?? ProfilePalette.DefaultFor(profiles.All.Select(p => (string?)p.Color)));
        Preview = editing is null ? null : profiles.PictureOf(editing);
        HasPicture = Preview is not null;
    }

    public string Title => _editing is null ? "Add profile" : "Edit profile";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    partial void OnNameChanged(string value) => NameError = null;

    [ObservableProperty]
    public partial string? NameError { get; private set; }

    public IReadOnlyList<ColorSwatchViewModel> Colors { get; }

    [ObservableProperty]
    public partial string SelectedColor { get; private set; } = ProfilePalette.FallbackKey;

    /// <summary>What the avatar will show: the picked picture, else none (the drawn icon on the colour).</summary>
    [ObservableProperty]
    public partial Bitmap? Preview { get; private set; }

    private Bitmap? _picked; // decoded here, unlike the profile's saved picture, which is the store's

    /// <summary>Shows another picture (or none) and disposes the picked one it replaces.</summary>
    private void ShowPicked(Bitmap? picture)
    {
        var replaced = _picked;
        Preview = _picked = picture;
        replaced?.Dispose();
    }

    [ObservableProperty]
    public partial bool HasPicture { get; private set; }

    [ObservableProperty]
    public partial string? PictureError { get; private set; }

    public bool CanRemove => _editing is { IsCurrent: false };

    public bool ShowsRemoveNote => _editing is { IsCurrent: true };

    [RelayCommand]
    private void SelectColor(ColorSwatchViewModel? swatch)
    {
        if (swatch is not null) SelectColor(swatch.Key);
    }

    private void SelectColor(string key)
    {
        SelectedColor = ProfilePalette.Resolve(key).Key;
        foreach (var swatch in Colors) swatch.IsSelected = swatch.Key == SelectedColor;
    }

    [RelayCommand]
    private async Task ChoosePictureAsync()
    {
        if (_profiles.FilePicker is not { } picker) return;
        try
        {
            await using var stream = await picker.PickAsync();
            if (stream is null) return;
            var png = await Task.Run(() => AvatarPictures.Prepare(stream));
            ShowPicked(AvatarPictures.Decode(png));
            HasPicture = true;
            PictureError = null;
            _picture = new PictureChange.Replace(png);
        }
        catch (AvatarPictureException e)
        {
            PictureError = e.Message;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PictureError = AvatarPictures.UnreadableMessage; // an offline cloud placeholder, a locked file
        }
    }

    [RelayCommand]
    private void RemovePicture()
    {
        ShowPicked(null);
        HasPicture = false;
        PictureError = null;
        _picture = new PictureChange.Remove();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var name = ProfileNames.Clean(Name);
        var others = _profiles.All.Select(p => new Profile(p.Id, p.Name, [], null));
        switch (ProfileNames.Check(name, others, _editing?.Id))
        {
            case ProfileNameError.Empty:
                NameError = "Enter a name";
                return;
            case ProfileNameError.TooLong:
                NameError = $"Use {ProfileNames.MaxLength} characters or fewer";
                return;
            case ProfileNameError.Taken:
                NameError = $"Another profile is already called {name}";
                return;
        }
        if (_editing is null) await _profiles.CreateAsync(name, SelectedColor, _picture);
        else await _profiles.UpdateAsync(_editing.Id, name, SelectedColor, _picture);
        _close();
    }

    [RelayCommand]
    private void Cancel() => _close();

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private async Task RemoveProfileAsync()
    {
        if (_editing is not { } profile) return;
        var name = profile.Name;
        if (!await _profiles.ConfirmAsync($"Remove {name}?",
                $"This signs {name} out of every server and forgets {name}'s choices on this PC.", "Remove")) return;
        await _profiles.RemoveAsync(profile.Id);
        _close();
    }
}
