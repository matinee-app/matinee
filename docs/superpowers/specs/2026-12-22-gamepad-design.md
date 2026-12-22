# Gamepad support: design

The owner chose SDL3, the button layout and a keyboard of our own on 2026-12-22. Items marked *(call)* were decided while
writing.

## Intent

Matinee can be used from the sofa, on a PC at the TV: every screen and the player with a gamepad alone, for 1.0. The keyboard
work ([2026-12-22-keyboard-navigation-design.md](2026-12-22-keyboard-navigation-design.md)) is the groundwork: what a press does,
where the focus goes and how it looks is decided there, and not again here.

## Goals and limits

- Every screen, dialog, menu and the player can be used with a standard Xbox-style controller, typing included.
- The focus shows for the gamepad as for the keyboard, never for the mouse. Keyboard and mouse behave as before.
- Nothing in how controllers are read ties Matinee to Windows.
- Not included: changing the buttons, rumble, gyro, touchpads, a pointer moved by a stick, a TV layout, waking a sleeping PC,
  and a promise about PlayStation controllers, which nobody here can test. SDL may well make them work.

## Approaches

**Reading controllers**
1. **Chosen: SDL3**, through the NuGet package `ppy.SDL3-CS`. It knows most controllers and gives them one layout, and has builds
   for Linux and macOS. It adds 3.5 MB on disk (1.4 MB compressed; libmpv is 122 MB). SDL is zlib, the package MIT; both fit
   GPL-3.0-or-later.
2. XInput: nothing to ship, but Windows and Xbox-compatible controllers only.
3. Windows.Gaming.Input or GameInput: Windows only; the second needs its own installer inside ours.

**Typing**, after the owner tried three keyboards with a controller
1. **Chosen:** a plain keyboard of our own, inside Matinee.
2. Windows' touch keyboard: didn't react to the controller, and had to be closed with the mouse.
3. Steam's: the nicest, but needs Steam, and the app didn't get the focus back when it closed.
4. Avalonia's own: needs a paid licence.

**From a press to the app, outside the player** *(call)*
1. **Chosen:** one method on the main window takes the gamepad's action. Where a key does the same, it goes in as that key's
   press, marked as the gamepad's. Dialogs, dropdowns, menus, search and forms then do exactly what they do for the keyboard,
   with no second set of rules.
2. Actions handed to each screen, dialog and menu: cleaner on paper, but Avalonia's dropdowns and context menus only
   understand keys, so both ways would exist side by side.
3. Real key presses through Windows: could type into another app.

In the player, actions go to `PlayerInput.Handle`, as part 3 of the keyboard work prepared.

## Buttons

By position, so "A" is the bottom button on every brand.

| Button | Browsing, dialogs, menus | Player |
|---|---|---|
| D-pad, left stick | Move | Left and Right seek, Up and Down enter the bars; in them, move |
| A | Select | Play or pause, or skip, play what's next or try again when on offer; in the bars, press |
| B | Back (Esc) | Back (Esc) |
| LB, RB | Previous, next group (Shift+Tab, Tab) | The same |
| LT, RT | Page up, page down | Previous, next chapter, in the bars too; in a menu, page up and down; with a card or the key help open, nothing |
| Menu (≡) | The focused item's menu | – |
| Y | Search | Fullscreen |
| X | On a recent search: removes it. Held with Up or Down on a row that can be moved: moves it | – |
| Right stick, up and down | – | Volume, by the usual step |

- Y does nothing while a dialog or menu is open. On the search page it goes to the box *(call)*.
- Y and the right stick work in the player whether or not the bars are up or a menu is open *(call)*.
- Nothing needs a stick: a leverless controller may have none. Without a right stick, the volume is on its slider in the bar.
- The Guide button is left to Windows and Steam. View, the stick presses and any extra buttons do nothing.
- The user's own shortcuts are for keys: someone who gave Page Down another meaning still pages with RT.
- When nothing has the focus yet, A shows where the user is, like the arrows, and presses nothing *(call)*. In the player A
  always means play or pause.
- On a text box Left and Right leave it, instead of moving the caret *(call)*: the on-screen keyboard has LB and RB for that.
- While the Shortcuts page waits for a key, B cancels and everything else is ignored. A gamepad press is never recorded.

**Sticks and triggers** *(call)*: a stick counts as pressed past about 55 % and as let go under about 35 %, so it doesn't flicker
at the edge. It gives one direction at a time, the stronger one. Triggers work the same way.

**Holding:** directions, triggers, the volume and, in the on-screen keyboard, X, LB and RB repeat after 0.4 s, then ten times a second.
There LT and RT don't. Outside it LB, RB, A, B, X, Y and Menu never repeat. A repeat counts as one, so a held Left stops at the page's edge as with
the keyboard. A new direction replaces the one before.

## Controllers coming and going

- Matinee starts looking after the first frame, in the background: starting must not get slower.
- Any connected controller works, at any time, without choosing one. With two, both work *(call)*.
- When one goes away, what it held is let go. Nothing else changes: a video plays on, and no message shows *(call)*.
- If SDL can't start, Matinee runs without gamepads and logs why.

**Not in front:** the gamepad does nothing unless one of Matinee's windows is the active one, also while a pinned video shows over
another app. What was held when Matinee came to the front, or when the player opened or closed, does nothing until it is
let go: B held to close the player must not also leave the page.

**Screen sleep:** Windows may not count a gamepad as activity. A press that Matinee takes restarts the timer for the screen, once and
without keeping it on *(call)*.

**Steam** can turn a controller into mouse and keyboard presses by itself, so that one press counts twice. Matinee can't tell
these from real ones. The switch below is the way out: with it off, Steam's presses are the only ones. The README says so in a
line or two. In the owner's trial on 2026-12-22 no press came twice.

## The on-screen keyboard

```
┌──────────────────────────────────────────────────────────────┐
│ Search                                                       │
│ blade ru|                                                    │
│                                                              │
│  1   2   3   4   5   6   7   8   9   0                       │
│  q   w   e   r   t   y   u   i   o   p                       │
│  a   s   d  [f]  g   h   j   k   l   -                       │
│  z   x   c   v   b   n   m   .   _   @                       │
│                                                              │
│ A Type  X Delete  Y Space  LT Capital  RT Symbols  ≡ Done  B Close │
└──────────────────────────────────────────────────────────────┘
```

- **Opens** with A on any text box that can be edited, in a dialog too. It never opens for the keyboard or mouse, and by
  itself only with a popup that asks for a name and was opened with the gamepad (the owner, after trying it). If
  a text box gets the focus on arrival, as in search, A is still needed *(call)*.
- **Place:** at the bottom centre, over everything, in Matinee's own look, light and dark. It may cover the box, so it shows the
  box's name and text itself, with the caret; a password as dots *(call)*.
- **Keys:** RT goes from the letters to symbols, two sets of accented letters, and back. LT gives a capital for one letter, on the
  accents too; twice in a row it stays. Movement wraps at the edges. The sets *(call)*:

  | Letters | Symbols | Accents 1 | Accents 2 |
  |---|---|---|---|
  | `1234567890` | `!"#$%&'()*` | `áàâäãåąæçć` | `ăāčďđðēėğģ` |
  | `qwertyuiop` | `+,-./:;<=>` | `éèêëęěíìîï` | `īįıķļľĺłņō` |
  | `asdfghjkl-` | `` ?@[\]^_`{\| `` | `ñńňóòôöõőø` | `œřŕșšśşťțţ` |
  | `zxcvbnm._@` | `}~€£§°«»…–` | `úùûüűůýžźż` | `þūųÿŵŷßŋ¿¡` |

- **Buttons:** A types, X deletes, Y is a space, LB and RB move the caret. Menu is done: it closes and does what Enter does in
  that box (connect, sign in, save, confirm). On the sign-in's user name it goes on to the password instead, still open
  *(call)*. B closes and keeps the text. Closed, the focus is on the box.
- The box keeps its rules, such as the longest name, and search finds while typing.
- A real keyboard can type into the box meanwhile; Esc closes the on-screen one. Keys can be clicked with the mouse; a click
  outside closes it, and does only that *(call)*.
- It closes when its box goes away. Losing the controller leaves it open.
- No word suggestions, no other scripts, no choice of layout.

## Closing Matinee

The menu of the profile button in the rail gets "Close Matinee" as its last entry, for everyone. Without it a gamepad could do
everything but leave: B on Home only goes between the page and the rail.

## Settings

On the Shortcuts page, a card at the top:

- **Use a gamepad:** a switch, on by default, for this PC (an application setting). Off lets go of everything at once and stops
  looking for controllers.
- Below it, the button table in short, as text: it is the only place that explains X.

The player's key help stays about keys *(call)*.

## What still needs a keyboard or mouse

- Giving a shortcut a new key.
- Choosing a profile picture: it opens Windows' own file window. The colours work.
- Pages Matinee opens in the browser.
- In the player: jumping to a percentage and restarting have no button. Seeking does the same.

## Constraints

- `Matinee.Core` stays free of SDL and Avalonia.
- The third-party notices, licence texts and package check cover SDL3 and its C# package.
- The tests need no controller and no SDL, and run on Linux. They send presses in where SDL's would arrive, with a fake clock.

## Behaviours to prove

By automated tests, at the lowest level that can fail for the right reason:

- A held direction repeats at the set times, stops when let go, when the controller goes away, when Matinee isn't in front and
  when the switch goes off. A stick resting at its edge doesn't flicker.
- What was held when Matinee came to the front, or when the player closed, does nothing until pressed again.
- From the gamepad's entry point: moving through a page, a dialog, a dropdown, an item's menu and the filter panel; the ring shows; a
  mouse click hides it.
- A shortcut the user put on a key doesn't fire for the gamepad, and recording a shortcut never takes a gamepad press.
- In the player: Up and Down enter the bars while the keyboard's stay volume; the right stick changes the volume; triggers
  change chapter in the bars.
- X with Up or Down moves a row; X removes a recent search, and never deletes in a text box.
- The keyboard types at the caret, keeps a name's longest length, hides a password, and Done acts as Enter does. Signing in
  works from the first screen on.

By driving the real app against the made-up server, on each screen, in both themes. SDL's made-up controller exists only inside the
program that makes it, so Debug builds, and never Release, take its presses from the `drive-with-fake-server` skill, which
learns steps for them. By the owner,
with the three controllers here, all of which SDL finds: a GameSir (as "Xbox Gaming Device"), a Steam Controller 2, and an 8BitDo
leverless (as "Xbox 360 Controller"). With and without Steam, reconnecting, and Matinee behind another window.

## Delivery

Two PRs, each usable by itself *(call)*:

1. Reading controllers, the buttons on every screen and in the player, the setting and the notices.
2. The on-screen keyboard. It comes before the next release: without it the first PR can't type. Until then A does nothing on a
   text box, where Enter would send the form.

## Left to the builder

Names and types, which thread reads SDL and how often, how the on-screen keyboard is drawn, and its exact sizes and colours.
