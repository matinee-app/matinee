# Keyboard navigation: design

The owner approved the approach on 2026-12-22, including Tab by group and the rail as a side area. Items marked *(call)*
were decided while writing.

## Intent

Every screen, gallery and the player can be used fully with the keyboard, as polish for 1.0: visible focus, a Tab order
that follows the picture, arrows, and context menus. The same work is the groundwork for gamepads on a home theatre PC.

Today, from the code and a headless probe of the real window:

- Nothing is focused at start, after opening a title, after going back or after the player closes. The next Tab starts at
  Settings in the rail. With five libraries, the rail is ten stops before the page.
- Right on a Home card threw focus to Settings: the card left the tree and focus was lost with it.
- Tab reached 4 of 12 cards in a Home row, because only built cards exist. In a library it visits every title before A–Z.
- Cards show focus only with the default outline, not with their hover look.
- The Menu key opens a card's menu; Shift+F10 doesn't. "Hide this row" on Home needs a right-click.
- The player's buttons can't take focus, on purpose. The episode menu has no keyboard route.

## Goals and limits

- Everything the mouse can do has a keyboard route: directly, through a card's menu, or by an existing shortcut.
- Focus is never lost and never jumps somewhere unrelated.
- Mouse use looks and behaves as it does now.
- Player shortcuts, including changed ones, keep working.
- Not included: gamepad input, a TV layout, an on-screen keyboard, changes to which shortcuts exist, focusable play
  buttons on cards.

## Approaches

**How to build it**
1. **Chosen:** one small shared navigation layer that takes actions and knows each screen's groups. It costs a
   foundation first; then every screen behaves alike and a gamepad only has to send the same actions.
2. Avalonia's XY focus everywhere: little code, but it can't reach cards that aren't built. In an earlier test on a
   1,000-title grid, a quick second Down jumped to the sort box.
3. Code per page, as Search and the profile picker have now: quick for one page, but the pages drift apart.

**Rail and page**
1. **Chosen:** the rail is a side area, entered with Left from the page's left edge.
2. Tab or F6 only: simple, but has no natural gamepad equivalent.
3. A rail hidden until called: good on a TV, too big a change for the mouse.

**Tab**
1. **Chosen:** Tab moves between groups, arrows inside them.
2. Tab through every card: a 600-title library takes 600 presses to pass.

## Design

### Actions

The layer works in actions: up, down, left, right, next group, previous group, page up, page down, first, last, select,
menu, back. Keys are translated to actions in one place. A gamepad would later send the same actions; nothing else
should have to change for it.

| Key | Action |
|---|---|
| Arrows | move |
| Tab, Shift+Tab | next, previous group |
| Page Up/Down, Home, End | page and ends, in grids, rows and lists |
| Enter, Space | select |
| Menu key, Shift+F10 | menu |
| Esc | back |

- The order for a key is: dialog, open menu or dropdown, player, shortcuts, the focused control, navigation.
- Keys with Ctrl or Alt are never navigation. Alt+Up/Down keeps moving rows in reorder lists.
- The player takes fewer keys: see Player.
- Navigation does nothing while the Shortcuts page is recording a key.

### Groups

A group is one Tab stop that remembers its last focused item. Groups are the rail, a toolbar, each card row, a grid, a
list, a set of links, the A–Z bar and the Settings categories. Separate buttons outside a toolbar and form fields are
stops of their own. Tab follows the visual order, top to bottom and left to right, and wraps at the ends *(call)*.

Within the page, arrows go to the nearest item in that direction and can cross from one group to the next:

- **Card row:** Left and Right step through every card, built or not. Up and Down go to the neighbouring group. Entering a
  row lands on its remembered card, or on the visible card nearest to where you came from if it has none.
- **Grid:** Up and Down keep the column; a shorter last line gives its last card. Page Up/Down moves by one screen of
  lines, Home and End go to the first and last title. A press on a card that is still loading keeps its place by index, so
  fast or held keys never leave the grid by accident.
- **Up from a grid's or row's first line** goes to the page's controls above it.
- **A–Z bar:** Right from the last column enters it. Enter jumps and moves focus to the first card of that letter *(call)*.
- Movement stops at the ends; only Tab wraps.

Controls that use arrows themselves:

- A closed dropdown lets arrows pass without changing its value. Enter or Space opens it.
- In lists where a choice acts at once (years, tracks, speed, aspect ratio), arrows only move the highlight. Enter picks.
  Otherwise moving through the audio tracks would switch each one, and the speed menu would close on the first arrow.
- A slider takes Left and Right; Up and Down leave it.
- A text box keeps Left, Right, Home and End for the caret; Up and Down leave it.

The focused item is always scrolled fully into view, with part of the next line or card showing.

### Rail

- Left at the page's left edge enters the rail, on the current page's entry. A held Left stops at the edge: entering needs
  a new press.
- Up and Down go through every entry in visual order, from the open/close button to Settings.
- Right returns to where you were in the page.
- Enter on a page's entry opens it and moves focus into it. On the entry that is already selected, it goes to that entry's
  bottom page as now, and focus returns to the last item there, so the scroll position stays *(call)*. Enter on the
  open/close button or Refresh leaves focus there.
- While the rail is closed, a keyboard-focused entry shows its name at once in its tooltip *(call)*. The rail doesn't open
  by itself: that would move the page.
- The profile and server menus open with the current choice focused, and give focus back to their button.
- Esc goes back when there is a page to go back to. On a top-level page it moves to the rail, and in the rail it returns
  to the page.
- The rail is one Tab stop, before the page's Back button.

### Where focus starts

| Screen | Start |
|---|---|
| Home | First card of the first row |
| Library, collection, genre, person | First card |
| Movie or episode | Resume, else Play |
| Series | Play all |
| Season | Continue, else Play all |
| Playlist | Play all, else the first row |
| Search | The search box, as now |
| Settings | The open category |
| Sign-in, profile picker, profile editor, dialogs | As now |
| A page that failed to load | Retry |
| An empty page | Its first control, else Back, else the rail |

- **Arrived by keyboard:** the start is focused as soon as it exists. While the page loads, another key press by the user
  wins, and focus isn't pulled away afterwards.
- **Arrived by mouse, or at app start:** nothing is focused. The first arrow or Tab press focuses the start, or the first
  card in view if the page was scrolled, and does nothing else. This keeps a stray Space from starting a video.
- After a click, navigation goes on from what was clicked if it can have focus. If the click opened another page, that
  page's start wins, also when the clicked control is still there, as a rail entry is *(call)*.
- **Going back or closing the player** returns to the card or button you left. Cards are found again by item, not by
  control, because pages may reload. With the mouse, that place is remembered but not shown until a key is pressed.
- **The focused item goes away** (marked watched, removed, row hidden, refresh): focus goes to the item now in its place,
  else the one before it, else the neighbouring group, else the page's start.

### Focus look

- A keyboard-focused card has the hover look plus a clear ring around the picture, but not the play button: Enter opens the
  title, so the button would promise the wrong thing *(call)*. The ring reads on both themes and over
  bright artwork, and isn't cut off at the edges of a row.
- Buttons, links, rail entries, switches and list rows share one ring style. The profile tiles keep their own.
- It shows only for keyboard focus, as Avalonia's `:focus-visible` does.

### Menus

- The Menu key and Shift+F10 open the focused item's menu next to it. Closing it gives focus back.
- Cards that show a play button on hover get "Play" at the top of their menu. Cards on Home get "Hide this row" at the end.
  The row title's right-click menu stays.

### Settings and forms

- Up and Down move through the categories without opening them. Enter opens one and moves into its first control. Right
  moves into the open one. Left from its controls returns to the list, and Left again enters the rail.
- Up and Down go from row to row; Left and Right between the controls in one row. A slider keeps Left and Right, so it is
  left with Up, Down or Shift+Tab.
- Reorder lists: Up and Down go from row to row, Alt+Up/Down moves the row as now.
- Sign-in, the profile editor, dialogs, the update banner and the notice's button follow the same rules. A dialog keeps
  focus inside, and gives it back when it closes.

### Search

It keeps its behaviour: Down from the box, Delete on a recent search, typing from anywhere goes to the box, Esc steps back
to the box and clears it. Its own arrow code is replaced by the shared layer where that does the same.

### Player

Two states. **Watching** is as today: arrows seek and set the volume, and every shortcut works. **In the controls** is new:

- Tab shows the controls and focuses Play/Pause, or enters a card that is up (reconnecting, connection error, up next) on
  its main button.
- Left and Right move along the bar. Up and Down move between the top buttons, the skip or undo button when shown, the
  seek bar and the bottom row. Tab moves between those groups.
- On the seek bar, Left and Right seek by the usual step, and Enter plays or pauses. On the volume slider Up and Down change
  the volume by the usual step, and Left and Right go on along the bar: Fullscreen is beyond it.
- Enter presses the focused control. This state takes only the plain arrows, Tab, Shift+Tab, Enter and Esc, whatever
  the user has set the arrows to. Every other key keeps its shortcut: Space is play/pause, Page Up/Down change chapter
  *(call)*.
- Esc returns to watching. The next Esc does what it does today.
- The controls hide after the usual time without a key or mouse movement, which also returns to watching. They stay in
  the cases they do now, such as while paused or in a menu.
- Focus on a card, or on the skip or undo button, doesn't time out: it stays until that goes away, even if the bars hide.
  Otherwise Enter on Cancel, pressed a little late, would play the next episode *(call)*.
- Clicking a control never enters this state, and any click leaves it, so Space and the arrows keep their meaning for mouse
  users.
- A card that comes up doesn't take the focus. When the focused card, skip or undo button goes away, focus goes to a card
  that is up now, else back to watching. When a button in a bar goes away, its neighbour gets the focus.
- Over the keyboard shortcuts panel, Up and Down scroll it, Enter and Esc close it.

While a menu is open, by mouse or keyboard, those same keys belong to it, and Space is still play/pause. It opens with the current choice focused. In the
episode menu Enter on a season folds it and on an episode plays it. Esc closes the menu and returns to its button if it was
opened by keyboard, else to watching.

Enter with nothing focused still skips an intro or plays what's next.

**Actions without a key.** The player takes actions apart from keys, for a gamepad. In the controls, cards and menus an action
does the same whichever device sent it, and nothing there needs Tab or a letter key. While watching, the keyboard's arrows
stay shortcuts, and an action sent by something else does this:

| Action | While watching |
|---|---|
| Up | Shows the controls and focuses the first of the top-right buttons |
| Down | Shows the controls and focuses Play/Pause |
| Up or Down with a card up | Focuses the card's main button |
| Left, Right | Seek by the usual step |
| Select | Skips, plays what's next or tries again when that is on offer; else plays or pauses |
| Back | The same as Esc |
| Page up, page down | Previous, next chapter |
| Next group | The same as Tab |

After the player closes, focus shows on the page if the player was closed with a key, or if the last thing in it was a
navigation key or a gamepad's action, not a click.

## Risks to settle first

- The player's controls are in a second window that is never activated, while keys often arrive in the main one. Focus and
  its ring must work there without breaking what `OverlayLink` does for activation and fullscreen. Try this on real
  Windows before building the player part. *(Tried on 2026-12-22: they work. The part 3 plan has the details.)*
- Focusing a card that isn't built yet: it must be scrolled to and built first, also while keys repeat quickly.
- The card that leaves the tree on Right on Home: find the cause before working around it.

## Delivery

Three PRs, each complete for the screens it covers:

1. The navigation layer, the rail, starting and restored focus, the focus look, menus, and the browsing pages (Home,
   library, series, season, details, playlist, search).
2. Settings, sign-in, profiles, dialogs, the update banner and the filter menu.
3. The player.

## Behaviours to prove

By automated tests, at the lowest level that can fail for the right reason:

- Arrows reach every card in a long row and a large grid, also with repeated presses before a layout.
- A held Left stops before the rail; a new press enters it.
- Back, and closing the player, return to the same item, also after the page reloaded.
- Arriving by mouse focuses nothing until a key is pressed, and that press activates nothing.
- Removing the focused item leaves focus on a neighbour.
- Arrows don't change a closed dropdown or pick a track or speed.
- Tab passes a large grid in one press.
- In the player, shortcuts other than the keys the controls take work in both states; focus on Cancel outlasts the
  timeout; and clicking a button doesn't change what Space does.

`TabReachesLibraryCardsBeyondTheScreen` and `TabReachesEpisodesBeyondTheScreen` prove the old Tab behaviour. The arrow tests
replace them, still covering cards beyond the screen. `TabWalksTheRowsAsShownThenLeaves` changes with reorder lists.

By driving the real app, for each PR: every screen in the table with the keyboard only, both themes, a small and a large
window, and slow loading. A throwaway fake Jellyfin server in the scratchpad, never committed, provides the data. Where it
falls short, a copy of the owner's data may be used through the `run-dev-build` skill. That copy talks to their real server
with their real sign-ins, so on it: browsing only, with no playback, watched or favourite changes, edits, sign-outs or
profile removals.

## Left to the builder

The layer's shape and names, how groups are declared in XAML or code, the ring's exact thickness and colours, and how
far XY focus is reused inside simple groups.
