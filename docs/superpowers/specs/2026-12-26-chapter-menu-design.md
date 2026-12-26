# Chapter menu and chapter names on the progress bar

## Why
Videos often come with named chapters. The player marks them on the progress bar and can step through them, but a name
shows only for a moment after a jump, and a chapter's start time shows nowhere. The owner wants an easy way to see what
the chapters are called and where they start.

## Goals
- A **chapter menu** in the bottom bar: every chapter's name and start time, and a jump to any of them.
- The **chapter's name in the progress bar's preview**, between the picture and the time.
- The menu works with the mouse, the keyboard and a gamepad, like the player's other menus.

## Non-goals
- Pictures for chapters, the current chapter's name beside the clock, a shortcut key for the menu, a setting, editing
  chapters.
- What the chapter keys and buttons do, intro and credits detection, and the marks on the progress bar stay the same.

## Rules

**Both**
- They show only when the video has at least two chapters, the rule the previous/next chapter buttons already follow.
- Chapters are in order of start time. One without a name is "Chapter 3", by its place in that order, as in the notice
  after a jump.
- The chapter at a position is the last one that starts at or before it. Before the first chapter there is none.

**Menu**
- A bookmark button, "Chapters", just left of the Episodes button's place. The icon is drawn by hand in
  `Theme/Icons.axaml`.
- A row is the name on the left and the start time on the right, without a number. The times use the clock's
  format.
- Every row is one line: a long name is cut off with "…". Pointing at a cut-off name shows all of it in a tooltip, and the
  row the keyboard or gamepad is on shows its whole name, over more lines when it needs them.
- The current chapter's row has the episode menu's accent tint. It follows playback while the menu is open.
- The menu opens scrolled to the current chapter, with the focus there for the keyboard and gamepad. It fits the window
  and scrolls when the list is long. Later chapter changes move the tint, not the scroll position or the focus.
- Picking a chapter goes to its start, shows the usual notice and closes the menu. Picking the current one goes back to
  its start. It counts as a deliberate seek, as with the chapter keys: no automatic skip where it lands. The tint goes by
  that seek's target until it lands.
- When another video starts while the menu is open, the list becomes that video's. If it has fewer than two chapters, the
  menu closes.

**Preview**
- The name is above the time, on one line, cut off with "…" at the preview's width. It shows while hovering and dragging,
  also when there is no picture.
- Before the first chapter, or with fewer than two, the preview looks as it does today.

**Narrow windows**
- The bar has no room to spare at 720, the smallest width. There the previous and next chapter buttons hide and the menu
  button stays, since it reaches every chapter. Page Up/Down and the gamepad's triggers still work.
- The extra button also moves the two existing limits up by its width of 40: the volume slider from 820 to about 860, and
  "Ends at" from 960 to about 1000. The chapter buttons hide below about 740. The layout test settles the exact numbers.

## Approaches
- **A menu button and the name in the preview (picked).** The menu answers "what is in here, and where"; the preview
  helps while scrubbing. It costs one more button in a full bar.
- **Only the name in the preview.** The smallest change, but a chapter has to be hunted for, and only with the mouse.
- **The chapter's name beside the clock, opening the menu.** Always in view, but its width changes with the name and it
  takes the most room in the bar.

## How it fits the code
- The server already sends names and start times with the video (`PlaybackSource.Chapters`), so nothing changes in Core or
  `Matinee.Jellyfin`, and there are no new requests.
- `PlayerViewModel` provides the rows, the current one, the jump and the preview's name. Naming and the jump reuse what the
  chapter keys use, so the menu, the preview and the notice can't disagree.
- `PlayerOverlayView` gets the button and its flyout. The rows are buttons, as in the episode menu, not a selection list:
  playback moves the current row, and that must never count as a pick. The flyout joins every place that lists the
  player's menus, so Esc, the wheel, the focus and keeping the controls up work as for the others.
- `docs/guide.md` mentions the menu and the names in the preview.

## Behaviours to prove
- The menu's rows have the right names, times and order, with unnamed and unordered chapters.
- The current row follows playback, and goes by the target of a seek that hasn't landed.
- Picking a row seeks to that chapter's start and closes the menu; playback moving into another chapter never seeks.
- A long name is cut off in the menu, with a tooltip only then, and shown in full on the focused row.
- The preview names the chapter under the pointer, and none before the first chapter or with fewer than two.
- Another video replaces the list, and closes the menu when it has fewer than two chapters.
- The menu opens on the current chapter with the keyboard, and Back closes it.
- Every button fits at each width limit, with the chapter buttons hidden only below theirs. `PlayerBarLayoutTests` covers
  this for today's bar and is extended.

`tests/CLAUDE.md` decides which of these need a new test and at what level.

## Left to the builder
The menu's width and spacing, the bookmark's exact shape, and the exact width limits.
