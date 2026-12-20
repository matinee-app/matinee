# Version preference Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A per-profile "Highest resolution" and "Prefer SDR over HDR" setting. It picks which version plays from
card Play, Play queue, next episode (when there's no carry-over) and the details page's default.

**Architecture:** The ranking lives in Core (`MediaVersions.Preferred`). `Closest` uses it in place of "the server's
first". `PlaybackPlanner` reads the preference from settings on every play and exposes `Preferred(sources)` for the
details page. The setting is stored as two flat personal members of `AppSettings`.

**Tech Stack:** .NET 10, Avalonia 12, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-20-version-preference-design.md`

## Global Constraints

- Defaults are Any and off. With the defaults, every pick is exactly what it is today: the server's first, or the
  `Closest` carry-over.
- The resolution bucket is by width: ≥3200 is 4K (2160), ≥1800 is 1080p (1080), ≥1200 is 720p (720), otherwise the
  height.
- Unknown size counts as fitting. Unknown range (null, "", "SDR", "Unknown", case-insensitive) counts as SDR.
- The details picker's list order and contents are unchanged.
- Both members are personal (per profile), like `AutoSkip`.
- Don't touch `src/Matinee.App/Features/Player/**`, `Platform/Windows/ThumbBar*`, or the Player test files (a
  parallel session owns them). This is why `PlaybackPlanner`'s new parameter is optional.

## Review Focus

- A 1920×800 scope file under a 1080p cap must count as fitting (bucket by width, not by height).
- With the default preference, the details page still selects the server's first version, even when a later version
  is taller.
- Every version is over the cap: the smallest one plays, and nothing throws.
- A settings file with an unknown `MaxResolution` number (a hand edit) reads as Any.
- The next episode with a named hint still follows the hint, even when the hint is over the cap.

---

### Task 1: The ranking rule in Core

**Files:**
- Create: `src/Matinee.Core/Playback/VersionPreference.cs`
- Modify: `src/Matinee.Core/Playback/MediaVersions.cs`
- Modify: `src/Matinee.App/Formatting/Labels.cs` (`Resolution` uses the Core bucket)
- Test: `tests/Matinee.Core.Tests/MediaVersionsTests.cs`

**Interfaces:**
- Produces:
  - `public enum MaxResolution { Any, Uhd, FullHd, Hd }`, all in namespace `Matinee.Core.Playback`
  - `public sealed record VersionPreference(MaxResolution MaxResolution, bool PreferSdr)` with
    `public static VersionPreference None { get; } = new(MaxResolution.Any, false);`
  - `public static int? MediaVersions.NominalHeight(int? width, int? height)`: 2160 / 1080 / 720 by the width buckets,
    otherwise `height` when > 0, otherwise null
  - `public static int? MediaVersions.CapHeight(MaxResolution max)`: null for Any, then 2160 / 1080 / 720
  - `public static bool MediaVersions.IsHdr(string? range)`
  - `public static PlaybackSource MediaVersions.Preferred(IReadOnlyList<PlaybackSource> sources, VersionPreference preference)`
  - `public static PlaybackSource MediaVersions.Closest(IReadOnlyList<PlaybackSource> sources, PlaybackSource? like, VersionPreference? preference = null)`

- [ ] **Step 1: Write the failing tests** in `MediaVersionsTests` (reuse `Source`/`V`. Add a `W(width, height, range)`
  helper for exact sizes):
  - `PreferredWithNoPreferenceTakesTheFirst`: [1080, 2160] with `None` → the 1080 one.
  - `CapTakesTheTallestThatFits`: [2160, 720, 1080], `FullHd` → 1080.
  - `ScopeFrameCountsByWidth`: [W(3840,1600), W(1920,800)], `FullHd` → the 1920×800 one.
  - `NothingFitsTakesTheSmallestOverTheCap`: [2160, 1440], `Hd` → 1440.
  - `UnknownHeightFitsButAfterKnownOnes`: [V(null, null), 1080] under `FullHd` → 1080; [V(null, null), 2160] under
    `FullHd` → the unknown one.
  - `PreferSdrPutsSdrFirst`: [2160 HDR10, 2160 SDR], `(Any, true)` → the SDR one. [2160 DOVI, 1080 null-range],
    `(Any, true)` → 1080.
  - `PreferSdrStillPlaysHdrWhenThereIsNoSdr`: [2160 HDR10, 1080 HLG], `(Any, true)` → the first.
  - `CapComesBeforeSdr`: [2160 SDR, 1080 HDR10], `(FullHd, true)` → 1080 HDR10.
  - `ClosestFallsBackToThePreference`: no hint with [2160, 1080] and `FullHd` → 1080. A hint with no height → 1080.
    A hint at 720 with no match at or under it → 1080.
  - `ClosestHintStillBeatsThePreference`: named hint "4K Remux" with `FullHd` → the 4K Remux.
  - `IsHdrReadsTheRange`: false for null, "", "SDR", "sdr", "Unknown". True for "HDR10", "HDR10Plus", "DOVIWithHDR10", "HLG".
  - Existing `Closest` tests stay unchanged (they cover the default `preference`).

- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter MediaVersionsTests`. Expected: build fails
  (`Preferred`, `VersionPreference` don't exist).

- [ ] **Step 3: Implement.** `Preferred` is a stable `OrderBy` over the sources (server order breaks ties). Keys, in
  order:
  1. fits: `cap is null || nominal is null || nominal <= cap`. Fitting versions come first.
  2. not fitting: `nominal` ascending.
  3. only when `PreferSdr`: `IsHdr` false first.
  4. only when a cap is set: `nominal ?? 0` descending.

  Without a cap and without PreferSdr, every key is equal, so the server's first wins. `Closest` replaces each
  `sources[0]` fallback (no hint, no hint height, the final `?? sources[0]`) with `Preferred(sources, preference ?? None)`.
  `Labels.Resolution` becomes `MediaVersions.NominalHeight(w, h) switch { 2160 => "4K", { } n => $"{n}p", null => null }`.

- [ ] **Step 4: Run** `dotnet test tests/Matinee.Core.Tests --filter MediaVersionsTests` and
  `dotnet test tests/Matinee.App.Tests --filter LabelsTests`. Expected: PASS.

- [ ] **Step 5: Commit** `feat(playback): rank versions by a resolution cap and SDR preference`

### Task 2: The setting, stored per profile

**Files:**
- Modify: `src/Matinee.Core/Settings/AppSettings.cs`, `SettingsStore.cs` (`SettingsFile`), `SettingsMembers.cs`
- Test: `tests/Matinee.Core.Tests/SettingsStoreTests.cs`, `tests/Matinee.Core.Tests/ProfileSettingsStoreTests.cs`

**Interfaces:**
- Consumes: `MaxResolution`, `VersionPreference` (Task 1)
- Produces: `AppSettings.MaxResolution` (default `Any`), `AppSettings.PreferSdr` (default `false`),
  `AppSettings.Versions => new(MaxResolution, PreferSdr)` (computed, like `ChapterKeywords`)

- [ ] **Step 1: Write the failing tests:**
  - `SettingsStoreTests.VersionPreferenceDefaultsRoundTripsAndFallsBackWhenUnknown`: the default `Versions` equals
    `VersionPreference.None`. Saving `MaxResolution = FullHd, PreferSdr = true` reads back from a new store.
    `{ "MaxResolution": 9 }` in `settings.json` reads as Any. A default save doesn't write either key to the file.
  - `ProfileSettingsStoreTests.AVersionPreferenceIsPersonal`: following `APersonalChangeGoesToTheProfileOnly`, a
    profile's `MaxResolution = Hd` lands in that profile's file only. Another profile still reads Any.

- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter "SettingsStoreTests|ProfileSettingsStoreTests"`.
  Expected: build fails.

- [ ] **Step 3: Implement.** Add the two members everywhere `AutoSkip` appears: `AppSettings` (members, `Equals`,
  `GetHashCode`), `SettingsFile` (nullable members, `From` sparse, `ToSettings` with `Enum.IsDefined` falling back to
  the default), and `SettingsMembers` (`SamePersonal`, `Overlay`, `PersonalDiff`).

- [ ] **Step 4: Run** the same filter. Expected: PASS.

- [ ] **Step 5: Commit** `feat(settings): store the version preference per profile`

### Task 3: Planner, card Play and the details default

**Files:**
- Modify: `src/Matinee.Core/Playback/PlaybackPlanner.cs`, `src/Matinee.App/AppServices.cs` (both `new PlaybackPlanner`),
  `src/Matinee.App/Features/Details/DetailsViewModel.cs`, `tests/Matinee.App.Tests/ShellSupport.cs`
- Test: `tests/Matinee.Core.Tests/PlaybackPlannerTests.cs`, `tests/Matinee.App.Tests/ShellViewModelTests.cs`,
  `tests/Matinee.App.Tests/DetailsViewModelTests.cs`

**Interfaces:**
- Consumes: `MediaVersions.Preferred`/`Closest(sources, like, preference)` (Task 1), `AppSettings.Versions` (Task 2)
- Produces: `PlaybackPlanner(IMediaServer server, TrackMemoryStore memory, Func<TrackPreference> defaults, Func<VersionPreference>? versions = null)`
  and `public PlaybackSource Preferred(IReadOnlyList<PlaybackSource> sources)`

- [ ] **Step 1: Write the failing tests:**
  - `PlaybackPlannerTests.PlanAsyncPlaysThePreferredVersion`: `Versions` = [4K HDR10, 1080 SDR] with a preference
    func returning `(FullHd, false)` → `request.Source` is the 1080 one. Change what the func returns to `None`, and the
    next `PlanAsync` plays the 4K (the preference is read on each play).
  - `PlaybackPlannerTests.PlanAsyncHintBeatsThePreference`: `like` named like the 4K → the 4K under `FullHd`.
  - `ShellViewModelTests.CardPlayFollowsTheVersionPreference`: save `MaxResolution = FullHd` to `_f.Settings`. Set
    `_f.Server.Versions` to [4K, 1080] and `PlayAsync` → `_f.Launcher.Requests[0].Source` is the 1080 one. The same
    goes for `PlayQueueAsync`.
  - `DetailsViewModelTests.DefaultVersionFollowsThePreference`: save `PreferSdr = true` → `LoadedWithVersions`
    selects `ms-hd`. `VersionsAreListedWithTheFirstSelected` still passes with the default settings (same list order).

- [ ] **Step 2: Run** `dotnet test tests/Matinee.Core.Tests --filter PlaybackPlannerTests` and
  `dotnet test tests/Matinee.App.Tests --filter "ShellViewModelTests|DetailsViewModelTests"`. Expected: new tests fail.

- [ ] **Step 3: Implement.** In the planner, `versions ?? (() => VersionPreference.None)`. `PlanAsync` passes `versions()`
  to `Closest`. Add `Preferred`. Both `AppServices` planners and `ShellSupport` pass `() => settings.Load().Versions`.
  In `DetailsViewModel.LoadAsync`, `_source = chosen ?? (playable.Count > 0 ? Context.Planner.Preferred(playable) : null)`.

- [ ] **Step 4: Run** the same filters. Expected: PASS.

- [ ] **Step 5: Commit** `feat(playback): card Play and the details page follow the version preference`

### Task 4: Settings page rows

**Files:**
- Modify: `src/Matinee.App/Features/Settings/SettingsViewModel.cs`, `SettingsView.axaml` (Playback card, after
  "Play the next episode automatically"), `src/Matinee.App/Formatting/Labels.cs`
- Test: `tests/Matinee.App.Tests/SettingsPageTests.cs`

**Interfaces:**
- Consumes: `AppSettings.MaxResolution`, `AppSettings.PreferSdr`
- Produces: `SettingsViewModel.MaxResolution`, `.PreferSdr`, `.MaxResolutions` (`[Any, Uhd, FullHd, Hd]`),
  `Labels.MaxResolution(MaxResolution)` → "Any", "4K", "1080p", "720p", and a `Labels.MaxResolutionLabel` converter
  like `AutoSkipModeLabel`

- [ ] **Step 1: Write the failing test** `SettingsPageTests.VersionPreferenceLoadsAndSaves`, modelled on
  `AutoSkipLoadsAndSaves`: it loads `FullHd`/`true` and saves `Hd` and `false`. It also checks the `MaxResolutions` list
  and the labels `"Any"` and `"1080p"`.

- [ ] **Step 2: Run** `dotnet test tests/Matinee.App.Tests --filter SettingsPageTests`. Expected: build fails.

- [ ] **Step 3: Implement.** The view model follows the `AutoSkip` pattern (load in the refresh, `Save(s => s with { ... })`
  on change). The view has two `settingRow`s:
  - "Highest resolution", with a ComboBox (Width 140) and the caption "Plays the version that fits when an item has several."
  - "Prefer SDR over HDR", with a ToggleSwitch and the caption "For screens or PCs that can't show HDR."

- [ ] **Step 4: Run** `dotnet test tests/Matinee.App.Tests --filter SettingsPageTests`, then the full `dotnet test`.
  Expected: PASS.

- [ ] **Step 5: Commit** `feat(settings): highest resolution and prefer SDR on the Playback page`
