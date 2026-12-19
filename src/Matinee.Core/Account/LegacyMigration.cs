using System.Security.Cryptography;
using Matinee.Core.Settings;
using Matinee.Core.Storage;

namespace Matinee.Core.Account;

/// <summary>Turns the single-account files (<c>account.json</c>, <c>token.bin</c>, <c>device.json</c>, the top-level
/// <c>track-memory.json</c> and the <c>Queries</c> in <c>ui-state.json</c>) into one profile with one server account.
/// The old files are copied from, never changed, so an older version still finds them.</summary>
public static class LegacyMigration
{
    /// <summary>Migrates when <c>profiles.json</c> doesn't exist yet and <c>account.json</c> holds a usable account. True
    /// when it migrated. Never throws: a file or secret store that can't be used right now returns false (and is passed to
    /// <paramref name="log"/>), and the next run retries (<c>profiles.json</c> is written last, so a failed run leaves
    /// nothing half-done that matters). Does nothing once <c>profiles.json</c> exists, so it is safe to call before every
    /// sign-in.</summary>
    public static bool RunIfNeeded(string dataDirectory, ProfileStore profiles, ISecretStore secrets, Action<Exception>? log = null)
    {
        try
        {
            return Migrate(dataDirectory, profiles, secrets);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            log?.Invoke(e);
            return false;
        }
    }

    private static bool Migrate(string dataDirectory, ProfileStore profiles, ISecretStore secrets)
    {
        if (File.Exists(Path.Combine(dataDirectory, "profiles.json"))) return false;
        // Strict: an account.json that exists but can't be read right now is a failure (retried), not "nothing to migrate".
        if (AtomicJsonFile.ReadStrict(Path.Combine(dataDirectory, "account.json"), SettingsJsonContext.Default.SavedAccount) is not { ServerUri: { IsAbsoluteUri: true, Scheme: "http" or "https" } } saved)
            return false;

        var device = AtomicJsonFile.ReadStrict(Path.Combine(dataDirectory, "device.json"), SettingsJsonContext.Default.DeviceIdentity)?.DeviceId;
        var account = new ServerAccount(StorageIds.New(), ServerTypes.Jellyfin, null, saved.ServerName ?? "", saved.ServerUri,
            saved.UserId ?? "", saved.UserName ?? "", StorageIds.New(), StorageIds.IsValid(device) ? device! : StorageIds.New());
        // One that would never load (no user id) migrates nothing, before a token is adopted for it.
        if (new AccountFile().Set(account).ToAccount() is null) return false;
        var name = string.IsNullOrWhiteSpace(saved.UserName) ? "Me" : saved.UserName;

        secrets.AdoptLegacyToken(account.SignInId);

        var folder = profiles.AccountDirectory(account.Id);
        var track = Path.Combine(dataDirectory, "track-memory.json");
        if (File.Exists(track))
        {
            Directory.CreateDirectory(folder);
            File.Copy(track, Path.Combine(folder, "track-memory.json"), overwrite: true);
        }

        var queries = AtomicJsonFile.ReadStrict(Path.Combine(dataDirectory, "ui-state.json"), SettingsJsonContext.Default.UiStateFile)?.Queries;
        if (queries is { Count: > 0 })
            AtomicJsonFile.Write(Path.Combine(folder, "grid-state.json"), queries, SettingsJsonContext.Default.DictionaryStringLibraryQueryFile);

        profiles.CreateMigrated(StorageIds.New(), name, account);
        return true;
    }
}
