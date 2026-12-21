# Drag to Reorder Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the shared reorder list a dnd-kit-like drag: the lifted row follows the mouse, a ghost shows where it lands, the others slide aside.

**Architecture:** `ReorderSlots` (no UI) works out the landing place and each row's shift from resting positions.
`ReorderList` captures the mouse itself, instead of the system's drag and drop, and shows two pictures of the row on a
canvas in its own template. The canvas is inside the scrolled content, so it scrolls and clips with the rows.

**Tech Stack:** .NET 10, Avalonia 12.2.2, xunit.v3 with Avalonia.Headless.

**Spec:** docs/superpowers/specs/2026-12-21-drag-reorder-design.md

## Global Constraints

- One implementation. `IReorderSource`, `PlaylistView.axaml` and `SettingsView.axaml` don't change. No new dependency.
- Alt+↑/↓, Tab and focus behave as today: their tests in `ReorderListTests` stay unchanged and green.
- Vertical lists only. Slides and the glide take 160 ms, `CubicEaseOut`. A drag starts after 4 px (`Nudge`).
- Nothing shown during a drag depends on the dragged row's container: it can be recycled.
- No `*-deferred.md` notes. PR title `feat(app): …`.

## Checked in Avalonia 12.2.2 (headless probe)

- `container.Bounds` ignores `RenderTransform`; `TranslatePoint` includes it. Measure resting rows with `Bounds`.
- `RenderTargetBitmap.Render(container)` draws the row at 0,0 whatever its place in the list.
- `container.RenderTransform` reads the animated value; `GetBaseValue(RenderTransformProperty)` reads the target.
- A captured pointer reports moves outside the window; `PointerReleased` comes before `PointerCaptureLost`.
- Showing another window doesn't raise `Deactivated` in headless.

## Review Focus

- The dragged row scrolls far out of view, so its container is reused: picture, ghost and drop stay right (Task 2).
- The mouse wheel turns during a drag: the lifted row stays under the mouse and the ghost follows (Task 2).
- The playlist reloads or Undo adds a row mid-drag: the drag cancels, nothing moves (Task 2).
- Another mouse button is pressed or released during a drag: the drag goes on (Task 2).
- A new drag, or a list change, starts while the last row still glides: no row stays hidden or shifted (Task 3).

### Task 1: Landing and sliding rules

**Files:** create `src/Matinee.App/Controls/ReorderSlots.cs`, `tests/Matinee.App.Tests/ReorderSlotsTests.cs`.

**Interfaces, produces:**

```csharp
internal readonly record struct ReorderSlot(int Index, double Top, double Height); // a row at rest, in the list's coordinates

/// rows: the realized rows, ascending and contiguous; the dragged one may be missing. from/height: the dragged row's.
internal sealed class ReorderSlots(IReadOnlyList<ReorderSlot> rows, int from, double height)
{
    public int Landing(double top);        // the index it lands at when the lifted row's top is here
    public double TopAt(int to);           // where the ghost goes
    public double Shift(int index, int to); // 0, -height or +height
}
```

Rules:

- `Landing`: a row below `from` is passed when `top + height > its middle`; one above when `top < its middle`. Passed
  rows below: the last passed. Passed rows above: the first passed. None passed: `from`, except that with `from` above
  the realized rows it is `first.Index - 1`, and with `from` below them `last.Index + 1`.
- `TopAt`: `to == from` and realized: its own top. `to > from`: bottom of row `to` minus `height`, or
  `first.Top - height` when `to` is just above the realized rows. `to < from`: top of row `to`, or the last row's
  bottom when `to` is just below them. No rows: 0.
- `Shift`: `-height` for `from < index <= to`, `+height` for `to <= index < from`, else 0.

- [ ] **Step 1: Write the failing tests.** Rows `r0..r3`, 40 high, unless given:

```csharp
[Theory]
[InlineData(0, 0, 0)]    // at rest
[InlineData(0, 19, 0)]   // not yet past the next row's middle
[InlineData(0, 21, 1)]
[InlineData(0, 500, 3)]
[InlineData(2, 61, 2)]
[InlineData(2, 59, 1)]
[InlineData(2, -50, 0)]
public void ARowLandsPastTheMiddlesItHasPassed(int from, double top, int to)

[Fact] public void RowsOfDifferentHeightsKeepTheirOrder() // heights 40, 100, 20; from 0
// Landing(49) == 0, Landing(51) == 1; TopAt(1) == 100; TopAt(2) == 120; Shift(1, 2) == -40

[Theory] // from, to, shifts of r0..r3
[InlineData(0, 2, "0 -40 -40 0")]
[InlineData(3, 1, "0 40 40 0")]
[InlineData(1, 1, "0 0 0 0")]
public void OnlyTheRowsBetweenSlide(int from, int to, string shifts)

[Fact] public void ADraggedRowThatIsNoLongerRealizedStillLands()
// rows 50..59 at Top = index * 40. from 0: Landing(2100) == 53, TopAt(53) == 2120, Landing(1900) == 49, TopAt(49) == 1960
// from 100: Landing(2100) == 53, TopAt(53) == 2120, Landing(2500) == 60, TopAt(60) == 2400

[Fact] public void TheOnlyRowStaysWhereItIs() // Landing(300) == 0, TopAt(0) == 0
```

- [ ] **Step 2:** `dotnet test tests/Matinee.App.Tests --filter ReorderSlots`: fails to compile, `ReorderSlots` missing.
- [ ] **Step 3:** Implement the rules above.
- [ ] **Step 4:** Same command: all pass.
- [ ] **Step 5:** Commit: `feat(app): work out where a dragged row lands`.

### Task 2: Drag with the mouse, lifted row and ghost

**Files:** modify `src/Matinee.App/Controls/{ReorderList,ReorderRow}.cs`, `Theme/ReorderList.axaml`,
`tests/Matinee.App.Tests/{ReorderListTests,HomeLayoutSettingsViewTests,PlaylistEditingTests}.cs`.

**Interfaces:**
- Consumes: `ReorderSlots` from Task 1.
- Produces, on `ReorderList`: `internal int? Landing` (null: no drag); `internal double ShiftOf(Control container)` (the
  target from `GetBaseValue`, not the animated value). Template parts: `PART_DragLayer` (`Canvas`, not hit-testable),
  holding `Image` `PART_Ghost` (opacity 0.35) and `Border` `PART_Lifted` (shadow, card background, an `Image` inside).
- `ReorderRow.Show(bool movable, bool dragged)`: `:dragged` hides the row's content (opacity 0, keeps its space).
- Removes: `DataFor`, `StartDrag`, `RowFormat`, every `DragDrop` handler, `GapAt`, `_gap`, `:dropabove`, `:dropbelow`
  and both mark borders.

Decisions:

- `ReorderList` gets its own `ControlTheme` (drop `StyleKeyOverride`): a `Panel` with the `ItemsPresenter`, then the layer.
- Left press on the grip captures the pointer to the list and marks the event handled. Past 4 px the drag starts: take
  one `RenderTargetBitmap` of the container at the window's `RenderScaling`, used by both images; remember the row,
  its index, its height and the grab offset; set the list's cursor to `SizeNorthSouth`.
- Every move and every scroll of the ancestor `ScrollViewer` (`ScrollChanged`) runs one `Update()`: lifted top = mouse Y
  − grab offset, clamped to the list; then landing, ghost top, and `RenderTransform` on each realized container.
- `PrepareContainerForItemOverride` applies `:dragged` and the shift too; `ClearContainerForItemOverride` clears them.
- Edge scrolling keeps `Step`/`ScrollStep` and calls `Update()`.
- Left release: end the drag, clear shifts, then `MoveTo(row, landing)` when it differs from the start; `_held = row`.
- Cancel on: Esc (handled in the window's tunnel handler, so the page doesn't go back), `PointerCaptureLost`, the
  window's `Deactivated`, any `ItemsView.CollectionChanged`, `Source` changing, detaching. Cancel releases the capture.
- Alt+↑/↓ during a drag is swallowed. Presses and releases of other buttons are ignored.

- [ ] **Step 1: Write the failing tests** in `ReorderListTests`, replacing those that use `Drag(…, IDataTransfer)` or
  `Marks`. Helpers, using `window.MouseDown/MouseMove/MouseUp`:

```csharp
private static Point Grip(Window window, ReorderList list, int row);              // the middle of that row's grip
private static void PickUp(Window window, ReorderList list, int row);             // press the grip, move 5 px down
private static void DragTo(Window window, ReorderList list, double listY);        // move the mouse to this Y in the list
private static void Drop(Window window);                                          // release where the mouse is
private static string Shifts(ReorderList list);                                   // ShiftOf each realized row, by index
```

| Test | Asserts |
|---|---|
| `ADropLandsWhereTheGhostIs` (0→2, 3→0, 0→3; plain and virtualized) | before the drop: `Landing`, ghost `Canvas.Top == landing * 40`, `Shifts` (0→2: `"0 -40 -40 0"`); after: the order, exactly one move, `Landing == null`, all shifts 0, layer not visible |
| `ThePickedUpRowStartsAsItsOwnGhost` | after `PickUp(0)`: `Landing == 0`, ghost top 0, only row 0 is `:dragged`, both images have a source |
| `ADropOnItsOwnPlaceMovesNothing` | pick up 1, go to row 3, come back, drop: `Moves` empty |
| `OnlyTheGripStartsADragAndAClickOnItDoesNothing` | press and move from a button, and press and release on the grip: `Landing == null`, `Moves` empty |
| `TheLiftedRowStaysInTheList` | mouse far above, below and to the side: lifted top is 0, then `3 * 40`; a side release still drops |
| `ACancelledDragPutsEverythingBack` (Esc, capture lost, row added, `Source = null`, list removed from the window) | `Landing == null`, shifts 0, nothing `:dragged`, `Moves` empty; a later release moves nothing |
| `EscDuringADragGoesNoFurther` | a bubbling `KeyDown` handler on the window doesn't see Esc during a drag, and does after it |
| `OtherMouseButtonsDontEndADrag` | right press and release mid-drag: `Landing` unchanged, then the drop moves |
| `ARowScrolledOutOfSightStillDrops` | 200 virtualized rows; pick up 0, set the offset to `100 * 40`; container 0 is gone, the ghost is in the viewport, no realized row is `:dragged`; the drop gives `Moves == ["r0>" + landing]` |
| `TurningTheWheelMidDragKeepsTheRowUnderTheMouse` | the lifted row's top relative to the scroller is unchanged; `Landing` grew |
| `HoldingADragNearAnEdgeScrollsUntilItEnds` (both edges) | the offset moves the right way and `Landing` follows; after Esc it stops |
| `AfterADropTheKeysGoOnWithTheDroppedRow` | as today, with the new helpers |
| `AltArrowsDoNothingMidDrag` | `Moves` empty |

  In `HomeLayoutSettingsViewTests`: replace the two drop tests with one, `DraggingARowByItsGripMovesAndSavesIt` (0→2;
  order `continue-watching, latest:m, next-up, favorites:m`, and the store has the same). In `PlaylistEditingTests`: add
  `DraggingARowByItsGripMovesItOnTheServer` (0→2; `Edits == ["MoveInPlaylistAsync(p1, entry-a, entry-c)"]`) and
  `AReloadMidDragCancelsIt` (no edits, no hidden row).

- [ ] **Step 2:** `dotnet test tests/Matinee.App.Tests --filter "ReorderList|HomeLayoutSettingsView|PlaylistEditing"`: the new tests fail.
- [ ] **Step 3:** Implement as decided above. Update the class comment and the grip's tooltip only where they're now wrong.
- [ ] **Step 4:** Same command: all pass, including the unchanged Alt+↑/↓ and Tab tests.
- [ ] **Step 5:** Commit: `feat(app): drag the row itself, with a ghost where it lands`.

### Task 3: Slides and the glide

**Files:** modify `ReorderList.cs`, `ReorderListTests.cs`.

**Interfaces, produces:** `internal bool IsGliding` on `ReorderList`.

Decisions:

- Rows realized when the drag starts, and rows whose shift changes later, slide with a `TransformOperationsTransition`.
  A row that scrolls into view gets its shift with no animation.
- On release the move is made at once. Each row still mid-slide starts from where it visibly is (animated value minus
  target, kept by item, since containers can change) and slides to 0; no row jumps.
- The lifted picture glides from its place to the ghost's; the ghost goes, and the row stays `:dragged` until the glide
  ends. A cancel glides back the same way when the row's own place is on screen, otherwise it just ends.
- A new press on a grip, a list change, a `Source` change or detaching ends the glide at once.

- [ ] **Step 1: Write the failing tests** (wait by polling `IsGliding` with a 2 s limit, never a fixed delay):

| Test | Asserts |
|---|---|
| `RowsSlideRatherThanJump` | right after a drag 0→2, row 1's animated Y is above -40 while `ShiftOf` is -40; later it reaches -40 |
| `TheMoveIsMadeBeforeTheGlideEnds` | right after `Drop`: order changed, `IsGliding`, the moved row is `:dragged`; when it ends: nothing `:dragged`, layer not visible |
| `ARowScrolledIntoViewIsAlreadyInPlace` | its animated Y equals `ShiftOf` at once |
| `AChangeDuringTheGlideLeavesNoRowHidden` (row added, new drag, list removed) | the old row isn't `:dragged`, all shifts are right |

- [ ] **Step 2:** `dotnet test tests/Matinee.App.Tests --filter ReorderList`: the new tests fail.
- [ ] **Step 3:** Implement. **Step 4:** Same command: all pass, five runs in a row (timing).
- [ ] **Step 5:** Commit: `feat(app): slide rows aside while dragging`.

### Task 4: Verify

- [ ] `dotnet test Matinee.slnx`: all pass, no build warnings.
- [ ] `git grep -nE "DragDrop|dropabove|DataFor" src tests`: no hits.
- [ ] Whole-branch review by a fresh reviewer; fix what it finds.
- [ ] Give the owner the `build/dev/run-dev.ps1 -Copy` command and this list: feel and look of a drag in Settings › Home
  and a long playlist, edge scrolling, Esc, switching windows mid-drag (not testable in headless), light and dark theme.
- [ ] Offer the PR.
