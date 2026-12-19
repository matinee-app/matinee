# Signing in to several servers

## Why
Someone with more than one Jellyfin server (their own and a friend's, or a home and a remote one), or more than one
user on a server, has to sign out and back in to move between them, and loses their place each time. The storage
already holds several accounts per profile (`2026-12-19-profiles-storage-design.md`); this step adds the UI for it.
Signing out also happens on one click today, with no way back except typing the password again; it should ask first.

## Goals
- Add a second (third…) server account to the current profile without signing out of the first.
- See one server at a time and switch between the signed-in ones in two clicks.
- Sign out of any one account, after a confirmation; the others stay signed in.
- Reopen on the account used last.

## Non-goals (later steps)
- A unified view across servers (merged Home, libraries or search).
- The "Who's watching?" profile picker, or more than one profile in the UI.
- Emby or Plex.
- Keeping accounts other than the current one live: no background requests, sync or notifications for them.
- Removing an account and its folder for good (sign-out keeps the account and its choices, as today).
- A keyboard shortcut for switching.

## Anti-goals
- After a switch, anything from the previous account shows up: a late page load, image, toast or session-expiry from
  the old session landing in the new one.
- A choice made just before a switch or sign-out (a library sort or filter, a track pick) is lost.
- Startup gets slower or touches the network before the first frame because there are more accounts.
- A one-server user's experience gets worse: more clicks, more prompts, or a different first screen.
- Signing out happens without the user confirming it.

## Constraints
- Same storage as now: `profiles.json`, per-account folders, tokens under `secrets\<signInId>.bin`. No new files; no
  format change beyond what `ProfileStore` already writes (`lastAccountId` already exists).
- One session runs at a time (`AppServices._signedIn`); a switch ends one session and starts another, through the same
  path start-up and sign-in use.
- Each account keeps its own device id, as today.
- Startup reads only local files.

## Approaches
1. **One server at a time, with a switcher (picked).** The shell is rebuilt for the chosen account, exactly as after a
   sign-in. Every screen already works this way; only the switcher, the add path, per-account sign-out and the
   confirmation are new.
2. **All servers at once (unified).** Every screen merges results from each server, dedupes, and handles one server
   being down. Several times the work, and it was agreed as a later step.
3. **One window per account.** Simple in the shell, but two players, two update banners and two copies of the window
   placement; and it doesn't match a single "current account" for the next start.

## What the user sees

### The server button
At the top of the rail, above Home: a round button with the current server's initials (one or two letters of its name;
the tooltip says "Server name — user"). It shows with one account too, so "Add a server…" can be found.

Clicking it opens a flyout:

```
  ✓ Home Jellyfin        mate
    Home Jellyfin        kids
    Anna's server        mate
  ─────────────────────────────
    Add a server…
```

- One row per signed-in account in the current profile (an account whose token is stored), in the order they were
  added. Server name, and the user name beside it. A check on the current one.
- Picking another row switches to it. Picking the current row closes the flyout.
- "Add a server…" opens login (below).

(The rail is 72 px wide and icon-only, so the switcher is a rail button with a flyout, not a name at the top of a
sidebar: my call.)

### Switching
Picking an account ends the current session and starts that one: Home, libraries and search load from its server, and
it becomes the one Matinee opens on next time. If its token turns out to be expired, the usual session-expired login
shows for that account (see Session expiry). If the player is open, it closes first, saving the position as it
always does.

### Adding a server
"Add a server…" shows the login screen, empty (not prefilled with the current server), with a **Cancel** button that
returns to the shell as it was: same page, same back stack. The shell is kept, not closed, while this login shows, and
is closed only once a sign-in there succeeds (my call; the player can't be open here, since the rail is under the
player layer). Signing in there:
- adds the account to the current profile and switches to it;
- if it's an account the profile already has (same server and user), updates it and switches to it, as sign-in does
  today;
- another user on a server already in the list is a separate account.
- the device id is reused from the profile's account with the same address and user, if there is one (as
  `LoginDevice` does for the prefilled account today, widened to every account in the profile), so re-adding an
  account doesn't register a new device. My call.

Login with nothing to go back to (first start, or after the last sign-out) has no Cancel button, as today.

### Signing out
Settings → Account lists every signed-in account, current one first, each as:

```
  Home Jellyfin                         [Sign out]
  Signed in as mate
  https://jellyfin.home.lan
```

followed by an **Add a server** button that does what the flyout's item does.

Every **Sign out** asks first, in a dialog over the window:

```
  Sign out of Home Jellyfin?

  You'll need your password to sign in as mate again.

                              [Cancel]  [Sign out]
```

Cancel (also Esc, or clicking outside) does nothing. Focus starts on Cancel, so Enter doesn't sign out by accident.

Confirming signs that account out as today: revoke the token on the server (best effort, 3 s), delete it locally, keep
the account, its folder and its device id. For an account that isn't the current one, the revoke uses its stored token
and device id without starting a session for it. While a sign-out runs, its row shows it's busy and the server button,
the other Sign out buttons and Add are disabled. The list in Settings updates as soon as the sign-out finishes. My
calls. Then:
- signing out of another account just removes its row;
- signing out of the current one switches to the most recently used account still signed in; with none left, login
  shows, prefilled with the account just signed out of (as today).

### Session expiry
A 401 on the current account deletes its token (as today) and shows login with "Your session expired. Sign in again.",
prefilled with that account. If other accounts are still signed in, login has a Cancel button, which switches to the
most recently used of them.

### Start-up
Open on the profile's last account if its token is there; else on the most recently used other account whose token is
there; else login. Only local files are read.

### One change at a time
Switching, adding, signing out and session expiry all end or start a session. They go through one gate in
`AppServices`: while one runs, the switcher and the account buttons are disabled, and a request that arrives anyway
(for example a 401 during a sign-out) waits for it and is then re-checked against the session now current: a 401
from a session that has ended does nothing, as the retired guard already does. My call.

## The confirmation dialog
Matinee has no dialogs yet. This adds one, reusable: an in-window overlay (dimmed backdrop, a card centred in the
window, drawn above the shell and the update banner) rather than a separate OS window, so it matches the custom title
bar and theme. A view model asks for it and awaits the answer, e.g. `Task<bool> ConfirmAsync(title, message,
confirmLabel)` on the root. One at a time; a second request while one is open is refused (returns false). When the root screen changes while it's
open (a 401 sends the user to login, say), it closes and answers false. My call on the overlay, the shape and the
lifetime.

## How it fits the code (for the builder)
- **Signed-in accounts** = accounts in the current profile with a token (`Secrets.ReadToken(signInId) is not null`).
  Reading the token files is local and cheap; nothing calls the server to check them.
- **Most recently used.** `profiles.json` keeps only `lastAccountId` today. Ordering by recency needs a little more:
  a `lastUsed` timestamp per account (unknown fields already survive, and older builds ignore it). Accounts without
  one (everything written so far) come after those with one: `lastAccountId` first, then file order. A switch writes
  `lastAccountId` and `lastUsed` in one update. My call; the builder may choose another way that gives the same order.
- **An account kept in memory only** (signed in while `profiles.json` couldn't be read) isn't in the file, so it isn't
  in the flyout or Settings list beyond the current row; switching away from it drops it, as the next start would.
- **Switching** = `UseSession(account, session)` + `Root.ShowShell()` + saving the account as last used, the same
  steps as start-up. The old shell is closed (it's `IClosable`) and its `SessionGuard` retired, so its late work is
  ignored. The old account's queued grid write is flushed before its store is dropped (this was a deferred minor in
  the storage step and becomes common now).
- **ProfileStore** gains: "make this account the last used" (no other change to the account), and a way to list a
  profile's accounts in recency order. Sign-out doesn't touch `profiles.json`.
- **Login** gains a mode, passed explicitly through `ShowLogin` rather than read from "the last account": what it's
  prefilled with (nothing for Add; the account signed out of; the expired account), whether it shows Cancel, and what
  Cancel does (restore the kept shell for Add; switch to the most recent other account after expiry).
- **Track picks** are made in the player, and the player closes (and saves) before any switch or sign-out can start;
  the builder confirms a pick is on disk before its session's stores are dropped.
- Image and preview caches are already keyed per server; nothing changes there.

## Tests
- Switching: the new shell loads the other server; the old guard is retired (a late 401 from the old session does
  nothing); the old account's queued grid write is on disk; the next start opens on the switched-to account.
- Add: Cancel returns to the same account; signing in adds an account and switches; the same server and user doesn't
  add a second account; same server, other user does.
- Sign-out: Cancel changes nothing (token still there, still signed in); confirming another account keeps the current
  session; confirming the current one switches to the most recent remaining; the last one goes to login, prefilled.
- Expiry with another account signed in: login has Cancel, and Cancel switches.
- Start-up: last account without a token falls back to the most recent one with a token; none → login; no network.
- Dialog: Esc and backdrop click cancel; focus starts on Cancel; a second request while one is open returns false.
- Flyout: lists only accounts with tokens, current one checked.

## Left to the builder
- Exact names, the overlay's look within the existing theme, and how the flyout rows are templated.
- How initials are picked from a server name (first letters of the first two words, else the first two letters).
- Where the recency order lives, within the constraint above.

## What comes next
Paused here on purpose. With this step, Matinee has one profile (made automatically, named after the first user who
signed in, else "Me") holding any number of server accounts. The storage already supports more profiles
(`2026-12-19-profiles-storage-design.md`). Its non-goals list "no adding a second server, no switching" as later
steps: this design did those.

The next step is **more profiles and the "Who's watching?" picker**: create, rename and remove a profile, pick one at
start-up and from the shell, and have Home, Up Next and the rest follow the picked profile's accounts. It is new UI
over what exists; `profiles.json` needs no format change.

Questions to settle before designing it:
- **Per-profile settings.** `settings.json` (subtitle style, default tracks, preview storage, keywords, update
  checks) is shared by everyone on the Windows login. Decide which settings belong to a person and which to the
  machine.
- **A profile isn't private.** Tokens are protected per Windows user (DPAPI), not per profile, and there are no PINs.
  Anyone at the keyboard can open any profile. The picker shouldn't suggest otherwise, unless protection becomes a
  goal of its own.
- **Renaming the default profile.** Its name came from the first sign-in and nobody has seen it yet.
- **Removing an account for good.** Sign-out keeps the account, its folder of choices and its device id, so login
  can offer it again. With several servers, a "Remove" that forgets it (and deletes its folder) will likely be wanted.
- **Choices per account, not per person.** Track picks and library sort/filter are kept per server account, so they
  don't follow a person from one server to another. Probably right, but confirm once profiles are visible.
- **The old single-account files** (`account.json`, `token.bin`, `device.json`, the top-level `track-memory.json`,
  the `Queries` in `ui-state.json`) are still kept for downgrade. Their removal is a separate cleanup, once no
  supported release reads them.

Still further out: a unified view across a profile's servers, and Emby or Plex accounts (both designs assumed them;
see the storage design's "Why one file" and "Plex and the unified view").
