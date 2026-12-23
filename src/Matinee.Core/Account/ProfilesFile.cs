using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matinee.Core.Account;

/// <summary>The shape of <c>profiles.json</c>. Profiles are kept as raw elements and parsed one at a time
/// (<see cref="ProfileFile"/>), so one bad element never fails the file. <see cref="Extra"/> keeps members a newer
/// build added through this build's rewrite. <see cref="Version"/> and <see cref="LastProfileId"/> are raw too, so a
/// value of another shape can't fail the file: an unknown version is written back as read.</summary>
internal sealed class ProfilesFile
{
    public JsonElement? Version { get; set; }
    public JsonElement? LastProfileId { get; set; }
    public List<JsonElement>? Profiles { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The last profile's id; null when it is missing or not text.</summary>
    public string? LastProfile() => LastProfileId is { ValueKind: JsonValueKind.String } id ? id.GetString() : null;

    public void SetLastProfile(string id) => LastProfileId = JsonSerializer.SerializeToElement(id, ProfilesJsonContext.Default.String);

    /// <summary>Sets the version to 1 when the file has none; any other version is kept.</summary>
    public void EnsureVersion()
    {
        if (Version is null or { ValueKind: JsonValueKind.Null }) Version = JsonSerializer.SerializeToElement(1, ProfilesJsonContext.Default.Int32);
    }
}

/// <summary>One profile element. Accounts are raw elements too, parsed one at a time (<see cref="AccountFile"/>).</summary>
internal sealed class ProfileFile
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? LastAccountId { get; set; }
    /// <summary>The avatar colour's palette key; text, so a newer build's key is kept as read.</summary>
    public string? Color { get; set; }
    /// <summary>The picture's file name in the profile's folder; only a Matinee name is ever used.</summary>
    public string? Avatar { get; set; }
    public List<JsonElement>? Accounts { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>One account element. Every member is nullable text and checked after the read (<see cref="ToAccount"/>), so
/// a value this build doesn't know (a <c>plex</c> server type) can't fail the read.</summary>
internal sealed class AccountFile
{
    public string? Id { get; set; }
    public string? ServerType { get; set; }
    // Written even when null, as the spec's file shows: null means "not known yet" (a migrated account).
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string? ServerId { get; set; }
    public string? ServerName { get; set; }
    public string? ServerUri { get; set; }
    public string? UserId { get; set; }
    public string? UserName { get; set; }
    public string? SignInId { get; set; }
    public string? DeviceId { get; set; }
    /// <summary>Text; anything else is kept as read and counts as not known, rather than failing the account.</summary>
    public JsonElement? ServerVersion { get; set; }
    /// <summary>When the account was last used, ISO 8601 (<c>"O"</c>). Text, so a value that isn't a time is kept as read.</summary>
    public string? LastUsed { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The account, or null when it is unusable: a server type this build doesn't use, an id, sign-in id or
    /// device id that isn't a Matinee id, no user id, or an address that isn't absolute http(s).</summary>
    public ServerAccount? ToAccount()
    {
        if (ServerType != ServerTypes.Jellyfin) return null;
        if (!StorageIds.IsValid(Id) || !StorageIds.IsValid(SignInId) || !StorageIds.IsValid(DeviceId)) return null;
        if (string.IsNullOrEmpty(UserId)) return null;
        if (!Uri.TryCreate(ServerUri, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        return new ServerAccount(Id!, ServerType, string.IsNullOrEmpty(ServerId) ? null : ServerId, ServerName ?? "", uri,
            UserId, UserName ?? "", SignInId!, DeviceId!,
            ServerVersion is { ValueKind: JsonValueKind.String } version ? version.GetString() : null);
    }

    /// <summary><see cref="LastUsed"/> as a time; null when missing or not a round-trip time.</summary>
    public DateTimeOffset? ParsedLastUsed() =>
        DateTimeOffset.TryParseExact(LastUsed, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;

    public void SetLastUsed(DateTimeOffset usedAt) => LastUsed = usedAt.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Null leaves the version there is: not hearing it says nothing about it.</summary>
    public void SetServerVersion(string? version)
    {
        if (version is not null) ServerVersion = JsonSerializer.SerializeToElement(version, ProfilesJsonContext.Default.String);
    }

    /// <summary>Overwrites every account member with <paramref name="account"/>'s, keeping <see cref="LastUsed"/> and <see cref="Extra"/>.</summary>
    public AccountFile Set(ServerAccount account)
    {
        Id = account.Id;
        ServerType = account.ServerType;
        ServerId = account.ServerId;
        ServerName = account.ServerName;
        ServerUri = account.ServerUri.AbsoluteUri;
        UserId = account.UserId;
        UserName = account.UserName;
        SignInId = account.SignInId;
        DeviceId = account.DeviceId;
        SetServerVersion(account.ServerVersion);
        return this;
    }
}

/// <summary><c>profiles.json</c> is camelCase, and null members are left out except where
/// <see cref="AccountFile.ServerId"/> says otherwise.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProfilesFile))]
[JsonSerializable(typeof(ProfileFile))]
[JsonSerializable(typeof(AccountFile))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
internal sealed partial class ProfilesJsonContext : JsonSerializerContext;
