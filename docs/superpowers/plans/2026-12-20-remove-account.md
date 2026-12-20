# Removing a server account for good Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Settings → Accounts lists the current profile's signed-out accounts with Sign in and Remove, and Remove
forgets the account for good (profile entry, token, folder).

**Architecture:** `ProfileStore` gains a removal of one account from one profile. `AppServices` lists the profile's
signed-out accounts next to the signed-in ones, and removes one under the same gate and busy state as sign-out.
`IAccounts` exposes both to Settings, which shows a second group of rows.

**Tech Stack:** .NET 10 / C#, Avalonia 12 (headless xUnit), CommunityToolkit.Mvvm.

**Spec:** `docs/superpowers/specs/2026-12-20-remove-account-design.md`

## Global Constraints
- Copy, verbatim: row line "Not signed in as {user}"; buttons "Sign in", "Remove"; busy text "Removing…"; confirmation
  title "Remove {server}?", message "Matinee forgets this account and your choices for it (track picks, library sort and
  filter). Signing in again starts fresh.", button "Remove"; failure notice "Couldn't remove the account. Try again."
- A signed-in account (the current one, or any with a readable token) is never removed: the service refuses.
- Order: signed-in accounts first (as today: the current one first in Settings), then signed-out ones in file order.
- Removal only touches the current profile's own entry for the account; other profiles are never changed.
- The image and preview caches are not touched.
- Builds and tests run with `-c Release` (the owner's dev build may lock Debug).
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; no `*-deferred.md` notes.

## Review Focus
- **An account whose token file exists but can't be read** (it lists as signed out, per
  `AnUnreadableTokenCountsAsSignedOut`): Remove still deletes the token file when it can, and logs when it can't. Test
  in Task 2.
- **`profiles.json` can't be written during a remove:** the account stays listed, its folder stays, and the notice
  shows. Test in Task 2.
- **Remove while another change is running** (a switch, a sign-out): it waits its turn under the gate, and the rows'
  buttons are disabled meanwhile. Test in Task 3 (buttons) and Task 2 (gate, via the existing busy flag).
- **Sign in from a signed-out row, then Cancel:** the same shell comes back. Signing in instead keeps the account's id
  and folder. Test in Task 2.
- **The last account of the profile removed while others are signed in elsewhere:** only this profile's entry goes.
  Test in Task 1.

---

## File map
- Core: `src/Matinee.Core/Account/ProfileStore.cs`; test `tests/Matinee.Core.Tests/ProfileStoreTests.cs`.
- App: `src/Matinee.App/AppServices.cs` (`ListNotSignedIn`, `RemoveAccountAsync`, `SignInAgain`, `AppAccounts`),
  `Features/Shell/IAccounts.cs`, `Features/Settings/SettingsViewModel.cs`, `Features/Settings/SettingsView.axaml`;
  tests `tests/Matinee.App.Tests/AccountsTests.cs`, `SettingsViewModelTests.cs`, `Support.cs` (`FakeAccounts`).

---

### Task 1: Remove one account from a profile

**Files:** Modify `src/Matinee.Core/Account/ProfileStore.cs`; test `tests/Matinee.Core.Tests/ProfileStoreTests.cs`.

**Interfaces:**
- Produces: `ProfileStore.RemoveAccountAsync(string profileId, string accountId, CancellationToken ct) ->
  Task<ServerAccount?>`: removes the account's element from that profile and returns it; null (and nothing written)
  when the profile or the account in it isn't there. Clears the profile's `lastAccountId` when it named this account.
  Throws `IOException`/`UnauthorizedAccessException` when the file can't be read or written (as other writes do).

- [ ] **Step 1: Failing tests:**
  - `RemovingAnAccountTakesItOutOfItsProfileOnly`: two profiles, each with an account on the same server; remove A's;
    A has no accounts, B still has its own; the returned account is A's.
  - `RemovingTheLastUsedAccountClearsTheProfilesLastAccount`: remove the profile's last account;
    `Profile.LastAccountId` is null; the other account stays.
  - `RemovingAnUnknownAccountWritesNothing`: file bytes unchanged, returns null (unknown account and unknown profile).
  - `RemovingAnAccountKeepsUnknownMembers`: an account element and a profile with an extra JSON member from a newer
    build; after removing a sibling account, both extra members are still there.
- [ ] **Step 2: Run, see them fail** (`dotnet test tests/Matinee.Core.Tests -c Release --filter FullyQualifiedName~ProfileStoreTests`).
- [ ] **Step 3: Implement** following `MarkUsedAsync`'s element handling (find by usable id, remove the element,
  re-serialize the profile, leave everything else as read).
- [ ] **Step 4: Run, see them pass**, then the whole Core project.
- [ ] **Step 5: Commit** `feat(accounts): remove one account from a profile`.

### Task 2: List signed-out accounts, sign in to one, remove one

**Files:** Modify `src/Matinee.App/AppServices.cs`, `Features/Shell/IAccounts.cs`, `tests/Matinee.App.Tests/Support.cs`;
test `tests/Matinee.App.Tests/AccountsTests.cs`.

**Interfaces:**
- Consumes: `ProfileStore.RemoveAccountAsync` (Task 1).
- Produces on `IAccounts`:
  - `IReadOnlyList<AccountEntry> NotSignedIn { get; }`: the current profile's accounts that aren't current and have no
    readable token, in file order (`IsCurrent` false). Refreshed with `SignedIn`; raises PropertyChanged.
  - `string? RemovingId { get; }`: the account being removed (its row shows busy); null otherwise.
  - `void SignIn(string accountId)`: login over the shell, prefilled with that account, Cancel back to the shell (as
    `AddServer`); nothing for an unknown id.
  - `Task RemoveAsync(string accountId)`: removes it for good, no confirmation (callers confirm).
- `FakeAccounts` gains settable `NotSignedIn` (with `Set`-style raising), `RemovingId`, and records `SignedInTo` and
  `Removed` lists.

- [ ] **Step 1: Failing tests** (`[AvaloniaFact]`, existing `AccountsTests` helpers):
  - `NotSignedInListsTheProfilesAccountsWithoutATokenInFileOrder`.
  - `SigningOutMovesTheAccountToNotSignedIn`.
  - `RemovingASignedOutAccountForgetsItAndDeletesItsFolder`: account gone from `profiles.json`, folder gone, not in
    either list.
  - `RemovingDeletesALeftoverTokenFile`: an unreadable (locked) token lists it as signed out; once unlocked before the
    remove, the token file is deleted.
  - `RemovingWhenProfilesJsonCantBeWrittenShowsTheNoticeAndKeepsEverything`.
  - `TheCurrentOrASignedInAccountIsNeverRemoved`: both refused, nothing written.
  - `SignInToASignedOutAccountPrefillsLoginOverTheShell`: `Root` shows login with that account's address; Cancel
    restores the same shell.
  - `SigningInAgainKeepsTheAccountsIdAndFolder`: sign in through that login; same account id; its grid-state file is
    still there.
  - `RemovingShowsTheRowBusyAndTheListBusy`: during the remove `RemovingId` is the account and `IsBusy` is true; both
    clear after.
- [ ] **Step 2: Run, see them fail.**
- [ ] **Step 3: Implement.** `ListNotSignedIn()` beside `ListSignedIn()`; `RemoveAccountAsync(accountId)` under
  `GatedAsync`: refuse when current or `ReadTokenOf(account)` is non-null; delete the token (log IO errors), call
  `Profiles.RemoveAccountAsync` (IO error → log, notice, return), then delete the folder (log IO errors).
  `SignInAgain(accountId)` → `Root.ShowLoginOverShell(new LoginRequest(null, account, Root.RestoreShell))`.
  `AppAccounts` gets `SetRemoving` like `SetSigningOut`, and `Refresh` fills both lists.
- [ ] **Step 4: Run, see them pass**, then the whole App project.
- [ ] **Step 5: Commit** `feat(accounts): list signed-out accounts, sign back in or remove one for good`.

### Task 3: Settings → Accounts shows signed-out rows

**Files:** Modify `Features/Settings/SettingsViewModel.cs`, `SettingsView.axaml`; test `SettingsViewModelTests.cs`.

**Interfaces:**
- Consumes: `IAccounts.NotSignedIn`, `RemovingId`, `SignIn`, `RemoveAsync` (Task 2).
- Produces: `SettingsViewModel.NotSignedInAccounts` (`IReadOnlyList<SignedOutAccountRowViewModel>`), rebuilt when
  `NotSignedIn` changes; `SignedOutAccountRowViewModel` with `ServerName`, `UserName` ("Not signed in as {user}"),
  `ServerAddress`, `IsBusy` (`RemovingId == Id`), `SignInCommand`, `RemoveCommand` (both disabled while
  `IAccounts.IsBusy`).

- [ ] **Step 1: Failing tests:**
  - `SignedOutAccountsShowAfterTheSignedInOnes`: rows, labels as in Global Constraints.
  - `RemoveAsksFirstAndRemovesOnYes` and `RemoveDoesNothingOnNo`: the exact title, message and button.
  - `SignInOpensLoginForThatAccount`: `FakeAccounts.SignedInTo` has the id.
  - `ARemovingRowShowsRemovingAndEveryButtonWaits`: busy row shows "Removing…" instead of its buttons; other rows'
    commands can't execute.
  - Headless view test: a signed-out row shows "Sign in" and "Remove" and no "Sign out"; a signed-in row the reverse.
- [ ] **Step 2: Run, see them fail.**
- [ ] **Step 3: Implement.** A second `ItemsControl` under the signed-in one in the Accounts card (same row layout,
  two buttons on the right, `Tag="RemovingIndicator"` on the busy text), then "Add a server".
- [ ] **Step 4: Run, see them pass**, then `dotnet test Matinee.slnx -c Release`.
- [ ] **Step 5: Commit** `feat(settings): signed-out accounts with Sign in and Remove`.

### Task 4: Verify and hand over

- [ ] **Step 1:** `dotnet test Matinee.slnx -c Release`. Expected: every project passes.
- [ ] **Step 2:** List the owner's manual checks in chat (with `build/dev/run-dev.ps1 -Copy`): sign out of a second
  server, its row appears as not signed in; Sign in brings it back with its choices; sign out again and Remove, it's
  gone and signing in again starts fresh.
