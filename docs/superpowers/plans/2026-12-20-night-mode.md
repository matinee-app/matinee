# Night mode Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A night mode that levels loud and quiet audio through mpv's `dynaudnorm`, toggled with `N` or a moon button, remembered per profile.

**Architecture:** `IPlayer.SetNightMode(bool)` sets mpv's whole `af` list (the labelled filter, or empty). The player view model owns the on/off state, applies the profile's setting at start, toggles it live with a notice, and saves it with the volume when the player closes. Settings › Playback mirrors it.

**Tech Stack:** .NET, Avalonia 12, libmpv, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-20-night-mode-design.md`

## Global Constraints

- Filter string, exactly: `@night:dynaudnorm=f=75:g=25:p=0.55`.
- Notices, exactly: "Night mode on" / "Night mode off". Key help: "Night mode". Tooltip: "Night mode (N)".
- Settings caption, exactly: "Evens out loud and quiet passages."
- Info overlay row: label "Audio filter", value "Night mode", only while on.
- Key: plain `N` (Shift+N stays next episode).
- Setting default off; sparse in the settings file like the others.

## Review Focus

- Toggling before the first file loads (or while loading): the filter must still be in place once playback runs.
- Next episode in the same player: the filter survives `loadfile`.
- A setting changed in another window while the player is open is kept when the player saves on close.
- Pressing Shift+N must still go to the next episode, not toggle night mode.

---

### Task 1: Setting

**Files:** Modify `src/Matinee.Core/Settings/AppSettings.cs`, `src/Matinee.Core/Settings/SettingsStore.cs`; Test `tests/Matinee.Core.Tests/SettingsStoreTests.cs`

**Produces:** `AppSettings.NightMode` (bool, default false), in `Equals`/`GetHashCode`, `SettingsFile.NightMode` (bool?, sparse).

- [ ] Test `NightModeRoundTripsAndIsSparse`: default writes no `nightMode`; `true` saves and loads back as true.
- [ ] Implement; run Core tests; commit.

### Task 2: mpv

**Files:** Modify `src/Matinee.Core/Playback/IPlayer.cs`, `src/Matinee.Mpv/MpvPlayer.cs`, `tests/Matinee.Core.Tests/Fakes/FakePlayer.cs`; Test `tests/Matinee.Mpv.Tests/MpvPlayerTests.cs`

**Produces:** `void IPlayer.SetNightMode(bool on)`; `MpvPlayer.NightModeFilter` const; `FakePlayer.NightMode` (bool, last set).

- [ ] Tests `NightModeSetsTheFilter` (after on, `af` reads back containing `dynaudnorm`; after off, empty) and `NightModeSurvivesTheNextLoad`.
- [ ] Implement with `TrySetProperty("af", on ? NightModeFilter : "")`; run Mpv tests; commit.

### Task 3: Player

**Files:** Modify `PlayerKeys.cs`, `PlayerViewModel.cs`, new `PlayerViewModel.NightMode.cs`, `PlaybackInfo.cs`; Test `PlayerKeysTests.cs`, `PlaybackInfoTests.cs`, player VM tests.

**Produces:** `PlayerCommand.ToggleNightMode`; `PlayerViewModel.IsNightMode` (observable), `ToggleNightModeCommand`; `PlaybackInfo.Lines(stats, state, source, bool nightMode = false)`.

- [ ] Tests: `N` maps to ToggleNightMode, Shift+N still NextEpisode, help has "Night mode"; Lines adds "Audio filter: Night mode" only when on; start applies the profile's NightMode to the player; toggle flips player + notice text; close saves NightMode (and leaves other settings alone).
- [ ] Implement; save NightMode together with the volume in one `UpdateAsync` at close; run App tests; commit.

### Task 4: UI

**Files:** `PlayerOverlayView.axaml` (moon button between speed and mute, `pinned` when on), `SettingsView.axaml` + `SettingsViewModel.cs` (switch with caption).

- [ ] Settings VM test for the `NightMode` property reading and saving; implement; build; commit.
