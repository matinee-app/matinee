# Light Theme Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A light theme, chosen per profile in Settings, that follows the operating system until the profile chooses.

**Architecture:** Colours become per-theme sets in Avalonia's `ThemeDictionaries`. The choice is a personal setting in
Core. A small `ThemeService` holds the theme of the profile in use, and `App` alone turns it into Avalonia's
`RequestedThemeVariant`, so tests can run many `AppServices` without sharing a theme.

**Tech Stack:** .NET 10, Avalonia 12 (FluentTheme), CommunityToolkit.Mvvm, xUnit with Avalonia.Headless.

**Spec:** [2026-12-22-light-theme-design.md](../specs/2026-12-22-light-theme-design.md). All colour values are in its
table; this plan doesn't repeat them.

## Global Constraints

- The dark theme looks as it does today.
- Text contrast is at least 4.5:1, selection bars 3:1, on every background they are used on.
- The player is dark in every theme.
- `Matinee.Core` references no Avalonia. Nothing new is Windows-only.
- Nothing but small local files is read before the first frame.
- Build and test with `-c Release`. Never touch `%LOCALAPPDATA%\Matinee` or a running Matinee.
- Follow `tests/CLAUDE.md`: tests below are behaviours to prove, each seen failing first. Extend the named test where
  there is one.
- **No commits, pushes or PRs without the owner's go-ahead.** Each task ends in a state that could be committed.

## Review Focus

1. A settings file naming a theme this version doesn't know: the profile keeps its volume, shortcuts and the rest (Task 1).
2. A shared `settings.json` with a theme, and a profile that picks *Same as system*: the profile's choice wins after a
   restart (Task 1).
3. Switching from a light profile to one that never chose: it follows the OS, not the last profile (Task 2).
4. Opening Settings: loading the page neither saves a theme nor changes the one on screen (Task 4).
5. Playing a video from a light app: controls, menus and panels stay light-on-dark (Task 3).

---

### Task 1: The setting

**Files:**
- Modify: `src/Matinee.Core/Settings/AppSettings.cs`, `SettingsStore.cs`, `SettingsMembers.cs`
- Create: `src/Matinee.Core/Settings/AppThemeConverter.cs`
- Test: `tests/Matinee.Core.Tests/SettingsStoreTests.cs`, `ProfileSettingsStoreTests.cs`

**Interfaces — produces:** `public enum AppTheme { System, Light, Dark }` and
`public AppTheme Theme { get; init; } = AppTheme.System;` on `AppSettings`.

- [ ] **Step 1: Write the failing tests**
  - The all-settings round trip in `SettingsStoreTests` (the one with `NightMode = true`) also carries `Theme = AppTheme.Light`.
  - `NightModeAndFillScreenArePersonal` also covers `Theme`: set in profile a, it reads back in a new store for a, and
    b and the shared file stay on `System`. Rename the test to fit.
  - New, a theory over a profile file whose `Theme` is `"Midnight"`, `7` or `{}`, and whose `Volume` is 140:
    `Theme` loads as `System` and `Volume` as 140; after an update of another setting, `Volume` is still 140.
  - New: shared file `Light`, profile picks `System`, a new store for the profile loads `System`.
- [ ] **Step 2: Run them** — `dotnet test tests/Matinee.Core.Tests -c Release --filter "FullyQualifiedName~SettingsStoreTests"`.
  Expected: they don't compile until `AppTheme` exists; with the bare property added, they fail on the values.
- [ ] **Step 3: Implement**
  - In `AppSettings`: the enum, the property, `Equals` and `GetHashCode` (in the inner `Combine`; the outer one is full).
  - In `SettingsFile`: `AppTheme? Theme`, ignored when null like its neighbours, plus `From` and `ToSettings`.
  - In `SettingsMembers`, as a personal setting: `SamePersonal`, `Overlay`, `PersonalDiff`.
  - `AppThemeConverter`: writes the enum's name. Reads a known name; anything else, of any JSON kind, becomes `System`
    and leaves the reader at the value's end. The model is `ShortcutsConverter`. It is needed because the context's
    string enum converter throws on an unknown name, which makes the whole file unreadable.
- [ ] **Step 4: Run them again.** Expected: PASS.

### Task 2: The theme of the profile in use

**Files:**
- Create: `src/Matinee.App/Theming/Themes.cs`, `src/Matinee.App/Theming/ThemeService.cs`
- Modify: `src/Matinee.App/AppServices.cs` (constructor, `UseProfile`, `CreateShell`),
  `Features/Shell/ShellContext.cs`
- Test: `tests/Matinee.App.Tests/ProfilesTests.cs`

**Interfaces:**
- Consumes: `AppTheme`, `AppSettings.Theme`.
- Produces:
  - `public sealed record ThemeOption(AppTheme Theme, string Label, ThemeVariant Variant)`
  - `public static class Themes { public static IReadOnlyList<ThemeOption> All { get; } public static ThemeOption Of(AppTheme theme); }`
    in dropdown order: "Same as system" / `ThemeVariant.Default`, "Light" / `Light`, "Dark" / `Dark`. This is the one
    list a later theme is added to. `Of` gives the first entry for a theme it doesn't hold.
  - `public sealed partial class ThemeService : ObservableObject { public AppTheme Current { get; } public void Use(AppTheme theme); }`,
    starting on `System`; `Current` raises PropertyChanged.
  - `AppServices.Theme`, and a last optional parameter `Theming.ThemeService? Theme = null` on `ShellContext`.

- [ ] **Step 1: Write the failing test.** Next to `SwitchingProfileSwitchesTheShortcuts`, and extending it if its set-up
  serves: a profile saved as `Light` gives `services.Theme.Current == Light`; switching to one that never chose gives
  `System`; at the startup picker, with no profile in use, it is `System`.
- [ ] **Step 2: Run it** — `dotnet test tests/Matinee.App.Tests -c Release --filter "FullyQualifiedName~ProfilesTests"`.
  Expected: FAIL.
- [ ] **Step 3: Implement**
  - `UseProfile` is the only place `_profileId` is set: call `Theme.Use` there, beside `Shortcuts.Use`, with `System`
    when the id is null. Load the settings once for both.
  - `CreateShell` passes `Theme` to the context.
  - Nothing reads the service yet: the app stays dark until Task 3 has the light colours.
- [ ] **Step 4: Run it again.** Expected: PASS.

### Task 3: The colours

**Files:**
- Modify: `src/Matinee.App/Theme/Colors.axaml`, `Controls.axaml`, `App.axaml`, `App.axaml.cs`
- Modify: `Features/Settings/SettingsView.axaml`, `Features/Settings/ShortcutsPage.axaml`,
  `Features/Shell/ShellView.axaml`, `Features/Details/DetailsView.axaml`, `Features/Series/SeriesView.axaml`,
  `Features/Profiles/ProfileEditorView.axaml`, `Features/Player/PlayerOverlayWindow.cs`
- Create: `tests/Matinee.App.Tests/ThemeColorTests.cs`
- Test: `tests/Matinee.App.Tests/PlayerOverlayWindowTests.cs`

**Interfaces — consumes:** `Themes`, `AppServices.Theme` (Task 2). **Produces:** for each token `X` in the spec's table, a `Color` `X` and a `SolidColorBrush` `XBrush` in
both theme dictionaries, plus the colour `SwatchOutline` with its brush, and `BackdropFadeBrush`.

- [ ] **Step 1: Write the failing tests**
  - `ThemeColorTests`, a theory over each variant in `Themes.All` except `Default`, reading brushes with
    `Application.Current.TryGetResource(key, variant, …)`:
    - `Text`, `TextMuted`, `AccentInk` and `Danger` have 4.5:1 or more on each of `Bg`, `Rail`, `Surface`, `SurfaceHover`;
    - `OnAccent` has 4.5:1 or more on `Accent` and `AccentHover`;
    - `AccentLine` has 3:1 or more on `Rail` and `Surface`.
    The failure message names the theme, both tokens and the ratio. WCAG 2 relative luminance.
  - `PlayerOverlayWindowTests`: shown while the application asks for `Light`, the window's `ActualThemeVariant` is
    `Dark`. Restore the application's variant in a `finally`: it is shared by the UI tests, which run one at a time.
- [ ] **Step 2: Run them** — filter `"FullyQualifiedName~ThemeColorTests|FullyQualifiedName~PlayerOverlayWindowTests"`.
  Expected: FAIL (no `AccentInkBrush`; the overlay is light).
- [ ] **Step 3: Implement**
  - `Colors.axaml`: `ThemeDictionaries` with `Dark` and `Light`, each with every token. The corner radii stay outside.
    Replace the header comment with the spec's three steps for adding a theme. Point Fluent's `SystemAccentColor`,
    `Light1` and `Dark1` at each theme's own values (`Accent`, `AccentHover`, `#D99A30`).
  - Which accent a use takes:

    | Use today | Becomes |
    |---|---|
    | `Background` with `AccentBrush` / `AccentHoverBrush`; the card's hover line; both progress bars | unchanged |
    | `Foreground`, `Stroke` or `Fill` with `AccentBrush` / `AccentHoverBrush` in the theme, shell and settings files; the "Press a key…" border | `AccentInkBrush` / `AccentInkHoverBrush` |
    | `Border.railBar` and `Border.navBar` when selected | `AccentLineBrush` |
    | `#E5806F` / `#F09A8B` | `DangerBrush` / `DangerHoverBrush` |
    | the two backdrop fades | `{DynamicResource BackdropFadeBrush}` |
    | `#66FFFFFF` round the subtitle swatches | `SwatchOutlineBrush` |
    | The switch colours in `Controls.axaml` | `Accent`, `AccentHover`, `SystemAccentColorDark1`, `OnAccent` as dynamic resources |

  - `PlayerOverlayWindow`'s constructor sets `RequestedThemeVariant = ThemeVariant.Dark`.
  - `App.axaml` becomes `RequestedThemeVariant="Default"`. In `App.OnFrameworkInitializationCompleted`, right after
    `AppServices.Create` and before `MainWindow` is made, set `RequestedThemeVariant` from
    `Themes.Of(services.Theme.Current).Variant`, and again on each change of `Current`.
- [ ] **Step 4: Run them again.** Expected: PASS.
- [ ] **Step 5: Look for leftovers** — search `src/Matinee.App` for `#RRGGBB` and `#AARRGGBB` in `.axaml`. Only the
  spec's fixed list remains: player scrims and tints, dialog backdrop, the picker's avatar overlay, the drag shadow,
  branding, and `Colors.axaml` itself.

### Task 4: The Appearance page

**Files:**
- Modify: `src/Matinee.App/Features/Settings/SettingsViewModel.cs`, `SettingsView.axaml`
- Test: `tests/Matinee.App.Tests/SettingsPageTests.cs`

**Interfaces:**
- Consumes: `Themes.All`, `Themes.Of`, `ShellContext.Theme`, `AppSettings.Theme`.
- Produces: `SettingsCategory.Appearance`; on the view model, `IReadOnlyList<ThemeOption> ThemeChoices`,
  `ThemeOption? Theme` and `bool AppliesFromNextVideo`.

- [ ] **Step 1: Write the failing tests**
  - A "theme" row in the page's table of settings (load, change, saved value), as "night mode" has.
  - New: picking Light sets the context's `ThemeService.Current` at once. Opening the page on a profile saved as `Dark`
    writes nothing and leaves `Current` as it was.
- [ ] **Step 2: Run them** — filter `"FullyQualifiedName~SettingsPageTests"`. Expected: FAIL.
- [ ] **Step 3: Implement**
  - The category "Appearance" goes first and takes the "Personal settings" heading from Playback. `SettingsMemory` and
    the fallback still open on Playback.
  - The change handler ignores null and does nothing while `_loading`; otherwise it calls `context.Theme?.Use` and `Save`.
  - The page is one card like the others: title "Appearance", row "Theme" with the caption "The player stays dark." and
    a 160-wide dropdown showing each option's `Label`.
  - Remove "Changes apply from the next video." from under the Settings title. Show the same words as a caption under
    the page note while `AppliesFromNextVideo`: Playback, Audio & subtitles, Player, Network & storage.
- [ ] **Step 4: Run them again.** Expected: PASS.

### Task 5: Look at every screen, then finish

**Files:** any view from Task 3 that needs a fix; `README.md` where it lists features.

- [ ] **Step 1: Compare the dark theme.** Render Home, a series, a movie and the Settings pages from `main` and from this
  branch with the same throwaway harness (outside the repo). Expected: the same picture, apart from the new Appearance
  entry, the moved caption, and a barely visible change in the switches' hover and pressed amber.
- [ ] **Step 2: Render the light theme** on the screens the mockups left out: profile picker, profile editor, sign-in,
  account and profile menus, a dropdown open, a confirmation, the Home and Side rail checkbox lists, Shortcuts, a library
  grid with its filter, the update banner. Look for the tick in a checked box and focus outlines on white. Fix shades
  within the contrast limits and list each change for the owner.
- [ ] **Step 3: Run everything** — build once, then the test projects side by side with `--no-build -c Release`.
  Expected: all pass, no warnings.
- [ ] **Step 4: README** — add the theme choice to the features, if the list has a place for it.
- [ ] **Step 5: Hand over.** Give the owner the `run-dev.ps1 -Copy` command and the checks only they can do: the title bar
  in both themes, changing Windows' colour mode while Matinee runs, no flash at startup with a light profile, and a video
  played from the light theme. Send the light screenshots. Then ask about committing and the PR, titled
  `feat: a light theme, for each profile, that follows Windows until you choose`; its text says that existing profiles
  turn light on a PC set to light, names the break each new test catches, and which tests were extended.
