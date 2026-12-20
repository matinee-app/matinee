using System.ComponentModel;
using Avalonia.Media.Imaging;

namespace Matinee.App.Features.Profiles;

/// <summary>One profile as the picker and the rail show it. <see cref="Color"/> is always a palette key (already
/// resolved, so a missing or unknown one shows as the fallback).</summary>
public sealed record ProfileEntry(string Id, string Name, string Color, string? Avatar, bool IsCurrent);

/// <summary>What an edit does to the profile's picture.</summary>
public abstract record PictureChange
{
    private PictureChange()
    {
    }

    public sealed record Keep : PictureChange;

    public sealed record Remove : PictureChange;

    /// <summary>A prepared picture (<see cref="AvatarPictures.Prepare"/>).</summary>
    public sealed record Replace(byte[] Png) : PictureChange;
}

/// <summary>Opens the system's file picker for a picture; null when the user cancels.</summary>
public interface IPictureFilePicker
{
    Task<Stream?> PickAsync();
}

/// <summary>
/// The profiles on this Windows login and the changes to them. Switching, creating, editing and removing run one at a
/// time, with the account changes (<see cref="Shell.IAccounts"/>); a request that arrives while one runs waits for it.
/// </summary>
public interface IProfiles : INotifyPropertyChanged
{
    /// <summary>Every profile in file order (the order they were created); raises PropertyChanged.</summary>
    IReadOnlyList<ProfileEntry> All { get; }

    /// <summary>The profile in use; null before one is picked.</summary>
    ProfileEntry? Current { get; }

    /// <summary>The profile used last (where the start-up picker's focus begins); null when there is none.</summary>
    string? LastUsedId { get; }

    /// <summary>A change of profile or account is running.</summary>
    bool IsBusy { get; }

    /// <summary>Ends the current session and opens the profile's most recently used signed-in account, else its login.</summary>
    Task SwitchToAsync(string profileId);

    /// <summary>Adds a profile; returns its id. It doesn't switch to it.</summary>
    Task<string> CreateAsync(string name, string color, PictureChange picture);

    Task UpdateAsync(string profileId, string name, string color, PictureChange picture);

    /// <summary>Signs the profile out of every server and forgets it. No confirmation (callers confirm); the profile in
    /// use is never removed.</summary>
    Task RemoveAsync(string profileId);

    /// <summary>The picker in manage mode over the shell, with Back to it.</summary>
    void ShowPicker();

    /// <summary>A yes/no question over the window (the root's confirmation dialog).</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel);

    /// <summary>The profile's picture; null when it has none or it can't be read.</summary>
    Bitmap? PictureOf(ProfileEntry entry);

    /// <summary>The system's picture picker; null where there is none (tests without a window).</summary>
    IPictureFilePicker? FilePicker { get; }
}
