# Side rail: design

Approved by the owner on 2026-12-22. Items marked *(call)* were decided while writing and approved with the rest.

## Intent

Make the rail easy to read and use before 1.0, also with many libraries or several of one type. Today:

- an entry shows only its library type's icon, so two movie libraries look the same;
- the order is the server's, so Playlists can sit between two movie libraries and Search moves with the library count;
- the list scrolls with no hint that there is more;
- Back appears at the top when needed and pushes every entry down.

## Goals and limits

- Libraries can be told apart by name, put in the user's order, and hidden.
- Icons don't move while browsing, or when the rail opens or closes.
- Not included: custom icons per library, reordering in the rail itself, a keyboard shortcut for opening the rail,
  arrow-key navigation, Matinee's own title bar.

## Approaches

**Telling libraries apart**
1. **Chosen:** a rail that opens to show names. Handles long names and many libraries; costs the page some width.
2. Names under slim icons: always visible, but fewer entries fit and names are cut at about 10 characters.
3. One icon per type with a menu: compact, but one more click for the most common action.

**Back**
1. **Chosen:** over the page's top left corner. The rail stays still. (First in the empty left margin; the owner found that
   too small and too close to the edge.)
2. A permanent slot in the rail: no movement, but takes a library's space and is dimmed on every root page.
3. A bar above the page or a custom title bar: takes height from every page, or brings back what #112 removed.

## Design

### Layout

From top to bottom:

1. the open/close button
2. Home, Search
3. divider, then the libraries (movies, shows, other)
4. divider, then Collections and Playlists
5. divider, then profile and server
6. divider, then Refresh and Settings

Parts 3 and 4 scroll together; the rest is always visible. In a window lower than about 640 px, Home and Search scroll
with them, so that libraries keep some room (added after the review, at the owner's request). An edge of the scrolling part fades when there is more in that
direction. A group with nothing to show has no divider.

### Slim and open

- Slim is 72 px wide, as today. Open is about 220 px *(call)*, with the name beside each icon; long names end in "…".
- The icons of Home, Search, the libraries, Refresh and Settings have the same position in both states.
- Slim keeps the names **under** the profile and server buttons. Open shows them beside the picture and the badge, and the
  room under those closes up, so these two move a little. Open, they have the same height and spacing as every other entry.
- The user's click slides the rail in about 0.2 s, with Avalonia's own transitions. A change of the window's width doesn't.
- An entry's name is its tooltip when slim. When open, only a cut-off name has a tooltip *(call)*.
- The rail starts open. The choice is a personal setting, so each profile has its own. Besides the button, it is a
  switch in Settings › Side rail *(call)*.
- In a window narrower than about 960 px *(call)* the rail is slim and the button is disabled, with a tooltip that says
  why *(call)*. The saved choice doesn't change, and the rail opens again when the window is wide enough.

### Order and visibility

- A new category, Settings › Side rail *(call)*, among the personal ones. It has two lists, "Libraries" and
  "Collections and playlists", each with check boxes and dragging like the Home rows (`Controls/ReorderList`), and
  "Reset to default". An entry can't move from one list to the other.
- Home and Search are fixed and not listed.
- The default is every library shown, in the server's order within its group. A new library appears at the end of its
  group.
- The choices are saved per account in `rail-layout.json`, beside `home-layout.json`, by the same rules: choices for
  libraries that are missing now are kept, and a file that can't be read right now is never overwritten. Share the code
  with the Home layout rather than copy it.
- A change shows in the rail at once. The saved order is applied when the rail is first filled, so entries never appear
  in one order and jump to another.
- Hiding only affects the rail. Home rows and search results stay.
- Right-clicking a library offers "Hide from rail" and "Customize rail…", which opens Settings › Side rail.
- Hiding the library that is open leaves its page open; no entry is selected until the user picks one *(call)*. If the
  choices can't be read, "Hide from rail" changes nothing and says so in a notice *(call)*.

### Back

- One 48 px button with the app's usual rounded corners, drawn by the shell over the page area, at the pages' own
  margins: 40 px from its left, in line with the content below, and 32 px from its top.
- It shows only when there is a page to go back to, also while a page loads or shows an error, always in the same place. It
  doesn't scroll: on season and playlist pages the list passes under it.
- On pages without a backdrop the title starts to the right of it and is centred on it.
- It is a solid dark colour, lighter under the pointer, so text that scrolls under it never shows through.
- The library header moves its sort and filter tools to a second row when they don't fit beside the title.
- The update banner pushes it down together with the page.
- It replaces the rail's Back button. Esc, the player's Back and the sign-in screens' Back stay as they are.

## Behaviours to prove

Chosen and written by `tests/CLAUDE.md`; this list isn't a number of tests.

- The saved order and hidden libraries apply within each group; new libraries come last; missing ones keep their choice.
- A locked layout file isn't overwritten.
- Changing the rail, or refreshing the libraries, never reloads or replaces the open page.
- Each profile keeps its own open or slim choice, and a narrow window doesn't change it.
- Back shows on pushed pages only and goes back. The two existing tests for the rail's Back button move to the new one.

The owner checks the look: bright backdrops, many libraries, long names, the narrow window, opening and closing.

## Left to the builder

The exact widths, fade and hover states, whether opening is animated, and how the Home layout code is shared.
