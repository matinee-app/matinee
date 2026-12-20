# Better Search Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The search page gets type chips (All, Movies, Shows, Episodes, People, Collections), up to 5 recent searches per
account, and full keyboard use (arrows, Enter, Esc, Ctrl+L).

**Architecture:** `IMediaServer` searches one kind at a time plus a separate people search; `SearchViewModel` fans out
one request per kind for All and one for a single chip. A `RecentSearchStore` in Core keeps 5 queries in the account
folder; the page saves the query when a result is opened, by wrapping the card actions. Arrow movement is Avalonia XY
focus; `SearchView` code-behind handles Esc, Down from the box, typing into the box; Ctrl+L is a shell key binding.

**Tech Stack:** .NET 10, Avalonia 12.2 (headless xUnit for view tests), CommunityToolkit.Mvvm, xUnit, FakeTimeProvider.

**Spec:** `docs/superpowers/specs/2026-12-20-better-search-design.md`

## Global Constraints

- Every visit starts at **All**; the chip is never remembered.
- Caps: **24** per kind under All (Movie, Series, Episode, BoxSet, people); **100** for a single chip.
- Groups under All, in order: **Movies, Shows, Episodes, Collections, People**.
- Recent searches: at most **5**, newest first, trimmed, case-insensitive de-dupe (newest spelling kept), saved only when
  a result is opened. File `recent-searches.json` in `ProfileStore.AccountDirectory(account.Id)`.
- Minimum query length stays **2**; debounce stays **300 ms**; a chip change searches at once.
- `Matinee.Jellyfin`: only the search calls change. Card classes (`CardRow`, `PosterCard`, `LandscapeCard`,
  `PersonCard`, `MediaCardViewModel`, `PersonCardViewModel`, `ICardActions`) are not changed.
- Esc is marked handled by the page only when the page acted on it.
- Conventional commits; each commit ends with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. Typing on while an All search's five requests are in flight: no stale group from the older query ever shows
   (Task 2 test `NewKeystrokeCancelsAllKindsInFlight`).
2. Changing chip during the 300 ms debounce: exactly one search runs, for the new chip (Task 3 test
   `ChipChangeDuringDebounceSearchesOnce`).
3. Opening a result after the box was edited but before new results arrived: the query saved is the one those results
   came from, not the half-typed text (Task 4 test `OpenSavesTheQueryTheResultsCameFrom`).
4. `recent-searches.json` corrupt, holding nulls/blank entries or more than 5, or unwritable: the page shows a sane list
   and never throws (Task 1 tests `CorruptFileReadsEmpty`, `BlankAndExtraEntriesDropped`, `UnwritableFolderKeepsListInMemory`).
5. Esc in a box with text never also navigates back when a page is under Search (Task 5 test
   `EscInBoxWithTextClearsAndIsHandled`).

---

### Task 1: RecentSearchStore

**Files:**
- Create: `src/Matinee.Core/Settings/RecentSearchStore.cs`
- Modify: `src/Matinee.Core/Settings/SettingsJsonContext.cs` (add `List<string?>` if not already serializable there)
- Test: `tests/Matinee.Core.Tests/RecentSearchStoreTests.cs`

**Interfaces:**
- Produces: `public sealed class RecentSearchStore(string directory)` with
  `public const int Max = 5;`
  `IReadOnlyList<string> Load()` (newest first; read from disk once, then the in-memory list),
  `IReadOnlyList<string> Add(string query)`, `IReadOnlyList<string> Remove(string query)`, `IReadOnlyList<string> Clear()`
  (each returns the new list at once and queues the write off the calling thread, in call order),
  `bool Flush(TimeSpan timeout)`.

- [ ] **Step 1: Write the failing tests** (use the `TempDir` helper the other store tests use)
  - `AddPutsNewestFirst`: Add "a1","b2" → `["b2","a1"]`; a new store on the same folder after `Flush` loads `["b2","a1"]`.
  - `AddTrimsAndMovesDuplicateToTop`: Add "Dune", "Alien", " dune " → `["dune","Alien"]`.
  - `KeepsFive`: Add q1..q6 → `["q6","q5","q4","q3","q2"]`.
  - `RemoveIsCaseInsensitive`: Add "Dune","Alien"; Remove "DUNE" → `["Alien"]`, persisted.
  - `ClearEmptiesAndPersists`.
  - `CorruptFileReadsEmpty`: file content `{nope` → `Load()` is empty; `Add("x")` then works.
  - `BlankAndExtraEntriesDropped`: file `["a",null,"  ","b","c","d","e","f","g"]` → `["a","b","c","d","e"]`.
  - `UnwritableFolderKeepsListInMemory`: directory path is an existing *file*; `Add("x")` returns `["x"]`, `Load()`
    returns `["x"]`, `Flush` returns true, nothing throws.
  - `AddIgnoresBlank`: Add "  " → empty list, nothing written.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter RecentSearchStoreTests` → FAIL (type missing).
- [ ] **Step 3: Implement** following `GridStateStore`: lock-guarded in-memory list, writes chained on a `Task` tail
  with `ContinueWith`, `AtomicJsonFile.Read` (lenient) for the first load, `AtomicJsonFile.Write`, IO and
  `UnauthorizedAccessException` swallowed. Creates the directory if missing before writing.
- [ ] **Step 4: Run** the same filter → PASS.
- [ ] **Step 5: Commit** `feat(search): recent search store`

### Task 2: Search one kind at a time, plus people; All fans out

**Files:**
- Modify: `src/Matinee.Core/IMediaServer.cs`, add `src/Matinee.Core/Models/SearchKind.cs`
- Modify: `src/Matinee.Jellyfin/JellyfinServer.cs` (search methods only), `src/Matinee.Jellyfin/Mapping/ItemMapper.cs`
  (a `ToPerson(ItemDto)` mapper)
- Modify: `tests/Matinee.Core.Tests/Fakes/FakeMediaServer.cs`
- Modify: `src/Matinee.App/Features/Search/SearchViewModel.cs`
- Test: `tests/Matinee.Jellyfin.Tests/JellyfinServerDetailsTests.cs`, `tests/Matinee.App.Tests/SearchViewModelTests.cs`

**Interfaces:**
- Produces:
  - `public enum SearchKind { Movie, Series, Episode, Collection }` (namespace `Matinee.Core`).
  - `Task<IReadOnlyList<MediaItem>> SearchAsync(string query, SearchKind kind, int limit, CancellationToken ct)`
    (replaces the old `SearchAsync(query, limit, ct)`).
  - `Task<IReadOnlyList<Person>> SearchPeopleAsync(string query, int limit, CancellationToken ct)`; people come back
    with `Kind = PersonKind.Actor`, `Role = null`, `Photo` from the primary image tag (or null).
  - Fake: `Search` keeps its type `Func<string, IReadOnlyList<MediaItem>>`; `SearchAsync` returns
    `Search(query)` filtered to the kind (`Collection` ↔ `MediaItemKind.Collection`), and logs
    `"SearchAsync({query}, {kind}, {limit})"`. New `Func<string, IReadOnlyList<Person>> SearchPeople = _ => []`,
    logged as `"SearchPeopleAsync({query}, {limit})"`.
  - `SearchGroup` gains `IReadOnlyList<PersonCardViewModel> People` (default empty) and `bool IsPeople`; constructor
    stays source compatible: `SearchGroup(string Title, CardShape Shape, IReadOnlyList<MediaCardViewModel> Items)` plus
    a static `SearchGroup.ForPeople(string title, IReadOnlyList<PersonCardViewModel> people)`.

- [ ] **Step 1: Write the failing Jellyfin tests** (replace `SearchEscapesTermAndRequestsMoviesSeriesEpisodes`)
  - `SearchAsksForOneKind` (Theory: Movie→`Movie`, Series→`Series`, Episode→`Episode`, Collection→`BoxSet`): path
    `/jellyfin/Items`, query
    `"?userId=user-1&searchTerm=blade%20runner%20%26%20co&includeItemTypes={type}&recursive=true&limit=24" + ImageParams`.
  - `SearchPeopleMapsNameAndPhoto`: stub returns an items page with two persons (one with `ImageTags.Primary`, one
    without); path `/jellyfin/Persons`, query `"?userId=user-1&searchTerm=tom&limit=24&enableImageTypes=Primary&imageTypeLimit=1"`;
    result names, `Photo` set for the first (`ImageKind.Primary`, its tag), null for the second, `Role` null.
- [ ] **Step 2: Write the failing VM tests** (update existing tests to the new call strings)
  - `SearchWaits300msAfterLastKeystroke`: after 300 ms the calls are exactly (any order)
    `SearchAsync(blade, Movie, 24)`, `SearchAsync(blade, Series, 24)`, `SearchAsync(blade, Episode, 24)`,
    `SearchAsync(blade, Collection, 24)`, `SearchPeopleAsync(blade, 24)`.
  - `ResultsGroupedByKind`: a movie, show, episode, collection and a person → titles
    `["Movies","Shows","Episodes","Collections","People"]`; People group `IsPeople`, its card's `Name` is the person's.
  - `EmptyKindsHaveNoGroup`: only movies → `["Movies"]`.
  - `NewKeystrokeCancelsAllKindsInFlight`: gate every call; type "first", advance, type "second", advance, open gate →
    every item/person shown has id/name from "second".
  - `PersonCardOpensPersonPage`: executing the person card's `OpenCommand` pushes the person's library page on the shell.
- [ ] **Step 3: Run** `dotnet test tests/Matinee.Jellyfin.Tests tests/Matinee.App.Tests --filter "Search"` → FAIL.
- [ ] **Step 4: Implement.** Jellyfin: `Persons?userId=…&searchTerm=…&limit=…` + `&enableImageTypes=Primary&imageTypeLimit=1`,
  parsed as `ItemsResultDto`, mapped with `ItemMapper.ToPerson`. VM: `RunAsync` awaits `Task.WhenAll` of the four kinds
  and people (shared token), then `Show`. Person cards: `new PersonCardViewModel(person, shell.OpenPerson)`.
- [ ] **Step 5: Run** the filter, then `dotnet build` for the solution → PASS, no other implementer broke.
- [ ] **Step 6: Commit** `feat(search): collections and people in results, one request per kind`

### Task 3: Type chips

**Files:**
- Modify: `src/Matinee.App/Features/Search/SearchViewModel.cs`, add `src/Matinee.App/Features/Search/SearchChip.cs`
- Test: `tests/Matinee.App.Tests/SearchViewModelTests.cs`

**Interfaces:**
- Produces: `public enum SearchFilter { All, Movies, Shows, Episodes, People, Collections }`;
  `public sealed partial class SearchChip : ObservableObject` with `SearchFilter Filter`, `string Label`,
  `bool IsSelected` (observable), `IRelayCommand SelectCommand`. On `SearchViewModel`:
  `IReadOnlyList<SearchChip> Chips` (labels "All","Movies","Shows","Episodes","People","Collections", All selected),
  `SearchFilter Filter` (observable), `bool ShowChips` (true when trimmed query ≥ 2 characters).

- [ ] **Step 1: Write the failing tests**
  - `StartsAtAll`: a new VM has `Filter == All` and only the All chip selected.
  - `SingleChipAsksForOneKindWithBigCap`: query "dune" settled; select Movies → the only new call is
    `SearchAsync(dune, Movie, 100)`, and `Results` titles are `["Movies"]`. Same for People →
    `SearchPeopleAsync(dune, 100)`; Collections → `SearchAsync(dune, Collection, 100)`.
  - `ChipChangeSearchesAtOnce`: after selecting a chip, the call is made without advancing time.
  - `ChipChangeDuringDebounceSearchesOnce`: type "dune", advance 100 ms, select Shows, advance 1 s → exactly one call,
    `SearchAsync(dune, Series, 100)`.
  - `ChipWithShortQueryDoesNotSearch`: select Movies with an empty query → no call.
  - `NothingFoundForChip`: Movies selected, server has only shows → `NoResults` true.
  - `ShowChipsFollowsQueryLength`: "" → false, "a" → false, "ab" → true.
- [ ] **Step 2: Run** `--filter SearchViewModelTests` → FAIL.
- [ ] **Step 3: Implement.** Changing `Filter` cancels the timer and any search, then runs at once when the query is
  long enough. A single filter maps Movies→`SearchKind.Movie`, Shows→`Series`, Episodes→`Episode`,
  Collections→`Collection`, People→`SearchPeopleAsync`; same group titles and shapes as under All.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(search): filter results by type`

### Task 4: Recent searches in the page

**Files:**
- Modify: `src/Matinee.App/Features/Search/SearchViewModel.cs`, add `src/Matinee.App/Features/Search/RecentSearchViewModel.cs`
- Modify: `src/Matinee.App/Features/Shell/ShellContext.cs` (add `RecentSearchStore? RecentSearches = null` as the last
  parameter), `src/Matinee.App/AppServices.cs` (`SignedIn` gets a `RecentSearchStore RecentSearches` built from the
  account folder in `UseSession`; `EndSession` flushes it with `GridFlushTimeout`; `CreateShell` passes it)
- Modify: `tests/Matinee.App.Tests/ShellSupport.cs` (fixture context gets a store on its temp dir; flush it in `Dispose`)
- Test: `tests/Matinee.App.Tests/SearchViewModelTests.cs`

**Interfaces:**
- Consumes: `RecentSearchStore` (Task 1).
- Produces: on `SearchViewModel`: `ObservableCollection<RecentSearchViewModel> RecentSearches`, `bool ShowRecent`
  (query shorter than 2 and at least one entry), `IRelayCommand ClearRecentCommand`.
  `public sealed partial class RecentSearchViewModel` with `string Text`, `IRelayCommand RunCommand`,
  `IRelayCommand RemoveCommand`. Card actions: a private `ICardActions` wrapper class in the Search folder whose
  `Open` saves then calls the shell, every other member delegating to the shell.

- [ ] **Step 1: Write the failing tests**
  - `RecentSearchesShownWhenBoxEmpty`: store pre-filled with "dune","alien" → `RecentSearches` texts
    `["alien","dune"]`, `ShowRecent` true; query "ab" → `ShowRecent` false; query "a" → true.
  - `OpeningACardSavesTheQuery`: search "  Dune ", open a movie card → store holds `["Dune"]`, shell pushed the page.
  - `OpeningAPersonSavesTheQuery`: same via a person card.
  - `OpenSavesTheQueryTheResultsCameFrom`: results for "dune" shown; set query to "dunk" (debounce pending); open a
    card → saved "dune".
  - `RunRecentSearchesAtOnce`: `RunCommand` on "alien" → `Query == "alien"`, calls made without advancing time.
  - `RemoveAndClear`: `RemoveCommand` drops that entry (store and list); `ClearRecentCommand` empties both and
    `ShowRecent` is false.
  - `NoStoreNoRecents`: context with `RecentSearches = null` → empty list, opening a card still works.
- [ ] **Step 2: Run** `--filter SearchViewModelTests` → FAIL.
- [ ] **Step 3: Implement.** Keep the query of the results on screen in a field set by `Show`; the wrapper saves that.
  The list is refreshed from each store call's return value.
- [ ] **Step 4: Run** the filter, then the full `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(search): recent searches per account`

### Task 5: The page: chips, recents, people, keyboard

**Files:**
- Modify: `src/Matinee.App/Features/Search/SearchView.axaml`, `src/Matinee.App/Features/Search/SearchView.axaml.cs`
- Test: create `tests/Matinee.App.Tests/SearchViewTests.cs` (headless, pattern of `LayoutBehaviourTests` /
  `ConfirmDialogTests`: show the view in a window, `window.KeyPressQwerty(...)` / `window.KeyPress(...)`,
  `Dispatcher.UIThread.RunJobs()`)

**Interfaces:**
- Consumes: `Chips`, `ShowChips`, `RecentSearches`, `ShowRecent`, `ClearRecentCommand`, `SearchGroup.IsPeople/People`.
- Produces: named elements `QueryBox`, `ChipRow` (ItemsControl of `ToggleButton Classes="quiet"` chips bound to
  `IsSelected`/`SelectCommand`), `RecentList` (each row a focusable `Button` running the search, with a ✕ `Button`
  bound to `RemoveCommand`, and a "Clear all" button), People groups render `cards:PersonCard` in a `WrapPanel`.

- [ ] **Step 1: Write the failing tests** (VM with fake server results: two movies, one show, one person)
  - `DownFromBoxGoesToChips`: box focused, results shown, Down → the All chip focused.
  - `DownFromEmptyBoxGoesToFirstRecent`: empty box, two recents, Down → first recent button focused; Up → box.
  - `DownFromChipsEntersResults` and `UpFromTopRowReturnsToChips` (XY focus).
  - `ArrowCrossesGroups`: focus the last movie card, Down → a card in Shows focused.
  - `EnterOpensFocusedCard`: Enter on a movie card → the shell's current page is that movie's details.
  - `EscFromCardFocusesBoxWithTextSelected`: text "dune", card focused, Esc → box focused, selection 0..4, text kept.
  - `EscInBoxWithTextClearsAndIsHandled`: shell with a page under Search (push Search over Home via the shell, or check
    `KeyEventArgs.Handled` from a raised event), Esc → `Query == ""`, the page is still Search.
  - `EscInEmptyBoxIsNotHandled`: raise Esc on the empty box → `Handled` false.
  - `TypingOnCardGoesToBox`: card focused, text input "x" → box focused, `Query == "dunex"`, caret at end.
  - `DeleteOnRecentRemovesIt`.
- [ ] **Step 2: Run** `--filter SearchViewTests` → FAIL.
- [ ] **Step 3: Implement.** XAML: `XYFocus.NavigationModes="Keyboard"` (and a sensible `XYFocus.NavigationStrategy`)
  on the scroll content; chips row above results, visible on `ShowChips`; recents panel visible on `ShowRecent`.
  Code-behind: KeyDown on the view (bubble) for Esc / Delete / Down-in-box / Up-from-chips-or-first-recent;
  `TextInput` on the view for type-to-box when the source isn't the `TextBox`. If XY focus skips the chips or the
  recents in tests, hand-code Up/Down between box, chips and the first row (spec fallback); leave card-to-card to XY focus.
- [ ] **Step 4: Run** `--filter SearchViewTests` and the full `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(search): keyboard, chips and recent searches on the page`

### Task 6: Ctrl+L

**Files:**
- Modify: `src/Matinee.App/Features/Shell/ShellView.axaml` (KeyBinding next to Ctrl+F),
  `src/Matinee.App/Features/Shell/ShellViewModel.cs`
- Test: `tests/Matinee.App.Tests/LayoutBehaviourTests.cs` (next to `CtrlFOnSearchRefocusesTheBox`)

**Interfaces:**
- Produces: `ShellViewModel.FocusSearchBoxCommand` (`[RelayCommand] void FocusSearchBox()`): calls
  `RequestFocus()` when `Pages.Current is SearchViewModel`, else nothing.

- [ ] **Step 1: Write the failing tests**
  - `CtrlLOnSearchFocusesTheBoxWithTextSelected`: copy of the Ctrl+F test with `Key.L`, `PhysicalKey.L`, "l" →
    box focused, selection 0..5.
  - `CtrlLElsewhereDoesNothing`: on Home, Ctrl+L → current page still Home, no search box in the tree.
- [ ] **Step 2: Run** `--filter LayoutBehaviourTests` → FAIL.
- [ ] **Step 3: Implement** the command and `<KeyBinding Gesture="Ctrl+L" Command="{Binding FocusSearchBoxCommand}" />`.
- [ ] **Step 4: Run** the full `dotnet test` → PASS.
- [ ] **Step 5: Commit** `feat(search): Ctrl+L focuses the search box`
