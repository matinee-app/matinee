# Better search: type filter, recent searches, keyboard

## Why

Search should get you to a title in a few keystrokes, TV-app style: type, arrow to it, Enter. Today collections and
people never show up, one shared cap of 40 lets episodes crowd out movies, arrows do nothing, and every search starts
from a blank box.

## Goals

- Filter results by type: All, Movies, Shows, Episodes, People, Collections.
- Collections and people appear in results (today the server is asked for collections but the page drops them; people
  aren't asked for at all).
- Recent searches per signed-in account, shown when the box is empty, each removable.
- Full keyboard use: arrows through results, Enter opens, Esc steps back toward the box, Ctrl+L focuses the box.

## Non-goals

- Arrow-key navigation anywhere but the search page (library grids, home rows stay as they are; another session is
  working in `Features/Library`).
- Search suggestions, fuzzy matching, or search history beyond 5 entries.
- Remembering the type filter.

## Anti-goals

- A remembered filter that silently hides results on the next visit.
- Recent searches littered with half-typed fragments ("the m", "the ma").
- Breaking the global Esc/back, Alt+Left or Ctrl+F behaviour elsewhere in the app.

## Decided with the owner

### Type filter

- A chip row above the results: **All · Movies · Shows · Episodes · People · Collections**. Shown while a search is
  active (query of 2+ characters); hidden when the box shows recent searches.
- Every visit to the page starts at **All**; the choice is not remembered (not per profile, not per session). Changing
  the chip keeps the query and searches again at once (no debounce).
- **All** shows grouped results as today, in this order: Movies, Shows, Episodes, Collections, People. Movies, Shows,
  Collections use poster cards; Episodes landscape cards (as today); People use the existing `PersonCard`.
- A single type shows just that group, with a larger cap.
- "Nothing found." when the chosen filter has no results.

### Fetching (approach 1A)

- **All** sends one request per type at once: Movie, Series, Episode, BoxSet (each capped at 24) plus a people search
  (capped at 24). Jellyfin's own web client does the same; it stops episodes crowding the other types.
- **One type** sends one request for that type, capped at 100.
- A new keystroke or chip change cancels everything in flight (as the 300 ms debounce does today).
- If any request of an All search fails, the page shows the error as today (unreachable server → the error message;
  401 → the session guard).

### Recent searches (approach 3A)

- Saved only when a result is **opened** from a search (click or Enter on a card, movie/show/episode/collection/person).
  The saved text is the trimmed query.
- At most **5**, newest first. Searching the same thing again (case-insensitive, trimmed) moves it to the top instead of
  adding a duplicate; the newest spelling wins.
- Shown when the box is empty (fewer than 2 characters typed counts as empty). Click or Enter on one puts it in the
  box and runs it at once. Each has an ✕ to remove it (Delete key on a focused one does the same), and a "Clear all"
  link removes them all.
- Kept in `recent-searches.json` in the signed-in account's folder (`ProfileStore.AccountDirectory`), next to
  `grid-state.json`. Switching profile or server shows that account's own list.

### Keyboard (approach 2A)

Arrow movement uses Avalonia's built-in directional (XY) focus over the page, so it handles wrapping rows of different
widths and the gaps between groups. A little code in `SearchView` handles the rest:

- **Down in the box** → the chips (when results show) or the first recent search (when the box is empty).
- **Left/Right on the chips** → the neighbouring chip; Down → into the results.
- **Arrows in the results** → the nearest card in that direction, across group boundaries; Up from the top row →
  the chips, Up from the chips → the box.
- **Enter** on a card opens it (and saves the search). Enter on a chip selects it. Enter on a recent search runs it.
- **Esc**:
  - focus on a card, chip or recent search → back to the box, text kept and selected;
  - in the box with text → clears it (recent searches show again);
  - in an empty box → not handled by the page, so the global Esc/back runs as today (Search is a root page, so it does
    nothing).
- **Typing a printable character while a card, chip or recent search has focus** → focus goes to the box and the
  character is appended to the query (caret at the end).
- **Up from the first recent search** → the box. **Delete** on a recent search removes it.
- **Ctrl+L** while the search page is the current page (anywhere in the shell, like Ctrl+F; not while a dialog or the
  player has the keyboard) → focus the box with its text selected. On any other page Ctrl+L does nothing.

## Constraints

- Avalonia 12.2, MVVM (CommunityToolkit), tests with xUnit and Avalonia headless (see `tests/Matinee.App.Tests`).
- Keep `Matinee.Jellyfin` changes to the search call (another session edits the items query).
- Shared card code (`CardRow`, cards, `ICardActions`, `PersonCardViewModel`) stays backward compatible.
- The global key handling in `MainWindow.axaml.cs` keeps working: the page only marks Esc handled when it acted on it.

## Approaches considered

1. **Fetching for All**: (A, picked) one request per type plus people, each with its own cap; (B) one items request
   capped at 60 plus one people request: fewer requests, but crowding remains. A picked because crowding is one of the
   problems being fixed, and the cost is ~5 small cancellable requests per pause in typing.
2. **Arrow keys**: (A, picked) Avalonia's built-in XY focus; (B) a hand-written nearest-card search. A picked as less
   code for the same behaviour; B is the fallback if XY focus misbehaves (for example skipping the chips).
3. **Where recents live**: (A, picked) the account folder, next to grid state, so they follow the server they were run
   against; (B) the profile folder, shared across its servers.

## Builder's calls (marked as such)

- **Server API shape** (builder's call): `IMediaServer.SearchAsync(string query, SearchKind kind, int limit, ct)` for
  titles, with `SearchKind { Movie, Series, Episode, Collection }`, and
  `IMediaServer.SearchPeopleAsync(string query, int limit, ct)` returning `IReadOnlyList<Person>` (Jellyfin `GET
  /Persons?searchTerm=…&userId=…&limit=…`, photo from the primary image tag; `Kind = Actor`, `Role = null`). The old
  `SearchAsync(query, limit, ct)` is replaced; only `JellyfinServer` and the test fake implement the interface.
- **Saving on open** (builder's call): the search page hands its cards an `ICardActions` wrapper that records the query
  and then delegates to the shell, and its person cards an open callback that does the same. No change to the card
  classes.
- **Store** (builder's call): `RecentSearchStore` in `Matinee.Core` (lenient read: missing or corrupt = empty list;
  writes atomic via `AtomicJsonFile`, failures swallowed, like `GridStateStore`). Kept in memory after the first read so
  the UI never waits on the disk; writes go off the UI thread in call order. Made per account in
  `AppServices.UseSession` and passed in `ShellContext` as an optional member (default null = no recents), so existing
  constructions still compile.
- **Ctrl+L** (builder's call): a `KeyBinding` in `ShellView` next to Ctrl+F, bound to a shell command that calls
  `RequestFocus()` only when the current page is the search page.
- Chip look: the app's existing toggle/pill style if one exists (the library toolbar), else a simple `ToggleButton`
  row styled to match.
