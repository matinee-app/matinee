# Keyboard navigation, PR 2: Settings and forms. Implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Settings, sign-in, "Who's watching?", the profile editor, dialogs, the update banner, the notice's button and the
filter menu can be used fully with arrows, Enter and Esc.

**Architecture:** Part 1's `FocusNavigator` stays the only thing that moves the focus. It learns two things: a *region* (the
open Settings page, entered sideways) and something *below* everything (the notice's button). A small `ScreenFocus` gives
the same keys to what has no shell around it: sign-in, profiles and dialogs. `MenuFocus` gets a second kind, a panel with
columns, for the filter menu.

**Tech stack:** .NET 10, Avalonia 12.2.2, xUnit with Avalonia.Headless.

**Spec:** [2026-12-22-keyboard-navigation-design.md](../specs/2026-12-22-keyboard-navigation-design.md), mainly "Settings and
forms". This plan doesn't repeat it. The player is PR 3.

## Decisions the design leaves open

Proposed here; approving the plan approves them.

1. **Settings categories:** Enter opens a category and goes to its first control. Right goes to where you were in the open
   category, else to its first control. Up and Down never cross between the list and the page.
2. **Tab in Settings:** the category list and each reorder list are one stop; every other control is a stop, as now.
3. **Profile colours:** one Tab stop that starts on the picked colour. Left and Right move, Enter picks.
4. **Filter panel:** by keyboard it opens visibly on the first choice. Up and Down stay in a column, Left and Right change
   column, Tab goes from column to column and to "Clear filters". Moving through the years picks nothing; Enter does.
5. **Notice button ("Undo"):** Down with nothing further down goes to it, any other arrow goes back. Tab reaches it last.
6. **Wheel over a dropdown that has the focus:** scrolls the page. Today it silently changes the setting, and with arrow keys
   far more dropdowns will have the focus.
7. **Held Esc:** goes back page by page only if its first press did. If that press closed a menu or dialog, or cleared the
   search, holding on does nothing more.

## Global constraints

- Read `tests/CLAUDE.md` before any test. Steps name behaviours, not test code. Each is first seen to fail.
- Build and test with `-c Release`; while working, only the affected class:
  `dotnet test tests/Matinee.App.Tests -c Release --filter "FullyQualifiedName~<Class>"`.
- With the mouse everything looks and works as now, except decision 6. No ring after a click.
- A text box keeps Left, Right, Home and End; a slider Left and Right.
- Never touch the owner's running Matinee or `%LOCALAPPDATA%\Matinee`.
- "Commit" steps are local, and only once the owner has agreed to them. Never push without asking.

## What probes of the current code showed

- On sign-in, Enter on "Use Quick Connect", "Cancel" or "Switch profile" signs in instead: key bindings on the form run
  before the focused button gets the key.
- "Change" sits inside the address box. The navigator stops at the box, so it would never reach the button.
- A closed `ComboBox` with the focus changes its value with the wheel.
- While a shortcut is being recorded, its button is hidden and `PageFocus` moves the focus to the next key.
- Focusing a `ListBoxItem` doesn't select it, Enter does. So the year list needs no special handling for that.
- "Who's watching?" losing its focus on arrows does **not** show headless, neither at start nor when opened from a menu.
  Find its cause in the real app before fixing it (task 4).

## Files

New: `src/Matinee.App/Focusing/ScreenFocus.cs`; tests `SettingsFocusTests.cs`, `ScreenFocusTests.cs`.

Changed: `Focusing/` (`FocusNavigator`, `NavGroup`, `PageFocus`, `MenuFocus`), `MainWindow`, `ShellView`, `SettingsView`,
`ReorderList`, `LoginView`, `ProfilePickerView`, `ProfileEditorView`, `UpdateBanner`, `LibraryView` (filter panel),
`Theme/Controls.axaml`.

## Review focus

What is most likely to bite, and the task that proves it:

- A button that goes off while its command runs (Connect, Sign out, Reset) keeps the focus afterwards. Tasks 1 and 3.
- Enter held from one screen into the next presses nothing there (a dialog's Cancel, a profile's tile). Task 3.
- Filter choices that arrive after the panel opened. Task 6.
- A setting scrolled far below the category list: Left still finds the list. Task 1.
- Mouse and keyboard mixed: arrows go on from what was clicked, and turning the wheel never pulls the page back. Tasks 1, 3.

---

### Task 1: Settings: categories and values

**Files:** change `NavGroup.cs`, `FocusNavigator.cs`, `PageFocus.cs`, `SettingsView.axaml(.cs)`; test `SettingsFocusTests.cs`
(through `NavWindow`).

**Produces:**
- `NavGroup.IsRegion` (bool): a container that isn't a stop itself, and remembers the last focused control in it.
- `NavGroup.Right` (Control) and `NavGroup.Left` (Control, inherited by what is inside): where that arrow goes when nothing
  is beside the focus. Either may name a group or a region.
- `bool FocusNavigator.EnterRegion(Control region, bool atStart)`: the remembered control, or with `atStart` the first; false
  when nothing in it can have the focus yet.
- `void PageFocus.GoTo(Func<bool> focus)`: tried after each layout until it succeeds. Another key, a click, the wheel or a
  page change ends it, as with the other waits.

**Decisions:**
- `SettingsView` gets `IsPage`. `CategoryList` is a `List` with `Right` = the panel of pages; that panel is the region, with
  `Left` = `CategoryList`.
- Up and Down never enter a region from outside, and from inside never go to its `Left` target. The banner above stays
  reachable from both.
- Enter on a category uses `GoTo`, because Home's and the rail's rows load after the page shows.
- A remembered control that is hidden (another category) counts as none.

- [ ] Write failing tests for: Down in the list moving without opening, Enter opening and landing on the first control, also
      when Home's rows arrive later; Right and then Left between the list and the page, also at 720×480 from a control scrolled
      below the list, and Left again entering the rail; Down through every control of the Playback page, changing no value;
      Down leaving a slider and Left/Right moving it; "Sign out" and "Remove" side by side reached with Left and Right.
- [ ] Add the mixed cases: a click on a switch, then Down, goes on from there with a ring; wheel after arrows leaves the
      scroll position alone.
- [ ] Run: they fail. Implement. Run the class, `PageFocusTests`, `FocusNavigatorTests` and `RailFocusTests`: they pass.
- [ ] Commit `feat: move through Settings with the arrow keys`.

### Task 2: Settings: lists, shortcuts and the wheel

**Files:** change `SettingsView.axaml(.cs)`, `ReorderList.cs`, `MainWindow.axaml.cs`, `ShortcutService.cs`, `ShellView`,
`Theme/Controls.axaml` or a small attached behaviour; test `SettingsFocusTests.cs`, `ReorderListTests.cs`.

**Decisions:**
- The three reorder lists become `Items` groups with `IdOf` set. `ReorderList`'s own Tab code then has no user left: remove it,
  with `TabWalksTheRowsAsShownThenLeaves`.
- `PageFocus` is suspended while a shortcut is being recorded, and a recorded key doesn't count as "using the keyboard".
- The wheel over a closed dropdown is passed on to what scrolls around it, everywhere in the app.

- [ ] Write failing tests for: Down through the rows of Home's list and on to "Reset to default", Alt+Down still moving the
      row, Tab passing the list in one press; nothing else focused while recording, then the row's + with a ring if recording
      began by keyboard and without if by mouse, also when the recorded key is an arrow; the wheel over a focused dropdown
      scrolling and leaving its value.
- [ ] Run: they fail. Implement. Run with `ShortcutsPageTests`, `HomeLayoutSettingsViewTests`, `PlaylistEditingTests`.
- [ ] Commit `feat: reach every list and shortcut in Settings with the arrow keys`.

### Task 3: Screens without the shell, and dialogs

**Files:** create `ScreenFocus.cs`; change `MainWindow.axaml(.cs)`, `ShellView.axaml.cs`; test `ScreenFocusTests.cs`.

**Produces:** `ScreenFocus(Control root)` with `bool HandleKey(NavAction action, bool isRepeat)`, `void InputWas(bool keyboard)`
and `bool IsActive { get; set; }`.

**Decisions:**
- `MainWindow` has two: one for the dialog layer, one for the window when no shell shows. A key goes to the dialog, then the
  shell, then the screen. The dialog's never leaves the dialog.
- Views keep choosing their own starting focus. `ScreenFocus` adds what `ShellView` has: a focus given by code gets its ring
  when the keyboard is in use (share that code), and a held Enter presses no button.
- Focus lost while the keyboard is in use (a button off or hidden) returns to the same control, else to the stop now in its
  place. With the mouse, or when the screen has just changed, the next arrow brings it back and does nothing else.
- Decision 7 is one flag: a repeated Esc goes back only when the press that began it did.

- [ ] Write failing tests for: arrows and Tab in a dialog with a text box staying inside it, and starting with a ring when
      opened by keyboard, without one by mouse; closing it giving the focus back on a screen without the shell; Enter held
      from the button that opened it not cancelling; Esc held in a menu or dialog leaving the page open, and held on a page
      still going back page by page.
- [ ] Run: they fail. Implement. Run the class, `ConfirmDialogTests`, `ShortcutRoutingTests`, `PageFocusTests`: they pass.
- [ ] Commit `feat: use dialogs with the arrow keys`.

### Task 4: Sign-in, "Who's watching?" and the profile editor

**Files:** change `LoginView.axaml`, `ProfilePickerView.axaml(.cs)`, `ProfileEditorView.axaml`, `Theme/Controls.axaml`; test
`ScreenFocusTests.cs`, `ProfileViewsTests.cs`.

**Decisions:**
- Sign-in's Enter bindings move from the panels to the text boxes. The locked address isn't a Tab stop, so "Change" is
  reached. Quick Connect's step starts on Cancel.
- The tiles with "Add profile" are one `Cluster`; the picker's own arrow code goes.
- The swatches are one `Cluster` with `IsStart` on the picked one, and a round ring that doesn't cover the neighbours.

- [ ] In the real app (`run-dev.ps1 -Fresh`, with two profiles made there), find why arrows show no focus on "Who's
      watching?", at start and from the rail's menu. Write a failing test if headless can show the cause; if not, say so.
- [ ] Write failing tests for: Enter on "Use Quick Connect" and on "Cancel" doing that and not signing in, and still
      signing in from the password box; "Change" reached with the arrows; every control of the editor reached with arrows
      only, Left and Right in the name box moving the caret, Right along the colours picking none until Enter; Up from
      "Manage profiles" returning to the tile you left.
- [ ] Run: they fail. Implement. Run both classes and `LoginViewModelTests`: they pass.
- [ ] Commit `feat: sign in and manage profiles with the arrow keys`.

### Task 5: The update banner and the notice

**Files:** change `UpdateBanner.axaml`, `MainWindow.axaml(.cs)`, `ShellView`, `FocusNavigator.cs`; test `ScreenFocusTests.cs`.

**Produces:** `Control? FocusNavigator.Below { get; set; }`: outside the root, the last Tab stop, and where Down goes when the
page has nothing further down and can't scroll on.

**Decisions:**
- The banner's buttons are one `Cluster`. When a button is replaced (Download by Cancel) the focus stays in the banner;
  when the banner goes, it returns to the page.
- Tab order on the screens without the shell: Back, banner, screen, notice.

- [ ] Write failing tests for: Up from the page's top to the banner and Down again, in the shell and on sign-in; Download
      then landing on Cancel, and Later landing in the page; Down from the last row of Home to "Undo", Enter running it and
      the focus returning to the page.
- [ ] Run: they fail. Implement. Run the class and `UpdateBannerViewTests`: they pass.
- [ ] Commit `feat: reach the update banner and Undo with the arrow keys`.

### Task 6: The filter panel

**Files:** change `MenuFocus.cs`, `LibraryView.axaml`; test `MenuFocusTests.cs`, `LibraryViewTests.cs`.

**Produces:** `MenuFocus.IsPanel` (bool), beside `IsMenu`: same opening and return of the focus, but it keeps the groups declared
inside it, and Tab goes from group to group.

**Decisions:**
- Each column is a `List`. The year list builds all its rows (there are about a hundred at most).
- With nothing to choose, the panel itself takes the focus, so Esc closes it. Once choices arrive, the first gets the focus,
  unless a key was pressed meanwhile.

- [ ] Write failing tests for: opened with Enter, the first genre focused with a ring; opened by mouse, no ring; Down, Right
      to the years, moving there changing no filter and Enter setting it; Esc closing it onto the Filter button with a ring;
      the same Esc in an empty panel; choices arriving late (`BeforeCall`) getting the focus.
- [ ] Run: they fail. Implement. Run both classes: they pass.
- [ ] Commit `feat: choose filters with the arrow keys`.

### Task 7: The whole of it

- [ ] Rebuild the solution (`dotnet build -c Release`), then run all six test projects.
- [ ] Repeat the new test classes 20 times, some of them with the CPU busy.
- [ ] Drive the real app against a throwaway fake server in the scratchpad: every screen above with arrows, Enter and Esc
      only, then with the mouse mixed in; both themes; 720×480 and large; slow loading; the panel and menus as real windows.
- [ ] One fresh reviewer for the whole branch. Fix what holds up, and run all tests again.
- [ ] Report to the owner, and ask before pushing or opening the PR.
