# Keyboard navigation, PR 1: rail and browsing pages. Implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Home, library, series, season, details, playlist, search and the rail can be used fully with the keyboard.

**Architecture:** The main window turns keys into actions on the way down (tunnel) and gives them to one `FocusNavigator`.
Pages declare their groups with attached properties; lists that build only what's on screen implement `INavItems`, so a
card is scrolled to, built and focused in one step. `PageFocus` decides where focus starts and returns.

**Tech stack:** .NET 10, Avalonia 12.2.2, xUnit with Avalonia.Headless.

**Spec:** [2026-12-22-keyboard-navigation-design.md](../specs/2026-12-22-keyboard-navigation-design.md). Read it first: this
plan doesn't repeat its behaviour. PRs 2 (Settings, forms, dialogs, filter menu) and 3 (player) get plans of their own.

## Global constraints

- Read `tests/CLAUDE.md` before any test. It decides which tests earn a place, so steps below name behaviours, not code.
  Each behaviour is first seen to fail.
- Build and test with `-c Release`. While working, run the affected class:
  `dotnet test tests/Matinee.App.Tests -c Release --filter "FullyQualifiedName~<Class>"`.
- Mouse use looks and behaves as now. Card play buttons stay unfocusable.
- Never touch the owner's running Matinee or `%LOCALAPPDATA%\Matinee`.
- "Commit" steps are local commits, made only once the owner has agreed to them. Never push without asking.

## What probes of the real window showed

- Right on Home loses focus because the row's `ScrollViewer` handles the arrow itself and scrolls the focused card out of
  the tree. So arrows must be taken on the tunnel route, before any control.
- `ItemsControl.ScrollIntoView(i)` builds the container at once, also 60 lines away; `Focus` then works without waiting for
  a layout.
- An open dropdown's keys do pass the window's tunnel handler, with a `ComboBoxItem` as source. A context menu's don't.
- A flyout focuses its first control when it opens. With nothing focusable in it, focus lands on Settings in the rail.
- Down on a closed `ComboBox` changes its value.

## Files

New, in `src/Matinee.App/Focusing/` (namespace `Matinee.App.Focusing`):

| File | Responsibility |
|---|---|
| `NavAction.cs` | The actions, and `NavKeys`, the only place that knows keys |
| `NavMath.cs` | Pure rules: the next index in a row or grid, the nearest rectangle in a direction |
| `NavGroup.cs` | Attached properties that declare groups, starts and exceptions |
| `INavItems.cs` | What a list tells the navigator about its items, built or not |
| `FocusNavigator.cs` | Finds the groups on screen and carries out an action |
| `PageFocus.cs` | Start, memory and return of focus, per page |

Changed: `MainWindow.axaml.cs`, `ShellView`, `CardRow`, `LibraryView`, `SeriesView`, `SeasonView`, `DetailsView`,
`PlaylistView`, `HomeView`, `SearchView`, the three media cards, `ReorderList`, `VirtualizedPage`, `Theme/Controls.axaml`.

Settings keeps its present Tab and arrows until PR 2: only pages with `NavGroup.IsPage` set use the navigator. Esc and the
rail already work there.

---

### Task 1: The rules, without any UI

**Files:** create `NavAction.cs`, `NavMath.cs`; test `NavMathTests.cs`.

**Produces:**
- `enum NavAction { Up, Down, Left, Right, NextGroup, PreviousGroup, PageUp, PageDown, First, Last, Select, Menu, Back }`
- `static NavAction? NavKeys.ActionOf(Key key, KeyModifiers modifiers)`: the spec's key table; null for anything with Ctrl or
  Alt, and for Shift except Shift+Tab and Shift+F10.
- `static int? NavMath.Next(NavAction action, int index, int count, int columns, int linesPerPage)`: null means "leave the
  group". A row is one line of `count` columns.
- `static int? NavMath.Nearest(Rect from, IReadOnlyList<Rect> to, NavAction direction)`: null when nothing lies that way.
  Candidates that overlap `from` across the direction come before those that don't; then the smallest gap wins.

- [ ] Write failing plain `[Theory]` tests for: keeping the column up and down; a shorter last line giving its last item;
      Page Up/Down stopping at the first and last line; Left in the first column and Up in the first line leaving; `Nearest`
      preferring an overlapping neighbour over a closer diagonal one.
- [ ] Run them: they fail. Implement. Run them: they pass.
- [ ] Commit `feat: add keyboard navigation rules`.

### Task 2: Navigator, groups and card rows, on Home

**Files:** create `NavGroup.cs`, `INavItems.cs`, `FocusNavigator.cs`; change `CardRow.axaml.cs`, `HomeView.axaml`,
`MainWindow.axaml.cs`, `ShellView.axaml(.cs)`; test `FocusNavigatorTests.cs`.

**Produces:**
- `enum NavGroupKind { None, Items, List, Cluster }`. `Items` has an `INavItems`; `List` is a column of controls; `Cluster` is
  moved through by `NavMath.Nearest` (toolbars, sets of links).
- `NavGroup` attached properties: `Kind`, `Id` (string; Home uses the row's id), `IsPage` (bool), `IsStart` (bool; the
  first visible one in tree order wins), `Down` (Control; where Down goes instead of the nearest).
- `INavItems`:

```csharp
public interface INavItems
{
    int Count { get; }
    int Columns { get; }          // Count for a row
    int LinesPerPage { get; }
    IEnumerable<(int Index, InputElement Control)> InView { get; } // built, and inside the list's own scroller
    int IndexOf(Visual control);  // -1 when it's not in here
    string? IdAt(int index);
    int IndexOfId(string id);     // -1 when it's gone
    InputElement? Build(int index); // scrolls to it; null while it is still loading
}
```

- `FocusNavigator(Control root, Control? rail = null, ContentControl? pageHost = null)` with `bool Handle(NavAction action, bool isRepeat)`,
  `bool FocusItem(Control group, int index)` and `event Action? LeavingLeft`, raised for a fresh Left with nothing to the left.

**Decisions:**
- `MainWindow.OnKeyDownTunnel` calls the navigator last: after dialog, player and shortcuts. It is skipped when the source
  is inside a popup, when a shortcut is being recorded, and when the page has no `IsPage`.
- `Select` is always left to the focused control. A `TextBox` also keeps Left, Right, First and Last, and a `Slider` Left
  and Right. Up and Down on a closed `ComboBox` are navigation.
- The window tracks held keys through KeyUp to know a repeat, and forgets them when it is deactivated.
- While `Build` returns null, the navigator keeps the wanted group and index: further moves count from there, and focus
  lands when the item exists.
- Tab goes over groups and ungrouped controls in tree order, with the rail first and Back second, and wraps.
- After focusing an item, bring it into view with `VirtualizedPage`'s 48-DIP peek; `TabThroughLines` keeps that part only.

- [ ] Write failing headless tests for: Right reaching every card of a 30-card row with no layout between presses, and Left
      coming back; Down and Up between rows returning to each row's card; Tab visiting each Home row once and wrapping; a
      key repeat after the window was deactivated and activated counting as a new press.
- [ ] Run them: they fail. Implement, with `CardRow` as the first `INavItems` and Home's rows as `Items`. Run: they pass.
- [ ] Run `CardRowTests`, `ShortcutRoutingTests` and `PlayerIntegrationTests`: they pass.
- [ ] Commit `feat: move through Home with the arrow keys`.

### Task 3: Grids: library, season, series and playlist

**Files:** change `LibraryView`, `SeasonView`, `SeriesView`, `PlaylistView`, `ReorderList.cs`, `VirtualizedPage.cs`; test
`VirtualizedPagesTests.cs`, `SeasonGridTests.cs`.

**Consumes:** `INavItems`, `NavGroup`, `FocusNavigator.FocusItem`.

**Produces:** `sealed class LineItems : INavItems` in `Focusing/LineItems.cs`, for an `ItemsControl` of lines, used by library
and season. `ReorderList` implements `INavItems` with one column; series' seasons are a `Cluster`.

**Decisions:**
- `LineItems.Build` scrolls to the line, then returns the slot's button, or null while the slot is a placeholder.
- Toolbars (library's title buttons, its sort and filter bar, each page's play buttons) are `Cluster` groups. A–Z is a
  `List`; Enter on a letter jumps as now, then `FocusItem` on that index.
- `ReorderList`'s own Tab handling stays for Settings; on the playlist page the navigator takes Tab first.

- [ ] Replace `TabReachesLibraryCardsBeyondTheScreen` and `TabReachesEpisodesBeyondTheScreen` with failing tests, keeping
      both window heights: Down and then Up reach every line and keep the column.
- [ ] Add failing tests for: Down pressed repeatedly while the server holds the next page (`BeforeCall`) landing on the
      right title once it loads, never on the toolbar; Tab passing a 600-title grid to A–Z in one press; Down over the sort
      box leaving its value alone; Enter on a letter focusing that letter's first title.
- [ ] Run: they fail. Implement. Run both classes, `PlaylistEditingTests` and `ReorderListTests`: they pass.
- [ ] Commit `feat: move through libraries, seasons and playlists with the arrow keys`.

### Task 4: Where focus starts and returns

**Files:** create `PageFocus.cs`; change `ShellView.axaml.cs`, `MainWindow.axaml.cs` and the page views (`IsStart`); test
`PageFocusTests.cs`.

**Produces:** `PageFocus(FocusNavigator navigator, Control pageHost)` with `void PageChanged(PageViewModel? page)`,
`void Suspend()` / `void Resume()` (player open), `void InputWas(bool keyboard)` and `bool Reveal()`: true when it focused
something, so the key that did it is used up.

**Decisions:**
- Memory is kept per `PageViewModel` in a `ConditionalWeakTable`: group id, item id and index, or the control itself for a
  plain button.
- A wanted focus is tried on each `LayoutUpdated` until it exists, and dropped as soon as the user presses a navigation
  key, clicks, or the page changes. No timers.
- The same path handles a focused item that disappears: last input was the keyboard, the page is current, and nothing is
  focused. It looks by id in the same group, then the same index, the one before, the next group, the start.
- Page starts are the spec's table. Retry is the start when the page shows an error. Settings' open category is marked as a
  start already now, so Enter on Settings in the rail moves in; the rest of that page waits for PR 2.
- When a click changed the page, the clicked control loses focus.

- [ ] Write failing tests for: opening a title and going back focusing the same card, also when Home reloads, and also when
      the same film is in two rows; the same after the player closes; going back by mouse focusing
      nothing until a key is pressed, which then shows the old card; arriving by mouse focusing nothing, and the first
      Down focusing the start without opening it; a click on a rail entry, then Down, landing in the page; marking the
      focused Continue Watching card as watched moving focus to its neighbour; focus staying on the same title when a
      narrower window changes the number of columns.
- [ ] Run: they fail. Implement. Run the class and `PlayerIntegrationTests`: they pass.
- [ ] Commit `feat: keep the keyboard's place between pages`.

### Task 5: The rail

**Files:** change `ShellView.axaml(.cs)`, `MainWindow.axaml.cs`; test `RailFocusTests.cs`.

**Consumes:** `LeavingLeft`, `PageFocus.Reveal`.

**Decisions:**
- The rail is one `List` ordered by position on screen, not by tree: its bottom entries are docked and come first there.
- Entering focuses `ShellViewModel.Selected`'s button. If the user hid it, Home.
- Esc: `OnKeyDownBubble` first returns from the rail to the page, then tries `TryGoBack`, then enters the rail.
- With names hidden, a keyboard-focused entry's tooltip opens at once and closes when focus leaves.
- The profile and server flyouts focus the current row on `Opened`, move with Up and Down, and return focus to their button.
  Flyout content is a `List` with its own `FocusNavigator`.

- [ ] Write failing tests for: a held Left stopping at the page's edge and a new press entering on the current entry; Right
      returning to the same card; Down from the top reaching Settings through every entry in screen order; Enter opening a
      page and focusing its start, and on the selected entry returning to the last item; Esc on a top-level page; focus
      staying on an entry when a refresh rebuilds the libraries.
- [ ] Run: they fail. Implement. Run the class, `ShellViewModelTests` and `ShortcutRoutingTests`: they pass.
- [ ] Commit `feat: reach the side rail with the arrow keys`.

### Task 6: Details and search

**Files:** change `DetailsView.axaml`, `SearchView.axaml(.cs)`; test `SearchViewTests.cs`.

**Decisions:**
- Details: links, play buttons, pickers and genres are `Cluster` groups; its rows are `CardRow`s already.
- Search: drop `XYFocus.NavigationModes` and the view's own Down and Up. Keep Esc, Delete and typing. Set `NavGroup.Down` on
  the box to the chips, or to the recent list when there are none, so "Clear all" isn't first.

- [ ] Run `SearchViewTests` before changing anything. They must still pass afterwards without being weakened.
- [ ] Make the change and run `SearchViewTests` and `DetailsViewTests`: they pass. Add a test only for a break they miss.
- [ ] Commit `refactor: use the shared navigation on the details and search pages`.

### Task 7: Focus look and menus

**Files:** change `Theme/Controls.axaml`, `PosterCard`, `LandscapeCard`, `EpisodeRowCard`, `PersonCard`, `HomeView`,
`PlaylistView.axaml`, `MainWindow.axaml.cs`; test `FocusNavigatorTests.cs`.

**Decisions:**
- `Button.card:focus-visible` gets the hover setters, without `playOverlay`, and a ring on `Border.card`. Its default adorner
  is emptied, as `profileTile` does. Other controls share one `FocusAdorner`.
- `NavAction.Menu` for Shift+F10 raises `ContextRequestedEventArgs` on the focused control, as the Menu key does by itself.
- "Play" is first in the menu of cards with a play button: `LandscapeCard`, `EpisodeRowCard` and playlist rows. "Hide this row" is last on Home only.

- [ ] Write failing tests for: Shift+F10 opening the focused card's menu and Esc returning to the card; "Hide this row" from
      a card removing the row and leaving focus on a neighbouring row.
- [ ] Run: they fail. Implement. Run: they pass.
- [ ] Commit `feat: show keyboard focus clearly and open menus with Shift+F10`.

### Task 8: Drive the real app, then finish

- [ ] In the scratchpad, write a throwaway fake Jellyfin server on localhost: sign-in, five libraries, 600 films, a long
      show, playlists, search, images of several brightnesses, and a delay that can be switched on. Take the calls it needs
      from `src/Matinee.Jellyfin`. Never commit it.
- [ ] Run the app on it with `build\dev\run-dev.ps1 -Data <scratchpad folder> -Configuration Release`. Check by window and
      process id that it is this build and not the owner's.
- [ ] With the keyboard only, go through every PR 1 screen in the spec's table and every rule under Rail, Groups, Where focus
      starts, Focus look and Menus. Do it in both themes, at 720×480 and maximized, with the rail open and closed, and once
      with the delay on. Then check that mouse-only use shows no focus.
- [ ] Use a copy of the owner's data only for what the fake can't show, browsing only, as the spec says.
- [ ] Fix what turns up, with a test where `tests/CLAUDE.md` says it earns one.
- [ ] Run all the test projects: `dotnet test -c Release`. Repeat the held-page test of Task 3 at least 20 times, some of
      them while the CPU is busy.
- [ ] Get a fresh review of the whole branch, fix what is real, and report the rest in chat. Then ask about the PR.

## Review focus

Most likely to bite someone, each covered by a test in the task named:

1. Pressing Down faster than the library loads: land on the right title (Task 3).
2. The same film in two Home rows: go back to the one that was opened (Task 4).
3. Resizing the window with a card focused: stay on that title (Task 4).
4. Refreshing with focus in the rail: stay on the entry (Task 5).
5. Switching apps with a key held: the next press counts as new (Task 2).
