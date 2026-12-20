# Removing a server account for good

The last piece of multi-account support (after #103–#107 and #110). Today signing out keeps the account in its profile,
with its device id and its folder of choices, so signing back in picks up where it left off. But a signed-out account
shows nowhere: Settings → Accounts and the rail's server switcher list signed-in accounts only. So an old or mistyped
server lingers with no way to see it or get rid of it, short of removing the whole profile.

## Goals
- Settings → Accounts shows the current profile's signed-out accounts too, each with **Sign in** and **Remove**.
- Remove forgets the account for good: it leaves the profile, and its token (if any) and its folder are deleted.

## Non-goals
- Removing a signed-in account in one step: sign out first (its row then offers Remove).
- The rail's server switcher: unchanged, signed-in accounts only.
- The image and preview caches: they're per server, shared with other accounts on it, and size-limited. They stay.
- Listing signed-out accounts on the login screen.

## Anti-goals
- Removing anything without asking first, or removing an account other than the one asked.
- A remove that half-happens silently: either the account is gone from the profile, or a notice says it couldn't be.

## Approaches
- **A. Signed-out rows in Settings → Accounts with Sign in and Remove** (picked by the owner). Makes signed-out
  accounts visible and quick to sign back in to; removing a signed-in account takes two steps.
- **B. A choice when signing out** ("Sign out" or "Sign out and remove"). One step, but accounts already signed out of
  stay hidden with no way to remove them. Rejected.

## Behaviour
- **The list:** the profile's signed-in accounts first, as today, then its signed-out ones, each group in file order.
  A signed-out row shows the server name, "Not signed in as {user}", and the address, with **Sign in** and **Remove**.
- **Sign in** opens login over the shell, prefilled with that account, with Cancel back to the shell (as Add a server
  does). Signing in matches the kept account, so its choices come back, as today.
- **Remove** asks: title "Remove {server}?", message "Matinee forgets this account and your choices for it (track
  picks, library sort and filter). Signing in again starts fresh.", button "Remove". On yes:
  - the account leaves the profile in `profiles.json`;
  - its token is deleted if one is left (a session expiry deletes the token itself; a failed delete is logged);
  - its folder (`accounts\<id>`) is deleted (a leftover folder is harmless and logged).
  - While it runs, the row shows "Removing…" and every account button waits, as sign-out does.
  - If `profiles.json` can't be written, nothing is removed and a notice says "Couldn't remove the account. Try again."
- A signed-in account, the current one included, is never removed (the service refuses), and has no Remove button.
- The list updates as soon as a sign-out or remove finishes.

## Left to the builder
- How the signed-out accounts reach Settings (a second list on `IAccounts`, or one list with a signed-in flag).
- The `ProfileStore` call's name and shape, reusing what profile removal does for each account.
