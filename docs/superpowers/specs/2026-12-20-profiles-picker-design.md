# Profiles and the "Who's watching?" picker

## Why
Matinee already stores profiles → server accounts (`2026-12-19-profiles-storage-design.md`) and lets one profile sign in
to several servers and switch between them (`2026-12-19-multi-server-signin-design.md`). It always has exactly one
profile, made automatically and named after the first user who signed in. Several people share one Windows login (the
case the storage was built for), so each needs their own profile: their own servers, their own Up Next, their own
choices. This step adds more profiles, a way to pick one, and a way to tell them apart at a glance.

This is the first of three PRs. Per-profile settings (PR 2) and removing a server account for good (PR 3) come after.

## Goals
- Create, edit and remove profiles. A profile has a **name**, a **colour** and, optionally, a **picture**.
- Pick a profile on a "Who's watching?" screen at start-up when there are two or more profiles (every launch,
  Netflix-style), and switch profile at any time from the rail without restarting Matinee.
- Tell profiles apart without a picture: each gets a colour from a fixed palette by default, and an Avalonia-drawn person
  icon on it.
- Make the rail's two switchers (profile and server) clear in purpose, and group the rail into sections.

## Non-goals (later steps)
- Per-profile settings (PR 2): `settings.json` stays shared by everyone on the Windows login.
- Removing a server account for good (PR 3): sign-out keeps the account, as today.
- PINs or any privacy between profiles. Tokens are protected per Windows user (DPAPI), not per profile.
- Cropping or positioning a picture: it's centre-cropped.
- An option to skip the picker at start-up.
- A unified view across servers; Emby or Plex.
- Removing the old single-account files.

## Anti-goals
- A one-profile user sees a new screen, an extra click or a prompt: with one profile Matinee opens straight on its
  account, as today.
- Anything from the previous profile shows up after a switch (late pages, images, toasts or a session expiry), the same
  rule as for switching accounts.
- The UI suggests a profile is private or protected.
- A start-up that touches the network before the first frame, or gets noticeably slower (the picker reads a few small
  local pictures).
- An older build loses a newer build's profile colour or picture when it rewrites `profiles.json`.

## Constraints
- Same storage: `profiles.json` (version 1, additive members only), per-account folders, tokens in `secrets\`.
  Unknown members already survive a rewrite through `[JsonExtensionData]`.
- Every change of session goes through `AppServices`' session gate (`GatedAsync`), one at a time.
- Core stays server-neutral; pictures are decoded and resized in the App (Avalonia), never in Core.
- Artwork is drawn in XAML (`Theme/Branding.axaml`); no Svg.Skia and no SVG converter.

## What the user sees

### The rail
The profile and server buttons move from the top of the rail to the bottom, above Refresh and Settings. The rail gets
three sections, split by dividers (a 1 px `Stroke` line, 32 px wide, centred, 8 px above and below):

```
  Home
  Search
  Movies          pages: scroll when the rail is too short
  Shows
  …
  (space)
  ───────
  (●)   Mate      profile: round avatar, name below
  [HJ]  Home Je…  server: rounded square with initials and a server badge, server name below
  ───────
  Refresh
  Settings
```

- **Profile button:** a 36 px circle in the profile's colour showing its picture, else the drawn person icon. The
  profile name is shown underneath in 11 px muted text, cut off with an ellipsis at the rail's width. Tooltip: "Profile: Mate".
- **Server button:** a 36 px rounded square (corner radius 10) with the server's initials, as today, and a small
  server glyph badge on its bottom-right corner. The server name is shown underneath, the same way. Tooltip:
  "Server: Home Jellyfin, signed in as mate".
- Different shapes (a circle is a person, a square is a place) plus the captions make it clear which is which. Neither
  takes the amber selection bar, because they aren't pages.
- The page list (Home, Search, libraries) scrolls, with no visible bar, when the window is too short to show
  everything. The bottom sections never scroll away. At the window's minimum height (480) with several libraries, the
  rail overflows even today.

### The profile flyout
Clicking the profile button opens a flyout:

```
  Who's watching?
  (●) Mate                 ✓
  (●) Jill
  (●) Kids
  ─────────────────────
  Manage profiles…
```

- One row per profile in file order (the order they were created), with a 24 px avatar and the name. The current one
  has a check.
- Picking another profile switches to it, with no restart (see Switching profile). Picking the current one closes the
  flyout.
- "Manage profiles…" opens the picker in manage mode, over the shell (see below).
- The server flyout gets a matching heading, "Servers", above its rows.

### "Who's watching?"
A full-window screen, centred:

```
                 Who's watching?

     (  M  )     (  J  )     (  K  )     (  +  )
      Mate        Jill        Kids     Add profile

                 [ Manage profiles ]
```

- One tile per profile: a 120 px avatar circle and the name under it. Hovering or focusing a tile shows a ring in the
  profile's colour. Click or Enter picks it. Arrow keys and Tab move between tiles. Focus starts on the last used
  profile.
- **Add profile** tile: a dashed circle with a plus. It opens the profile editor for a new profile.
- **Manage profiles** puts the screen in manage mode: each tile gets a pencil overlay, clicking a tile opens the editor
  for it, and the button reads **Done**.
- **When it shows:**
  - At start-up when there are two or more profiles. No session starts until a profile is picked, so nothing loads from
    a server behind it.
  - From the rail's "Manage profiles…", over the kept shell (the way "Add a server" keeps it today). Here it opens in
    manage mode, with a **Back** button, also Esc, that returns to the shell as it was. Picking the current profile also
    returns to the shell. Picking another one switches to it.
  - When a login has nowhere else to go back to and other profiles exist (see Login).
- No copy says or suggests a profile is private. There are no lock icons.

### The profile editor
Opened from the picker: "Add profile" or "Edit profile".

```
  Edit profile

      (  picture  )      [ Choose picture… ]
                         [ Remove picture  ]

  Name
  [ Jill                        ]

  Colour
  (●)(●)(●)(●)(●)(●)(●)(●)(●)(●)(●)

                              [ Cancel ]  [ Save ]

  Remove profile
```

- **Name:** required. It's trimmed, can be up to 30 characters, and must be unique among the profiles, ignoring case.
  The errors show inline: "Enter a name" and "Another profile is already called Jill". Save stays enabled and shows
  the error when clicked.
- **Colour:** the palette's swatches as radio buttons. A new profile starts on its default colour (see Colours). The
  avatar preview follows the choice live.
- **Picture:**
  - "Choose picture…" opens the system file picker filtered to PNG, JPEG, WebP and BMP. The picture is centre-cropped
    to a square and shown in the preview at once.
  - "Remove picture" (shown only when there is one) goes back to the drawn icon on the colour.
  - Nothing is written until Save.
  - A file that can't be decoded shows "Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file." under the
    buttons and keeps the previous picture.
- **Save** writes the profile and returns to the picker. **Cancel** (also Esc) discards the changes.
- **Remove profile:** edit mode only, at the bottom, in danger style. It isn't shown for the profile in use (Matinee
  doesn't remove the session it's running). The note "Switch to another profile to remove this one." shows in its
  place. Removing asks first, in the existing confirmation dialog:

  ```
  Remove Jill?

  This signs Jill out of every server and forgets Jill's choices on this PC.

                              [Cancel]  [Remove]
  ```

  Confirming:
  1. Revokes every signed-in account of that profile on its server (best effort, 3 s each, all at once; this works
     offline).
  2. Deletes their tokens.
  3. Removes the profile from `profiles.json`. This is the commit point.
  4. Deletes its account folders and its picture folder (best effort; a leftover folder is harmless).
  5. Returns to the picker.

  Because the profile in use can't be removed, at least one profile always stays.

### Switching profile
Switching profile is one gated change, like switching account. It can be started from the rail's flyout, from the picker
over the shell, or by picking at start-up:

1. The current session ends: its guard is retired, its queued grid choice is flushed, and the shell is closed. The
   player can't be open, because the rail and the picker sit under the player layer.
2. The picked profile becomes current, in memory first and then written as `lastProfileId` (a failed write is logged,
   and the next start opens the picker or the previous profile).
3. That profile's most recently used signed-in account opens, exactly as at start-up. With none, login shows for that
   profile (see Login).

The server flyout, Settings → Accounts, "Add a server", sign-out and session expiry all act on the current profile
only, as they do today.

### Login
- A sign-in always lands in the current profile: the profile the user picked, not whatever `profiles.json` last
  recorded.
- Login shown for a profile with no signed-in account is prefilled with that profile's last account if it has one, else
  empty.
- Login shown when there's no signed-in account left in this profile, but other profiles exist, gets a **Switch
  profile** button that opens the picker. This applies to a new profile, after the last sign-out, and after an expiry
  with no other account in this profile to cancel to.
- With a single profile, login is unchanged from today.

### Start-up
- **No profiles yet (first run):** login. The first sign-in creates the first profile, as today, now with the first
  palette colour.
- **One profile:** open on its account, as today. No picker.
- **Two or more:** the picker. Nothing else happens until a profile is picked.

Only local files are read before the first frame: `profiles.json`, token files, and the pictures of the profiles shown.

## Colours
Eleven avatar colours, chosen for the dark theme. They're mid-tone and muted so they sit beside the amber accent
(`#F0B44C`) without competing with it. Amber and yellow are left out on purpose, so a profile never looks "selected".
Every colour gives at least 3:1 contrast against the light icon and text colour (`#ECEEF2`) and against both the rail
(`#0B0C0F`) and the page (`#0F1115`).

| # | Key          | Colour    | vs `#ECEEF2` | vs rail |
|---|--------------|-----------|--------------|---------|
| 1 | `blue`       | `#4F6FA8` | 4.3          | 3.9     |
| 2 | `terracotta` | `#B5603F` | 3.8          | 4.4     |
| 3 | `teal`       | `#2F8A84` | 3.6          | 4.7     |
| 4 | `plum`       | `#8A5A9E` | 4.5          | 3.8     |
| 5 | `moss`       | `#6E7F3A` | 3.8          | 4.4     |
| 6 | `rose`       | `#B0566F` | 4.1          | 4.1     |
| 7 | `ocean`      | `#2E7FA8` | 3.8          | 4.4     |
| 8 | `mauve`      | `#9A6A8A` | 3.8          | 4.5     |
| 9 | `sage`       | `#5E8A5A` | 3.4          | 4.9     |
| 10| `indigo`     | `#5B5FB8` | 4.8          | 3.5     |
| 11| `steel`      | `#5F6B7A` | 4.7          | 3.6     |

- The order alternates warm and cool, so the first few profiles look clearly different.
- **Default colour:** the first palette colour no profile uses. When every colour is used, the first of those used
  least, so it wraps around evenly. This isn't critical code: it only spreads colours out by default.
- The colour is stored on the profile by key, so the default never changes on its own afterwards. Anyone can pick
  another colour in the editor. Two profiles may share a colour.
- A profile without a stored colour (the existing default profile, or one written by an older build) is given one by
  the same rule, in file order. The colour is saved by a background fill after the first frame (like the server-id
  fill), so start-up doesn't write anything first.
- An unknown key (from a newer build) shows as `steel` and is kept as it is in the file.

## The profile icon
An Avalonia drawing, `ProfileGlyph`, in `Theme/Branding.axaml`: a head-and-shoulders silhouette (a circle over a rounded
bust, cut off by the avatar's circle) in `#ECEEF2` at about 90 % opacity, sized to the avatar. It sits on the
profile's colour. The same drawing is used at every size (24, 36 and 120 px), so it's drawn on a 256 × 256 grid with
no detail thinner than about 8 units. The builder draws it and shows it to the owner before it's used everywhere.

## Pictures
- **Picked:** decoded with Avalonia, cropped to the largest square in its middle (a 4000 × 3000 photo keeps its middle
  3000 × 3000), then scaled down to 256 × 256 (never a 256 px cut-out of the original), and encoded as PNG in memory, so the
  editor previews exactly what will be saved. Files over 50 MB are refused with the same message as an unreadable one.
- **Stored** on Save at `profiles\<profileId>\avatar-<id>.png`, with a new id for each picture. A new picture never
  overwrites the file an open screen may still be showing, and the old file is deleted after the save lands. The
  profile records the file name.
- **Shown** through a small in-memory cache keyed by file name. A missing or unreadable file shows the drawn icon, and
  the error is logged once.
- The original file is never referenced again. Moving or deleting it changes nothing.

## How it fits the code (for the builder)

### `profiles.json`
Each profile gains two optional members, read as text like every other member:

```json
{ "id": "p-…", "name": "Jill", "color": "terracotta", "avatar": "avatar-3f2a….png", "lastAccountId": "a-…", "accounts": [ … ] }
```

`version` stays 1. Older builds ignore these members and keep them through a rewrite, via the profile's extension data.

### `ProfileStore`
`ProfileStore` gains the operations below. All of them are gated read-modify-write from a strict read, like the existing
ones:
- `CreateProfileAsync(name, color)` returns the new profile's id.
- `UpdateProfileAsync(id, name, color, avatar)`.
- `RemoveProfileAsync(id)` removes the entry and returns its accounts, so the caller can revoke, delete tokens and
  clean up folders.
- `SetLastProfileAsync(id)`.
- `FillColorsAsync(assignments)` is the background colour fill.
- `Profile` gains `Color` (a palette key, or null) and `Avatar` (a file name, or null).
- `ProfileDirectory(profileId)` gives the picture folder.
- `ResolveSignIn` takes the profile id explicitly instead of reading `CurrentProfile` from the file.

Name rules and the default colour are plain functions in Core (`ProfilePalette`, `ProfileNames`), so they're easy to
test.

### `AppServices`
- It holds the **current profile id** in memory. `ListSignedIn`, `SwitchToAsync`, `ShowExpired`, sign-out, `LoginDevice`
  and sign-in all use it instead of `Profiles.Load().CurrentProfile`.
- Start-up sets it from `lastProfileId` with one profile, and leaves it unset until a pick with two or more.
- `SwitchProfileAsync(profileId)` is gated. It ends the session, sets the profile, writes `lastProfileId` and opens its
  most recent signed-in account, else login.
- Removing a profile is gated too.
- An `IProfiles` service, like `IAccounts`, gives the rail, the flyout and the picker:
  - the profile list (id, name, colour, avatar, is current), as a snapshot refreshed after each change;
  - switch, create, update and remove;
  - `IsBusy`.

### Root and views
- `RootScreen` gains `Profiles`.
- The picker and the editor are one root screen: the editor is a state of the picker view model, so Cancel returns to
  the same scroll and focus.
- "Over the shell" reuses the held-shell mechanism behind `ShowLoginOverShell` / `RestoreShell`.
- `LoginRequest` gains an optional "Switch profile" action, next to `Cancel`.
- The rail moves the switchers into a bottom section. The page list goes in a `ScrollViewer` with hidden bars.
- The file picker is Avalonia's `StorageProvider.OpenFilePickerAsync`, behind a small interface so tests don't need
  a window.

## Tests
- **Palette:** first unused colour; wrap-around to the least used; an unknown key shows as `steel`; existing profiles
  with no colour are filled in file order and written once, after start-up.
- **Names:** an empty or whitespace name, 31 characters, and a case-insensitive duplicate are refused; renaming to its
  own name in another case is allowed.
- **Store:**
  - create, update and remove keep other profiles, unusable records and unknown members unchanged;
  - `color` and `avatar` survive a rewrite by a store that doesn't know them (via extension data);
  - a locked file makes the change fail without writing.
- **Start-up:**
  - one profile opens on its account with no picker;
  - two profiles show the picker and start no session and make no request;
  - none shows login.
- **Switching:**
  - the old guard is retired (a late 401 from the old profile's session does nothing);
  - its queued grid write is on disk;
  - the new profile's most recent signed-in account opens;
  - a profile with none shows login with Switch profile;
  - the next start remembers the pick (one profile left) or shows the picker.
- **Sign-in after a switch** lands in the picked profile, even when writing `lastProfileId` failed.
- **Remove:**
  - Cancel changes nothing;
  - confirming revokes and deletes every token of that profile only, removes it from the file, and deletes its folders;
  - the current profile has no Remove.
- **Pictures:**
  - a wide and a tall image come out 256 × 256, centre-cropped;
  - an undecodable file keeps the old picture and shows the message;
  - Save writes a new file and deletes the old one;
  - a missing file shows the icon.
- **Picker:** focus starts on the last used profile; Esc and Back over the shell restore it unchanged; manage mode
  opens the editor; picking the current profile over the shell returns to it.
- **Login:** Switch profile shows only with other profiles and no signed-in account left in this one.

## Left to the builder
- Exact names, tile and editor layout within the theme, and the flyout row template.
- The server badge glyph (an existing icon, or a small new one in `Icons.axaml`).
- How the picture cache is shared between the rail, the flyout and the picker.
- Whether removing a profile's folders runs inside the gate or right after it.

## What comes next
- **PR 2, per-profile settings.** Each profile holds its own playback and subtitle settings: default tracks, subtitle
  style and size, autoplay next, auto-skip, seek step and volume. Machine settings stay shared: hardware decoding, cache,
  preview storage, chapter keywords and update checks. The current shared values seed every profile.
- **PR 3, remove a server account for good.** "Remove" beside "Sign out" in Settings → Accounts, which also deletes the
  account's folder.
