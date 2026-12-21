# Drag to reorder: design

Approved by the owner on 2026-12-21.

## Intent

Reordering in Matinee should feel like dnd-kit: grab a handle, carry the real row, see a ghost where it will land, and
have the other rows slide out of the way. While dragging, it is always clear what letting go will do. The first version
(`Controls/ReorderList`) shows only a line, and shows it in places where a drop does nothing.

## Goals

- A drag starts only from the row's handle.
- The dragged row itself is shown, lifted, under the mouse.
- A ghost (a faded copy) shows the exact place it would land.
- The other rows slide aside, animated.
- No mark ever promises a move that wouldn't happen.
- One implementation, used by Settings › Home and playlists; the pages keep only `ItemsSource`, `Source` and a template.
- Tests drive it with real (headless) mouse input.

## Non-goals

Dragging between lists, horizontal lists or grids, dragging several rows, changes to Alt+↑/↓ or Tab, changes to how a
move is saved (`IReorderSource` stays as it is).

## Constraints

- Playlists use a `VirtualizingStackPanel`: the dragged row's container may be recycled while the list scrolls. Nothing
  shown during a drag may depend on that container.
- Rows may differ in height.
- No new dependency.

## Approaches

1. **Extend our own list** (picked): keeps virtualization, the keys, focus and edge scrolling; real mouse input in
   tests. We own the animation code.
2. **Sortable.Avalonia 2.4.1** (MIT, Avalonia 12): handles, animation and auto-scroll, but virtualizing panels are an
   open request there, so playlists would have to create every row.
3. **Keep the system's drag and drop and add visuals**: smallest change, but made for dragging between apps, and
   headless tests can't start a real one.

## Behaviour

- **Start:** press the handle and move a few pixels. A plain click does nothing.
- **During:** the lifted row moves up and down only. The ghost starts in the row's own place. A row slides when the
  lifted row passes its middle, over about 150–200 ms. Near an edge the list scrolls, as today.
- **Let go:** the move is made at once, and the lifted row glides into the ghost's place on top of it. (Changed while
  planning from "glides, then moves": leaving the page during the glide would have lost the move.) Back where it
  started: nothing is moved or saved. Letting go off to the side drops at the ghost too (this used to cancel).
- **Cancel:** Esc, the window losing focus, losing the mouse capture, the list changing, `Source` changing or the list
  leaving the window. Everything goes back and nothing is saved.
- **Unchanged:** Alt+↑/↓ (after a drop it goes on with the dropped row), Tab order, saving.

## How

- The control captures the mouse itself instead of using the system's drag and drop.
- Where the row lands and how far each row slides is worked out in a small class without UI.
- The control owns the mouse, the scrolling, the pictures and the animation.

Left to the builder: how the lifted row and ghost are drawn, exact durations, easing and shadow.

## Testing

- Unit tests for the landing and sliding rules, with rows of different heights.
- Headless tests with real press, move and release: plain and virtualized lists, scrolling, every way to cancel, and
  both pages.
- Smoothness and look: the owner, in a dev build.
