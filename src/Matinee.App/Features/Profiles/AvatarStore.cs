using Avalonia.Media.Imaging;
using Matinee.Core.Account;

namespace Matinee.App.Features.Profiles;

/// <summary>
/// Profile pictures on disk: <c>profiles\{profileId}\avatar-{id}.png</c>, a new file for every picture so a screen still
/// showing the old one never sees it change under it. Loaded pictures are cached by file name; a missing or unreadable
/// one loads as null (the drawn icon shows instead) and is logged once.
/// </summary>
public sealed class AvatarStore(ProfileStore profiles, Action<string, Exception> log)
{
    private readonly Dictionary<string, Bitmap?> _loaded = [];
    private readonly Lock _lock = new();

    /// <summary>Writes the prepared PNG under a new name in the profile's folder and returns the name.</summary>
    public string Save(string profileId, byte[] png)
    {
        var folder = profiles.ProfileDirectory(profileId);
        Directory.CreateDirectory(folder);
        var name = AvatarFiles.NewName();
        File.WriteAllBytes(Path.Combine(folder, name), png);
        return name;
    }

    public Bitmap? Load(string profileId, string? fileName)
    {
        if (!AvatarFiles.IsValid(fileName) || !StorageIds.IsValid(profileId)) return null;
        lock (_lock)
        {
            if (_loaded.TryGetValue(fileName!, out var cached)) return cached;
        }
        Bitmap? bitmap = null;
        try
        {
            bitmap = AvatarPictures.Decode(File.ReadAllBytes(Path.Combine(profiles.ProfileDirectory(profileId), fileName!)));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log("profiles", e);
        }
        lock (_lock)
        {
            _loaded[fileName!] = bitmap;
        }
        return bitmap;
    }

    /// <summary>Best effort: a leftover file is harmless. A name that isn't a Matinee one deletes nothing.</summary>
    public void Delete(string profileId, string fileName)
    {
        if (!AvatarFiles.IsValid(fileName) || !StorageIds.IsValid(profileId)) return;
        try
        {
            File.Delete(Path.Combine(profiles.ProfileDirectory(profileId), fileName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log("profiles", e);
        }
    }

    /// <summary>Deletes the profile's whole picture folder, best effort.</summary>
    public void DeleteProfile(string profileId)
    {
        if (!StorageIds.IsValid(profileId)) return;
        try
        {
            var folder = profiles.ProfileDirectory(profileId);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log("profiles", e);
        }
    }
}
