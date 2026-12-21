# Playlist management, and one shared drag-to-reorder list

## Intent

Fix up a lineup from Matinee (take things out, change the order, rename it, delete it) without opening Jellyfin web.
Dragging rows works the same in every list because there is **one implementation**: a later change to it applies
everywhere at once (owner's requirement).

## Goals

- `ReorderList` (`src/Matinee.App/Controls`): the only drag-reorder code and the only grip and drop-mark XAML. Used by
  Settings › Home and the playlist page. `HomeRowDrag` goes; Home behaves as before.
- Playlist page: drag or Alt+↑/↓ to reorder, "Remove from playlist" on a row's right-click menu, Rename and Delete in
  the toolbar. The playlist card's right-click menu has Rename… and Delete… too.
- "Add to playlist ›" leaves out playlists the user can't edit, and a deleted or renamed one changes there at once.

Non-goals: sharing playlists with other users; per-row arrow buttons (rejected in #127).

## Approaches (dragging)

- **A (picked): a list control that wraps every row** in a container drawing the grip and the drop mark. A list gives
  its items, a row's key and how to move a row, and nothing else.
- B: an attached behaviour on a plain ItemsControl. The grip and mark would still be copied into each row template.

## Owner's decisions

- A reorder shows at once; when the server refuses, the row goes back and a notice says so.
- Remove takes the item out at once; the notice has **Undo**, which puts it back where it was.
- Rename and Delete in both places. Delete asks first, in the in-window dialog.

## What Jellyfin does (source of 10.10 and 10.11)

- Move and Remove take the playlist **entry id** (`PlaylistItemId`). The server now skips a title that's already in the
  playlist; in an older playlist with one twice, both share an entry id, so removing one removes both.
- Move's index counts every entry the user may see, including those Matinee leaves out (music). So Matinee says "after
  that entry" and the index comes from the server's list at that moment.
- 10.10.3–10.10.7 put an entry one place too low when moving down and can't move one to the top. After a move the
  order is read back and corrected with further moves, which needs no version check.
- `GET /Playlists/{id}/Users/{me}` says whether the user may edit (404/403: no). `fields=CanDelete` says who may delete
  (owner or administrator). `DELETE /Items/{id}` answers 401, not 403, when refused: that must not sign the user out.
- Rename is `POST /Playlists/{id}` with only `Name`: null fields are left alone.

## Rules

- Edits on a page go to the server one at a time, in order. After a failure the ones still waiting are dropped, the page
  shows the last order the server confirmed, and it reloads if the server answered.
- Undo puts the item after the nearest entry that was above it and is still there.
- Alt+↑/↓ moves the row under the mouse or the focused one, whichever was used last, and keeps moving that row until
  the mouse moves.
- A list that can't be edited shows no grip and ignores drags and Alt+arrows.
- While dragging within 48 px of the scroll viewer's top or bottom edge, the list scrolls.
