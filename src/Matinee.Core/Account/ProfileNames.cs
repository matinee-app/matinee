namespace Matinee.Core.Account;

public enum ProfileNameError { Empty, TooLong, Taken }

/// <summary>A profile's name: trimmed, 1 to <see cref="MaxLength"/> characters, and unique among the profiles ignoring
/// case.</summary>
public static class ProfileNames
{
    public const int MaxLength = 30;

    public static string Clean(string? name) => (name ?? "").Trim();

    /// <summary>What's wrong with <paramref name="name"/> (after <see cref="Clean"/>), or null when it's fine. The profile
    /// <paramref name="exceptProfileId"/> (the one being renamed) doesn't count as taking it.</summary>
    public static ProfileNameError? Check(string? name, IEnumerable<Profile> profiles, string? exceptProfileId)
    {
        var clean = Clean(name);
        if (clean.Length == 0) return ProfileNameError.Empty;
        if (clean.Length > MaxLength) return ProfileNameError.TooLong;
        return profiles.Any(p => p.Id != exceptProfileId && string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))
            ? ProfileNameError.Taken
            : null;
    }
}
