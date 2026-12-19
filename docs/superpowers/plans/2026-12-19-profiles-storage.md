# Profiles and Per-Account Storage Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Store sign-in data as profiles → server accounts, with per-account tokens, show choices and grid choices,
and server-scoped cache keys. Migrate existing installs, and change nothing on screen.

**Architecture:** A new `ProfileStore` in `Matinee.Core/Account` owns `profiles.json`, with account records inline.
It reads each profile and account element on its own, so a bad element never sinks the file, and it rewrites only
the elements it changes. Tokens move to a keyed `ISecretStore`. `TrackMemoryStore` and a new `GridStateStore` are
created per signed-in account, over `accounts\<id>\`. `LegacyMigration` turns today's files into the new layout at
startup. `AppServices` is rewired around one `SignedIn` record that carries the account's client info and its
stores.

**Tech Stack:** .NET 10, C#, System.Text.Json source generation, Avalonia 12, xunit.v3 (VSTest runner),
DPAPI.

**Spec:** `docs/superpowers/specs/2026-12-19-profiles-storage-design.md`

## Global Constraints

- `Matinee.Core` must not reference `Matinee.Jellyfin`.
- Everything goes through `AtomicJsonFile`: reads are lenient and writes atomic.
- Startup must not touch the network before the first frame (`StartupDefersNetworkUntilAfterTheFirstRenderPass`
  must keep passing).
- Ids are new GUIDs in "N" format (32 lower-case hex). A folder or file name never contains a server address or a
  user name.
- `serverType` is text; `jellyfin` is the only value this build can use.
- `version` in `profiles.json` is `1`.
- Old files (`account.json`, `token.bin`, `device.json`, top-level `track-memory.json`, and the `Queries` in
  `ui-state.json`) are never deleted or emptied by this work.
- `DpapiSecretStore` keeps entropy `"Matinee.v1"` and `DataProtectionScope.CurrentUser`.
- Nothing visible changes: same screens, same copy.

## Review Focus

1. **An id from `profiles.json` used as a path:** an account id or sign-in id like `..\..\x` must never reach
   `Path.Combine`. Ids that aren't 32 hex characters make the element unusable (Task 2,
   `IdsThatAreNotGuidsMakeTheAccountUnusable`), and `DpapiSecretStore` throws `ArgumentException` on such an id
   (Task 4, `RejectsSignInIdsThatAreNotGuids`).
2. **Sign-in racing the background server-id fill:** both write `profiles.json`, and both changes must land (Task 2,
   `ConcurrentUpdatesBothLand`).
3. **Upgrading with an expired session** (`account.json` present, `token.bin` missing): Matinee starts at login with
   the address prefilled, and signing in reuses the migrated account and its device id (Task 6,
   `MigratedAccountWithoutTokenPrefillsAndReusesOnSignIn`).
4. **Sign-out, then sign in as someone else on the same server:** a new account is created and becomes current,
   and the first user's show choices stay in their own folder (Task 6,
   `SigningInAsAnotherUserCreatesASecondAccount`).
5. **Downgrade safety:** after migration and some use, the old files still hold what the previous version needs.
   `ui-state.json` keeps its `Queries` when the window position is saved (Task 3,
   `SavingTheWindowKeepsLegacyQueries`), and migration leaves the old files in place (Task 5,
   `MigrationLeavesOldFilesInPlace`).

---

### Task 1: Server id from the probe

**Files:**
- Modify: `src/Matinee.Jellyfin/Dto/SystemDtos.cs`, `src/Matinee.Jellyfin/ServerProbe.cs`
- Test: `tests/Matinee.Jellyfin.Tests/ServerProbeTests.cs`

**Interfaces:**
- Produces: `PublicServerInfo(Uri ServerUri, string ServerName, Version Version, bool QuickConnectEnabled, string? ServerId = null)`.
  `ServerProbe.GetServerIdAsync(Uri server, CancellationToken ct) -> Task<string?>` makes a single GET of
  `System/Info/Public` on exactly that address, and returns `Id`, or null when it's blank. Failures throw as
  `JellyfinHttp.SendAsync` does; the caller swallows them.

- [ ] **Step 1: Write failing tests**, following the existing stub pattern in `ServerProbeTests`:
  - `ProbeReturnsTheServerId`: the public-info body has `"Id":"abc123"`, and `ProbeAsync(...).ServerId == "abc123"`.
  - `ProbeWithoutIdLeavesServerIdNull`: no `Id`, so `ServerId` is null.
  - `GetServerIdReadsOnlyThatAddress`: `GetServerIdAsync(new Uri("http://h:8096/"))` returns `"abc123"`. Exactly one
    request is made, to `http://h:8096/System/Info/Public`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Jellyfin.Tests --filter "FullyQualifiedName~ServerProbeTests"` and
  expect a compile failure or FAIL.
- [ ] **Step 3: Implement.** Add `string? Id` to `PublicSystemInfoDto`. `TryCandidateAsync` fills `ServerId`.
  `GetServerIdAsync` reuses the same request building.
- [ ] **Step 4: Run** the same command and expect PASS.
- [ ] **Step 5: Commit** with `feat(jellyfin): read the server id from public system info`.

---

### Task 2: ProfileStore

**Files:**
- Create: `src/Matinee.Core/Account/ServerAccount.cs`, `src/Matinee.Core/Account/ProfileStore.cs`,
  `src/Matinee.Core/Account/ProfilesFile.cs`
- Modify: `src/Matinee.Core/Settings/SettingsJsonContext.cs` (register the file types)
- Test: `tests/Matinee.Core.Tests/ProfileStoreTests.cs`

**Interfaces:**
- Produces (all in `Matinee.Core.Account`):
  ```csharp
  public static class ServerTypes { public const string Jellyfin = "jellyfin"; }

  public sealed record ServerAccount(string Id, string ServerType, string? ServerId, string ServerName, Uri ServerUri,
      string UserId, string UserName, string SignInId, string DeviceId)
  {
      /// <summary>ServerId when known, else AddressKey(ServerUri).</summary>
      public string ServerKey { get; }
      /// <summary>uri.GetLeftPart(UriPartial.Path) trimmed of '/', lower-case.</summary>
      public static string AddressKey(Uri uri);
      /// <summary>ServerKeys.CacheKeyFor(ServerId, ServerUri): safe in file names.</summary>
      public string CacheKey { get; }
      /// <summary>Same user (ordinal) and same server: ServerIds equal when both are known, else AddressKeys equal.</summary>
      public bool IsSameAccount(ServerAccount other);
  }

  public static class ServerKeys
  {
      /// <summary>First 16 lower-case hex chars of SHA-256(serverId ?? ServerAccount.AddressKey(uri)).</summary>
      public static string CacheKeyFor(string? serverId, Uri uri);
  }

  public sealed record Profile(string Id, string Name, IReadOnlyList<ServerAccount> Accounts, string? LastAccountId);

  public sealed record ProfileSnapshot(IReadOnlyList<Profile> Profiles, string? LastProfileId)
  {
      public static ProfileSnapshot Empty { get; }
      /// <summary>The last profile (else the first), and its last account (else its first); null when none.</summary>
      public (Profile Profile, ServerAccount Account)? Current { get; }
  }

  /// <summary>What a successful sign-in learned. DeviceId is the one the token was issued to.</summary>
  public sealed record SignInCandidate(string ServerType, string? ServerId, string ServerName, Uri ServerUri,
      string UserId, string UserName, string DeviceId);

  /// <summary>Where a sign-in goes. NewProfileName is set when the profile doesn't exist yet.</summary>
  public sealed record SignInPlan(string ProfileId, string? NewProfileName, ServerAccount Account);

  public sealed class ProfileStore(string dataDirectory)
  {
      public ProfileSnapshot Load();                                    // lenient
      public string AccountDirectory(string accountId);                 // {data}\accounts\{id}; throws ArgumentException unless 32 hex
      public SignInPlan ResolveSignIn(SignInCandidate candidate);       // reads, writes nothing
      public Task CommitSignInAsync(SignInPlan plan, CancellationToken ct);
      public Task SetServerIdAsync(string accountId, string serverId, CancellationToken ct);
      internal void CreateMigrated(string profileId, string profileName, ServerAccount account); // sync, for Task 5
  }
  ```

**File shape** (`ProfilesFile.cs`, internal). Each element is parsed on its own, so one bad element never fails
the file:
- `ProfilesFile { int? Version; string? LastProfileId; List<JsonElement>? Profiles; [JsonExtensionData] Dictionary<string, JsonElement>? Extra }`
- `ProfileFile { string? Id; string? Name; string? LastAccountId; List<JsonElement>? Accounts; [JsonExtensionData] Extra }`
- `AccountFile { string? Id, ServerType, ServerId, ServerName, ServerUri, UserId, UserName, SignInId, DeviceId; [JsonExtensionData] Extra }`

Every member is serialized camelCase, as in the spec. Write null members only where the spec shows them
(`serverId`).

- An element that fails `JsonSerializer.Deserialize` is unusable but kept as its raw `JsonElement`. So is an account
  that fails validation: `serverType` isn't `jellyfin`, `id`, `signInId` or `deviceId` isn't 32 hex, `userId` or
  `serverUri` is missing, or `serverUri` isn't an absolute http(s) URI.
- Unusable elements never appear in `ProfileSnapshot` and are never matched. A rewrite puts them back unchanged and
  in their original place.
- Updates re-serialize only the element they change, and that element's `Extra` survives.

**Writes:** a `SemaphoreSlim(1,1)` gate, then read-modify-write from `AtomicJsonFile.ReadStrict`. If the file exists
but `ReadStrict` returns null (corrupt), move it to `profiles.json.corrupt` (overwrite) before writing. A file that
can't be read throws out of the update, and nothing is written.

**`ResolveSignIn` rules:**
- Profile: the current profile. If there's none, a new profile id with `NewProfileName = candidate.UserName`, or
  `"Me"` when blank.
- Account: a usable account in that profile for which `IsSameAccount` holds gets reused. Its id, `SignInId` and
  folder stay. `DeviceId`, `ServerName`, `ServerUri` and `UserName` come from the candidate. `ServerId` is the
  candidate's, or the existing one when the candidate's is null.
- Otherwise: a new account with new `Id`, `SignInId` and the candidate's `DeviceId`.

**`CommitSignInAsync`:** creates the profile if it's missing, upserts the account by id, and sets the profile's
`lastAccountId` and the file's `lastProfileId`.

- [ ] **Step 1: Write failing tests** in `ProfileStoreTests` (a `TempDir`; the raw JSON written with
  `File.WriteAllText` where a test needs a hand-made file):
  - `MissingFileLoadsEmpty`: `Load()` equals `Empty` in content, and `Current` is null.
  - `FirstSignInCreatesProfileNamedAfterUser`: resolve then commit for `alex`. `Load().Current` gives profile `alex`
    and an account with that device id. `File.ReadAllText` shows `"version": 1` and `"serverType": "jellyfin"`.
  - `SameUserSameServerIdReusesAccount`: a second sign-in with the same `ServerId`, a different `ServerUri` and a
    new device id. Same account id and `SignInId`; the new `DeviceId` and `ServerUri`.
  - `SameUserSameAddressWithoutServerIdReusesAccount`: the existing account has `ServerId` null and the candidate has
    `"srv1"` at the same address. Reused, and `ServerId == "srv1"`.
  - `DifferentServerIdsAreDifferentAccounts`: same address and user, ids `a` and `b`. Two accounts, and the second
    is current.
  - `AnotherUserCreatesSecondAccountAndMakesItCurrent`.
  - `UnknownServerTypeIsSkippedAndKept`: the file holds a `plex` account with an extra `"futureField": 7` next to a
    jellyfin account. `Load()` shows one account. After `SetServerIdAsync` on the jellyfin one, the plex element
    and `futureField` are still there with the same values, in the same order.
  - `MalformedAccountElementDoesNotSinkTheFile`: one account has `"userId": 5`. The other loads, and a rewrite
    keeps the `5`.
  - `IdsThatAreNotGuidsMakeTheAccountUnusable`: an account `"id": "..\\..\\x"` is skipped.
    `AccountDirectory("..\\x")` throws `ArgumentException`.
  - `CorruptFileIsMovedAsideBeforeNextWrite`: write `"{not json"`. `Load()` is empty. After a commit,
    `profiles.json.corrupt` holds `"{not json"` and `profiles.json` holds the new account.
  - `LockedFileFailsTheUpdateWithoutWriting`: hold `profiles.json` open with `FileShare.None` (see
    `tests/Matinee.App.Tests/LockHolder.cs` for the pattern). `CommitSignInAsync` throws `IOException`. After the
    lock is released, the content is unchanged.
  - `ConcurrentUpdatesBothLand`: start `CommitSignInAsync` for user B and `SetServerIdAsync` for account A at the
    same time. Both changes are visible afterwards.
  - `CacheKeyIsSixteenHexAndDiffersByServer`: the same item on two server keys gives different `CacheKey`s, and
    `CacheKey` matches `^[0-9a-f]{16}$`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter "FullyQualifiedName~ProfileStoreTests"` and
  expect a compile failure.
- [ ] **Step 3: Implement** the records, file types and `ProfileStore` per the interfaces and rules above.
- [ ] **Step 4: Run** the same command and expect PASS.
- [ ] **Step 5: Commit** with `feat(core): profiles.json store with inline server accounts`.

---

### Task 3: GridStateStore split out of UiStateStore

**Files:**
- Create: `src/Matinee.Core/Settings/GridStateStore.cs`
- Modify: `src/Matinee.Core/Settings/UiState.cs`, `src/Matinee.Core/Settings/SettingsJsonContext.cs`,
  `src/Matinee.App/Features/Shell/ShellContext.cs`, `src/Matinee.App/Features/Library/LibraryViewModel.cs`,
  `src/Matinee.App/AppServices.cs`, plus tests that build a `ShellContext` (`tests/Matinee.App.Tests/ShellSupport.cs`
  and any others the compiler finds)
- Test: `tests/Matinee.Core.Tests/GridStateStoreTests.cs`, `tests/Matinee.Core.Tests/UiStateStoreTests.cs`

**Interfaces:**
- Produces: `public sealed class GridStateStore(string directory)` over `{directory}\grid-state.json`, with the shape
  `Dictionary<string, LibraryQueryFile>`. It has `QueryFor(string key) -> LibraryQuery`,
  `SaveQuery(string key, LibraryQuery query) -> Task` (never faults), `Flush(TimeSpan) -> bool`, and the
  `internal Action? BeforeQueryWrite` test hook. The pending/queued-write behaviour, `ToQuery` and `ToFile` move here
  unchanged from `UiStateStore`.
- `UiState` becomes `UiState(WindowPlacement? Window)`. `UiStateStore` keeps `Load()` and `SaveWindow(...)`. Its
  file record `UiStateFile` keeps its `Queries` member, read and written back untouched.
- `ShellContext`: the member `UiStateStore UiState` becomes `GridStateStore Grids`.
- For now, `AppServices` creates `new GridStateStore(env.DataDirectory)`. Task 6 moves it per account.

- [ ] **Step 1: Move** the query tests from `UiStateStoreTests` into `GridStateStoreTests`, retargeted at
  `GridStateStore`. Add `SavingTheWindowKeepsLegacyQueries` to `UiStateStoreTests`: `ui-state.json` holds
  `Queries` with one entry, and after `SaveWindow(...)` the file still has that entry with its values.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter "FullyQualifiedName~GridStateStoreTests|FullyQualifiedName~UiStateStoreTests"`
  and expect a compile failure.
- [ ] **Step 3: Implement** the split, and update `ShellContext`, `LibraryViewModel` and the test helpers.
- [ ] **Step 4: Run** `dotnet test Matinee.slnx` and expect PASS.
- [ ] **Step 5: Commit** with `refactor(core): grid sort and filter in their own store`.

---

### Task 4: Keyed secret store and server-scoped cache keys

**Files:**
- Modify: `src/Matinee.Core/Account/ISecretStore.cs`, `src/Matinee.App/Platform/Windows/DpapiSecretStore.cs`,
  `tests/Matinee.App.Tests/Support.cs` (`InMemorySecretStore`, `FailingSecretStore`),
  `src/Matinee.App/Images/ImageLoader.cs`, `src/Matinee.App/Playback/PreviewDiskCache.cs`,
  `src/Matinee.App/AppServices.cs`
- Test: `tests/Matinee.App.Tests/DpapiSecretStoreTests.cs`, `ImageLoaderTests.cs`, `PreviewDiskCacheTests.cs`

**Interfaces:**
- Adds to `ISecretStore`. The old parameterless members stay until Task 6 removes them:
  ```csharp
  string? ReadToken(string signInId);
  void WriteToken(string signInId, string token);
  void DeleteToken(string signInId);
  /// <summary>Copies the pre-profiles token (token.bin), if any, to signInId; the old copy stays. False when there's none.</summary>
  bool AdoptLegacyToken(string signInId);
  ```
- `DpapiSecretStore` stores under `{data}\secrets\{signInId}.bin`, and throws `ArgumentException` unless the id is
  32 hex characters. `AdoptLegacyToken` copies the bytes of `token.bin`; it doesn't decrypt them.
- `InMemorySecretStore(string? legacyToken = null)` exposes `IReadOnlyDictionary<string, string> Tokens` and
  `string? LegacyToken`. `FailingSecretStore(string? legacyToken = null)`: reads work, adopting works, and writes
  and deletes throw as today.
- `public sealed record ImageSource(IMediaServer Server, string CacheKey)` in `Matinee.App.Images`.
  `ImageLoader(Func<ImageSource?> source, DiskImageCache disk, DisplayTrackedCache<string, Bitmap> memory)`, with
  `static string KeyFor(string cacheKey, ImageRef image, int bucket) => $"{cacheKey}_{ItemId}_{Kind}_{Tag}_{bucket}"`.
  `TryAcquireCached` returns false when `source()` is null.
- `PreviewCacheKey(string ServerKey, string ItemId, string MediaSourceId, TimeSpan Duration, long? Bitrate)`: the
  `ServerKey` is the first field in the hashed string.
- Until Task 6, `AppServices` passes `ServerKeys.CacheKeyFor(null, account.ServerUri)` (Task 2) for the saved
  account.

- [ ] **Step 1: Write failing tests:**
  - `KeyedTokensDoNotOverwriteEachOther` (`WindowsFact`): two ids, two tokens, each reads back its own.
  - `RejectsSignInIdsThatAreNotGuids` (`WindowsFact`): `WriteToken("..\\x", "t")` throws `ArgumentException`.
  - `AdoptLegacyTokenCopiesAndKeepsTheOriginal` (`WindowsFact`): write a legacy token through the old
    `WriteToken(string)`. `AdoptLegacyToken(id)` is true, `ReadToken(id)` equals it, and `token.bin` still exists.
  - `AdoptLegacyTokenWithoutOneIsFalse`.
  - `ImageKeysDifferByServer`: two `ImageSource`s with the same `ImageRef` give different disk keys.
  - `PreviewFoldersDifferByServer`: the same item on two server keys gives different `FolderName`s.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter "FullyQualifiedName~DpapiSecretStoreTests|FullyQualifiedName~ImageLoaderTests|FullyQualifiedName~PreviewDiskCacheTests"`
  and expect a compile failure or FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test Matinee.slnx` and expect PASS.
- [ ] **Step 5: Commit** with `feat: tokens by sign-in id; server in cache keys`.

---

### Task 5: Legacy migration

**Files:**
- Create: `src/Matinee.Core/Account/LegacyMigration.cs`
- Modify: `src/Matinee.Core/Account/SavedAccount.cs` (keep `SavedAccount` and `DeviceIdentity`, made internal, as
  the legacy shapes)
- Test: `tests/Matinee.Core.Tests/LegacyMigrationTests.cs` (with a small in-test `ISecretStore` fake, because Core
  tests can't see App's)

**Interfaces:**
- Consumes: `ProfileStore.CreateMigrated` and `AccountDirectory` (Task 2), and `ISecretStore.AdoptLegacyToken`
  (Task 4).
- Produces: `public static class LegacyMigration { public static bool RunIfNeeded(string dataDirectory, ProfileStore profiles, ISecretStore secrets); }`.
  It returns true when it migrated, and never throws: `IOException`, `UnauthorizedAccessException` and
  `CryptographicException` return false, so the next start retries.

**Rules:**
- Runs only when `profiles.json` doesn't exist and `account.json` reads as a `SavedAccount`.
- New profile id, account id and sign-in id. The profile is named after `UserName`, or `"Me"` when blank. The
  account has `serverType` jellyfin and `serverId` null. Its `DeviceId` is `device.json`'s, or a new GUID when it's
  missing or blank.
- Steps, in order:
  1. `AdoptLegacyToken(signInId)`, with the result ignored.
  2. If it exists, `File.Copy` `track-memory.json` to `AccountDirectory(id)\track-memory.json`, overwriting.
  3. If `ui-state.json` has `Queries`, write them as `grid-state.json` in the account folder.
  4. `CreateMigrated(...)` last.

- [ ] **Step 1: Write failing tests:**
  - `MigratesAFullOldLayout`: from `account.json`, `device.json` `"dev-old"`, a legacy token, `track-memory.json`
    with one series, and `ui-state.json` with one query. Afterwards `Current` has the same server, user and
    `DeviceId == "dev-old"`, the fake holds the token under the new `SignInId`, the account folder has the track
    file, and `new GridStateStore(folder).QueryFor(key)` equals the saved query.
  - `MigrationLeavesOldFilesInPlace`: all five old files still exist, byte-for-byte unchanged.
  - `NoTokenStillMigratesTheAccount`.
  - `NoAccountFileMigratesNothing`: returns false, and there's no `profiles.json`.
  - `CorruptAccountFileMigratesNothing`.
  - `ExistingProfilesFileSkipsMigration`.
  - `FailureBeforeCommitRetriesCleanly`: the fake's `AdoptLegacyToken` throws `IOException` on the first run, which
    returns false with no `profiles.json`. The second run returns true.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter "FullyQualifiedName~LegacyMigrationTests"` and
  expect a compile failure.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the same command and expect PASS.
- [ ] **Step 5: Commit** with `feat(core): migrate the single-account files into profiles`.

---

### Task 6: Rewire AppServices around profiles

**Files:**
- Modify: `src/Matinee.App/AppServices.cs`, `src/Matinee.App/Navigation/SessionGuard.cs`,
  `src/Matinee.App/Features/Login/LoginViewModel.cs`, `src/Matinee.Core/Account/ISecretStore.cs`,
  `src/Matinee.App/Platform/Windows/DpapiSecretStore.cs` and `tests/Matinee.App.Tests/Support.cs` (remove the old
  parameterless members)
- Create: `src/Matinee.App/Features/Login/LoginDevice.cs`
- Delete: `src/Matinee.Core/Account/AccountStore.cs`, `tests/Matinee.Core.Tests/AccountStoreTests.cs`
- Test: `tests/Matinee.App.Tests/StartupTests.cs`, `LoginViewModelTests.cs`, `SessionGuardTests` (wherever the guard
  is tested now), `tests/Matinee.App.Tests/LoginDeviceTests.cs`

**Interfaces:**
- Consumes: everything from Tasks 1–5.
- `public sealed record SignedIn(ServerAccount Account, JellyfinSession Session, JellyfinServer Server, JellyfinClientInfo Client, TrackMemoryStore TrackMemory, GridStateStore Grids)`.
  `SignedIn`'s `Account` changes type, and so does the `AppServices.Account` property (`ServerAccount?`).
- `AppServices` loses `Accounts`, `Client` and `TrackMemory`, and gains `Profiles` (`ProfileStore`). `UiState` stays,
  window only.
  - `Start()`: run `LegacyMigration.RunIfNeeded` first, then `Profiles.Load().Current`, then
    `Secrets.ReadToken(account.SignInId)`.
  - `UseSession(ServerAccount, JellyfinSession)` builds the client info
    `new JellyfinClientInfo(MachineName, account.DeviceId, AppVersion)`, the server, and the per-account stores at
    `Profiles.AccountDirectory(account.Id)`.
- `public sealed class LoginDevice(ServerAccount? prefilled)` with `string DeviceIdFor(Uri server)`. It returns
  `prefilled.DeviceId` when `ServerAccount.AddressKey(server)` equals `ServerAccount.AddressKey(prefilled.ServerUri)`. Otherwise it returns one fresh GUID, made once per `LoginDevice` instance.
- `LoginViewModel(ServerProbe probe, Func<Uri, JellyfinAuthenticator> authenticatorFor, TimeProvider time, string? message, string? lastServer)`.
  It calls `authenticatorFor(_server.ServerUri)` once per attempt (password, or one Quick Connect session). The
  `SignedIn` event signature is unchanged.
- `CreateLogin`: `prefilled = Profiles.Load().Current?.Account`, `device = new LoginDevice(prefilled)`. The probe
  uses a client with `device.DeviceIdFor(prefilled?.ServerUri ?? any)`; an unauthenticated call, so any id is fine.
  `authenticatorFor = uri => new JellyfinAuthenticator(Api, ClientFor(device.DeviceIdFor(uri)))`. The prefill is
  `prefilled?.ServerUri`.
- Sign-in, as `SignedInAsync`: resolve
  `Profiles.ResolveSignIn(new SignInCandidate(ServerTypes.Jellyfin, server.ServerId, server.ServerName, server.ServerUri, session.UserId, session.UserName ?? "", device.DeviceIdFor(server.ServerUri)))`.
  Then `Secrets.WriteToken(plan.Account.SignInId, ...)` (failures swallowed as today), then
  `UseSession(plan.Account, ...)`, then `ShowShell`, then `await Profiles.CommitSignInAsync(plan)` (`IOException` and
  `UnauthorizedAccessException` swallowed as today). The `LoginDevice` used is the one `CreateLogin` made for this
  login screen.
- Sign-out: `LogoutAsync` with the signed-in `Client`, then `Secrets.DeleteToken(account.SignInId)`. The account
  stays in `profiles.json`.
- `SessionGuard(RootViewModel root, ISecretStore secrets, string signInId)`: deletes only that token.
- `ImageLoader` source:
  `() => _signedIn is { } s ? new ImageSource(s.Server, s.Account.CacheKey) : null`. Previews use
  `s.Account.CacheKey`. `CreatePlayer`, `CreateShell` and `CreatePreviews` take `TrackMemory`, `Grids` and the
  server from `_signedIn`.
- `ISecretStore` ends with only the keyed members and `AdoptLegacyToken`.

- [ ] **Step 1: Update existing StartupTests and write the new ones.** Existing tests that seed with `AccountStore`
  now seed old-style. A helper `SeedLegacyAccount(string dir, string serverUri, string serverName, string userId, string userName)`
  writes `account.json` with `File.WriteAllText` in the old shape, plus `InMemorySecretStore("tok-abc")` as the
  legacy token, so these tests also cover migration. Assertions on `secrets.Token` become `secrets.Tokens.Values.Single()`.
  New tests:
  - `SignedInStartFromNewLayoutShowsShell`: seed through `ProfileStore` and `Tokens`.
  - `SignOutKeepsTheAccountAndItsFolder`: after sign-out, `Profiles.Load().Current` still has the account, its token
    is gone, the login prefill is its address, and the account folder's `track-memory.json` is still there.
  - `MigratedAccountWithoutTokenPrefillsAndReusesOnSignIn`: legacy account with no token, and `device.json` set to
    `"dev-old"`. Login is shown with the address prefilled. Signing in to that address sends
    `DeviceId="dev-old"` (assert on the recorded request's `Authorization` header) and keeps the account id.
  - `SigningInAsAnotherUserCreatesASecondAccount`: sign out, sign in as `bob`. There are two accounts, `bob` is
    current, and alex's folder is untouched.
  - `ExpiryDeletesOnlyThatAccountsToken`: two accounts with tokens, and a 401 on the current one. Only its token is
    gone.
  - `RequestsCarryTheAccountsDeviceId`: a shell request's `Authorization` header has the account's `DeviceId`.
- [ ] **Step 2: Write `LoginDeviceTests`:**
  - `PrefilledAddressUsesItsDeviceId`.
  - `OtherAddressUsesOneFreshIdPerLoginScreen`: two calls give the same id, and a new instance gives a different one.
  - `NoPrefillUsesFreshId`.
  
  Also update `LoginViewModelTests` to the new constructor (`uri => new JellyfinAuthenticator(client, Client)`).
- [ ] **Step 3: Run** `dotnet test tests/Matinee.App.Tests --filter "FullyQualifiedName~StartupTests|FullyQualifiedName~LoginDeviceTests|FullyQualifiedName~LoginViewModelTests"`
  and expect a compile failure.
- [ ] **Step 4: Implement**, then delete `AccountStore` and its tests.
- [ ] **Step 5: Run** `dotnet test Matinee.slnx` and expect PASS, including
  `StartupDefersNetworkUntilAfterTheFirstRenderPass`.
- [ ] **Step 6: Commit** with `feat(app): sign-in, sign-out and stores per server account`.

---

### Task 7: Fill a missing server id in the background

**Files:**
- Modify: `src/Matinee.App/AppServices.cs`, `src/Matinee.App/App.axaml.cs`
- Test: `tests/Matinee.App.Tests/StartupTests.cs`

**Interfaces:**
- Consumes: `ServerProbe.GetServerIdAsync` (Task 1), `ProfileStore.SetServerIdAsync` (Task 2).
- Produces: `public Task FillServerIdAsync()` on `AppServices`. When the signed-in account's `ServerId` is null, it
  probes that account's `ServerUri` with the account's client info. If the same `SignedIn` is still current
  afterwards (a reference check), it saves the id and replaces `_signedIn` with
  `Account = account with { ServerId = id }`. Every failure is logged via `Log.Write("profiles", e)` and swallowed.
  It's a no-op when signed out or when the id is already known. `App.axaml.cs` calls it, fire-and-forget
  (`.Forget()`), right after `services.StartUpdates()`.

- [ ] **Step 1: Write failing tests:**
  - `FillServerIdSavesItAndSwitchesTheCacheKey`: a migrated account, and a stub answering `{"Id":"srv1", ...}`.
    After `FillServerIdAsync`, `Profiles.Load().Current.Account.ServerId == "srv1"` and
    `services.Account.CacheKey` has changed.
  - `FillServerIdIsANoOpWhenKnown`: no request is made.
  - `FillServerIdFailureIsLoggedAndHarmless`: the stub returns 500. `ServerId` stays null, the app is still on the
    shell, and the log has an entry.
  - `FillServerIdAfterSignOutWritesNothing`: sign out while the request is pending (a stub gate). `profiles.json` is
    unchanged.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter "FullyQualifiedName~StartupTests"` and expect
  FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test Matinee.slnx` and expect PASS.
- [ ] **Step 5: Commit** with `feat(app): learn a migrated account's server id in the background`.

---

### Task 8: Manual check on a real install

- [ ] **Step 1:** Copy the current `%LOCALAPPDATA%\Matinee` to a scratch folder. Run the new build with
  `MATINEE_DATA_DIR` pointing at the copy.
- [ ] **Step 2:** Check that it opens signed in, Home loads, a series keeps its audio/subtitle choice, and a library
  keeps its sort. `profiles.json` gets a `serverId` within a few seconds of startup.
- [ ] **Step 3:** Close it and run the previous release against the same copy. Check that it still opens signed in
  (downgrade). Do this before signing out: sign-out revokes the token that `token.bin` also holds.
- [ ] **Step 4:** Back on the new build, sign out, then sign back in, and check that the same account and folder are
  reused.
