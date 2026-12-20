# Home customization — design

Regrade item 16. Status: approved in conversation (2026-12-20); this document writes it down.

## Intent

Let each person shape their own Home page: put the rows they use first, hide the ones they never open from Home, and
add favorites rows. Home should open on what *they* watch instead of making them scroll past libraries they don't
browse from there.

## What exists today

`HomeViewModel` loads, all at once: **Next Up** (landscape cards), **Continue Watching** (landscape, minus anything
already in Next Up), then **"Recently added in &lt;library&gt;"** (poster cards, 16 items) for every library except
Collections, in rail order. Empty rows are hidden. The order is fixed in code and XAML (two fixed blocks plus an
`ItemsControl` of `HomeRow`).

So "a Latest row per library" already exists; this work makes the existing rows movable and hideable and adds
favorites rows. Nothing new is needed on the Jellyfin side: the library grid's Favorites filter
(`LibraryQuery.FavoritesOnly`) already asks the server for favorites.

## Goals

- Every Home row can be reordered and hidden, Next Up and Continue Watching included.
- A **"Favorites in &lt;library&gt;"** row per library (the user picked per library over one mixed row), **hidden by
  default**.
- Edited in **Settings › Home**, plus **right-click a row's title on Home → "Hide this row"** (the user's choice).
- The layout is kept **per server account** (so per profile, and per server within it).

## Non-goals

- No "Edit Home" mode on the Home page itself (rows are dragged in Settings › Home only).
- No new row kinds beyond favorites (no genre rows, no "because you watched").
- No per-row item counts, card shapes or sorting options.
- No syncing the layout to the server (Jellyfin's display preferences are not used).
- No row for Collections (unchanged: a request per start for little use).

## Anti-goals

- A hidden row must not cost a request: hiding things must never make Home slower.
- Editing the layout must not touch `settings.json` or the personal/application split from #110.
- A broken or hand-edited `home-layout.json` must never break Home: it falls back to the default layout.

## Where it's stored

`home-layout.json` in the account's folder (`Profiles.AccountDirectory(account.Id)`), next to `grid-state.json` and
`recent-searches.json`. An account lives inside one profile, so this is per profile and per server. Removing an account
(#111) removes its folder and the layout with it.

The user picked this over keeping it in the profile's `settings.json` keyed by account: it matches the other
per-account stores and leaves the settings model untouched.

### Row ids

| Row | Id |
|---|---|
| Next Up | `next-up` |
| Continue Watching | `continue-watching` |
| Recently added in X | `latest:<libraryId>` |
| Favorites in X | `favorites:<libraryId>` |

### File shape

An ordered list; only rows the user has a choice for need be in it, but Matinee writes every row it showed in
Settings:

```json
{ "rows": [ { "id": "latest:abc", "visible": true }, { "id": "next-up", "visible": true }, … ] }
```

### Resolving the layout

Given the available rows (built from the server's libraries) and the saved list:

1. Saved entries whose id is available come first, in saved order, with their saved visibility.
2. Every available row not in the file follows, in **default order** with its **default visibility**. So a library added
   on the server later shows up at the end, its Recently added row visible and its Favorites row hidden right after it.
3. Saved entries whose id isn't available (a library that's gone, a row kind from a newer version, e.g. a future
   playlists row) are not shown, but **are kept** when the file is written again, after the shown rows. A library that
   comes back gets its old place-ish back (at the end of the saved order) and its old visibility.

**Default order and visibility** (also what Reset restores): Next Up, Continue Watching, then for each library in rail
order: Recently added (visible), Favorites (hidden).

A missing, unreadable or corrupt file = no saved entries (the default layout). Duplicate ids: the first wins. Unknown
JSON members are ignored.

## Home page

- Builds the available rows, resolves the layout, and **requests only the visible rows**. Requests still start
  together, and a failure in one is still observed with the others (as today).
- Shows the rows in layout order; an empty row stays hidden (as today).
- Next Up and Continue Watching keep landscape cards and the Next Up de-duplication of Continue Watching. The
  de-duplication only applies when Next Up is visible (if Next Up is hidden, Continue Watching shows everything).
- **Favorites in X**: `GetLibraryItemsAsync(library, FavoritesOnly, sort DateCreated descending, limit 16)`, poster cards.
  For a shows library that lists favorite series (what the library grid lists). Jellyfin keeps no "date favorited", so
  newest on the server first is the sort.
- Home's rows become one list of row view models (title, row id, cards, card shape). The XAML becomes one
  `ItemsControl` that picks the landscape or poster `CardRow` per row.
- **Right-click a row's title** → context menu with **"Hide this row"**: saves that row as hidden and removes it from the
  page at once (no reload). The title is the only place: right-clicking a card keeps the card's own menu.
- Home reloads on reveal when the layout changed since it loaded (like the watched-state check today), so coming back
  from Settings shows the new layout.

## Settings › Home

- A new category **Home**, in the **Personal settings** group (after the existing personal categories).
- At the top: "Rows on Home for &lt;server name&gt; · &lt;user name&gt;" — it edits the signed-in account's layout, the one Home
  shows. Other servers' layouts are edited after switching to them.
- A list of every available row in layout order. Each row: a grip, then a checkbox (shown on Home) with the row's title.
- **Reordering** (changed after the first build, the user's call): drag a row by its grip; a line marks the gap it will
  land in. From the keyboard, Alt+↑/↓ on a row moves it one place, and focus stays on the moved row so repeated presses
  keep moving the same one. No per-row up/down buttons: the user found that a quick second click landed on the row that
  had just slid under the pointer and moved that one instead.
- **Reset to default** under the list.
- Each change saves at once, like the other categories (no Save button).
- The list needs the libraries: it uses the shell's cached library list (the same one Home uses). While it loads the list
  shows nothing; if it fails, an inline "Can't reach &lt;server&gt;." with Retry, like other server pages.

## Store

`HomeLayoutStore(directory)` in `Matinee.Core.Settings`, built with the account's other stores in `UseSession` and
carried on `SignedIn` / `ShellContext` (optional member, like `RecentSearches`). Like `RecentSearchStore`: read once
then kept in memory, writes queued in the background in call order, a failed write dropped (the layout lives on in
memory). It exposes the saved entries, a save of a whole edited list (keeping unavailable entries as described above),
and a version number that changes on every save (for Home's reload-on-reveal). Resolving the layout is a pure function
in Core, so it's tested without the UI.

## Testing

TDD. Core: resolution rules (order, defaults, new library, gone library kept, unknown ids kept, duplicates, corrupt
file), store reads/writes/version. App: Home requests only visible rows, shows them in order, hides via the context
menu, reloads on reveal after a change, Continue Watching de-dup only with Next Up visible; Settings › Home lists rows,
moves, toggles, resets, saves. Then the user's dev-build check on a copy of their data.

## Builder's calls (decided while writing; open to change)

- Favorites rows sit right after their library's Recently added row by default.
- Unavailable saved entries are written back after the shown ones.
- Favorites sort is newest on the server first, 16 items, like Recently added.
- "Hide this row" lives on the row title only.
- If every row is hidden, Home shows a short line: "Nothing on Home. Choose rows in Settings › Home."
