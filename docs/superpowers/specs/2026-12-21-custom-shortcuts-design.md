# Custom keyboard shortcuts: design

Date: 2026-12-21.

## Why
Matinee's shortcuts are fixed. People should be able to fit them to their own habits and keyboard. The keys are also
described in more than one place: the player's table drives the keys and the **?** overlay, but the tooltips are typed by
hand, and the shortcuts outside the player are separate again.

## Goals
- A **Shortcuts** page in Settings lists every shortcut and lets the user add, replace, remove and reset keys.
- Choosing a key another action uses warns, and going ahead takes that key from the other action.
- One central list of actions and default keys. Key handling, tooltips, button text, the **?** overlay and the Settings
  page are all built from it plus the profile's changes.
- Shortcuts follow a key's **location** on the keyboard, so they keep working when the layout changes.
- Key names shown are those of the current layout and change while the app runs.

## Non-goals
- Mouse buttons, the volume wheel, gamepads, and chords of several keys in sequence.
- System-wide shortcuts while Matinee isn't in front.
- Import, export, or copying shortcuts between profiles.
- Rebinding keys that belong to a control rather than an action: Enter, Tab, arrows in lists, Alt+↑/↓ for reordering,
  the search box's own keys.

## Anti-goals
- A state the user can't get out of. Esc always works.
- A tooltip, button or list that names a key that no longer does the thing.
- A shortcut that swallows typing in a text box.

## Approaches
1. **One list for the whole app, saving only the changes (picked).** New shortcuts and improved defaults in later
   versions reach everyone. It costs moving search, refresh and back over from their own handling.
2. The same list, saving the full set on the first change. Simpler to load, but the profile is frozen at that version:
   later shortcuts would arrive with no key.
3. Extend only the player's table. Smallest, but the other shortcuts stay fixed and there's still no single place.

## Decided with the owner
- Shortcuts are a **personal** setting: each profile has its own.
- Keys are matched by **location**, defaults included, not by the character printed on them.
- Key names update live when the keyboard layout changes.

## Actions
Two groups, which never clash with each other because the player gets every key while a video is open.

**Player:** every action in today's table, with today's default keys read as US locations.
**Outside the player:** Search (Ctrl+F), Go to the search box (Ctrl+L), Refresh (F5), Back (Alt+Left).

The player's own "Close the player" (Alt+Left) is separate from Back.

On a US layout no default changes. On Hungarian:

| Action | Before | After |
|---|---|---|
| Slower / Faster | AltGr+F / AltGr+G | Ő / Ú |
| Subtitle delay − (audio delay with Ctrl) | Z | Y |
| Jump to 0 % | 0 | Ö (numpad 0 unchanged) |
| Show the shortcuts | Shift+, | Shift+- |

### Fixed keys
- **Esc:** closes a menu, leaves fullscreen, closes the player, goes back.
- **Media keys** (play/pause, next, previous, stop): Windows also delivers them through its own media controls, so
  removing one here wouldn't stop it working. They stay in the **?** overlay and aren't editable.

## Which keys can be chosen
A shortcut is one key with any of Ctrl, Alt and Shift.

- **Refused everywhere,** with a short reason: Esc, Enter, Tab, Alt+F4, media keys, anything with the Windows key, and a
  modifier on its own (recording just keeps waiting).
- **Refused outside the player:** a plain key or Shift+key, unless it's F1–F24 ("Add Ctrl or Alt, so it doesn't get in the
  way of typing"); Ctrl+Alt with a key, which is AltGr on many layouts and types characters; and Alt+↑/↓, which reorders
  rows.
- Text editing wins in a text box: a shortcut set to Ctrl+V still pastes there. Shortcuts with Alt, and function keys,
  work in a text box, as Alt+Left and F5 do today.
- No shortcut works while a dialog is open, or while the Settings page is waiting for a key.

## Clashes
- Only the same key with the same modifiers in the same group is a clash.
- The question: "**M** is already used by **Mute**. Use it for **Night mode** instead?", with *Use it* and *Cancel*.
- *Use it* takes that key only. The other action keeps its other keys and may end up with none.
- Choosing a key the action already has does nothing.
- Resetting one action can clash too, when another action has taken one of its default keys. It asks the same way,
  naming every action that would lose a key.

## The Settings page
A new **Shortcuts** category under Personal settings, after Audio & subtitles. The sections are cards.

```
Playback
  Play / pause          [ Space ✕ ] [ K ✕ ]  [ + ]
  Back one step         [ Left ✕ ]           [ + ]
  Next episode          [ Press a key…   ]            <- recording
Sound and subtitles
  Mute                  Not set              [ + ]  Reset
  ...
Picture · Window · Jump to a point · Outside the player

[ Reset all shortcuts ]
```

- Clicking a key replaces it, ✕ removes it, and **+** adds one. While recording, the row reads "Press a key…". Esc, a
  click elsewhere, leaving the page or switching to another window cancels.
- A refused key shows its reason in the row and recording continues.
- **Reset** shows only on a changed action. **Reset all shortcuts** asks first and is disabled when nothing changed.
- A caption explains: "Shortcuts follow the key's place on the keyboard, so they work in any layout. Esc and the media
  keys can't be changed."
- Every change is saved at once and applies at once.
- Buttons are reachable and usable from the keyboard, with names a screen reader can read ("Remove M from Mute").

## Showing keys
- Letters and characters are shown as the current layout types them, in capitals: M, Ő, [. A key that only adds an accent
  shows the accent. Keys that type nothing keep fixed names (Space, Page Up, F11, Left). Numpad keys read "Num 4".
- Shift with a key reads "Shift+N", except where it types "?", which reads "?", as today.
- When the layout can't name a key, its US name is used.
- **Tooltips** show the action's first key: "Mute (M)". With no key, just "Mute". The Video button lists the first key of
  each of its actions, and Playback speed those of slower and faster, leaving out any without a key.
- **Button text** that names a key ("Save frame (P)") follows the same rule. "Back (Esc)" stays, since Esc is fixed.
- **The ? overlay** lists every action that has a key, with all its keys, including the fixed ones. The ten jump keys
  share one row while all ten are on their defaults ("0–9" on US; "Ö, 1–9 / Num 0–9" on Hungarian) and get a row each once
  one is changed. Its hint line names the current key for showing the shortcuts.
- **Live updates:** names are read again when Windows reports a layout change to either window, and when Matinee becomes
  active. Everything on screen then updates without reopening.

## Matching keys
- Match on the key's location plus exact modifiers.
- Numpad digits with Num Lock off count as the arrow or navigation key they act as, as today.
- When an input device or tool sends no location, use the location the key's name has on a US keyboard.
- The typed-character matching for [, ] and ? goes away.

## Storage
- A new personal member of the profile's `settings.json`: a map from action name to its keys, for changed actions only.
  An empty list means no key. For example `"Shortcuts": { "ToggleMute": ["U"], "SaveFrame": [] }`. Keys are stored by
  location name with modifiers (`Ctrl+Z`), never by the character shown.
- Taking a key from another action stores both actions' new lists. An action set back to its defaults leaves the map.
- Reading: a changed action uses its stored keys. Any other uses its defaults, minus keys a changed action uses, so a later
  version's new default never takes a key the user chose.
- Damaged or hand-edited files: unreadable or refused keys are skipped, and an action whose listed keys are all skipped
  uses its defaults. If two changed actions list the same key, the first in the app's list keeps it. Names this version
  doesn't know are kept in the file, so going back to an older version loses nothing.
- With no profile in use, the defaults apply. Switching profile switches the shortcuts at once.

## Testing
- Unit tests for matching, clashes, resets, reading and saving, refused keys, and names in US and Hungarian through a
  stand-in for the layout, so results don't depend on the machine.
- View tests for recording, the clash question, cancelling, tooltips and the overlay following a change.
- A test that no tooltip or button in the views names a changeable key by hand.
- No test may depend on real time.
- In the real app: switch between US and Hungarian on the Settings page, in the player's tooltips and in the **?** overlay,
  with the video window and then the controls in focus.

## README
The player keys table is labelled as the defaults on a US keyboard, gains the shortcuts it's missing, and says where to
change them.

## Calls made while writing this up
The refused-key rules, fixed media keys, capitals for key names, "Num 4", the single row for jump keys, the category's
name and place, the section names, and the first-key-only rule for tooltips. The owner hasn't discussed these.

## Left to the builder
- The types for the list, the profile's changes and the current names, and how the views bind to them.
- How the fixed and Alt shortcuts are routed so that text boxes and open menus behave as described.
- The exact visuals of the key buttons, within the existing card, row and button styles.
