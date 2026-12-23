using System.Security.Cryptography;
using System.Text;

namespace Matinee.Core.Account;

/// <summary>The <c>serverType</c> values in <c>profiles.json</c>. It is text, so a type a newer build added can't fail
/// the read; this build uses only <see cref="Jellyfin"/>.</summary>
public static class ServerTypes
{
    public const string Jellyfin = "jellyfin";
}

/// <summary>One user on one server, kept inline in its profile in <c>profiles.json</c>. The token lives in an
/// <see cref="ISecretStore"/> under <see cref="SignInId"/>; the account's own files under
/// <see cref="ProfileStore.AccountDirectory"/>.</summary>
/// <param name="ServerVersion">As the server last said, for a problem report; null when not known yet.</param>
public sealed record ServerAccount(string Id, string ServerType, string? ServerId, string ServerName, Uri ServerUri,
    string UserId, string UserName, string SignInId, string DeviceId, string? ServerVersion = null)
{
    /// <summary><see cref="ServerId"/> when known, else <see cref="AddressKey"/> of <see cref="ServerUri"/>.</summary>
    public string ServerKey => ServerId ?? AddressKey(ServerUri);

    /// <summary><see cref="ServerKeys.CacheKeyFor"/> this account's server: safe in file names.</summary>
    public string CacheKey => ServerKeys.CacheKeyFor(ServerId, ServerUri);

    /// <summary>The address up to its path (no query or fragment), without a trailing '/', lower-case.</summary>
    public static string AddressKey(Uri uri) => uri.GetLeftPart(UriPartial.Path).TrimEnd('/').ToLowerInvariant();

    /// <summary>Same server type and user (ordinal), and same server: server ids equal when both are known, else
    /// address keys equal.</summary>
    public bool IsSameAccount(ServerAccount other) =>
        string.Equals(ServerType, other.ServerType, StringComparison.Ordinal)
        && string.Equals(UserId, other.UserId, StringComparison.Ordinal)
        && (ServerId is not null && other.ServerId is not null
            ? string.Equals(ServerId, other.ServerId, StringComparison.Ordinal)
            : AddressKey(ServerUri) == AddressKey(other.ServerUri));
}

public static class ServerKeys
{
    /// <summary>The first 16 lower-case hex characters of SHA-256 of the server id, or of the address key when the id
    /// isn't known.</summary>
    public static string CacheKeyFor(string? serverId, Uri uri)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(serverId ?? ServerAccount.AddressKey(uri)));
        return Convert.ToHexStringLower(hash)[..16];
    }
}

/// <summary>Ids Matinee generates: GUIDs in "N" format, so an id read from a file is safe to use as a file name.</summary>
public static class StorageIds
{
    public static string New() => Guid.NewGuid().ToString("N");

    /// <summary>Exactly 32 lower-case hex characters.</summary>
    public static bool IsValid(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigitLower);
}
