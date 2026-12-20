using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Matinee.Core.Storage;

namespace Matinee.Core.Account;

/// <summary>A person using Matinee, and the server accounts they have signed in with.</summary>
/// <param name="LastUsed">Account id to the time it was last used; only accounts with a readable <c>lastUsed</c>.</param>
/// <param name="Color">The avatar colour's palette key as stored (<see cref="ProfilePalette"/>); null when none is.</param>
/// <param name="Avatar">The picture's file name in the profile's folder; null when there is none or the stored name isn't
/// a Matinee one.</param>
public sealed record Profile(string Id, string Name, IReadOnlyList<ServerAccount> Accounts, string? LastAccountId,
    IReadOnlyDictionary<string, DateTimeOffset>? LastUsed = null, string? Color = null, string? Avatar = null)
{
    /// <summary>The accounts, most recently used first: those with a <see cref="LastUsed"/> time (newest first), then the
    /// <see cref="LastAccountId"/> account when it has none, then the rest in file order.</summary>
    public IReadOnlyList<ServerAccount> ByRecency()
    {
        var used = LastUsed ?? new Dictionary<string, DateTimeOffset>();
        var ordered = Accounts.Where(a => used.ContainsKey(a.Id)).OrderByDescending(a => used[a.Id]).ToList();
        if (Accounts.FirstOrDefault(a => a.Id == LastAccountId && !used.ContainsKey(a.Id)) is { } last) ordered.Add(last);
        ordered.AddRange(Accounts.Where(a => !ordered.Contains(a)));
        return ordered;
    }
}

/// <summary>What <c>profiles.json</c> held when read: only the usable profiles and accounts.</summary>
public sealed record ProfileSnapshot(IReadOnlyList<Profile> Profiles, string? LastProfileId)
{
    public static ProfileSnapshot Empty { get; } = new([], null);

    /// <summary>The last profile (else the first), and its last account (else its first); null when either is
    /// missing.</summary>
    public (Profile Profile, ServerAccount Account)? Current
    {
        get
        {
            if (CurrentProfile is not { } profile) return null;
            var account = profile.Accounts.FirstOrDefault(a => a.Id == profile.LastAccountId) ?? (profile.Accounts.Count > 0 ? profile.Accounts[0] : null);
            return account is null ? null : (profile, account);
        }
    }

    /// <summary>The last profile (else the first), whether or not it has a usable account; null when there's none.</summary>
    public Profile? CurrentProfile => Profiles.FirstOrDefault(p => p.Id == LastProfileId) ?? (Profiles.Count > 0 ? Profiles[0] : null);
}

/// <summary>What a successful sign-in learned. <see cref="DeviceId"/> is the one the token was issued to.</summary>
public sealed record SignInCandidate(string ServerType, string? ServerId, string ServerName, Uri ServerUri,
    string UserId, string UserName, string DeviceId);

/// <summary>Where a sign-in goes. <see cref="NewProfileName"/> is set when the profile doesn't exist yet.</summary>
public sealed record SignInPlan(string ProfileId, string? NewProfileName, ServerAccount Account);

/// <summary><c>{dataDirectory}/profiles.json</c>: the profiles and their server accounts, inline. Reads are lenient: a
/// missing or corrupt file loads as <see cref="ProfileSnapshot.Empty"/>, and an element that can't be read or used is
/// skipped. Writes rewrite only the elements they change; the rest, unusable ones included, go back as read.</summary>
public sealed class ProfileStore(string dataDirectory)
{
    private const string FallbackProfileName = "Me";

    // One writer at a time: concurrent writes would share the .tmp file, and a read-modify-write must not interleave
    // (sign-in and the background server-id fill both write this file).
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string FilePath => Path.Combine(dataDirectory, "profiles.json");

    public ProfileSnapshot Load() => ToSnapshot(AtomicJsonFile.Read(FilePath, ProfilesJsonContext.Default.ProfilesFile));

    private static ProfileSnapshot ToSnapshot(ProfilesFile? file)
    {
        if (file is null) return ProfileSnapshot.Empty;
        var profiles = new List<Profile>();
        foreach (var element in file.Profiles ?? [])
        {
            if (UsableProfile(element) is not { } profile) continue;
            var accounts = new List<ServerAccount>();
            var lastUsed = new Dictionary<string, DateTimeOffset>();
            foreach (var accountElement in profile.Accounts ?? [])
            {
                var record = Parse(accountElement, ProfilesJsonContext.Default.AccountFile);
                if (record?.ToAccount() is not { } account) continue;
                accounts.Add(account);
                if (record.ParsedLastUsed() is { } usedAt) lastUsed[account.Id] = usedAt;
            }
            profiles.Add(new Profile(profile.Id!, profile.Name ?? "", accounts, profile.LastAccountId, lastUsed));
        }
        return new ProfileSnapshot(profiles, file.LastProfile());
    }

    /// <summary><c>{dataDirectory}/accounts/{accountId}</c>. Throws <see cref="ArgumentException"/> unless the id is a
    /// Matinee id (32 lower-case hex), so an id from the file never walks out of the folder.</summary>
    public string AccountDirectory(string accountId)
    {
        if (!StorageIds.IsValid(accountId)) throw new ArgumentException("Not an account id.", nameof(accountId));
        return Path.Combine(dataDirectory, "accounts", accountId);
    }

    /// <summary>Where <paramref name="candidate"/> goes, without writing anything: the current profile (a new one only
    /// when there is none), and the account in it that <see cref="ServerAccount.IsSameAccount"/> matches, updated from
    /// the candidate, else a new account. A file that exists but can't be read right now throws
    /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>).</summary>
    public SignInPlan ResolveSignIn(SignInCandidate candidate)
    {
        // Strict: a file that exists but can't be read right now throws, rather than reading as empty and planning a
        // second profile. A corrupt one still reads as empty.
        var profile = ToSnapshot(AtomicJsonFile.ReadStrict(FilePath, ProfilesJsonContext.Default.ProfilesFile)).CurrentProfile;
        var signedIn = new ServerAccount("", candidate.ServerType, candidate.ServerId, candidate.ServerName,
            candidate.ServerUri, candidate.UserId, candidate.UserName, "", candidate.DeviceId);
        var existing = profile?.Accounts.FirstOrDefault(a => a.IsSameAccount(signedIn));
        var account = existing is null
            ? signedIn with { Id = StorageIds.New(), SignInId = StorageIds.New() }
            : existing with
            {
                ServerId = candidate.ServerId ?? existing.ServerId,
                ServerName = candidate.ServerName,
                ServerUri = candidate.ServerUri,
                UserName = candidate.UserName,
                DeviceId = candidate.DeviceId,
            };
        return profile is null
            ? new SignInPlan(StorageIds.New(), string.IsNullOrWhiteSpace(candidate.UserName) ? FallbackProfileName : candidate.UserName, account)
            : new SignInPlan(profile.Id, null, account);
    }

    /// <summary>Creates the plan's profile if it's missing, adds or replaces its account (by id), and makes both the
    /// last used, stamping the account's <c>lastUsed</c> with <paramref name="usedAt"/>. A server id the record gained
    /// since the plan was resolved is kept when the plan's is null.</summary>
    public Task CommitSignInAsync(SignInPlan plan, DateTimeOffset usedAt, CancellationToken ct) =>
        UpdateAsync(file =>
        {
            Commit(file, plan.ProfileId, plan.NewProfileName, plan.Account, usedAt);
            return true;
        }, ct);

    /// <summary>Marks a usable account as used now: its <c>lastUsed</c>, its profile's last account and the last
    /// profile, in one write. Nothing is written when there's no such account.</summary>
    public Task MarkUsedAsync(string accountId, DateTimeOffset usedAt, CancellationToken ct) =>
        UpdateAsync(file =>
        {
            var profiles = file.Profiles ?? [];
            for (var p = 0; p < profiles.Count; p++)
            {
                if (UsableProfile(profiles[p]) is not { Accounts: { } accounts } profile) continue;
                var a = accounts.FindIndex(e => UsableAccount(e)?.Id == accountId);
                if (a < 0) continue;
                var account = Parse(accounts[a], ProfilesJsonContext.Default.AccountFile)!;
                account.SetLastUsed(usedAt);
                accounts[a] = Serialize(account, ProfilesJsonContext.Default.AccountFile);
                profile.LastAccountId = accountId;
                profiles[p] = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
                file.SetLastProfile(profile.Id!);
                return true;
            }
            return false;
        }, ct);

    /// <summary>Fills in the server id of a usable account; nothing is written when there's no such account or the id
    /// is already that.</summary>
    public Task SetServerIdAsync(string accountId, string serverId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(serverId);
        return UpdateAsync(file =>
        {
            var profiles = file.Profiles ?? [];
            for (var p = 0; p < profiles.Count; p++)
            {
                if (UsableProfile(profiles[p]) is not { Accounts: { } accounts } profile) continue;
                var a = accounts.FindIndex(e => UsableAccount(e)?.Id == accountId);
                if (a < 0) continue;
                var account = Parse(accounts[a], ProfilesJsonContext.Default.AccountFile)!;
                if (account.ServerId == serverId) return false;
                account.ServerId = serverId;
                accounts[a] = Serialize(account, ProfilesJsonContext.Default.AccountFile);
                profiles[p] = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
                return true;
            }
            return false;
        }, ct);
    }

    /// <summary>Writes a migrated account like <see cref="CommitSignInAsync"/>, synchronously (migration runs at
    /// startup, before anything else uses the store), but stamps no <c>lastUsed</c>.</summary>
    internal void CreateMigrated(string profileId, string profileName, ServerAccount account)
    {
        _gate.Wait();
        try
        {
            var file = ReadForUpdate(out var corrupt);
            Commit(file, profileId, profileName, account, null);
            if (corrupt) MoveAside();
            AtomicJsonFile.Write(FilePath, file, ProfilesJsonContext.Default.ProfilesFile);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads the file, applies <paramref name="change"/> (false: nothing to write) and writes it, as one step
    /// behind the gate.</summary>
    private async Task UpdateAsync(Func<ProfilesFile, bool> change, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var file = ReadForUpdate(out var corrupt);
            if (!change(file)) return;
            if (corrupt) MoveAside();
            await AtomicJsonFile.WriteAsync(FilePath, file, ProfilesJsonContext.Default.ProfilesFile, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The file to change. One that exists but can't be read right now throws: better to drop the change than
    /// to write over every account. One that is corrupt reads as empty (<paramref name="corrupt"/>), and the caller
    /// moves it aside (<see cref="MoveAside"/>) before writing.</summary>
    private ProfilesFile ReadForUpdate(out bool corrupt)
    {
        var file = AtomicJsonFile.ReadStrict(FilePath, ProfilesJsonContext.Default.ProfilesFile);
        corrupt = file is null && File.Exists(FilePath);
        return file ?? new ProfilesFile();
    }

    /// <summary>Keeps a corrupt file as <c>profiles.json.corrupt</c> (replacing an older one), so the write that
    /// replaces it never loses it.</summary>
    private void MoveAside() => File.Move(FilePath, FilePath + ".corrupt", overwrite: true);

    private static void Commit(ProfilesFile file, string profileId, string? newProfileName, ServerAccount account, DateTimeOffset? usedAt)
    {
        var record = new AccountFile().Set(account);
        if (record.ToAccount() is null) throw new ArgumentException("Not a usable account.", nameof(account));

        file.EnsureVersion();
        var profiles = file.Profiles ??= [];
        var p = profiles.FindIndex(e => UsableProfile(e)?.Id == profileId);
        var profile = p >= 0
            ? UsableProfile(profiles[p])!
            : new ProfileFile { Id = profileId, Name = string.IsNullOrWhiteSpace(newProfileName) ? FallbackProfileName : newProfileName };

        var accounts = profile.Accounts ??= [];
        var a = accounts.FindIndex(e => UsableAccount(e)?.Id == account.Id);
        if (a >= 0)
        {
            // A server-id fill that landed after the plan was resolved is kept, not undone by the plan's null.
            var existing = Parse(accounts[a], ProfilesJsonContext.Default.AccountFile)!;
            var updated = existing.Set(account with { ServerId = account.ServerId ?? existing.ServerId });
            if (usedAt is { } stamp) updated.SetLastUsed(stamp);
            accounts[a] = Serialize(updated, ProfilesJsonContext.Default.AccountFile);
        }
        else
        {
            if (usedAt is { } stamp) record.SetLastUsed(stamp);
            accounts.Add(Serialize(record, ProfilesJsonContext.Default.AccountFile));
        }
        profile.LastAccountId = account.Id;

        var element = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
        if (p >= 0) profiles[p] = element;
        else profiles.Add(element);
        file.SetLastProfile(profileId);
    }

    /// <summary>The profile element, or null when it can't be read or has no id.</summary>
    private static ProfileFile? UsableProfile(JsonElement element) =>
        Parse(element, ProfilesJsonContext.Default.ProfileFile) is { Id: { Length: > 0 } } profile ? profile : null;

    private static ServerAccount? UsableAccount(JsonElement element) =>
        Parse(element, ProfilesJsonContext.Default.AccountFile)?.ToAccount();

    private static T? Parse<T>(JsonElement element, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return element.Deserialize(type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement Serialize<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToElement(value, type);
}
