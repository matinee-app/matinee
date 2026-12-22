# Keyboard navigation, PR 3: the player. Implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Everything in the player can be reached and used with Tab, arrows, Enter and Esc, and by navigation actions alone, so
a gamepad only has to send actions.

**Architecture:** One `PlayerInput` per player takes keys and actions from every window and decides who gets them: the
shortcuts, or the controls. `PlayerFocus`, in the overlay view, is the "in the controls" state and moves the focus with part
1's `FocusNavigator`. The menus use part 1 and 2's `MenuFocus`.

**Tech stack:** .NET 10, Avalonia 12.2.2, xUnit with Avalonia.Headless.

**Spec:** [2026-12-22-keyboard-navigation-design.md](../specs/2026-12-22-keyboard-navigation-design.md), "Player". This plan
doesn't repeat it.

## What the spike showed

A throwaway build, driven with real key presses and clicks on Windows, windowed and fullscreen:

- **Focus and its ring work in the controls' window, and it never gets activated by that.** The main window stays in front,
  so nothing in `OverlayLink` has to change.
- Avalonia sends keys to whatever has the focus, whichever window Windows gave them to. Once a control has the focus, the main
  window no longer sees the keys; in a menu, only the menu's own window does. Shortcuts must be passed on from there.
- Hidden controls can't take the focus: entering shows them first.
- The focus is dropped in two cases: fullscreen while the overlay is the active window (after a click on it), and switching to
  another app. Giving it back once a window is active again works.
- "Keep on top" hides in fullscreen, so it can vanish while it has the focus.

## Decisions the design leaves open

Proposed here; approving the plan approves them. They are in the design under "Player".

1. **Actions while watching** (not from the keyboard's arrows): Up enters at the first of the top-right buttons, Down at
   Play/Pause. While a card is up, both go to its main button.
   - Left and Right seek by the usual step.
   - Select skips when there is something to skip (or play next, or try again), else plays or pauses: Enter and Space in one.
   - Back does what Esc does. Page up and down change chapter, Next group enters like Tab. The others do nothing.
2. **Volume slider:** Up and Down change the volume, Left and Right go along the bar. **This changes the design**, which gives
   the slider Left and Right: Fullscreen is to the right of it, and arrows alone could never reach it. Up is "louder" here as
   it is while watching.
3. **Seek bar:** Select on it plays or pauses.
4. **Mouse press while in the controls:** back to watching. Moving the mouse only keeps the controls up.
5. **What had the focus goes away:** a card, or the skip or undo button: to the main button of a card now up, else back to
   watching. A button in a bar: to its neighbour.
6. **A card that comes up never takes the focus by itself**, so an Enter meant for something else can't press it.
7. **Menus:** an episode picked with the keyboard goes back to watching; every other pick stays in, or returns to, its button.
8. **Keyboard shortcuts panel:** Up and Down scroll it, Select and Back close it.
9. **After the player closes** the ring shows if it was closed by key, or if the last thing in it was a
   navigation key or a gamepad's action, not a click.
   Volume, pause and other shortcuts don't count, just as
   they don't outside the player.

## Global constraints

- Read `tests/CLAUDE.md` before any test. Steps name behaviours, not test code. Each is first seen to fail.
- Build and test with `-c Release`; while working, only the affected class. Rebuild the whole solution before the full run.
- While watching, the keyboard and the mouse do exactly what they do now, except for Tab.
- No key sends Up or Down into the controls while watching.
- Never touch the owner's running Matinee or `%LOCALAPPDATA%\Matinee`. Play only from a fake server, with silent test videos.
- "Commit" steps are local. Never push without asking.

## Files

New in `src/Matinee.App/Features/Player/`: `PlayerInput.cs`, `PlayerFocus.cs`. New tests: `PlayerInputTests.cs`,
`PlayerFocusTests.cs`, `PlayerMenuFocusTests.cs`.

Changed: `PlayerOverlayView.axaml(.cs)`, `PlayerOverlayWindow.cs`, `PlayerViewModel(.Controls).cs`, `SeekBar.cs`,
`KeyHelpView.axaml(.cs)`, `MainWindow.axaml.cs`, `Focusing/MenuFocus.cs`, `Focusing/FocusNavigator.cs`, the design document.

## Review focus

What is most likely to bite, and the task that proves it:

- Enter or Esc held across a change: Enter that opened the video or pressed Close, Esc that left the controls. Tasks 1 and 5.
- A shortcut pressed while a menu has the focus, also a changed one, and Space with no shortcut on it. Tasks 1 and 4.
- A click in the middle of keyboard use, then Space and the arrows. Task 2.
- The focused button disappearing: fullscreen, last episode, a card replaced by another. Tasks 2 and 3.
- The episode list refreshing, or the next episode starting, while its menu is open. Task 4.

---

### Task 1: Keys and actions

**Files:** create `PlayerInput.cs`; change `PlayerViewModel.cs`, `PlayerOverlayWindow.cs`, `MainWindow.axaml.cs`; test
`PlayerInputTests.cs` (plain facts, with a fake `IPlayerControls`).

**Produces:**
- `interface IPlayerControls { bool IsActive { get; } bool Enter(NavAction from); bool Handle(NavAction action, bool isRepeat); }`:
  `IsActive` is "in the controls or a menu is open".
- `PlayerViewModel.Input` (`PlayerInput`), with `IPlayerControls? Controls { get; set; }`.
- `bool PlayerInput.Handle(NavAction action, bool isRepeat = false)`: **the entry point for a gamepad.**
- `bool PlayerInput.HandleKey(Key key, KeyModifiers modifiers, PhysicalKey physical = PhysicalKey.None)`, `HandleKeyUp`,
  `ForgetHeldKeys()`: for the main window, the overlay and its menus. `PlayerViewModel.HandleKey` stays, for shortcuts only.

**Decisions:**
- Active: plain arrows, Tab, Shift+Tab, Enter and Esc become actions; any other key goes to the shortcuts, and one without a
  shortcut and without Ctrl or Alt is swallowed, so it can't press or scroll what has the focus.
- Watching: only Tab and Shift+Tab become actions; everything else is a shortcut as now.
- A repeated Select or Back does nothing. Repeated moves and seeks go on.

- [ ] Write failing tests for: each action while watching (decision 1), with and without something to skip; the arrow keys
      while watching still seeking and setting the volume, also when changed to other commands; in the controls, arrows going
      to the controls although shortcuts use them, and Space, M and a changed key still being shortcuts; Space without a
      shortcut swallowed; a held Esc that left the controls not closing the player.
- [ ] Run: they fail. Implement, and route all three kinds of window through it. Run the class, `PlayerViewModelTests`,
      `PlayerMoreControlsTests`, `ShortcutRoutingTests`: they pass.
- [ ] Commit `feat(player): take navigation actions apart from keys`.

### Task 2: In the controls

**Files:** create `PlayerFocus.cs`; change `PlayerOverlayView.axaml(.cs)`, `SeekBar.cs`, `PlayerViewModel.cs`,
`FocusNavigator.cs`; test `PlayerFocusTests.cs` (real overlay view, actions through `PlayerInput.Handle`).

**Produces:**
- `PlayerFocus : IPlayerControls`, made by the overlay view, which sets `Input.Controls`; `void Leave()`.
- `PlayerViewModel.ShowControls()`, now internal, for `PlayerFocus` to call on every action.

**Decisions:**
- Nothing over the video can have the focus while watching: one style on the overlay, turned over by a class (`keys`) set while
  in the controls. That keeps clicks from ever moving the focus. What is in a menu always can.
- Groups: the top bar (Back and the buttons), the seek bar, the bottom row. The skip and undo buttons are stops of their own.
- `FocusNavigator.KeepsFor` stays as it is for other sliders; `PlayerFocus` handles the volume slider and seek bar itself,
  through `StepVolume`, `SeekBack` and `SeekForward`.
- Entering always starts at the same place (decision 1); within the controls a group remembers its last button.
- Every action shows the controls and restarts their timer. When they hide, so does the state.
- When either window becomes active and the focus is gone, it returns to its control, else the nearest in that group.
- The seek bar draws its thumb and thicker track while focused, besides the shared ring.

- [ ] Write failing tests for: Tab, and the Up and Down actions, entering where they should with a ring, also from hidden
      controls; every visible button, the seek bar and the volume reached with arrows alone, with chapters and next shown and
      in a window too narrow for the slider; seek bar and volume steps; Back returning to watching and the next Back leaving
      fullscreen; the timeout returning to watching when playing and not when paused; fullscreen while "Keep on top" has the
      focus; a click on a button, then Space and the arrows doing what they do while watching, from both states.
- [ ] Run: they fail. Implement. Run the class, `PlayerBarLayoutTests`, `PlayerVolumeSliderViewTests`, `FocusNavigatorTests`.
- [ ] Commit `feat(player): use the controls with the arrow keys`.

### Task 3: Skip, undo and the cards

**Files:** change `PlayerOverlayView.axaml`, `PlayerFocus.cs`, `KeyHelpView.axaml(.cs)`; test `PlayerFocusTests.cs`.

**Decisions:** each card's button row is a `Cluster` whose main button (Close, Try again, Play now) has `NavGroup.IsStart`. Focus
on a card, skip or undo outlasts the bars; leaving that place upwards or downwards shows them again.

- [ ] Write failing tests for: Tab, Up and Down each entering a card on its main button; focus on Cancel surviving the timeout
      and Select there keeping the next episode from playing; reconnecting turning into a connection error moving to "Try
      again"; skip pressed, then watching; a card coming up leaving the focus alone; the shortcuts panel scrolled and closed by
      actions.
- [ ] Run: they fail. Implement. Run the class and `PlayerReconnectTests`: they pass.
- [ ] Commit `feat(player): use the cards and the skip button with the arrow keys`.

### Task 4: The menus

**Files:** change `PlayerOverlayView.axaml(.cs)`, `PlayerFocus.cs`, `PlayerOverlayWindow.cs`, `MenuFocus.cs`; test
`PlayerMenuFocusTests.cs`.

**Produces:** `static bool MenuFocus.Handle(Control content, NavAction action)`: what its own key handler does, for actions that
aren't keys. Select presses what has the focus.

**Decisions:**
- Episodes and speed are `IsMenu`. Audio and subtitles, and Video, are `IsPanel` with a group per column and the step rows below
  them. Track lists build every row, so all of them can be reached.
- Shortcuts reach the player from a menu through a class handler on the popup, as `MainWindow` has for its own menus. Headless
  menus lie over the window instead, so a key must not count twice there.
- Closing returns to the button with a ring if the state was "in the controls", else to watching.
- Enter on the speed already in use closes that menu, as a click does.

- [ ] Write failing tests for: each menu opening on the current choice; moving through tracks, aspect and speed changing
      nothing until Select; both columns, the delay and size steps, the switches and "Save frame" reached by arrows; a season
      folded and unfolded, and an episode played; Back returning to the button, and to watching when the mouse opened it; Space
      and a changed shortcut working in an open menu; the focused episode kept when the list refreshes, and the new one focused
      when the next episode starts.
- [ ] Run: they fail. Implement. Run with the four player menu view test classes and `MenuFocusTests`: they pass.
- [ ] Commit `feat(player): use the player's menus with the arrow keys`.

### Task 5: Leaving the player

**Files:** change `MainWindow.axaml.cs`, `PlayerInput.cs`; test `PageFocusTests.cs`, `PlayerInputTests.cs`.

**Produces:** `bool? PlayerInput.UsedKeyboard` (null: nothing in the player said), and the keys held down, handed over between
`MainWindow` and `PlayerInput` when a player opens or closes.

- [ ] Write failing tests for: the ring after closing with Esc when the video was started by mouse; none after a click on Back
      when it was started by keyboard; volume keys changing neither; Enter held on a card's Close not pressing the page's Play.
- [ ] Run: they fail. Implement. Run the classes and `ScreenFocusTests`: they pass.
- [ ] Commit `feat(player): return to the page the way you left the player`.

### Task 6: The real app, and the whole suite

- [ ] With `run-dev-build` in Release, a data folder in the scratchpad and the fake server: every control, card and menu by
      keyboard only; mouse and keyboard mixed; windowed, fullscreen, 720×480; another app in between; the connection dropped and
      back; both themes on the page behind.
- [ ] A temporary key that sends actions through `PlayerInput.Handle`, never committed, to see Up, Down and Select as a gamepad
      would send them.
- [ ] A review of the branch by a fresh agent. Fix what it finds.
- [ ] Rebuild the solution, then run all six test projects.
- [ ] Report, and ask before pushing.
