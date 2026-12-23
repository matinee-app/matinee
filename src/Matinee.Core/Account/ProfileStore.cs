using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Matinee.Core.Storage;

namespace Matinee.Core.Account;

/// <summary>A person using Matinee, and the server accounts they have signed in with.</summary>
/// <param name="LastUsed">Account id to the time it was last used; only accounts with a readable <c>lastUsed</c>.</param>
/// <param name="Color">The avatar colour's palette key as stored (<see cref="ProfilePalette"/>); null when none is.</param>
/// <param name="Avatar">The picture's file name in the profile's folder; null when there is none or the stored name isn't
/// a Matinee one (<see cref="AvatarFiles.IsValid"/>).</param>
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
    string UserId, string UserName, string DeviceId, string? ServerVersion = null);

/// <summary>Where a sign-in goes. <see cref="NewProfileName"/> and <see cref="NewProfileColor"/> are set when the profile
/// doesn't exist yet.</summary>
public sealed record SignInPlan(string ProfileId, string? NewProfileName, ServerAccount Account, string? NewProfileColor = null);

/// <summary>Profile picture file names: <c>avatar-{32 hex}.png</c>, a new one for every picture, so a name read from the
/// file can never point outside the profile's folder.</summary>
public static class AvatarFiles
{
    private const string Prefix = "avatar-", Extension = ".png";

    public static string NewName() => Prefix + StorageIds.New() + Extension;

    public static bool IsValid(string? fileName) =>
        fileName is { Length: 43 } && fileName.StartsWith(Prefix, StringComparison.Ordinal)
        && fileName.EndsWith(Extension, StringComparison.Ordinal) && StorageIds.IsValid(fileName[Prefix.Length..^Extension.Length]);
}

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

    /// <summary>As <see cref="Load"/>, but a file that exists and can't be read right now throws
    /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>) instead of reading as empty.</summary>
    public ProfileSnapshot LoadStrict() => ToSnapshot(AtomicJsonFile.ReadStrict(FilePath, ProfilesJsonContext.Default.ProfilesFile));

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
            profiles.Add(new Profile(profile.Id!, profile.Name ?? "", accounts, profile.LastAccountId, lastUsed, profile.Color,
                AvatarFiles.IsValid(profile.Avatar) ? profile.Avatar : null));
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

    /// <summary><c>{dataDirectory}/profiles/{profileId}</c>, where the profile's picture lives. Throws
    /// <see cref="ArgumentException"/> unless the id is a Matinee id, as <see cref="AccountDirectory"/> does.</summary>
    public string ProfileDirectory(string profileId)
    {
        if (!StorageIds.IsValid(profileId)) throw new ArgumentException("Not a profile id.", nameof(profileId));
        return Path.Combine(dataDirectory, "profiles", profileId);
    }

    /// <summary>Where <paramref name="candidate"/> goes, without writing anything: the profile <paramref name="profileId"/>
    /// (a new one with that id when it doesn't exist), else the current profile (a new one only when there is none), and the account in it that <see cref="ServerAccount.IsSameAccount"/> matches, updated from
    /// the candidate, else a new account. A file that exists but can't be read right now throws
    /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>).</summary>
    public SignInPlan ResolveSignIn(SignInCandidate candidate, string? profileId = null)
    {
        // Strict: a file that exists but can't be read right now throws, rather than reading as empty and planning a
        // second profile. A corrupt one still reads as empty.
        var snapshot = ToSnapshot(AtomicJsonFile.ReadStrict(FilePath, ProfilesJsonContext.Default.ProfilesFile));
        var profile = profileId is null ? snapshot.CurrentProfile : snapshot.Profiles.FirstOrDefault(p => p.Id == profileId);
        var signedIn = new ServerAccount("", candidate.ServerType, candidate.ServerId, candidate.ServerName,
            candidate.ServerUri, candidate.UserId, candidate.UserName, "", candidate.DeviceId, candidate.ServerVersion);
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
                ServerVersion = candidate.ServerVersion ?? existing.ServerVersion,
            };
        return profile is null
            ? new SignInPlan(profileId ?? StorageIds.New(),
                string.IsNullOrWhiteSpace(candidate.UserName) ? FallbackProfileName : candidate.UserName, account,
                ProfilePalette.DefaultFor(snapshot.Profiles.Select(p => p.Color)))
            : new SignInPlan(profile.Id, null, account);
    }

    /// <summary>Creates the plan's profile if it's missing, adds or replaces its account (by id), and makes both the
    /// last used, stamping the account's <c>lastUsed</c> with <paramref name="usedAt"/>. A server id the record gained
    /// since the plan was resolved is kept when the plan's is null.</summary>
    public Task CommitSignInAsync(SignInPlan plan, DateTimeOffset usedAt, CancellationToken ct) =>
        UpdateAsync(file =>
        {
            Commit(file, plan.ProfileId, plan.NewProfileName, plan.Account, usedAt, plan.NewProfileColor);
            return true;
        }, ct);

    /// <summary>Adds a profile with no accounts at the end; the last profile stays as it is. Returns its id.</summary>
    public async Task<string> CreateProfileAsync(string name, string color, CancellationToken ct)
    {
        var id = StorageIds.New();
        await UpdateAsync(file =>
        {
            file.EnsureVersion();
            (file.Profiles ??= []).Add(Serialize(new ProfileFile { Id = id, Name = name, Color = color, Accounts = [] },
                ProfilesJsonContext.Default.ProfileFile));
            return true;
        }, ct).ConfigureAwait(false);
        return id;
    }

    /// <summary>Sets the profile's name, colour and picture (null: none); false when there's no such profile.</summary>
    public async Task<bool> UpdateProfileAsync(string profileId, string name, string color, string? avatar, CancellationToken ct)
    {
        var found = false;
        await UpdateAsync(file =>
        {
            if (FindProfile(file, profileId) is not { } p) return false;
            var profile = UsableProfile(file.Profiles![p])!;
            profile.Name = name;
            profile.Color = color;
            profile.Avatar = avatar;
            file.Profiles[p] = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
            return found = true;
        }, ct).ConfigureAwait(false);
        return found;
    }

    /// <summary>Removes the profile and returns its usable accounts (so the caller can forget their tokens and folders);
    /// null when there's no such profile. The last profile is cleared when it was this one.</summary>
    public async Task<IReadOnlyList<ServerAccount>?> RemoveProfileAsync(string profileId, CancellationToken ct)
    {
        IReadOnlyList<ServerAccount>? removed = null;
        await UpdateAsync(file =>
        {
            if (FindProfile(file, profileId) is not { } p) return false;
            removed = [.. (UsableProfile(file.Profiles![p])!.Accounts ?? []).Select(UsableAccount).OfType<ServerAccount>()];
            file.Profiles.RemoveAt(p);
            if (file.LastProfile() == profileId) file.LastProfileId = null;
            return true;
        }, ct).ConfigureAwait(false);
        return removed;
    }

    /// <summary>Removes the account from the profile and returns it (so the caller can forget its token and folder); null,
    /// with nothing written, when the profile or the account in it isn't there. Other profiles are never changed, and the
    /// profile's last account is cleared when it was this one.</summary>
    public async Task<ServerAccount?> RemoveAccountAsync(string profileId, string accountId, CancellationToken ct)
    {
        ServerAccount? removed = null;
        await UpdateAsync(file =>
        {
            if (FindProfile(file, profileId) is not { } p) return false;
            var profile = UsableProfile(file.Profiles![p])!;
            var accounts = profile.Accounts ?? [];
            var a = accounts.FindIndex(e => UsableAccount(e)?.Id == accountId);
            if (a < 0) return false;
            removed = UsableAccount(accounts[a]);
            accounts.RemoveAt(a);
            if (profile.LastAccountId == accountId) profile.LastAccountId = null;
            file.Profiles[p] = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
            return true;
        }, ct).ConfigureAwait(false);
        return removed;
    }

    /// <summary>Makes the profile the one the next start opens; nothing is written for an unknown id.</summary>
    public Task SetLastProfileAsync(string profileId, CancellationToken ct) =>
        UpdateAsync(file =>
        {
            if (FindProfile(file, profileId) is null || file.LastProfile() == profileId) return false;
            file.SetLastProfile(profileId);
            return true;
        }, ct);

    /// <summary>Gives colours to profiles that still have none (<see cref="ProfilePalette.FillMissing"/>); a profile that
    /// gained one meanwhile keeps its own. Nothing is written when no profile needs one.</summary>
    public Task FillColorsAsync(IReadOnlyList<(string ProfileId, string Color)> assignments, CancellationToken ct) =>
        UpdateAsync(file =>
        {
            var changed = false;
            foreach (var (profileId, color) in assignments)
            {
                if (FindProfile(file, profileId) is not { } p) continue;
                var profile = UsableProfile(file.Profiles![p])!;
                if (profile.Color is not null) continue;
                profile.Color = color;
                file.Profiles[p] = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
                changed = true;
            }
            return changed;
        }, ct);

    /// <summary>The index of the usable profile with that id; null when there is none.</summary>
    private static int? FindProfile(ProfilesFile file, string profileId)
    {
        var index = (file.Profiles ?? []).FindIndex(e => UsableProfile(e)?.Id == profileId);
        return index >= 0 ? index : null;
    }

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

    /// <summary>Saves what the server of a usable account said about itself; null leaves what is there. Nothing is
    /// written when there's no such account or nothing is new.</summary>
    public Task SetServerIdentityAsync(string accountId, string? serverId, string? serverVersion, CancellationToken ct) =>
        UpdateAsync(file =>
        {
            var profiles = file.Profiles ?? [];
            for (var p = 0; p < profiles.Count; p++)
            {
                if (UsableProfile(profiles[p]) is not { Accounts: { } accounts } profile) continue;
                var a = accounts.FindIndex(e => UsableAccount(e)?.Id == accountId);
                if (a < 0) continue;
                var account = Parse(accounts[a], ProfilesJsonContext.Default.AccountFile)!;
                var known = account.ToAccount()!;
                if ((serverId ?? known.ServerId) == known.ServerId && (serverVersion ?? known.ServerVersion) == known.ServerVersion) return false;
                account.ServerId = serverId ?? account.ServerId;
                account.SetServerVersion(serverVersion);
                accounts[a] = Serialize(account, ProfilesJsonContext.Default.AccountFile);
                profiles[p] = Serialize(profile, ProfilesJsonContext.Default.ProfileFile);
                return true;
            }
            return false;
        }, ct);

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

    private static void Commit(ProfilesFile file, string profileId, string? newProfileName, ServerAccount account, DateTimeOffset? usedAt,
        string? newProfileColor = null)
    {
        var record = new AccountFile().Set(account);
        if (record.ToAccount() is null) throw new ArgumentException("Not a usable account.", nameof(account));

        file.EnsureVersion();
        var profiles = file.Profiles ??= [];
        var p = profiles.FindIndex(e => UsableProfile(e)?.Id == profileId);
        var profile = p >= 0
            ? UsableProfile(profiles[p])!
            : new ProfileFile
            {
                Id = profileId, Name = string.IsNullOrWhiteSpace(newProfileName) ? FallbackProfileName : newProfileName,
                Color = newProfileColor,
            };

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
