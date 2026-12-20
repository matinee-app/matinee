# Playback Speed Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Playback speed 0.5×–2× in the player: `[` / `]` / Backspace, a bottom-bar button with a list of steps, a
notice over the video and a "Speed" row in the info overlay.

**Architecture:** mpv holds the speed. `IPlayer.SetSpeed` sets mpv's `speed`; `MpvPlayer` observes it into
`PlayerState.Speed` like `volume`. The view model only mirrors the state. One mpv instance lives as long as the player
and mpv keeps `speed` across `loadfile`, so speed lasts until the player closes.

**Tech Stack:** .NET, Avalonia 12, CommunityToolkit.Mvvm, libmpv, xUnit (+ Avalonia.Headless for views).

**Spec:** `docs/superpowers/specs/2026-12-20-playback-speed-design.md`

## Global Constraints

- Steps exactly: 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2. Min 0.5, max 2, normal 1.
- Labels use the real multiplication sign `×` and invariant culture: "1×", "1.5×", "0.75×".
- Notice text: `Speed <label>` ("Speed 1.5×").
- Not saved in settings. `audio-pitch-correction` not touched. `MpvPlayer.LoadAsync` must not reset `speed`.
- Key help copy: "Slower", "Faster", "Normal speed". Tooltip: "Playback speed ([ / ])".
- Source files UTF-8 without BOM.

## Review Focus

- **AltGr layouts:** `[` arrives as some other `Key` with Ctrl+Alt and symbol "["; it must still map (Task 3 test).
- **Ends of the range:** `]` at 2× stays 2× and still shows "Speed 2×"; `[` at 0.5× likewise (Task 4 test).
- **Off-grid speed** (mpv reports e.g. 1.1 from somewhere else): `]` goes to 1.25, `[` to 1, the menu checks nothing
  (Task 1 and Task 4 tests).
- **Next episode:** speed set before the second load still reads back after it (Task 2 mpv test).
- **Backspace in a text field:** the player has no text input; Backspace is only mapped in the player key map, so no
  conflict — no test needed beyond the key map.

---

### Task 1: Core speed model

**Files:**
- Create: `src/Matinee.Core/Playback/PlaybackSpeed.cs`
- Modify: `src/Matinee.Core/Playback/IPlayer.cs`, `tests/Matinee.Core.Tests/Fakes/FakePlayer.cs`
- Test: `tests/Matinee.Core.Tests/PlaybackSpeedTests.cs`

**Interfaces:**
- Produces: `static class PlaybackSpeed { const double Min = 0.5, Max = 2, Normal = 1; IReadOnlyList<double> Steps;
  double Step(double current, int direction); double Clamp(double speed); string Label(double speed); }`
- Produces: `PlayerState.Speed` — `public double Speed { get; init; } = PlaybackSpeed.Normal;` declared in the record
  body (keeps every positional constructor call unchanged).
- Produces: `IPlayer.SetSpeed(double speed)` — clamped to Min–Max. `FakePlayer.SetSpeed` emits
  `State with { Speed = PlaybackSpeed.Clamp(speed) }`.

- [ ] **Step 1: Write failing tests** in `PlaybackSpeedTests`:
  - `StepsAreQuarterSteps`: `Assert.Equal([0.5, 0.75, 1, 1.25, 1.5, 1.75, 2], PlaybackSpeed.Steps)`.
  - `StepUpAndDown` theory: (1, +1 → 1.25), (1, −1 → 0.75), (2, +1 → 2), (0.5, −1 → 0.5), (1.1, +1 → 1.25),
    (1.1, −1 → 1), (3, −1 → 2), (0.1, +1 → 0.5).
  - `Labels` theory: 1 → "1×", 1.5 → "1.5×", 0.75 → "0.75×", 2 → "2×".
  - `ClampKeepsTheRange`: Clamp(4) == 2, Clamp(0.1) == 0.5, Clamp(1.3) == 1.3.
  - `InitialStateIsNormalSpeed`: `PlayerState.Initial.Speed == 1`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter PlaybackSpeedTests` — fails to compile.
- [ ] **Step 3: Implement.** `Step`: up → first step greater than `current + 1e-9`, else Max; down → last step less
  than `current − 1e-9`, else Min (an out-of-range value lands on the nearest end). `Label`:
  `speed.ToString("0.##", CultureInfo.InvariantCulture) + "×"`. Add `SetSpeed` to `IPlayer` with a doc comment
  ("mpv `speed`; kept across files, clamped to Min–Max") and to `FakePlayer`.
- [ ] **Step 4: Run** `dotnet test tests/Matinee.Core.Tests` — all pass (the build of App/Mpv may now fail until
  Task 2; run the Core project only).
- [ ] **Step 5: Commit** `feat(player): playback speed model` (stage the files above by path).

### Task 2: mpv speed

**Files:**
- Modify: `src/Matinee.Mpv/MpvPlayer.cs`
- Test: `tests/Matinee.Mpv.Tests/MpvStateTests.cs`, `tests/Matinee.Mpv.Tests/MpvPlayerTests.cs`

**Interfaces:**
- Consumes: `PlaybackSpeed`, `PlayerState.Speed`, `IPlayer.SetSpeed` (Task 1).
- Produces: `MpvPlayer.Prop.Speed`, observed as `"speed"` (`MpvFormat.Double`).

- [ ] **Step 1: Write failing tests.**
  - `MpvStateTests.ThePlayersOwnSettingsStillApplyBetweenFiles`: add
    `Assert.Equal(1.5, MpvPlayer.Apply(Reset, MpvPlayer.Prop.Speed, 1.5, previousFile: true).Speed)`.
  - `MpvPlayerTests.SpeedSetBeforeTheNextLoadSticks`: load a file, `SetSpeed(1.5)`, wait until `State.Speed == 1.5`,
    load a second file (as the existing second-load test does), assert `State.Speed == 1.5` after it plays.
  - `MpvPlayerTests.SpeedClampsToTheRange`: after load, `SetSpeed(2)` → waits for 2; `SetSpeed(4)` → stays 2.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.Mpv.Tests --filter "MpvStateTests|Speed"` — fails.
- [ ] **Step 3: Implement** `SetSpeed` as
  `TrySetProperty("speed", PlaybackSpeed.Clamp(speed).ToString("0.###", CultureInfo.InvariantCulture))`; add
  `Prop.Speed` at the end of the enum, observe it beside `volume`, and in `Apply`:
  `Prop.Speed => s with { Speed = value is double v && double.IsFinite(v) ? v : s.Speed }`. Not in the
  `previousFile` skip list.
- [ ] **Step 4: Run** `dotnet test tests/Matinee.Mpv.Tests` — all pass.
- [ ] **Step 5: Commit** `feat(player): mpv playback speed`.

### Task 3: Speed keys

**Files:**
- Modify: `src/Matinee.App/Features/Player/PlayerKeys.cs`
- Test: `tests/Matinee.App.Tests/PlayerKeysTests.cs`

**Interfaces:**
- Produces: `PlayerCommand.SpeedDown`, `SpeedUp`, `SpeedReset` (appended after `ToggleInfo`).

- [ ] **Step 1: Write failing tests.**
  - `SpeedKeysMap` theory: `OemOpenBrackets → SpeedDown`, `OemCloseBrackets → SpeedUp`, `Back → SpeedReset`
    (no modifiers).
  - `SpeedKeysMatchTheTypedBracket`: `Map(Key.D8, KeyModifiers.Control | KeyModifiers.Alt, "[") == SpeedDown` and
    `Map(Key.D9, KeyModifiers.Control | KeyModifiers.Alt, "]") == SpeedUp` (AltGr layouts).
  - `SpeedKeysInTheHelp`: `Help()` contains `("[", "Slower")`, `("]", "Faster")`, `("Backspace", "Normal speed")`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter PlayerKeysTests` — fails.
- [ ] **Step 3: Implement.** Bindings after the volume/mute rows; `Map` falls back to symbol "[" / "]" the same way as
  "?"; `Descriptions` entries; `KeyName`: `OemOpenBrackets → "["`, `OemCloseBrackets → "]"`, `Back → "Backspace"`.
  Update the class doc comment's key list.
- [ ] **Step 4: Run** the filter again — passes.
- [ ] **Step 5: Commit** `feat(player): speed keys`.

### Task 4: View model and info row

**Files:**
- Create: `src/Matinee.App/Features/Player/PlayerViewModel.Speed.cs`
- Modify: `src/Matinee.App/Features/Player/PlayerViewModel.cs` (`Execute` switch, `OnStateChanged`),
  `src/Matinee.App/Features/Player/PlaybackInfo.cs`
- Test: `tests/Matinee.App.Tests/PlayerSpeedTests.cs` (set up like `PlayerMoreControlsTests`),
  `tests/Matinee.App.Tests/PlaybackInfoTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 3.
- Produces on `PlayerViewModel`: `sealed record SpeedOption(double Value, string Label)` (in the Speed file);
  `static IReadOnlyList<SpeedOption> SpeedOptions` (one per step); `[ObservableProperty] string SpeedLabel`
  (from state, "1×" initially); `[ObservableProperty] SpeedOption? SelectedSpeed` (the option equal to the state's
  speed, null when off-grid; setting it from the UI calls `SetSpeed` and shows the notice, guarded by `_syncing`);
  `void StepSpeed(int direction)`; `void ResetSpeed()`.
- Produces: `PlaybackInfo` row `("Speed", PlaybackSpeed.Label(state.Speed))` after "Cache".

- [ ] **Step 1: Write failing tests** in `PlayerSpeedTests`:
  - `RightBracketSpeedsUp`: `HandleKey(OemCloseBrackets)` → `_player.State.Speed == 1.25`, `Notice == "Speed 1.25×"`,
    `SpeedLabel == "1.25×"`.
  - `LeftBracketSlowsDown`: → 0.75, "Speed 0.75×".
  - `BackspaceResets`: emit Speed 1.5, Backspace → 1, "Speed 1×".
  - `AtTheTopItStaysAndSaysSo`: emit Speed 2, `]` → 2, "Speed 2×"; same at 0.5 with `[`.
  - `PickingFromTheMenuSetsTheSpeed`: `vm.SelectedSpeed = SpeedOptions[4]` → speed 1.5, notice "Speed 1.5×".
  - `MenuFollowsThePlayer`: emit Speed 1.75 → `SelectedSpeed.Value == 1.75`; emit 1.1 → `SelectedSpeed == null`,
    `SpeedLabel == "1.1×"`; and emitting does not call SetSpeed back (state stays 1.1).
  - `OffGridStepsOntoTheGrid`: emit 1.1, `]` → 1.25.
  - `PlaybackInfoTests.FullStatsReadAsLines`: expected keys end with `"Cache", "Speed"`; new
    `SpeedRowShowsTheLabel`: state with Speed 1.5 → `"1.5×"`.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter "PlayerSpeedTests|PlaybackInfoTests"` — fails.
- [ ] **Step 3: Implement.** `Execute` cases for the three commands; `OnStateChanged` sets `SpeedLabel` and
  `SelectedSpeed` inside the `_syncing` block; notice uses the target value (mpv reports back asynchronously).
- [ ] **Step 4: Run** the filter, then all of `tests/Matinee.App.Tests` — pass.
- [ ] **Step 5: Commit** `feat(player): playback speed in the player`.

### Task 5: Bottom-bar speed button

**Files:**
- Modify: `src/Matinee.App/Features/Player/PlayerOverlayView.axaml`
- Test: `tests/Matinee.App.Tests/PlayerSpeedViewTests.cs` (headless, like `PlayerVolumeSliderViewTests`)

**Interfaces:**
- Consumes: `SpeedLabel`, `SpeedOptions`, `SelectedSpeed` (Task 4).

- [ ] **Step 1: Write failing tests:** `SpeedButtonShowsTheSpeed` — the overlay has a `Button` named `SpeedButton`
  whose content text is "1×", and after the player emits 1.5 it reads "1.5×"; its tooltip is
  "Playback speed ([ / ])". `SpeedMenuListsTheSteps` — opening its flyout shows a `ListBox` named `SpeedList` with 7
  items, and selecting the 1.5 item sets the player's speed to 1.5.
- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter PlayerSpeedViewTests` — fails.
- [ ] **Step 3: Implement.** In the bottom bar's grid add an `Auto` column before mute (renumber mute, slider,
  fullscreen). `SpeedButton` (`Classes="player"`, text `{Binding SpeedLabel}`, fixed min width so 0.75× doesn't
  shift the bar) with a `Flyout` (placement top) holding `SpeedList` (`Classes="tracks"`,
  `ItemsSource={x:Static p:PlayerViewModel.SpeedOptions}`, `SelectedItem={Binding SelectedSpeed, Mode=TwoWay}`,
  item template shows `Label`). The flyout counts as an open menu the way the tracks flyout does (keeps the controls
  up), and closes after a pick.
- [ ] **Step 4: Run** all of `tests/Matinee.App.Tests` — pass.
- [ ] **Step 5: Commit** `feat(player): speed button in the player bar`.

### Finish

- [ ] `dotnet test` for the whole solution — all pass.
- [ ] Dev build with the `run-dev-build` skill (`-Copy`): play an episode, `]` twice → "Speed 1.5×", audible pitch
  normal, the button reads 1.5×, the info overlay says 1.5×; Shift+N → next episode still 1.5×; close and reopen the
  player → 1×.
- [ ] PR against `main`, title `feat(player): playback speed, 0.5× to 2×`.
