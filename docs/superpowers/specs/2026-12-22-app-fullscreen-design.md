# Fullscreen for the whole app

## Why

Only a video can be fullscreen today. On a TV (HTPC) the library should be too, without a title bar, and Matinee should
open that way again. Part of 1.0, so it has to work with the keyboard and a gamepad.

## Decided with the owner

Fullscreen is one state for the whole app, with two rules that hold everywhere:

1. **Only a deliberate switch changes it**, and it stays until the next switch: from the library into a video, from a video
   back to the library, and to the next launch.
2. **Esc and B mean "back" and never change it.** In a video they leave the controls or close what is open (menu, key list,
   playback info) first, as today, then close the video. The step "leave fullscreen" is gone.

| Where | What switches it |
|---|---|
| Anywhere | F11 (new outside the player; can be changed in Settings → Shortcuts) |
| Library | "Full screen" / "Exit full screen" in the profile menu, above "Close Matinee" |
| Video | F, F11, Y, a double-click, the button in the bottom bar: as today |

It is saved for the app, not per profile.

Accepted changes for someone who uses Matinee in a window: Esc in a fullscreen video closes it, and after a video made
fullscreen the library is fullscreen too.

## Details (Claude's calls)

- F11 also works on sign-in and "Who's watching?", which have no profile menu, and while a dialog is open. Not while a
  shortcut is being recorded. Held down, it switches once.
- The shortcut is a new `AppCommand`, so a key someone already gave to another action outside the player stays theirs.
- It is saved at each switch, not only on closing, so it survives a PC that is switched off. It goes next to the window's
  placement in `ui-state.json`; it is not a setting and has no line in Settings. A file without it means "not fullscreen".
- Matinee opens fullscreen from its first frame, on the monitor it was on. Leaving fullscreen restores the earlier size and
  position, or maximized, also after a restart.
- Only Matinee changes the state, minimizing or Windows doesn't. (Changed while building: maximized, then fullscreen, then
  minimized and restored, a window fills the screen but Avalonia 12.2.2 reports "maximized", so what it reports can't be
  followed. Leaving fullscreen allows for it.)
- When the display scaling or the resolution changes, a fullscreen window is fitted to its monitor again (found by the owner:
  the window kept its size, but its content was laid out for the old scaling, past the edge or short of it).
- "Keep on top" stays hidden in a fullscreen video.
- The texts that say Esc leaves fullscreen change: the shortcut's label in Settings and the key list, and the README. The
  README also gets F11 outside the player and the menu item for gamepads.

## Approaches

- **One state in `RootViewModel`; the window and the player follow it (picked).** One place to read, save and test, and the
  player can't disagree with the library.
- **The player keeps its own state, and the window reconciles the two.** Closer to today's code, but it is what led to rules
  that depend on how a video was started.
- **The window's own state is the truth.** Least code, but the view models can't be tested without a window, and minimized
  hides whether the app is fullscreen.

## Checked beforehand

A throwaway app on Avalonia 12.2.2, on two monitors at 100 %: a window set to fullscreen before it is shown opens that way
without a title bar, goes back to its earlier bounds or to maximized, and is fullscreen again after minimizing. Not checked:
scaling above 100 %, and monitors with different scaling.

## Behaviours to prove

- A switch in the library holds in the video opened next, and a switch in a video holds in the library after it.
- Esc and B close a fullscreen video and leave the app fullscreen. This replaces the tests of the old order.
- The state survives a restart, together with the size, position and maximized state from before it.
- F11 works in the library, on the screens without the rail and over a dialog.
- The menu item can be reached and used with a gamepad.

Checked in the running app: the first frame, the controls over the video when switching, and leaving fullscreen after a
restart.

## Not part of this

A gamepad button for fullscreen outside the player (Y is Search there), choosing a monitor, a "start fullscreen" setting.
