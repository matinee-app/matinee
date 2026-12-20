# Playlists Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Browse and play Jellyfin video playlists, add cards to them and create new ones from a card's right-click menu.

**Architecture:** The Jellyfin "playlists" user view becomes `LibraryKind.Playlists` and opens in the existing library
grid (filters hidden); playlist cards (`MediaItemKind.Playlist`) open a new list page with Play all/Shuffle over the
existing `PlayQueue` path. Cards get "Add to playlist ›" through a default member on `ICardActions` that the shell
implements over a small cached playlist list; "New playlist…" asks for a name in the existing in-window dialog, which
gains an optional text box.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, xUnit; Jellyfin 10.10/10.11 REST.

**Spec:** `docs/superpowers/specs/2026-12-20-playlists-design.md`

## Global Constraints

- Out of scope: removing, reordering, renaming, deleting, sharing playlists; a Home row; music.
- A show, season or collection is sent to Jellyfin as its own id; Matinee never expands it.
- Only video: audio playlists never show; inside a playlist only Jellyfin types `Movie`, `Episode`, `Video` are kept.
- Play all resumes a half-watched first item (`ShellViewModel.PlayQueueAsync`, unchanged).
- Notices: `Added to {name}.`, `Created {name}.`, `Can't reach {server}.` (existing wording), `Couldn't add to {name}.`,
  `Couldn't create the playlist.`
- Conventional commits ending with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; no `*-deferred.md` notes.

## Review Focus

1. A playlist the user deleted in Jellyfin web while its page or the menu list was cached → a notice, no crash (Task 2/6 tests: 404 on add maps to `Couldn't add to {name}.`).
2. An empty playlist, or one holding only audio → the page says "This playlist is empty." and Play all/Shuffle are hidden (Task 4).
3. The name box left empty or whitespace → the Create button is disabled; Esc/Cancel creates nothing (Task 5).
4. F5/Refresh after creating a playlist in Jellyfin web → the submenu shows it (catalog cleared on Refresh, Task 6).
5. Right-click a playlist card or a collection card → no "Add to playlist" entry (Task 6).

---

### Task 1: Kinds, mapping and the Playlists grid query

**Files:**
- Modify: `src/Matinee.Core/Models/Library.cs` (`LibraryKind.Playlists`), `src/Matinee.Core/Models/MediaItem.cs` (`MediaItemKind.Playlist`)
- Modify: `src/Matinee.Jellyfin/Mapping/ItemMapper.cs` (drop "playlists" from the skip list; `"playlists" => LibraryKind.Playlists`; `"Playlist" => MediaItemKind.Playlist`)
- Modify: `src/Matinee.Jellyfin/JellyfinServer.cs` (`LibraryTypes`: Playlists → `Playlist`; Playlists grid adds `&mediaTypes=Video`)
- Modify: `src/Matinee.App/Features/Shell/ShellViewModel.cs` (`IconFor`: Playlists → `IconPlaylists`), `src/Matinee.App/Theme/*` icon geometry `IconPlaylists` (stacked lines + play triangle, drawn like the other rail icons)
- Test: `tests/Matinee.Jellyfin.Tests/JellyfinServerBrowsingTests.cs`, fixture `userviews.json`

**Interfaces:**
- Produces: `LibraryKind.Playlists`, `MediaItemKind.Playlist`.

- [ ] **Step 1: Tests.** `LibrariesMapKindsAndHideMusic` now expects a `new MediaLibrary("lib-playlists", "Playlists", LibraryKind.Playlists)` entry (add a `"CollectionType": "playlists"` view to the fixture if absent). New `PlaylistsGridAsksForVideoPlaylists`: `GetLibraryItemsAsync(new MediaLibrary("pl-view","Playlists",LibraryKind.Playlists), new LibraryQuery(LibrarySort.Name,false,false,false), 0, 50, ct)` → query contains `parentId=pl-view`, `includeItemTypes=Playlist`, `mediaTypes=Video`; a reply item `{"Id":"p1","Type":"Playlist","Name":"Marathon"}` maps to `MediaItemKind.Playlist`.
- [ ] **Step 2:** Run `dotnet test tests/Matinee.Jellyfin.Tests --filter "LibrariesMapKinds|PlaylistsGrid"` → FAIL.
- [ ] **Step 3:** Implement as listed under Files. Fix any `switch` over the two enums that the compiler or tests flag (`PlaceholderIcon` → `IconPlaylists` for Playlist).
- [ ] **Step 4:** Same filter → PASS; `dotnet build` clean.
- [ ] **Step 5:** Commit `feat(playlists): map Jellyfin's playlists view and playlist items`.

### Task 2: Server calls for playlists

**Files:**
- Modify: `src/Matinee.Core/IMediaServer.cs`, `src/Matinee.Jellyfin/JellyfinServer.cs`, `src/Matinee.Jellyfin/Dto/` (new `CreatePlaylistRequest {Name, Ids, UserId, MediaType}`, `CreatePlaylistResultDto {Id}`), `src/Matinee.Jellyfin/JellyfinJsonContext.cs`
- Modify: `tests/Matinee.Core.Tests/Fakes/FakeMediaServer.cs`
- Test: new `tests/Matinee.Jellyfin.Tests/JellyfinServerPlaylistTests.cs`

**Interfaces:**
- Produces on `IMediaServer`:
  - `Task<IReadOnlyList<MediaItem>> GetPlaylistItemsAsync(string playlistId, CancellationToken ct)` — playlist order, video only.
  - `Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync(CancellationToken ct)` — the user's video playlists by name.
  - `Task<string> CreatePlaylistAsync(string name, IReadOnlyList<string> itemIds, CancellationToken ct)` — the new id.
  - `Task AddToPlaylistAsync(string playlistId, IReadOnlyList<string> itemIds, CancellationToken ct)`.
- Fake: `PlaylistItems: Func<string, IReadOnlyList<MediaItem>>`, `Playlists: IReadOnlyList<MediaItem>`, `CreatedPlaylistId: string = "new-playlist"`; calls recorded as `GetPlaylistItemsAsync(id)`, `GetPlaylistsAsync()`, `CreatePlaylistAsync(name, id1|id2)`, `AddToPlaylistAsync(id, id1|id2)`.

- [ ] **Step 1: Tests.**
  - `PlaylistItemsComeInPlaylistOrderVideoOnly`: request path `/jellyfin/Playlists/p%201/Items`, query has `userId=user-1` and `fields=UserData`; reply `[Episode e2, Audio a1, Movie m1, Video v1, Book b1]` → ids `["e2","m1","v1"]`.
  - `PlaylistsListsVideoPlaylistsByName`: path `/jellyfin/Items`, query has `includeItemTypes=Playlist`, `recursive=true`, `mediaTypes=Video`, `sortBy=SortName`.
  - `CreatePlaylistPostsNameItemsAndVideo`: POST `/jellyfin/Playlists`, JSON body `{"Name":"Marathon","Ids":["m1"],"UserId":"user-1","MediaType":"Video"}`; reply `{"Id":"p9"}` → returns `"p9"`.
  - `AddToPlaylistPostsIds`: POST `/jellyfin/Playlists/p1/Items`, query `?ids=m1%2Cs1&userId=user-1` (or `ids=m1,s1`; assert on the decoded value).
  - `AddToMissingPlaylistThrowsHttpError`: 404 → the same exception type `SetPlayedAsync` throws on 404 (check `JellyfinHttp.SendAsync`).
- [ ] **Step 2:** `dotnet test tests/Matinee.Jellyfin.Tests --filter JellyfinServerPlaylistTests` → FAIL (doesn't compile).
- [ ] **Step 3:** Implement; POSTs use `JellyfinHttp.Request(HttpMethod.Post, …, body)` as `ReportAsync` does; items filtered on `ItemDto.Type` before mapping. Add the fake members.
- [ ] **Step 4:** Same filter → PASS; whole solution builds.
- [ ] **Step 5:** Commit `feat(playlists): Jellyfin calls to list, read, create and add to playlists`.

### Task 3: The Playlists grid

**Files:**
- Modify: `src/Matinee.App/Features/Library/LibraryViewModel.cs`, `LibraryView.axaml`, `src/Matinee.App/Features/Cards/MediaCardViewModel.cs` (`CanMarkWatched` false for Playlist too)
- Test: `tests/Matinee.App.Tests/LibraryViewModelTests.cs`, `MediaCardViewModelTests.cs`

**Interfaces:**
- Produces: `LibraryViewModel.ShowsFilters` (false for a Playlists library), instance `SortChoices` (`Name`, `Date added` for playlists; all five otherwise) replacing the view's `x:Static SortOptions` binding; `EmptyMessage` "No playlists yet." for a Playlists library.

- [ ] **Step 1: Tests.** `PlaylistsLibraryHidesFiltersAndOffersNameAndDateAdded`, `PlaylistsLibraryHasNoPlayAll` (`CanPlayAll` false), `PlaylistsLibraryEmptyMessage`, `PlaylistCardCannotBeMarkedWatched`; an existing movies-library test asserts `ShowsFilters` true and five `SortChoices`.
- [ ] **Step 2:** Run the filter → FAIL.
- [ ] **Step 3:** Implement. Remembered `Unwatched`/`Favorites`/genre filters from an old state key must not apply to a Playlists grid: its `Query` ignores them. A remembered sort that isn't offered falls back to Name.
- [ ] **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(playlists): Playlists rail page on the library grid`.

### Task 4: The playlist page

**Files:**
- Create: `src/Matinee.App/Features/Playlists/PlaylistViewModel.cs`, `PlaylistView.axaml(.cs)`; register the view where pages map to views (see how `SeasonViewModel` is mapped)
- Modify: `ShellViewModel.Open`: `MediaItemKind.Playlist => new PlaylistViewModel(item, _context, this)`
- Test: new `tests/Matinee.App.Tests/PlaylistViewModelTests.cs`

**Interfaces:**
- Consumes: `IMediaServer.GetPlaylistItemsAsync`, `ShellViewModel.PlayQueueAsync`, `PlayQueue.Of`.
- Produces: `PlaylistViewModel : ServerPageViewModel` with `Title`, `Rows: ObservableCollection<MediaCardViewModel>` (Landscape shape, actions = shell), `IsEmpty`, `CanPlayAll`, `PlayAllCommand`, `ShuffleCommand`, retry/error as other pages.

- [ ] **Step 1: Tests.**
  - `RowsKeepThePlaylistsOrder` (server order `[e2, m1, e1]` → rows in that order).
  - `PlayAllQueuesInOrderAndResumesTheFirst`: first item has `ResumePosition = 10 min` → launched request's start is 10 min (as `PlayAllTests` checks resume) and `Queue` ids equal the playlist's.
  - `ShuffleQueuesTheSameItems` (same id set).
  - `EmptyPlaylistSaysSoAndHidesPlayAll` ("This playlist is empty.").
  - `UnreachableServerShowsRetry` (`Throws["GetPlaylistItemsAsync"]` = `HttpRequestException` → `ErrorMessage` "Can't reach …").
  - `RowOpensTheItemsPage` (OpenCommand pushes `DetailsViewModel`).
  - `WatchedChangeReachesRows` (UserData hub change flips the row's `Played`).
  - Shell test `PlaylistCardOpensThePlaylistPage`.
- [ ] **Step 2:** FAIL.
- [ ] **Step 3:** Implement. View: title, Play all and Shuffle buttons styled like the library toolbar's, then a vertical virtualized list of rows reusing `EpisodeRowCard` (or the landscape card in a row layout if `EpisodeRowCard` assumes a season) with title/subtitle/runtime and the badges.
- [ ] **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(playlists): playlist page with Play all and Shuffle`.

### Task 5: A name box in the in-window dialog

**Files:**
- Modify: `src/Matinee.App/Navigation/ConfirmDialogViewModel.cs`, its view, `RootViewModel.cs`, `AppServices.cs` (wire `ShellContext.Prompt`), `ShellContext.cs` (`Func<string, string, string, Task<string?>>? Prompt = null`)
- Test: `tests/Matinee.App.Tests/ConfirmDialogTests.cs`

**Interfaces:**
- Produces: `RootViewModel.PromptAsync(string title, string placeholder, string confirmLabel) : Task<string?>` (trimmed text, null on cancel); `ConfirmDialogViewModel.HasInput`, `Text`; Confirm disabled while `HasInput` and `Text` is blank; Enter confirms, Esc cancels, the box has focus on open.

- [ ] **Step 1: Tests.** `PromptReturnsTrimmedText`, `PromptCancelReturnsNull`, `PromptConfirmDisabledWhileBlank`, `SecondPromptWhileOpenReturnsNull`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement. **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(playlists): name prompt in the in-window dialog`.

### Task 6: Add to playlist from a card

**Files:**
- Create: `src/Matinee.App/Features/Playlists/PlaylistActions.cs` (cached list + add/create), `PlaylistMenuEntry.cs`
- Modify: `MediaCardViewModel.cs` (`ICardActions` default member `PlaylistActions? Playlists => null`), `ShellViewModel.cs` (implements it; `Refresh` clears the cache), forwarding in `DetailsViewModel.SiblingActions`, `SavingCardActions`, `SeasonViewModel`; `PosterCard.axaml`, `LandscapeCard.axaml`, `EpisodeRowCard.axaml` (submenu, loaded when the context menu opens)
- Test: new `tests/Matinee.App.Tests/PlaylistActionsTests.cs`, `MediaCardViewModelTests.cs`

**Interfaces:**
- Consumes: Task 2's server calls, Task 5's `ShellContext.Prompt`.
- Produces: `PlaylistActions(ShellContext context)` with `Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync()` (cached until `Clear()` or a create), `Task AddAsync(MediaItem playlist, MediaItem item)`, `Task CreateWithAsync(MediaItem item)`, `void Clear()`. Card: `CanAddToPlaylist` (actions has `Playlists` and kind is Movie, Series, Season, Episode or Other), `PlaylistMenu: ObservableCollection<PlaylistMenuEntry>` and `Task LoadPlaylistMenuAsync()` (playlists by name, then "New playlist…"; on a load failure only "New playlist…").

- [ ] **Step 1: Tests.**
  - `AddSendsTheItemAndNotifies` → fake call `AddToPlaylistAsync(p1, m1)`, notice `Added to Marathon.`
  - `AddingAShowSendsTheShowId` → `AddToPlaylistAsync(p1, s1)` (no episode fetch call).
  - `CreatePromptsAndCreatesWithTheItem` → prompt answers "Marathon" → `CreatePlaylistAsync(Marathon, m1)`, notice `Created Marathon.`, next `GetPlaylistsAsync()` asks the server again.
  - `CreateCancelledDoesNothing`.
  - `AddFailureNotifies` (404 → `Couldn't add to Marathon.`; unreachable → `Can't reach {server}.`).
  - `PlaylistsAreCachedUntilClear` (two loads → one server call; after `Clear` → two).
  - Card: `MenuListsPlaylistsThenNewPlaylist`, `NoAddToPlaylistOnPlaylistOrCollectionCards`, `NoAddToPlaylistWithoutPlaylistActions`.
- [ ] **Step 2:** FAIL. **Step 3:** Implement; the three card views hook `ContextMenu.Opening` (one shared attached behaviour, not three code-behinds) to call `LoadPlaylistMenuAsync`. **Step 4:** PASS.
- [ ] **Step 5:** Commit `feat(playlists): Add to playlist and New playlist on cards`.

### Task 7: Verify

- [ ] `dotnet test` (whole solution) → all green.
- [ ] Dev build on a copy of the owner's data (`run-dev-build`, `-Copy`): rail item and grid; the owner's playlist page (order, resume on Play all); create "Matinee test" from a movie card; add an episode and a show; open the test playlist and note what Jellyfin stored for the show (and its order) for the PR; check whether `mediaTypes=Video` hides an audio playlist if one exists.
- [ ] PR `feat(playlists): browse, play and add to playlists` against `main`.
