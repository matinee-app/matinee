# Random pick in library grids

## Intent
"I don't know what to watch": narrow a grid (Unwatched, a genre, a decade…), then let Matinee choose one title and open its page.
It never plays anything.

## Behaviour
- A **Random pick** button (die icon + "Random pick") in the grid's title row, first, before Play all and Shuffle. It shows on
  every library-style grid: library, collection, genre and person. It's disabled while the grid is empty or still loading.
- A press picks one title from what the grid shows now (its filters and toggles applied) and opens its page through
  `ShellViewModel.Open`, as clicking the card would. To try again, press Back and press the button again.
- No repeats in a row: a press never picks the position the previous pick on this grid used. A one-title grid picks that title.
- Mixed grids pick shows, not episodes: the genre, person and Shows grids already list series. A collection opens whatever
  the member is (an episode member opens the episode's page, like its card).
- A failed fetch does nothing visible (like the A–Z jump); an expired login goes to the guard.

## Approaches
1. **Random position in the grid's list (chosen).** The grid already knows its count. Pick a random index other than the
   last one, use the cached item if that page is loaded, else fetch that one position with the grid's query. No
   `Matinee.Jellyfin` change, and "no repeats" is exact. If the list shrank and the index comes back empty, ask the server
   for the count again and pick within it.
2. Server `sortBy=Random&limit=1` through a hidden `LibrarySort.Random`. One request, but no-repeat needs retries, and the
   saved-state loader must refuse the value.
3. A new `IMediaServer` method per grid kind. It duplicates four queries; dropped.

## Left to the builder
- The randomness source is injectable so tests are deterministic.
- The icon geometry, drawn in `Theme/Icons.axaml` in the style of the others.
