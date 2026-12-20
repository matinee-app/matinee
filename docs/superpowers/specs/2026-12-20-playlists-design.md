# Playlists: browse, play, add, create

## Intent

Watch a lineup put together on the server (a marathon, a "watch next" list) from Matinee, and grow it from Matinee's
cards, without opening Jellyfin web. Regrade item 15.

## Goals

- A **Playlists** rail item, present when Jellyfin's user views include its "playlists" view (Jellyfin only lists it
  when the user has playlists), placed where Jellyfin orders it.
- The Playlists page is the **library grid** (poster cards with artwork, paging, Random pick), sorted by name or date
  added; no genre/rating/year filters, no unwatched/favourites toggles that make no sense for playlists.
- A playlist card opens a **playlist page**: a vertical list in the playlist's own order (thumb, title, show/episode
  line, runtime, watched and progress marks), **Play all** and **Shuffle** at the top. A row opens the item's page.
- Play all resumes a half-watched first item (owner), via `ShellViewModel.PlayQueueAsync`, like collections.
- Audio playlists are hidden; inside a playlist only movies, episodes and plain videos are listed and queued.
- Card right-click menu (poster, landscape, episode-row cards): **Add to playlist ›** with the user's video playlists
  and **New playlist…**. New playlist asks for a name in an in-window dialog (like ConfirmDialog) and creates the
  playlist with the right-clicked item in it. A notice confirms: "Added to <name>" / "Created <name>".
- A show, season or collection is handed to Jellyfin as is (owner): Jellyfin decides what it stores (it is expected to
  store the episodes as they are at add time). Custom expansion may come later if needed.

## Non-goals (later PR)

Removing items, reordering, renaming, deleting, sharing playlists. No Home row (another session owns Home). Music.

## Approaches

- **A (picked): reuse the library grid for the Playlists page; a new list page for one playlist.** New
  `LibraryKind.Playlists` and `MediaItemKind.Playlist`; the grid hides the filters that don't apply. Least new code,
  consistent look; a few playlist branches in the sort/filter bar.
- B: both pages new. Cleaner split but duplicates paging, images, empty/error states and Refresh.
- C: reuse the collection grid for a playlist. Rejected: it sorts and filters, losing the playlist's order.

## Server (`IMediaServer`, Jellyfin, fake server)

- Playlists view: `ItemMapper` maps collection type "playlists" to `LibraryKind.Playlists` (no longer skipped).
  Its grid lists `Playlist` items of the view, skipping those whose `MediaType` is `Audio`.
- `GetPlaylistItemsAsync(playlistId, ct)`: `GET /Playlists/{id}/Items?userId=…&fields=UserData` (paged internally),
  which returns the playlist's order; keep Movie, Episode and Video types only.
- `GetPlaylistsAsync(ct)`: the user's video playlists by name, for the card submenu.
- `CreatePlaylistAsync(name, itemIds, ct)`: `POST /Playlists` `{Name, Ids, UserId, MediaType: "Video"}`, returns the id.
- `AddToPlaylistAsync(playlistId, itemIds, ct)`: `POST /Playlists/{id}/Items?ids=…&userId=…`.

## Left to the builder

- Whether Jellyfin filters playlists by media type server-side (`mediaTypes=Video` on the view) or it must be done
  client-side; check against the owner's 10.10/10.11 server in the dev build. Also check what Jellyfin stores when a
  series is added, and say so in the PR.
- When the submenu's playlist list loads (on menu open, cached in the shell context, refreshed after a create and on
  Refresh/F5) and how a failure shows (a notice).
- Empty playlist page text; a playlist whose items are all unplayable shows as empty.
