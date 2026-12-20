using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Profiles;

namespace Matinee.App.Tests;

/// <summary>An <see cref="IProfiles"/> that records what was asked of it.</summary>
public sealed partial class FakeProfiles : ObservableObject, IProfiles
{
    public static readonly ProfileEntry Mate = new("p-mate", "Mate", "blue", null, true);
    public static readonly ProfileEntry Jill = new("p-jill", "Jill", "terracotta", null, false);

    public IReadOnlyList<ProfileEntry> All { get; private set; } = [Mate, Jill];
    public ProfileEntry? Current => All.FirstOrDefault(p => p.IsCurrent);
    public string? LastUsedId { get; set; }
    public bool IsBusy { get; private set; }
    public IPictureFilePicker? FilePicker { get; set; }

    public List<string> Switched { get; } = [];
    public List<(string Name, string Color, PictureChange Picture)> Created { get; } = [];
    public List<(string Id, string Name, string Color, PictureChange Picture)> Updated { get; } = [];
    public List<string> Removed { get; } = [];
    public List<(string Title, string Message, string Confirm)> Asked { get; } = [];
    public bool ConfirmAnswer { get; set; } = true;
    public int PickerShown { get; private set; }
    public Dictionary<string, Bitmap> Pictures { get; } = [];

    public Task SwitchToAsync(string profileId)
    {
        Switched.Add(profileId);
        return Task.CompletedTask;
    }

    public Task<string> CreateAsync(string name, string color, PictureChange picture)
    {
        Created.Add((name, color, picture));
        return Task.FromResult("p-new");
    }

    public Task UpdateAsync(string profileId, string name, string color, PictureChange picture)
    {
        Updated.Add((profileId, name, color, picture));
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string profileId)
    {
        Removed.Add(profileId);
        return Task.CompletedTask;
    }

    public void ShowPicker() => PickerShown++;

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
    {
        Asked.Add((title, message, confirmLabel));
        return Task.FromResult(ConfirmAnswer);
    }

    public Bitmap? PictureOf(ProfileEntry entry) => Pictures.GetValueOrDefault(entry.Id);

    public void Set(params ProfileEntry[] entries)
    {
        All = entries;
        OnPropertyChanged(nameof(All));
        OnPropertyChanged(nameof(Current));
    }

    public void SetBusy(bool busy)
    {
        IsBusy = busy;
        OnPropertyChanged(nameof(IsBusy));
    }
}

/// <summary>A picked file that can't be read (an offline cloud placeholder, a locked file).</summary>
public sealed class FailingFilePicker(Exception error) : IPictureFilePicker
{
    public Task<Stream?> PickAsync() => Task.FromException<Stream?>(error);
}

/// <summary>Hands out the given bytes as the picked file, or nothing.</summary>
public sealed class FakeFilePicker(byte[]? bytes) : IPictureFilePicker
{
    public Task<Stream?> PickAsync() => Task.FromResult<Stream?>(bytes is null ? null : new MemoryStream(bytes));
}
