# Signing in to Several Servers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Sign in to several servers in one profile, switch between them from a rail button, add one without signing
out, and confirm every sign-out.

**Architecture:** One session at a time, as today. `ProfileStore` learns recency; `RootViewModel` learns a
confirmation overlay and a login that can sit over a kept shell; `AppServices` gains an `IAccounts` service (list,
switch, add, sign out) behind one gate, which the shell's rail and Settings use.

**Tech Stack:** C# / .NET 10, Avalonia 12, CommunityToolkit.Mvvm, System.Text.Json source generation, xunit.v3
(Avalonia.Headless for App tests).

**Spec:** `docs/superpowers/specs/2026-12-19-multi-server-signin-design.md`

## Global Constraints

- `Matinee.Core` must not reference `Matinee.Jellyfin`.
- Startup must not touch the network before the first frame (`StartupDefersNetworkUntilAfterTheFirstRenderPass` must
  keep passing). Listing signed-in accounts reads local token files only.
- The only addition to `profiles.json` is `lastUsed` per account (ISO 8601 round-trip string, `"O"` format). `version`
  stays `1`; unknown fields and unusable elements still survive a rewrite.
- One session runs at a time; a switch goes through the same `UseSession` + `Root.ShowShell()` path as start-up.
- A session that has ended can't affect the next: its `SessionGuard` is retired before the next session starts.
- Exact copy:
  - Dialog title `Sign out of {ServerName}?`, message `You'll need your password to sign in as {UserName} again.`,
    buttons `Cancel` and `Sign out`.
  - Flyout item `Add a server…` (with the ellipsis character); Settings button `Add a server`; login button `Cancel`.
  - Server button tooltip `{ServerName} — {UserName}` (em dash).
  - Session expiry keeps `SessionGuard.ExpiredMessage`.
- A one-account user sees the same first screen as today; the only new things are the server button and the dialog.
- Never edit `global.json`. Run dotnet from a folder whose `global.json` pins the installed SDK.

## Review Focus

1. **Late work from a session that was switched away from** (a 401, a page load finishing): nothing reaches the new
   session. Task 4, `ALate401FromTheOldSessionDoesNothingAfterASwitch`.
2. **A double click on a flyout row, or a 401 during a sign-out:** requests are serialised by the gate; the second
   switch to the same account is a no-op. Task 4, `TwoSwitchesAtOnceRunOneAfterTheOther`.
3. **A token file that can't be read right now** (locked; `DpapiSecretStore.ReadToken` throws `IOException`): the
   account counts as not signed in for the list and the start-up fallback; nothing crashes. Task 4,
   `AnUnreadableTokenCountsAsSignedOut`.
4. **Signing out of the current account when the only other one has lost its token:** login shows, prefilled with
   the account signed out of. Task 4, `SigningOutOfTheCurrentWithNoOtherTokenShowsLogin`.
5. **Signing out of another account whose server doesn't answer:** the local token is gone after the 3 s revoke
   timeout, and the current session is untouched. Task 4, `SigningOutOfAnotherAccountOfflineStillSignsItOut`.

---

### Task 1: Account recency in `ProfileStore`

**Files:**
- Modify: `src/Matinee.Core/Account/ProfilesFile.cs`, `src/Matinee.Core/Account/ProfileStore.cs`
- Test: `tests/Matinee.Core.Tests/ProfileStoreTests.cs`

**Interfaces:**
- Produces:
  - `AccountFile.LastUsed` (`string?`, JSON `lastUsed`).
  - `Profile` gains a last parameter `IReadOnlyDictionary<string, DateTimeOffset>? LastUsed = null` (account id →
    time; only accounts with a parseable `lastUsed`).
  - `Profile.ByRecency()` → `IReadOnlyList<ServerAccount>`: accounts with a `LastUsed`, newest first; then the
    `LastAccountId` account if it has none; then the rest in file order.
  - `ProfileSnapshot.CurrentProfile` becomes `public`.
  - `ProfileStore.CommitSignInAsync(SignInPlan plan, DateTimeOffset usedAt, CancellationToken ct)`: as today, and
    sets the account's `lastUsed`. (The existing two-argument overload is removed; update callers.)
  - `ProfileStore.MarkUsedAsync(string accountId, DateTimeOffset usedAt, CancellationToken ct)`: in one write, sets
    that account's `lastUsed`, its profile's `lastAccountId` and the file's `lastProfileId`. No write when no usable
    account has that id.

- [ ] **Step 1: Write the failing tests** in `ProfileStoreTests`:
  - `ByRecencyPutsNewestFirstThenLastAccountThenFileOrder`: three accounts A, B, C committed in that order; `B` marked
    used at T+2, `C` at T+1, `lastAccountId` = A with no `lastUsed` → `[B, C, A]`. With no `lastUsed` anywhere and
    `lastAccountId` = C → `[C, A, B]`.
  - `MarkUsedWritesLastUsedAndLastAccountInOneWrite`: after `MarkUsedAsync(A.Id, t)`, the raw file has
    `"lastUsed":"<t.ToString("O")>"` on A, `lastAccountId` = A, `lastProfileId` = A's profile; `Load().Current` is A.
  - `MarkUsedOfAnUnknownAccountWritesNothing`: file bytes unchanged.
  - `CommitSignInStampsLastUsed`.
  - `AnUnparseableLastUsedIsIgnoredAndKept`: `"lastUsed":"yesterday"` → that account sorts as if it had none, and the
    value survives a `MarkUsedAsync` on another account byte-for-byte.
- [ ] **Step 2: Run and see them fail:** `dotnet test tests/Matinee.Core.Tests --filter ProfileStoreTests`.
- [ ] **Step 3: Implement.** Parse `lastUsed` with `DateTimeOffset.TryParseExact(..., "O", CultureInfo.InvariantCulture,
  DateTimeStyles.RoundtripKind, ...)`; write with `ToString("O", CultureInfo.InvariantCulture)`. `MarkUsedAsync` goes
  through `UpdateAsync`. Update `AppServices.SignedInAsync` and test callers to pass `Time.GetUtcNow()`.
- [ ] **Step 4: Run** Core and App tests; all pass.
- [ ] **Step 5: Commit** `feat(core): remember when each account was last used`.

### Task 2: The confirmation dialog

**Files:**
- Create: `src/Matinee.App/Navigation/ConfirmDialogViewModel.cs`, `src/Matinee.App/Navigation/ConfirmDialog.axaml(.cs)`
- Modify: `src/Matinee.App/Navigation/RootViewModel.cs`, `src/Matinee.App/MainWindow.axaml`
- Test: `tests/Matinee.App.Tests/ConfirmDialogTests.cs`

**Interfaces:**
- Produces:
  - `ConfirmDialogViewModel(string title, string message, string confirmLabel)` with `Title`, `Message`,
    `ConfirmLabel`, `ConfirmCommand`, `CancelCommand`, and `Task<bool> Answer`.
  - `RootViewModel.Dialog` (`ConfirmDialogViewModel?`, observable).
  - `RootViewModel.ConfirmAsync(string title, string message, string confirmLabel)` → `Task<bool>`: shows the dialog,
    answers when a button is pressed. A second call while one is open returns `false` at once. Every root screen
    change (`Show`) and opening the player close an open dialog with `false`.

- [ ] **Step 1: Write the failing tests:**
  - `ConfirmAnswersTrueOnConfirmAndFalseOnCancel` (view model).
  - `ASecondConfirmWhileOneIsOpenAnswersFalse`.
  - `ShowingLoginClosesAnOpenDialogWithFalse`.
  - Headless view tests over `MainWindow`: `EscapeCancelsTheDialog`, `ClickingTheBackdropCancels`,
    `FocusStartsOnCancel` (the focused element after open is the Cancel button), `EnterOnOpenDoesNotConfirm`.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.** The overlay is the window's top layer in `MainWindow.axaml`: a dimmed full-window
  backdrop (theme's existing scrim/overlay brush, or a new one in the theme) and a centred card using the existing
  `settingsCard`-style look; buttons right-aligned, Cancel then the accent confirm button. It covers the title bar
  area except the caption buttons, and blocks input to what's under it.
- [ ] **Step 4: Run** App tests; all pass.
- [ ] **Step 5: Commit** `feat(app): an in-window confirmation dialog`.

### Task 3: Login with Cancel over a kept shell

**Files:**
- Create: `src/Matinee.App/Features/Login/LoginRequest.cs`
- Modify: `src/Matinee.App/Navigation/RootViewModel.cs`, `src/Matinee.App/Features/Login/LoginViewModel.cs`,
  `LoginView.axaml`, `LoginDevice.cs`, `src/Matinee.App/AppServices.cs` (`CreateLogin` only)
- Test: `tests/Matinee.App.Tests/RootViewModelTests.cs`, `LoginViewModelTests.cs`, `LoginDeviceTests.cs`

**Interfaces:**
- Produces:
  - `LoginRequest(string? Message, ServerAccount? Prefill, Action? Cancel = null)`. `Prefill` null = empty form.
    `Cancel` null = no Cancel button.
  - `RootViewModel` takes `Func<LoginRequest, ObservableObject> createLogin` (was `Func<string?, …>`);
    `ShowLogin(LoginRequest request)` replaces `ShowLogin(string?)`.
  - `RootViewModel.ShowLoginOverShell(LoginRequest request)`: shows login but keeps the current shell (not closed) in
    a held slot. `RestoreShell()`: puts the held shell back as `Current` (same instance, `Screen = Shell`) and drops
    the login. Any other `Show…` closes the held shell. `ShowLoginOverShell` when `Current` isn't the shell behaves
    like `ShowLogin`.
  - `LoginViewModel` takes a `LoginRequest` in place of `message` and `lastServer`: `ServerAddress` =
    `Prefill?.ServerUri.ToString() ?? ""`; `CanCancel`; `CancelCommand` invokes `Cancel`.
  - `LoginDevice(ServerAccount? prefilled, IReadOnlyList<ServerAccount> known)`: an account in `known` (or
    `prefilled`) with the same address key and user name (OrdinalIgnoreCase) gives its device id; else the screen's
    fresh id. Quick Connect (null user) still gets the fresh id.
  - `SessionGuard` call sites use `ShowLogin(new LoginRequest(ExpiredMessage, …))` — Task 4 rewires expiry; here keep
    its behaviour (prefill = the current profile's current account, no Cancel).

- [ ] **Step 1: Write the failing tests:**
  - `RootViewModelTests.RestoreShellBringsBackTheSameShellWithItsPage`: a fake `IClosable` shell; after
    `ShowLoginOverShell` then `RestoreShell`, `Current` is the same instance, `Close()` was never called.
  - `RootViewModelTests.ShowShellAfterLoginOverShellClosesTheHeldShell`.
  - `LoginViewModelTests.CancelShowsOnlyWithACancelAction` and `CancelRunsIt`.
  - `LoginViewModelTests.NoPrefillMeansAnEmptyAddress`.
  - `LoginDeviceTests.AKnownAccountsUserGetsItsDeviceIdWithoutPrefill` and
    `AnotherUserOnAKnownServerGetsTheFreshId`.
  - Existing tests are updated to the new constructors; their assertions stay.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.** `CreateLogin(LoginRequest)` builds `LoginDevice(request.Prefill,
  Profiles.Load().CurrentProfile?.Accounts ?? [])`. The Cancel button sits under the existing buttons on every login
  step (bare style, like "Change server"), visible when `CanCancel`.
- [ ] **Step 4: Run** App tests; all pass.
- [ ] **Step 5: Commit** `feat(app): login can be cancelled back to the shell`.

### Task 4: Accounts: list, switch, add, sign out, expiry, start-up

**Files:**
- Create: `src/Matinee.App/Features/Shell/IAccounts.cs`
- Modify: `src/Matinee.App/AppServices.cs`, `src/Matinee.App/Navigation/SessionGuard.cs`,
  `src/Matinee.App/Features/Shell/ShellContext.cs` (replace `AccountInfo? Account` and `Func<Task>? SignOutAsync` with
  `IAccounts? Accounts`), callers of those two members
- Test: `tests/Matinee.App.Tests/AccountsTests.cs` (new, same harness as `StartupTests`), `StartupTests.cs`,
  `SessionGuardTests.cs`

**Interfaces:**
- Consumes: Task 1 (`ByRecency`, `MarkUsedAsync`, `CommitSignInAsync(plan, usedAt, ct)`), Task 3 (`LoginRequest`,
  `ShowLoginOverShell`, `RestoreShell`).
- Produces (in `IAccounts.cs`):
  ```csharp
  public sealed record AccountEntry(string Id, string ServerName, string UserName, string ServerAddress, bool IsCurrent);

  public interface IAccounts : INotifyPropertyChanged
  {
      IReadOnlyList<AccountEntry> SignedIn { get; }   // in the order added (file order); raises PropertyChanged
      AccountEntry? Current { get; }
      bool IsBusy { get; }                             // a switch, add or sign-out is running
      string? SigningOutId { get; }                    // the row that shows busy
      Task SwitchToAsync(string accountId);            // no-op for the current one
      void AddServer();                                // login over the kept shell, empty, with Cancel
      Task SignOutAsync(string accountId);             // no confirmation here; callers confirm
      Task<bool> ConfirmAsync(string title, string message, string confirmLabel); // Root.ConfirmAsync
  }
  ```
  `AppServices.Accounts` is the one instance; `AppServices.SignOutAsync()` (no argument) stays as a thin wrapper
  for the current account so existing tests keep compiling.
- `SessionGuard(Action onExpired, ISecretStore secrets, string signInId)`: on the first 401 deletes the token, as
  today, then calls `onExpired` (instead of `root.ShowLogin`).

Behaviour:
- **Signed in** = `Profiles.Load().CurrentProfile` accounts, in file order, whose `Secrets.ReadToken` returns a token
  (the fallbacks below pick from them by `ByRecency()`);
  a read that throws `IOException`, `UnauthorizedAccessException` or `CryptographicException` counts as no token and
  is logged (`"profiles"`). An in-memory-only current account (not in the file) is listed as the current row only.
- **The gate:** a `SemaphoreSlim(1,1)` in `AppServices` around switch, add's sign-in commit, sign-out and expiry.
  `IsBusy` is true while it's held.
- **Switch:** under the gate, if the target is still signed in: flush the old account's grids
  (`Grids.Flush(2 s)`), `UseSession(target, session from its token)`, `Root.ShowShell()`, then
  `MarkUsedAsync` (IO failures logged, not thrown). If its token is gone, run expiry for it.
- **Add:** `Root.ShowLoginOverShell(new LoginRequest(null, null, Cancel: Root.RestoreShell))`. Its sign-in goes
  through the existing `SignedInAsync` (which now flushes the old grids and closes the held shell via `ShowShell`).
- **Sign-out (id):** under the gate, `SigningOutId = id`. Revoke with a client for that account's device id and a
  session from its stored token (3 s, best effort; a missing token skips the revoke), delete the token (IO errors
  swallowed, as today). If it was the current account: retire the guard, flush its grids, then switch to the first
  remaining signed-in account; with none, `Root.ShowLogin(new LoginRequest(null, thatAccount))`. Raise
  `PropertyChanged(SignedIn)`.
- **Expiry (current):** under the gate, the guard has deleted the token; retire it; show
  `Root.ShowLogin(new LoginRequest(ExpiredMessage, expiredAccount, Cancel))` where `Cancel` is null when no other
  account is signed in, else switches to the first of them.
- **Start-up:** the current profile's `LastAccountId` account if its token reads; else the first `ByRecency()`
  account with a token; else login prefilled with `Current?.Account`. No network.

- [ ] **Step 1: Write the failing tests** in `AccountsTests` (two accounts seeded on two servers with tokens, as
  `StartupTests.SeedAccountAsync` does, plus a second server address):
  - `SignedInListsAccountsWithTokensInTheOrderAdded` (a switch doesn't reorder it).
  - `SwitchingOpensTheOtherAccountAndIsRememberedForNextStart` (new `AppServices` over the same folder opens on it).
  - `SwitchingFlushesTheOldAccountsQueuedGridChoice` (use `GridStateStore.BeforeQueryWrite` to hold the write, then
    assert the file after the switch).
  - `ALate401FromTheOldSessionDoesNothingAfterASwitch`.
  - `TwoSwitchesAtOnceRunOneAfterTheOther` (start both without awaiting; one `ShowShell` per distinct target).
  - `AddServerCancelRestoresTheSameShell`.
  - `AddServerSignInAddsAndSwitches`; `AddServerWithAnExistingAccountUpdatesItAndKeepsItsDeviceId`.
  - `SigningOutOfAnotherAccountKeepsTheCurrentSession`.
  - `SigningOutOfAnotherAccountOfflineStillSignsItOut` (handler never answers; fake time not needed, the 3 s timeout
    is real — keep it one test).
  - `SigningOutOfTheCurrentSwitchesToTheMostRecentOther`.
  - `SigningOutOfTheCurrentWithNoOtherTokenShowsLogin` (prefilled with the signed-out account, no Cancel).
  - `ExpiryWithAnotherAccountOffersCancelThatSwitches`; `ExpiryWithNoOtherAccountHasNoCancel`.
  - `StartupFallsBackToTheMostRecentAccountWithAToken`.
  - `AnUnreadableTokenCountsAsSignedOut` (a secret store whose `ReadToken` throws `IOException` for one id).
  - Existing `StartupTests` and `SessionGuardTests` updated to the new signatures; their assertions stay.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.** `IAccounts` is implemented by a small class inside `AppServices.cs` (or beside it)
  that calls back into `AppServices`; keep `UseSession` the one place a session starts.
- [ ] **Step 4: Run** all App tests, including `StartupDefersNetworkUntilAfterTheFirstRenderPass`; all pass.
- [ ] **Step 5: Commit** `feat(app): switch, add and sign out of server accounts`.

### Task 5: The server button and its flyout

**Files:**
- Create: `src/Matinee.App/Features/Shell/ServerInitials.cs`, `src/Matinee.App/Features/Shell/AccountSwitcherViewModel.cs`
- Modify: `src/Matinee.App/Features/Shell/ShellViewModel.cs`, `ShellView.axaml`
- Test: `tests/Matinee.App.Tests/ServerInitialsTests.cs`, `AccountSwitcherTests.cs`, `ViewSmokeTests.cs`

**Interfaces:**
- Consumes: `IAccounts` (Task 4) from `ShellContext.Accounts`.
- Produces:
  - `ServerInitials.For(string serverName)` → `string`: first letters of the first two words (letters or digits),
    upper-case; one word → its first two letters (first letter upper, second as written upper-cased too); empty or
    no letters → `"?"`.
  - `AccountSwitcherViewModel(IAccounts accounts)`: `Initials`, `ToolTip` (`{ServerName} — {UserName}`), `Rows`
    (one per `SignedIn` entry, `IsCurrent`), `PickCommand(AccountEntry)` (switch; current → nothing),
    `AddServerCommand`, all disabled while `IsBusy`. Updates when `IAccounts` raises `PropertyChanged`.
  - `ShellViewModel.Switcher` (`AccountSwitcherViewModel?`, null when `Accounts` is null, so existing tests need no
    change).

- [ ] **Step 1: Write the failing tests:**
  - `ServerInitialsTests`: `"Home Jellyfin"` → `"HJ"`; `"jellyfin"` → `"JE"`; `"Anna's server"` → `"AS"`;
    `"  "` → `"?"`; `"4K Media Box"` → `"4M"`.
  - `AccountSwitcherTests` over a fake `IAccounts`: rows match `SignedIn`, in its order, with the current checked; picking another
    row calls `SwitchToAsync` with its id; picking the current one doesn't; commands disabled while busy; the list
    updates when the fake raises `PropertyChanged`.
  - `ViewSmokeTests`: the shell renders with a switcher; the flyout shows rows and `Add a server…`.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.** In `ShellView.axaml` the button is `DockPanel.Dock="Top"` above the rail items (below the
  Linux back button), 48×48 hit area like the rail buttons, a 36 px circle with the initials; its `Flyout` lists rows
  (server name, user name muted, a check glyph on the current), a separator, then `Add a server…`.
- [ ] **Step 4: Run** App tests; all pass.
- [ ] **Step 5: Commit** `feat(app): a server switcher on the rail`.

### Task 6: Settings lists every account and confirms sign-out

**Files:**
- Modify: `src/Matinee.App/Features/Settings/SettingsViewModel.cs`, `SettingsView.axaml`
- Test: `tests/Matinee.App.Tests/SettingsViewModelTests.cs`, `ViewSmokeTests.cs`

**Interfaces:**
- Consumes: `IAccounts` (Task 4).
- Produces: `SettingsViewModel.Accounts` (rows: `ServerName`, `UserName` as `Signed in as {0}`, `ServerAddress`,
  `IsBusy` for the signing-out row, `SignOutCommand`); `AddServerCommand`. The old `ServerName` / `UserName` /
  `ServerAddress` / `SignOutCommand` members go.

- [ ] **Step 1: Write the failing tests** over a fake `IAccounts`:
  - `SignOutAsksFirstWithTheServerAndUserName`: `ConfirmAsync` receives exactly `Sign out of Home Jellyfin?`,
    `You'll need your password to sign in as mate again.`, `Sign out`.
  - `CancelledSignOutDoesNothing`; `ConfirmedSignOutSignsOutThatAccount`.
  - `TheListFollowsTheAccounts` (fake raises `PropertyChanged` after removing a row).
  - `TheCurrentAccountIsFirst`.
  - `ButtonsAreDisabledWhileBusy`; `AddServerOpensLogin`.
- [ ] **Step 2: Run and see them fail.**
- [ ] **Step 3: Implement.** The Account card shows each row (current first, then the rest in `SignedIn` order) with its own
  `Sign out` button, then `Add a server`.
- [ ] **Step 4: Run** all tests (`dotnet test Matinee.slnx`); all pass except the known
  `PublishOutputCarriesPinnedLibmpv` environment failure.
- [ ] **Step 5: Commit** `feat(app): sign out of any account, after confirming`.

### Task 7: Manual check

Run the built app against a copy of the data folder (`MATINEE_DATA_DIR`) and a second Jellyfin server or user:
- Add a server, cancel: same page as before. Add it for real: switches; the flyout lists both.
- Switch back and forth; restart: opens on the last used.
- Sign out of the other account from Settings: dialog text, Esc and Cancel do nothing, Sign out removes the row.
- Sign out of the current one: lands on the remaining account; sign out of the last: login, prefilled.
