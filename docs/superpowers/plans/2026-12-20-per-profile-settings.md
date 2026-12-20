# Per-profile settings Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each profile keeps its own personal settings (playback taste, languages, subtitles, volume) while application
settings stay shared, and the Settings page groups its categories under "Personal settings" and "Application settings".

**Architecture:** `SettingsStore` gains a profile-bound form (`ForProfile`) that reads personal members from
`profiles\<id>\settings.json` over the inherited values in `settings.json`, and routes each write to the right file.
`AppServices.Settings` returns the store bound to the profile in use, so every caller (shell, Settings page, player) is
bound by construction. The Settings page gets grouped categories and a new Player category.

**Tech Stack:** .NET 10 / C#, Avalonia 12 (headless xUnit), CommunityToolkit.Mvvm, System.Text.Json source generation.

**Spec:** `docs/superpowers/specs/2026-12-20-per-profile-settings-design.md`

## Global Constraints
- Personal members: `DefaultTracks`, `SeekStepSeconds`, `AutoplayNext`, `SeekBarPreviews`, `AutoSkip`,
  `SubtitleScale`, `SubtitleStyle`, `Volume`.
- Application members: `HardwareDecoding`, `IntroKeywords`, `OutroKeywords`, `CacheMiB`, `PreviewStorageMiB`,
  `AutomaticUpdateChecks`.
- `settings.json` keeps its format. A profile-bound store never writes personal members to it, and never changes the
  personal members already in it (they are the inherited values).
- `profiles\<profileId>\settings.json` uses the same JSON shape, with personal members only, each written only when it
  differs from the inherited value. Reads clamp exactly as `settings.json` reads do.
- The unbound store (`new SettingsStore(dataDirectory)`) behaves exactly as today; it is what runs before any profile
  exists, when nothing on screen can change a personal setting.
- A file that exists but can't be read drops the change (`AtomicJsonFile.ReadStrict` throws), as today.
- Copy, verbatim: side-list headings "Personal settings", "Application settings"; category labels "Playback",
  "Audio & subtitles", "Accounts", "Player", "Network & storage", "About"; personal page note "{name}'s settings"
  ("Your settings" with no profile service); application page note "Shared by everyone on this PC".
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Findings left over go in chat, never in a
  committed `*-deferred.md` note.

## Review Focus
- **A hand-edited or corrupt profile settings file** (bad JSON, out-of-range values, a partial `subtitleStyle`): reads
  as the inherited values (corrupt) or clamped values, never throws on `Load`. Test in Task 1.
- **The Settings page and the player saving to the same profile at once** (a style change while the volume is saved):
  both changes land. Test in Task 1.
- **A volume save after its profile was removed**: skipped, the profile folder is not recreated. Test in Task 1.
- **An application change with personal members in `settings.json`**: those members stay byte-for-value as they were.
  Test in Task 1.
- **Switching profile while a video's volume save is pending**: the volume lands in the profile the video started in.
  Test in Task 2.

---

## File map
- Core: `src/Matinee.Core/Settings/SettingsStore.cs` (modify), `src/Matinee.Core/Settings/SettingsMembers.cs` (new:
  which members are personal, overlay and split helpers on `SettingsFile`).
- App: `src/Matinee.App/AppServices.cs`, `Features/Settings/SettingsViewModel.cs`, `Features/Settings/SettingsView.axaml`.
- Tests: `tests/Matinee.Core.Tests/ProfileSettingsStoreTests.cs` (new), `tests/Matinee.App.Tests/ProfilesTests.cs`,
  `SettingsPageTests.cs`, `SettingsViewModelTests.cs` (extend).

---

### Task 1: A settings store bound to a profile

**Files:**
- Create: `src/Matinee.Core/Settings/SettingsMembers.cs`
- Modify: `src/Matinee.Core/Settings/SettingsStore.cs`
- Test: `tests/Matinee.Core.Tests/ProfileSettingsStoreTests.cs`

**Interfaces:**
- Produces:
  - `SettingsStore.ForProfile(string profileDirectory, Func<bool> profileExists) -> SettingsStore`: a store bound to
    the profile. It shares the parent's per-file gates (one `SemaphoreSlim` per file path, held by the root store), so
    every bound store and the root serialise writes to the same file.
  - `SettingsStore.ProfileDirectory` (`string?`, null when unbound).
  - On a bound store, `Load()`, `UpdateAsync(change, ct)`, `SaveAsync(settings, ct)` (= `UpdateAsync(_ => settings)`)
    and `FlushAsync(ct)` (waits for both files' gates) behave as below.

- [ ] **Step 1: Write the failing tests** in `ProfileSettingsStoreTests` (temp folder, like `SettingsStoreTests`):
  - `AProfileWithNoFileReadsTheInheritedValues`: `settings.json` with `SeekStepSeconds = 30`, `Volume = 80`; the bound
    store's `Load()` has 30 and 80.
  - `APersonalChangeGoesToTheProfileOnly`: bound to A, `UpdateAsync(s => s with { SubtitleScale = 1.5 })`; A reads 1.5;
    B (another bound store) and the unbound store read the inherited 1.0; `settings.json` text unchanged.
  - `AnApplicationChangeGoesToTheSharedFileAndKeepsItsPersonalMembers`: `settings.json` has `Volume = 80`; bound to A,
    `UpdateAsync(s => s with { CacheMiB = 500 })`; B reads `CacheMiB` 500; `settings.json` still has `volume: 80`; A's
    file isn't created.
  - `TheProfileFileHoldsOnlyWhatDiffersFromTheInherited`: inherited `SeekStepSeconds = 30`; set A to 15 then back to 30;
    A's file has no `seekStepSeconds`.
  - `AnInheritedChangeReachesAProfileThatNeverChangedIt`: A sets `Volume`; then `settings.json` gets `autoplayNext:
    false` by the unbound store; A reads `AutoplayNext == false` and its own volume.
  - `ASubtitleStyleChangeIsKeptWhole`: A sets a style with a changed `TextColor`; A reads it back equal; B reads the
    inherited style.
  - `ACorruptProfileFileReadsTheInheritedValues` and `OutOfRangeProfileValuesAreClamped` (`seekStepSeconds: 9999` reads
    as `SettingsLimits.MaxSeekStep`).
  - `AnUpdateWithAnUnreadableProfileFileDropsTheChange`: the profile file locked with `FileShare.None`;
    `UpdateAsync` throws `IOException`; nothing written.
  - `ConcurrentChangesToOneProfileBothLand`: two bound stores for A (separately created from the same root) run
    `Volume = 50` and `SubtitleScale = 1.2` at once; both land.
  - `AChangeForARemovedProfileIsSkipped`: `profileExists` returns false; `UpdateAsync(Volume = 50)` writes nothing and
    the profile folder doesn't exist afterwards; the returned settings still carry the change.
- [ ] **Step 2: Run them and see them fail.** `dotnet test tests/Matinee.Core.Tests --filter FullyQualifiedName~ProfileSettingsStoreTests`.
  Expected: build errors for `ForProfile`, then failures.
- [ ] **Step 3: Implement.**
  - `SettingsMembers` (internal): the personal/application split as methods on `SettingsFile`:
    - `SettingsFile Overlay(SettingsFile? profile)`: a copy of this (the shared file) with each personal member replaced
      by the profile's when the profile's is non-null.
    - `void TakeApplicationMembers(SettingsFile from)`: sets only the application members from `from`.
    - `static SettingsFile PersonalDiff(AppSettings updated, AppSettings inherited)`: personal members of `updated` that
      differ from `inherited`, written whole (a `SubtitleStyle` that differs is written with every member, not sparse
      against the default), all else null.
  - Bound `Load()`: lenient-read both files; `shared.Overlay(profile).ToSettings()` (a missing or corrupt file reads as
    empty).
  - Bound `UpdateAsync`: take the shared file's gate, then the profile file's (always in that order). Strict-read both.
    `inherited = shared.ToSettings()`, `current = shared.Overlay(profile).ToSettings()`, `updated = change(current)`.
    - Application members changed: write `shared` with `TakeApplicationMembers(SettingsFile.From(updated))`.
    - Personal members changed: if `profileExists()`, write `PersonalDiff(updated, inherited)` (an empty diff deletes no
      file: it writes `{}`); otherwise skip.
    - Return `updated`.
- [ ] **Step 4: Run them and see them pass**, then `dotnet test tests/Matinee.Core.Tests` (the existing
  `SettingsStoreTests` stay green unchanged).
- [ ] **Step 5: Commit** `feat(settings): a settings store bound to a profile`.

### Task 2: The profile in use picks the settings

**Files:**
- Modify: `src/Matinee.App/AppServices.cs`
- Test: `tests/Matinee.App.Tests/ProfilesTests.cs`

**Interfaces:**
- Consumes: `SettingsStore.ForProfile` (Task 1).
- Produces: `AppServices.Settings` returns the store bound to the profile in use (unbound when none). A bound store is
  made once per profile id and reused. `profileExists` checks `Profiles.Load()` for the id.

- [ ] **Step 1: Write the failing tests** (`[AvaloniaFact]`, using the existing `ProfilesTests` helpers):
  - `EachProfileKeepsItsOwnPersonalSettings`: in Mate, `services.Settings.UpdateAsync(SubtitleScale = 1.5)`; switch to
    Jill; `services.Settings.Load().SubtitleScale` is 1.0; switch back; 1.5.
  - `ApplicationSettingsAreSharedAcrossProfiles`: in Mate set `HardwareDecoding = false`; switch to Jill; false.
  - `ANewShellReadsTheNewProfilesSettings`: after a switch, the new `ShellViewModel`'s `ShellContext.Settings` is the
    store bound to Jill (`ProfileDirectory` ends with Jill's id).
  - `AVolumeSavedAfterASwitchLandsInTheProfileTheVideoStartedIn`: take `var mates = services.Settings` (what a player
    holds), switch to Jill, `await mates.UpdateAsync(Volume = 40)`; Mate reads 40 after switching back, Jill reads the
    inherited 100.
  - `BeforeAPickTheStoreIsUnbound`: two profiles at start-up (picker showing): `services.Settings.ProfileDirectory` is
    null.
- [ ] **Step 2: Run them and see them fail.**
- [ ] **Step 3: Implement.** Keep the unbound store as `_sharedSettings`; `Settings` computes from `_profileId` with a
  small cache. In `CreatePlayer`, capture `var settings = Settings;` once and use it for the planner lambda, the session
  and the player (today the planner lambda re-reads the property). `StartUpdates` and the exit flush keep using
  `Settings` (application members and every file's gate are shared).
- [ ] **Step 4: Run them and see them pass**, then `dotnet test tests/Matinee.App.Tests`.
- [ ] **Step 5: Commit** `feat(settings): each profile keeps its own personal settings`.

### Task 3: Settings page: grouped categories and the Player category

**Files:**
- Modify: `src/Matinee.App/Features/Settings/SettingsViewModel.cs`, `SettingsView.axaml`
- Test: `tests/Matinee.App.Tests/SettingsPageTests.cs`, `SettingsViewModelTests.cs`

**Interfaces:**
- Consumes: `ShellContext.Profiles` (`IProfiles?`, from #107) for the profile name.
- Produces:
  - `SettingsCategory { Playback, AudioAndSubtitles, Accounts, Player, NetworkAndStorage, About }` (this order).
  - `SettingsCategoryItem` gains `string? Heading` (non-null on the first item of a group: "Personal settings" on
    Playback, "Application settings" on Player) and `bool IsPersonal`.
  - `SettingsViewModel.PageNote` (`string`): "{name}'s settings" / "Your settings" on personal categories, "Shared by
    everyone on this PC" on application ones; follows `Category` and the current profile's name.

- [ ] **Step 1: Write the failing tests:**
  - `CategoriesAreGroupedPersonalThenApplication`: labels and order as in Global Constraints; headings on Playback and
    Player only.
  - `PageNoteNamesTheProfileOnPersonalPages`: with `FakeProfiles` (Mate current), Playback shows "Mate's settings";
    Player shows "Shared by everyone on this PC"; without a profiles service, "Your settings".
  - Headless view tests: the side list shows both headings above their first category; `HardwareDecoding` and the
    intro/credits keyword boxes are on the Player page; "Skip automatically" and "Seek bar previews" stay on Playback.
  - Update `SettingsPageTests` that assert the old category order (line ~348) to the new order.
- [ ] **Step 2: Run them and see them fail.**
- [ ] **Step 3: Implement.** In the view, render `Heading` as a caption `TextBlock` above the item's button (margin
  `13,16,0,4`, not focusable); add a `PageNote` caption at the top of every page; move the Hardware decoding row out of
  Playback and the keyword boxes (with their caption) out of "Skip intro and credits" into a new `PlayerPage`
  `ScrollViewer` with two cards ("Hardware decoding" row, "Intro and credits chapters" card). Keyword commit-on-leave
  works as before.
- [ ] **Step 4: Run them and see them pass**, then `dotnet test Matinee.slnx`.
- [ ] **Step 5: Commit** `feat(settings): personal and application groups, and a Player category`.

### Task 4: Verify and hand over

- [ ] **Step 1:** `dotnet test Matinee.slnx`. Expected: every test passes, nothing newly skipped.
- [ ] **Step 2:** Run the app on a throwaway data folder (`MATINEE_DATA_DIR`) with two profiles and capture the Settings
  side list and the Player page. Send them to the owner.
- [ ] **Step 3:** List the owner's manual checks in chat:
  - on a copy of the real data folder, every profile opens with today's settings;
  - change subtitle size as one profile, switch, the other is unchanged;
  - change hardware decoding, switch, it's the same;
  - change volume in the player, switch and play, the other profile keeps its own.
