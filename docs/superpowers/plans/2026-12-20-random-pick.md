# Random pick Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A "Random pick" button on every library-style grid that opens one random title's page from what the grid shows.

**Architecture:** `LibraryViewModel` picks a random index into its current `PagedItemSource` (never the previous pick's index),
uses the cached item when its page is loaded, else fetches that one position through the grid's own fetch with the current
query, and opens it with `ShellViewModel.Open`.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-20-random-pick-design.md`

## Global Constraints
- No change to `Matinee.Jellyfin` or `IMediaServer`.
- The saved grid query is never changed by a pick.

## Review Focus
- Grid with one title: the pick opens it every time (no endless "avoid the last" loop).
- The list shrank since it loaded (fetch at the index is empty): re-pick within the new total once, else do nothing.
- A fetch fails: nothing opens, no error banner; an expired login goes to login.
- The grid's query changes between press and response: don't open a stale pick.
- A press while the grid is empty: does nothing (the button is disabled too).

---

### Task 1: Pick and open (view model)

**Files:**
- Modify: `src/Matinee.App/Features/Library/PagedItemSource.cs` — `public MediaItem? Cached(int index)`: the item if its page is loaded, else null, starting no load.
- Modify: `src/Matinee.App/Features/Library/LibraryViewModel.cs`
- Test: `tests/Matinee.App.Tests/RandomPickTests.cs`

**Interfaces:**
- Produces: `RandomPickCommand` (async relay, no parameter); `internal Func<int, int> NextIndex { get; set; } = Random.Shared.Next;`
  (`maxExclusive` → index); `public bool CanRandomPick` (`Items.Count > 0`), raised after each load.

- [ ] Write failing tests: `PicksTheCachedTitleAndOpensItsPage`, `FetchesOnePositionWithTheGridsQueryWhenNotLoaded`
  (asserts start = index, count = 1, query equals `vm.Query`, saved query unchanged), `NeverPicksTheSamePositionTwiceInARow`,
  `OneTitleGridAlwaysPicksIt`, `ShrunkListPicksAgainWithinTheNewTotal`, `FailedPickOpensNothing`, `ExpiredLoginGoesToLogin`,
  `ShowOpensTheSeriesPage`, `EmptyGridCannotPick`.
- [ ] Run them: they fail to compile.
- [ ] Implement; the no-repeat draw is `i = NextIndex(count - 1); if (i >= last) i++` when `0 <= last < count`, else `NextIndex(count)`.
- [ ] Run `dotnet test tests/Matinee.App.Tests --filter RandomPick`: pass.

### Task 2: Button and icon (view)
- Modify: `src/Matinee.App/Theme/Icons.axaml` — `IconDice`.
- Modify: `src/Matinee.App/Features/Library/LibraryView.axaml` — button first in the title row, bound to `RandomPickCommand`,
  `IsEnabled="{Binding CanRandomPick}"`, tooltip "Open a random title from this list".
- [ ] Full `dotnet test`, then commit.
