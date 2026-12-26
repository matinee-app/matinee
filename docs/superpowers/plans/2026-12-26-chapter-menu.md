# Chapter Menu Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A menu in the player that lists every chapter with its start time and jumps to it, and the chapter's name in the
progress bar's preview.

**Architecture:** `PlayerViewModel` turns the video's chapters into rows that live as long as the chapters do; only their
"current" flag changes during playback, so the open menu keeps its scroll position and focus. The menu is a flyout of row
buttons, built and wired like the episode menu. The preview gets one more bound text.

**Tech Stack:** C#, Avalonia, CommunityToolkit.Mvvm, xUnit with Avalonia.Headless.

**Spec:** [2026-12-26-chapter-menu-design.md](../specs/2026-12-26-chapter-menu-design.md)

## Global Constraints

- Everything new shows only with two or more chapters (`HasChapters`).
- An unnamed chapter is "Chapter N", N being its place by start time.
- No change to `Matinee.Core`, `Matinee.Jellyfin` or the settings, and no shortcut key.
- Read `tests/CLAUDE.md` before touching a test. As `CLAUDE.md` asks, the steps name the behaviours to prove, not test
  code; extend the tests named here before adding new ones.
- Build and test with `-c Release`. Never touch the owner's running Matinee or its data.
- Don't commit, push or open a PR without the owner's yes, so the tasks have no commit steps.

## Review Focus

- Another video starts within 10 s of a jump: the new list must not mark a chapter by the old video's seek (Task 1).
- The server sends the same chapters again, as a new object, while the menu is open: the rows, the scroll position and the
  focus stay (Task 1).
- The next episode has no chapters while the menu is open: only this menu closes, and the focus isn't lost (Task 2).
- Playback crosses into another chapter while the keyboard is on some other row: nothing seeks and the focus stays (Task 2).
- The window narrows while the focus is on a chapter button that hides: a neighbour takes the focus (Task 2).

---

### Task 1: Chapter rows, the jump and the preview's name

**Files:**
- Create: `src/Matinee.App/Features/Player/ChapterMenu.cs`
- Modify: `src/Matinee.App/Features/Player/PlayerViewModel.Controls.cs`, `PlayerViewModel.cs`, `PlayerOverlayView.axaml`
  (the preview box only)
- Test: `tests/Matinee.App.Tests/PlayerMoreControlsTests.cs`

**Interfaces, used by Task 2:**
- `sealed partial class ChapterRow : ObservableObject` with `string Name`, `TimeSpan Start`, `string Time`
  (`Labels.Position(Start)`) and the observable `bool IsCurrent`
- On `PlayerViewModel`: `IReadOnlyList<ChapterRow> ChapterMenu` (observable; empty with fewer than two chapters),
  `GoToChapterCommand` taking a `ChapterRow`, and `string? PreviewChapter` (observable)

- [ ] **Step 1: Write the failing tests**, with the class's `Chapters` (0:00 "Prologue", 5:00 "Part A", 12:00 unnamed):
  - Given out of order, the rows are Prologue 0:00, Part A 5:00, Chapter 3 12:00. With one chapter there are none
    (extend `HasChaptersNeedsTwo`).
  - The current row follows the position. After a pick it is the picked one at once, also while mpv still reports the old
    position. With a first chapter that starts at 1:00, no row is current at 0:30.
  - Picking a row seeks to its start and shows the notice with its name. Picking the current one seeks to its start.
  - The same chapters in a new `PlaybackSource` keep the same row objects. Other chapters replace them.
  - Another video that starts before a jump has landed marks the chapter at its own position.
  - The preview names the chapter under the pointer. It is null before the first chapter, with fewer than two chapters,
    and once the pointer leaves.
  - Picking a chapter that is an intro doesn't auto-skip it: a data row or assertion in `SeekingIntoTheIntroDoesNotAutoSkipIt`.
- [ ] **Step 2: Run them and see them fail**
  `dotnet test tests/Matinee.App.Tests -c Release --filter "FullyQualifiedName~PlayerMoreControlsTests"`
- [ ] **Step 3: Implement the rows.** `ShowItem` builds `ChapterMenu`, and only when the chapters differ by value
  (`SequenceEqual`) from those it was built from. Take the naming out of the current `GoToChapter`, so the rows, the notice
  and the preview share it.
- [ ] **Step 4: Implement the current row.** One method sets `IsCurrent` from `ChapterPosition`: the last row that starts at
  or before it. Call it when a state arrives, after `UserSeek`, and after the rows are built. `OnItemChanged` clears
  `_pendingSeek`, since its target belongs to the old video.
- [ ] **Step 5: Implement the jump.** `GoToChapterCommand` goes through the existing `GoToChapter`, so it keeps the
  deliberate seek, the notice and doing nothing while the connection is lost.
- [ ] **Step 6: Implement the preview's name.** Set `PreviewChapter` in `OnSeekHover`, and again when the rows are replaced
  while the pointer is on the bar. In the preview box, put it above the time in the same dark label: one line,
  `CharacterEllipsis`, never wider than the preview's 240, hidden when null. The time below it uses `OnVideoMutedBrush`
  only while there is a name.
- [ ] **Step 7: Run the class again.** Expected: all pass.

### Task 2: The menu button, its flyout and the narrow bar

**Files:**
- Modify: `src/Matinee.App/Theme/Icons.axaml`, `src/Matinee.App/Features/Player/PlayerOverlayView.axaml` and `.axaml.cs`
- Test: `tests/Matinee.App.Tests/PlayerBarLayoutTests.cs`, `PlayerMenuFocusTests.cs`, `PlayerFocusTests.cs`

**Interfaces:** uses Task 1's `ChapterMenu`, `ChapterRow` and `GoToChapterCommand`. Names for the tests: `ChaptersButton`,
`ChaptersScroll`, `ChapterStepButtons`.

- [ ] **Step 1: Write the failing tests**
  - `EveryButtonFitsAndTheVolumeSliderMakesRoom`: one button more than today, and two fewer where the chapter buttons
    hide. Test each limit and one below it.
  - `TheMenusOpenUpwardsWithinASmallWindow`: a row for `ChaptersButton`, with enough chapters to need scrolling.
  - With the keyboard, the menu opens on the current chapter and in view, also when it is far down a long list. Select
    jumps there, closes the menu and goes back to watching. Back closes it without a jump.
  - While it is open and the focus is on another row, playback entering the next chapter moves the tint, seeks nowhere and
    leaves the focus.
  - While it is open, a next episode with other chapters gives its list and focuses its current row; one without chapters
    closes the menu, and the focus goes to a neighbour. Extend the setup of `TheNextEpisodeStartingFocusesItsRow`.
  - Narrowing the window with the focus on "Next chapter" moves the focus to a neighbour: extend
    `TheNeighbourTakesOverFromAButtonThatGoesAway`.
- [ ] **Step 2: Run the three classes and see the new cases fail**
  `dotnet test tests/Matinee.App.Tests -c Release --filter "FullyQualifiedName~PlayerBarLayoutTests|FullyQualifiedName~PlayerMenuFocusTests|FullyQualifiedName~PlayerFocusTests"`
- [ ] **Step 3: Add the button.** `IconBookmark` is `M7,4 H17 V20 L12,16 L7,20 Z`. `ChaptersButton` comes first in the panel
  that holds `EpisodesButton`, with the tip and accessible name "Chapters", visible with `HasChapters`.
- [ ] **Step 4: Add the flyout.** Placement `TopEdgeAlignedRight`. A `ScrollViewer` (`ChaptersScroll`, 360 wide,
  `nav:MenuFocus.IsMenu`, no sideways scrolling) around an `ItemsControl` of buttons. They reuse the classes `episode` and
  `current`, which bring the tint and the starting focus. In a row the name is on the left, on one line with "…" (a tooltip when cut off, in full on the focused row), and the time, in tabular
  digits, is on the right. Keep the episode menu's right gutter for the scroll bar.
- [ ] **Step 5: Wire it like the other menus.** Add it to the list that sets the data context and `IsMenuOpen`, to
  `OpenFlyout`, and to the flyouts hidden when `IsMenuOpen` turns false. On opening, limit its height to
  `Math.Min(480, RoomAbove(ChaptersButton))`; once open, scroll to the current row, sharing the scrolling code with the
  episode menu. A click on a row does what `OnEpisodeClick` does (leave the controls, hide the flyout), then runs
  `GoToChapterCommand`.
- [ ] **Step 6: Handle another video while it is open.** When `ChapterMenu` is replaced, hide this flyout if the new list is
  empty. Otherwise, after layout, scroll to the current row and, when the keyboard is in use, focus it.
- [ ] **Step 7: Make room.** Put the previous and next chapter buttons in one panel, `ChapterStepButtons`, whose visibility
  follows the width while the buttons keep their `HasChapters` binding. Start with the limits 740 for this panel, 860 for
  the volume slider and 1000 for "Ends at". If the layout test shows one is too low, raise it to the next multiple of 10
  that fits.
- [ ] **Step 8: Run the three classes and `PlayerEpisodeMenuViewTests`.** Expected: all pass.

### Task 3: Guide and final checks

**Files:** `docs/guide.md`

- [ ] **Step 1: Update the guide.** The "Chapter keys and buttons" line in the player's list also mentions the menu with
  names and times, and the names in the progress bar's preview.
- [ ] **Step 2: Tidy the tests.** See each new test fail for its own reason, as `tests/CLAUDE.md` asks, and merge or remove
  any that catches no break of its own.
- [ ] **Step 3: Run every test project** with `dotnet test -c Release`. Expected: no failures.
- [ ] **Step 4: Look at it in the real app** with the `drive-with-fake-server` skill and a video that has named, unnamed and
  long-named chapters: the menu by mouse and keyboard, a jump, the preview at both ends of the bar, and the bar at 720, just
  below and above each limit, and 1280. Take screenshots for the owner.
- [ ] **Step 5: Report and ask.** Give the owner the final width limits, the screenshots and anything found but left alone,
  then ask before committing. Proposed PR title:
  `feat: see a video's chapters by name and time, and jump to one`
