# Home customization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Reorder and hide Home rows, add hidden-by-default "Favorites in <library>" rows, edited in Settings › Home
and by right-clicking a row title ("Hide this row"), stored per server account in `home-layout.json`.

**Architecture:** A pure resolver in Core (`HomeLayout`) turns the server's libraries plus the saved choices into the
ordered, shown/hidden row list. `HomeLayoutStore` keeps the choices in the account folder (in memory after the first
read, writes queued in the background, like `RecentSearchStore`). Home and a new `HomeLayoutSettings` view model both
go through the resolver; Home requests only visible rows.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, System.Text.Json source generation, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-20-home-customization-design.md`

## Global Constraints

- Row ids: `next-up`, `continue-watching`, `latest:<libraryId>`, `favorites:<libraryId>`.
- Default order: Next Up, Continue Watching, then per library in server order (Collections excluded): Recently added
  (visible), Favorites (hidden).
- Titles: "Next Up", "Continue Watching", "Recently added in {Name}", "Favorites in {Name}".
- File: `home-layout.json` in the account folder, `{ "rows": [ { "id": "…", "visible": true } ] }`.
- Favorites row: `GetLibraryItemsAsync(library, LibraryQuery.Default with { Sort = LibrarySort.DateAdded, Descending = true, FavoritesOnly = true }, 0, 16, ct)`, poster cards.
- A hidden row sends no request. Corrupt/missing file = default layout. Writes that fail are dropped.
- Only touch `Features/Home`, `Features/Settings`, `Matinee.Core/Settings`, plus the wiring lines in `AppServices`,
  `ShellContext`, `ShellViewModel` and the test fixture.
- Conventional commits; end each message with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- All-hidden copy: "Nothing on Home. Choose rows in Settings › Home."

## Review Focus

- The saved file lists a library that's gone, then it comes back → its old visibility returns (Task 1 test
  `GoneLibraryKeepsItsChoice`).
- Hide a row on Home, then open Settings › Home → it shows unchecked (Task 4 test `HideRowSavesAndRemovesIt` reads the
  store).
- Next Up hidden → Continue Watching shows partly watched episodes too (Task 3 test `ContinueWatchingNotDedupedWhenNextUpHidden`).
- Two libraries with the same name → distinct ids keep them apart (Task 1 test `SameNamedLibrariesStayApart`).
- A save while the library list failed to load must not wipe the file → Settings shows the error and saves nothing
  (Task 5 test `LibraryFailureShowsErrorAndSavesNothing`).

---

### Task 1: HomeLayout resolver (Core)

**Files:**
- Create: `src/Matinee.Core/Settings/HomeLayout.cs`
- Test: `tests/Matinee.Core.Tests/HomeLayoutTests.cs`

**Interfaces:**
- Produces:
  - `public enum HomeRowKind { NextUp, ContinueWatching, Latest, Favorites }`
  - `public sealed record HomeRowSpec(string Id, HomeRowKind Kind, MediaLibrary? Library, bool VisibleByDefault) { public string Title { get; } }`
  - `public sealed record HomeRowChoice(string Id, bool Visible)`
  - `public sealed record HomeLayoutRow(HomeRowSpec Row, bool Visible)`
  - `public static class HomeLayout`:
    - `IReadOnlyList<HomeRowSpec> Available(IReadOnlyList<MediaLibrary> libraries)` — default order, Collections skipped.
    - `IReadOnlyList<HomeLayoutRow> Resolve(IReadOnlyList<HomeRowSpec> available, IReadOnlyList<HomeRowChoice> saved)` — spec "Resolving the layout" rules 1–2; duplicate saved ids: first wins.
    - `IReadOnlyList<HomeRowChoice> Merge(IReadOnlyList<HomeLayoutRow> shown, IReadOnlyList<HomeRowChoice> saved)` — the shown rows in order, then saved entries whose id isn't among them (rule 3).
    - `IReadOnlyList<HomeLayoutRow> Default(IReadOnlyList<HomeRowSpec> available)` = `Resolve(available, [])`.

- [ ] **Step 1: Write the failing tests** in `HomeLayoutTests`:
  - `AvailableIsDefaultOrder`: libraries Movies(m), Box(c, Collections), Shows(s) → ids `["next-up","continue-watching","latest:m","favorites:m","latest:s","favorites:s"]`; `VisibleByDefault` false only for `favorites:*`; titles "Recently added in Movies", "Favorites in Shows".
  - `NoSavedChoicesGivesDefault`: Resolve with `[]` → same order, visibility = defaults.
  - `SavedOrderAndVisibilityWin`: saved `[latest:m true, next-up false]` → order starts `latest:m, next-up`, next-up hidden, the rest follow in default order.
  - `NewLibraryGoesToTheEnd`: saved covers everything for Movies; Shows is new → `latest:s` (visible), `favorites:s` (hidden) last.
  - `GoneLibraryKeepsItsChoice`: saved has `latest:x false`; x not available → not in Resolve; `Merge(resolved, saved)` ends with `latest:x false`; Resolve with x available again → `latest:x` hidden.
  - `UnknownIdsAreKept`: saved `playlists:1 true` survives `Merge`.
  - `DuplicateSavedIdFirstWins`: saved `[next-up false, next-up true]` → next-up hidden, appears once.
  - `SameNamedLibrariesStayApart`: two "Movies" libraries a, b → four distinct ids.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter FullyQualifiedName~HomeLayoutTests` → FAIL (types don't exist).
- [ ] **Step 3: Implement** `HomeLayout.cs` with the interfaces above (ordinal id comparison).
- [ ] **Step 4: Run** the same filter → PASS.
- [ ] **Step 5: Commit** `feat(home): resolve the Home row layout`.

### Task 2: HomeLayoutStore (Core)

**Files:**
- Create: `src/Matinee.Core/Settings/HomeLayoutStore.cs`
- Modify: `src/Matinee.Core/Settings/SettingsJsonContext.cs` (add `[JsonSerializable(typeof(HomeLayoutFile))]`)
- Test: `tests/Matinee.Core.Tests/HomeLayoutStoreTests.cs`

**Interfaces:**
- Consumes: `HomeRowChoice` (Task 1).
- Produces: `public sealed class HomeLayoutStore(string directory)`:
  - `IReadOnlyList<HomeRowChoice> Load()` — read once, then memory; entries with blank ids dropped.
  - `void Save(IReadOnlyList<HomeRowChoice> rows)` — replaces the list, bumps `Version`, queues the write.
  - `void Hide(string id)` — sets that entry's `Visible = false` if present; otherwise appends `(id, false)`. Callers that know the full layout use `Save` instead (Task 4 does).
  - `long Version { get; }` — 0 until the first save this run.
  - `bool Flush(TimeSpan timeout)`.
  - `internal sealed record HomeLayoutFile(List<HomeRowChoiceFile>? Rows)`, `internal sealed record HomeRowChoiceFile(string? Id, bool Visible)` (camelCase names via `[JsonPropertyName]` so the file reads `rows`/`id`/`visible`).

- [ ] **Step 1: Write the failing tests**: `MissingFileLoadsEmpty`, `CorruptFileLoadsEmpty` (write `"{not json"`), `SaveRoundTripsThroughANewStore` (save, `Flush`, new store over the same dir `Load` equals), `SaveBumpsVersion`, `FileUsesCamelCaseNames` (raw text contains `"rows"` and `"visible"`), `BlankIdsAreDropped`, `HideKeepsOrderAndAppendsUnknown`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter FullyQualifiedName~HomeLayoutStoreTests` → FAIL.
- [ ] **Step 3: Implement** following `RecentSearchStore`'s lock + `_tail.ContinueWith` + `AtomicJsonFile` pattern.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(home): keep the Home layout per account`.

### Task 3: Home builds rows from the layout

**Files:**
- Modify: `src/Matinee.App/Features/Shell/ShellContext.cs` (add `HomeLayoutStore? HomeLayout = null` last)
- Modify: `src/Matinee.App/AppServices.cs` (`SignedIn` gets `HomeLayoutStore HomeLayout`; built in `UseSession` with `new HomeLayoutStore(folder)`; carried in the `with { ServerId }` rebuild; passed to `ShellContext`; flushed next to `RecentSearches` in `EndSession` and `OnExit`)
- Modify: `tests/Matinee.App.Tests/ShellSupport.cs` (fixture passes `HomeLayout: new HomeLayoutStore(_dir.Path)`, flushes it in `Dispose`)
- Modify: `src/Matinee.App/Features/Home/HomeViewModel.cs`, `HomeView.axaml`
- Test: `tests/Matinee.App.Tests/HomeViewModelTests.cs`

**Interfaces:**
- Consumes: `HomeLayout`, `HomeLayoutStore` (Tasks 1–2).
- Produces:
  - `public sealed record HomeRow(string Id, string Title, CardShape Shape, IReadOnlyList<MediaCardViewModel> Items)` (replaces the old record).
  - `HomeViewModel.Rows : ObservableCollection<HomeRow>` (replaces `NextUp`, `ContinueWatching`, `RecentlyAdded`, `HasNextUp`, `HasContinueWatching`; update existing tests to read `Rows`).
  - `HomeViewModel.IsEmpty : bool` — loaded, no error, no rows.
  - `HomeViewModel.Layout : IReadOnlyList<HomeLayoutRow>` (internal, for Task 4).

- [ ] **Step 1: Write the failing tests** (keep the three existing concurrency/fault tests passing, adapted to `Rows`):
  - `RowsFollowSavedOrder`: libraries Movies; store saved `[latest:m true, next-up true]`; NextUp and Latest have items → `Rows` ids `["latest:m","next-up"]` (Continue Watching empty → absent).
  - `HiddenRowsSendNoRequest`: saved `next-up false`, `latest:m false` → `_f.Server.Calls` has no `GetNextUpAsync`, no `GetLatestAsync`.
  - `FavoritesRowWhenShown`: saved `favorites:m true`; `LibraryPage` returns one item for a query with `FavoritesOnly` → a row "Favorites in Movies", `Shape == CardShape.Poster`; assert the query had `FavoritesOnly`, descending date added, limit 16.
  - `FavoritesHiddenByDefault`: no saved file → no `GetLibraryItemsAsync` call.
  - `ContinueWatchingNotDedupedWhenNextUpHidden`: same episode in NextUp and Resume, saved `next-up false` → Continue Watching row contains it.
  - `AllHiddenIsEmpty`: every row saved hidden → `IsEmpty` true, `Rows` empty.
  - `RevealAfterLayoutChangeReloads`: load, `store.Save(...)`, `OnRevealed()` → reloaded (`Rows` reflects new order).
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter FullyQualifiedName~HomeViewModelTests` → FAIL.
- [ ] **Step 3: Implement.** `LoadAsync`: libraries → `HomeLayout.Available` → `Resolve(available, store?.Load() ?? [])` → start one task per visible row (Next Up/Resume tasks start before awaiting the libraries, but only if their saved choice says visible — read the store first, then decide), `Task.WhenAll`, build `HomeRow`s in layout order skipping empty ones. `_loadedAt` also records `store.Version`; `OnRevealed` reloads when either changed. XAML: one `ItemsControl` over `Rows`; the item template switches on `Shape` (two `CardRow`s with `IsVisible` bound to the shape, landscape 320×180 / poster 150×225 as today); an empty-state `TextBlock` bound to `IsEmpty` with the copy from Global Constraints.
- [ ] **Step 4: Run** the App test filter → PASS; `dotnet build` clean.
- [ ] **Step 5: Commit** `feat(home): build Home rows from the saved layout`.

### Task 4: "Hide this row"

**Files:**
- Modify: `src/Matinee.App/Features/Home/HomeViewModel.cs`, `HomeView.axaml`
- Test: `tests/Matinee.App.Tests/HomeViewModelTests.cs`

**Interfaces:**
- Consumes: `HomeViewModel.Layout`, `HomeLayout.Merge`, `HomeLayoutStore.Save`.
- Produces: `[RelayCommand] void HideRow(HomeRow row)` → `HideRowCommand`.

- [ ] **Step 1: Write the failing test** `HideRowSavesAndRemovesIt`: load with default layout, `HideRowCommand.Execute(row latest:m)` → `Rows` lacks it immediately; `store.Load()` holds every row of the layout with `latest:m` hidden; no new server calls; a later `OnRevealed()` does not reload (the page already shows the change: set `_loadedAt` version after the save).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement**: save `Merge(Layout with that row hidden, store.Load())`, update `Layout`, remove from `Rows`, refresh `IsEmpty`. XAML: the row title `TextBlock` gets a `ContextMenu` with one `MenuItem` "Hide this row" bound to `$parent[UserControl].((vm:HomeViewModel)DataContext).HideRowCommand` with the row as parameter. Set `Background="Transparent"` on the title so a right-click anywhere on it hits.
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(home): hide a row from its title's menu`.

### Task 5: Settings › Home

**Files:**
- Create: `src/Matinee.App/Features/Settings/HomeLayoutSettings.cs`
- Modify: `src/Matinee.App/Features/Settings/SettingsViewModel.cs` (enum gets `Home` after `AudioAndSubtitles`; category `new(SettingsCategory.Home, "Home", null, isPersonal: true)` after "Audio & subtitles"; constructor gains optional `Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>>? libraries = null`, default `context.Server.GetLibrariesAsync`; property `HomeLayout` built lazily; it loads when the Home category is first shown)
- Modify: `src/Matinee.App/Features/Shell/ShellViewModel.cs` (rail: `new SettingsViewModel(_context, _settingsMemory, GetLibrariesAsync)`)
- Modify: `src/Matinee.App/Features/Settings/SettingsView.axaml` (a `HomePage` `ScrollViewer` like the others)
- Test: `tests/Matinee.App.Tests/HomeLayoutSettingsTests.cs`

**Interfaces:**
- Consumes: `HomeLayout.*`, `HomeLayoutStore`.
- Produces: `public sealed partial class HomeLayoutSettings : ObservableObject`
  - ctor `(HomeLayoutStore? store, Func<CancellationToken, Task<IReadOnlyList<MediaLibrary>>> libraries, string serverName, string? userName)`
  - `string Owner` — "Rows on Home for {serverName} · {userName}" (without " · …" when userName is null; userName from `context.Accounts?.Current?.UserName`).
  - `ObservableCollection<HomeRowSetting> Rows`; `HomeRowSetting : ObservableObject { string Id; string Title; bool Visible (set saves); IRelayCommand MoveUpCommand, MoveDownCommand (CanExecute false at the ends) }`.
  - `IAsyncRelayCommand LoadCommand` (also Retry), `IRelayCommand ResetCommand`, `string? ErrorMessage` ("Can't reach {serverName}." on failure).

- [ ] **Step 1: Write the failing tests**: `ListsRowsInLayoutOrder`, `ToggleSavesAtOnce` (store `Load()` reflects it), `MoveUpSwapsAndSaves`, `EndButtonsDisabled` (first's MoveUp, last's MoveDown `CanExecute` false, updated after a move), `ResetRestoresDefaultKeepsUnavailable` (saved `latest:gone false` survives reset; available rows back to defaults), `OwnerNamesTheAccount`, `LibraryFailureShowsErrorAndSavesNothing` (libraries throw → `ErrorMessage` set, `Rows` empty, `store.Version` unchanged), and in `SettingsViewModelTests` `HomeIsAPersonalCategoryAfterAudio`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter "FullyQualifiedName~HomeLayoutSettingsTests|FullyQualifiedName~SettingsViewModelTests"` → FAIL.
- [ ] **Step 3: Implement.** Each change: `store.Save(HomeLayout.Merge(current rows as HomeLayoutRow, store.Load()))`. XAML page: title "Home", `PageNote` line as other personal pages, `Owner` caption, the list (CheckBox with Title + two small icon buttons ▲▼ with tooltips "Move up"/"Move down"), "Reset to default" button, error + Retry block.
- [ ] **Step 4: Run** → PASS; `dotnet build` clean.
- [ ] **Step 5: Commit** `feat(settings): Home category to order and hide rows`.

### Task 6: Verify

- [ ] **Step 1:** `dotnet test` (whole solution) → all pass.
- [ ] **Step 2:** Dev build on a copy of the owner's data (`run-dev-build` skill, `-Copy`): Settings › Home lists rows for the current account; reorder/hide shows on Home; right-click a title → Hide this row; turn on a Favorites row; switch server → its own layout.
- [ ] **Step 3:** Open the PR against `main`, titled `feat(home): reorder and hide Home rows, favorites rows`.
