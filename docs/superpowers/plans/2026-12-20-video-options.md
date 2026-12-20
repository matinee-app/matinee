# Video options Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Aspect override, fill screen, deinterlace and save frame in the player, through a "Video" flyout and keys.

**Architecture:** Four `IPlayer` members map to mpv properties and one command. A `PlayerViewModel.Video.cs` partial owns
the state, the notices, the frame file name, and applies/saves Fill screen like night mode. The overlay gets one
top-bar flyout; Settings › Playback gets one switch.

**Tech Stack:** .NET, Avalonia 12, libmpv, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-20-video-options-design.md`

## Global Constraints

- Aspect list, in order: Auto, 16:9, 4:3, 1.85:1, 2.35:1, 2.39:1; mpv values `-1`, `16:9`, `4:3`, `1.85:1`, `2.35:1`, `2.39:1`.
- Keys: C (cycle aspect), W (fill), D (deinterlace), P (save frame); plain, no modifiers.
- Notices: "Aspect 2.35:1" / "Aspect auto", "Fill screen on" / "Fill screen off", "Deinterlace on" / "Deinterlace off",
  "Frame saved: <file name>", "Couldn't save the frame".
- Info rows, only when not default: "Aspect" = "2.35:1 (override)", "Fill screen" = "On", "Deinterlace" = "On".
- Frame: PNG, `Pictures\Matinee`, `<title> <hh-mm-ss>.png`, invalid file-name characters removed, ` (2)`… on clash.
- `AppSettings.FillScreen` default off, sparse in the file. Settings caption: "Crops the picture to fill the screen when their shapes differ."

## Review Focus

- Next episode in the same player: aspect, panscan and deinterlace survive `loadfile` (mpv test).
- Save frame while loading / no video: a failed command shows "Couldn't save the frame", no crash.
- Titles with `:` `?` `/` (e.g. "Show: Part 1/2") make a valid file name.
- Two saves in the same second don't overwrite each other.
- C/W/D/P with Ctrl/Alt (AltGr) don't fire (only the plain keys map).

---

### Task 1: mpv and IPlayer

**Files:** Modify `src/Matinee.Core/Playback/IPlayer.cs`, `src/Matinee.Mpv/MpvPlayer.cs`,
`tests/Matinee.Core.Tests/Fakes/FakePlayer.cs`; Test `tests/Matinee.Mpv.Tests/MpvPlayerTests.cs`.

**Produces:** `void SetAspectOverride(string? ratio)` (null = auto), `void SetFillScreen(bool on)`,
`void SetDeinterlace(bool on)`, `Task SaveFrameAsync(string path)` (throws `PlayerException` on failure). FakePlayer
records `AspectOverride`, `FillScreen`, `Deinterlace`, `SavedFrames` (list of paths) and a `FailSaveFrame` switch.

- [ ] Test `VideoOptionsSetAndSurviveTheNextLoad`: set 2.35:1, fill, deinterlace; load twice; assert `video-aspect-override`
  reads 2.35, `panscan` 1, `deinterlace` yes; then auto/off restores -1/0/no.
- [ ] Test `SaveFrameWritesAPng`: after load, `SaveFrameAsync(temp\x.png)`; file exists, starts with PNG magic.
- [ ] Run, see fail; implement (screenshot via `Task.Run` + `screenshot-to-file path video`, `screenshot-format=png`
  set at create); run, pass.

### Task 2: Player view model

**Files:** Create `src/Matinee.App/Features/Player/PlayerViewModel.Video.cs`, `src/Matinee.App/Features/Player/FrameFile.cs`;
Modify `PlayerKeys.cs`, `PlayerViewModel.cs`, `PlaybackInfo.cs`, `AppSettings.cs`, `SettingsStore.cs`;
Test `tests/Matinee.App.Tests/PlayerVideoOptionsTests.cs`, `FrameFileTests.cs`, `PlayerKeysTests.cs`, `PlaybackInfoTests.cs`,
`tests/Matinee.Core.Tests/SettingsStoreTests.cs`.

**Produces:** `AspectOption(string? Value, string Label)`, `PlayerViewModel.AspectOptions`, `SelectedAspect`,
`IsFillScreen`, `IsDeinterlace`, commands `ToggleFillScreen`, `ToggleDeinterlace`, `SaveFrame`, `CycleAspect`;
`PlayerCommand.CycleAspect/ToggleFillScreen/ToggleDeinterlace/SaveFrame`; `FrameFile.PathFor(string folder, string title, TimeSpan position, Func<string,bool> exists)`;
`PlaybackInfo.Lines(..., VideoOptions video)`.

- [ ] Tests: keys map (and Ctrl+C doesn't); cycle wraps to Auto with notices; fill starts from setting and saves on
  close; deinterlace notice; save frame notice with file name and the failure notice; FrameFile sanitizes and numbers;
  info rows appear only when set; FillScreen round-trips sparse.
- [ ] Run, fail; implement; run, pass.

### Task 3: Overlay and Settings

**Files:** Modify `PlayerOverlayView.axaml`, `Theme/Icons.axaml` (`IconVideo`), `SettingsView.axaml`, `SettingsViewModel.cs`;
Test `tests/Matinee.App.Tests/SettingsPageTests.cs`, a headless view test for the flyout button.

- [ ] Test `FillScreenLoadsAndSaves` in Settings; a view test that the Video button exists with tooltip "Video (C / W / D / P)".
- [ ] Implement, `dotnet test` all green, dev build check, commit, PR.
