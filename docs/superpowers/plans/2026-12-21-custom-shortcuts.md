# Custom keyboard shortcuts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every player and app-wide shortcut can be changed per profile in Settings, matched by key location, with every tooltip, button and help row showing the current key in the current keyboard layout.

**Architecture:** A static `ShortcutCatalog` lists every action with its defaults. An immutable `ShortcutSet` resolves the catalog plus the profile's changes and does all clash logic. One app-long `ShortcutService` holds the current set and the layout's key names and raises `Changed`; key handlers, an attached property for tooltips, the **?** overlay and the Settings page all read it.

**Tech Stack:** .NET / C#, Avalonia 12.2 (headless xUnit), CommunityToolkit.Mvvm, System.Text.Json source generation, user32 P/Invoke.

**Spec:** `docs/superpowers/specs/2026-12-21-custom-shortcuts-design.md`

## Global Constraints
- Match by `PhysicalKey` plus exact modifiers. Never by `KeySymbol`.
- `Shortcuts` is a **personal** settings member. Only changed actions are stored; an empty list means no key.
- Player and Outside the player are separate groups and never clash.
- Fixed and not editable: Esc, the four media keys.
- Core stays free of Avalonia: it stores action names and key strings and doesn't interpret them.
- Copy, verbatim: category "Shortcuts"; sections "Playback", "Sound and subtitles", "Picture", "Window", "Jump to a point", "Outside the player"; "Press a key…"; "Not set"; "Reset"; "Reset all shortcuts"; "Use it"; caption "Shortcuts follow the key's place on the keyboard, so they work in any layout. Esc and the media keys can't be changed."
- No test depends on real time or on the machine's keyboard layout.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Leftover findings go in chat, never in a `*-deferred.md` note.

## Review Focus
- **Holding the key while recording it** (Space repeats, then is released with a button or the clash dialog focused): the key is recorded once and presses nothing. Task 6.
- **A damaged `Shortcuts` entry** (null list, unknown key name, a refused key such as `Escape`): skipped, defaults used, nothing throws. Tasks 1 and 2.
- **Num Lock off:** numpad 4 seeks back like Left, and isn't "Jump to 40 %". Task 2.
- **Rebinding Back while typing in a text box:** Ctrl+V as Back still pastes; Alt+Left still goes back. Task 4.
- **Switching profile:** the previous person's shortcuts and tooltips are gone at once, also on the login screen. Task 4.

## File map
- Core, modify: `Settings/AppSettings.cs`, `Settings/SettingsStore.cs`, `Settings/SettingsMembers.cs`.
- App, new folder `src/Matinee.App/Shortcuts/`: `KeyChord.cs`, `ShortcutCatalog.cs` (actions, groups, sections), `ShortcutRules.cs`, `ShortcutSet.cs`, `KeyNames.cs` (`IKeyNames`, `UsKeyNames`, naming), `ShortcutService.cs`, `ShortcutTip.cs` (attached properties), `ShortcutHelp.cs`.
- App, new: `Platform/Windows/WindowsKeyNames.cs`, `Features/Player/PlayerCommand.cs`, `Features/Settings/ShortcutSettings.cs`, `Features/Settings/ShortcutsPage.axaml(.cs)`.
- App, delete: `Features/Player/PlayerKeys.cs`.
- App, modify: `AppServices.cs`, `App.axaml.cs`, `MainWindow.axaml.cs`, `RootViewModel.cs`, `ShellContext.cs`, `ShellViewModel.cs`, `ShellView.axaml(.cs)`, `PlayerViewModel*.cs`, `PlayerOverlayView.axaml`, `PlayerOverlayWindow.cs`, `KeyHelpView.axaml`, `SettingsViewModel.cs`, `SettingsView.axaml`, `Win32.cs`.
- `README.md`.

Test command: `dotnet test tests/Matinee.App.Tests --filter FullyQualifiedName~<Class>` (or `tests/Matinee.Core.Tests`).

---

### Task 1: Store the changes per profile

**Files:** Modify the three Core settings files. Test: `tests/Matinee.Core.Tests/SettingsStoreTests.cs`, `ProfileSettingsStoreTests.cs`.

**Interfaces — Produces:** `AppSettings.Shortcuts : IReadOnlyDictionary<string, IReadOnlyList<string>>`, default empty, included in value equality by content (key order irrelevant, list order relevant).

- [ ] **Step 1: Failing tests**
  - `ShortcutsRoundTrip`: save `{ ToggleMute: ["U"], SaveFrame: [] }`; a new store loads an equal `AppSettings`.
  - `NoShortcutsWritesNoMember`: saving defaults leaves `Shortcuts` out of the JSON.
  - `ANullShortcutListIsSkipped`: file `{"Shortcuts":{"ToggleMute":null,"SaveFrame":["J"]}}` loads with only `SaveFrame`.
  - `ShortcutsArePersonal`: two bound stores; a change through one is absent from the other and from the shared `settings.json`.
  - `ClearingInheritedShortcutsSticks`: shared file has `ToggleMute: ["U"]`; a bound store saves an empty map; it reloads as empty.
- [ ] **Step 2:** Run both classes. Expected: compile failure on `Shortcuts`.
- [ ] **Step 3:** Implement. `SettingsFile.Shortcuts` is `Dictionary<string, List<string>?>?`, ignored when null. Add it to `From`, `ToSettings`, `Equals`, `GetHashCode` (count only), `SamePersonal`, `Overlay` (whole map replaces), `PersonalDiff`.
- [ ] **Step 4:** Run `dotnet test tests/Matinee.Core.Tests`. Expected: all pass.
- [ ] **Step 5:** Commit `feat(settings): store shortcut changes per profile`.

### Task 2: The list, matching and clashes

**Files:** Create `KeyChord.cs`, `ShortcutCatalog.cs`, `ShortcutRules.cs`, `ShortcutSet.cs`, `Features/Player/PlayerCommand.cs` (the enum moves here, with `PercentOf` as `PlayerCommands.PercentOf`). Test: `tests/Matinee.App.Tests/ShortcutSetTests.cs`. `PlayerKeys` stays until Task 4.

**Interfaces — Produces:**
```csharp
public readonly record struct KeyChord(PhysicalKey Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    public static KeyChord From(Key key, KeyModifiers modifiers, PhysicalKey physical);
    public bool IsMedia { get; }
    public bool BeatsTextEditing { get; }          // has Alt, or is F1–F24
    public override string ToString();             // "Ctrl+Alt+Shift+Z": PhysicalKey name
    public static bool TryParse(string? text, out KeyChord chord);
}
public enum AppCommand { Search, FocusSearchBox, Refresh, Back }
public enum ShortcutGroup { Player, App }
public enum ShortcutSection { Playback, SoundAndSubtitles, Picture, Window, Jump, App }
public sealed record ShortcutAction(string Id, ShortcutSection Section, string Label,
    IReadOnlyList<KeyChord> Defaults, IReadOnlyList<KeyChord> Fixed, PlayerCommand? Player = null, AppCommand? App = null)
{ public ShortcutGroup Group { get; } public bool IsEditable { get; } } // only Escape isn't
public static class ShortcutCatalog
{
    public static IReadOnlyList<ShortcutAction> All { get; }
    public static ShortcutAction ById(string id);  // throws KeyNotFoundException
    public static ShortcutAction Of(PlayerCommand c); public static ShortcutAction Of(AppCommand c);
}
public static class ShortcutRules { public static string? Refusal(KeyChord chord, ShortcutGroup group); public static bool IsModifier(PhysicalKey key); }
public sealed class ShortcutSet
{
    public static ShortcutSet Default { get; }
    public static ShortcutSet From(IReadOnlyDictionary<string, IReadOnlyList<string>> changes);
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Changes { get; }
    public IReadOnlyList<KeyChord> KeysOf(ShortcutAction action);     // editable keys
    public IReadOnlyList<KeyChord> AllKeysOf(ShortcutAction action);  // plus Fixed
    public ShortcutAction? Find(ShortcutGroup group, KeyChord chord); // Fixed included
    public bool IsChanged(ShortcutAction action); public bool HasChanges { get; }
    public IReadOnlyList<(ShortcutAction Action, KeyChord Key)> Clashes(ShortcutAction action, IReadOnlyList<KeyChord> keys);
    public ShortcutSet With(ShortcutAction action, IReadOnlyList<KeyChord> keys); // takes clashing keys from the others
}
```

Decisions:
- Ids are the `PlayerCommand` names and `App.Search`, `App.FocusSearchBox`, `App.Refresh`, `App.Back`. `Play` and `Pause` aren't in the catalog.
- Defaults and labels are those of `PlayerKeys` today, except: `[`/`]` are `BracketLeft`/`BracketRight`, `?` is Shift+`Slash`. Media keys are `Fixed` on `TogglePause`, `NextEpisode`, `Restart`, `Stop`; Esc is `Fixed` on `Escape`. `Restart` and `Stop` have no defaults, so they're on the page as "Not set". App labels: "Search", "Go to the search box", "Refresh", "Back". Jump labels: "Jump to 0 %" … "Jump to 90 %".
- Sections: Playback = pause, seek, chapters, speed, next episode, restart, stop. Sound and subtitles = volume, mute, night mode, tracks, delays. Picture = aspect, fill, deinterlace, save frame. Window = fullscreen, info, key list, close the player.
- `KeyChord.From`: a missing location, or a numpad digit/decimal whose `Key` isn't the matching `NumPad*`/`Decimal`, resolves through the reverse of `PhysicalKeyExtensions.ToQwertyKey`, preferring non-numpad keys.
- Refusals: Esc, Enter, NumPadEnter, Tab, media keys "This key can't be changed."; Windows key "Shortcuts can't use the Windows key."; Alt+F4 "Alt+F4 closes the window."; App group without Ctrl/Alt and not F1–F24 "Add Ctrl or Alt, so it doesn't get in the way of typing."; App group Ctrl+Alt and not F1–F24 "Ctrl+Alt types characters on many keyboards."; App group Alt+↑/↓ "Alt+↑/↓ moves rows."
- `With` compares with the defaults as a set; equal means the action leaves `Changes`. `Changes` keeps entries it doesn't understand, verbatim. Resolution is as in the spec's Storage section.

- [ ] **Step 1: Failing tests** (`M` = `PhysicalKey.M`, and so on)
  - `DefaultsMatchTodaysUsKeys`: a theory over today's whole table (Space, K, arrows, digits, numpad digits, `[`, `]`, Backspace, letters, F11, Shift+N, Ctrl+Z, Ctrl+X, Shift+/, Alt+Left, media keys, Esc) → the same commands; Shift+M and Q → null.
  - `NoTwoActionsShareADefaultInAGroup`; `EveryIdIsUnique`; `NoDefaultIsRefused`.
  - `HungarianLayoutMatchesByPlace`: `From(Key.OemOpenBrackets, None, BracketLeft)` → SpeedDown; `From(Key.Y, None, PhysicalKey.Z)` → SubtitleDelayDown; `From(Key.Oem3, None, Digit0)` → SeekPercent0.
  - `NoLocationFallsBackToTheUsPlace`: `From(Key.MediaStop, None, PhysicalKey.None)` finds Stop; `From(Key.M, …None)` finds mute.
  - `NumLockOffActsAsTheArrow`: `From(Key.Left, None, NumPad4)` → SeekBack; `From(Key.NumPad4, None, NumPad4)` → SeekPercent40.
  - `ChordTextRoundTrips` for `Ctrl+Z`, `Shift+Slash`, `BracketLeft`, `Ctrl+Alt+Shift+F5`; `TryParse` is false for null, "", "Ctrl+", "Nope", "7".
  - `UsingATakenKeyTakesOnlyThatKey`: With(ToggleMute, [K]) → TogglePause keeps [Space], both in `Changes`; `Clashes` gave `(TogglePause, K)`.
  - `AnActionCanEndUpWithNoKey`: With(ToggleNightMode, [M]) → ToggleMute has no keys and `Changes["ToggleMute"]` is empty.
  - `SameKeyInTheOtherGroupIsNoClash`: Ctrl+Z on `App.Refresh` leaves AudioDelayDown alone.
  - `BackToDefaultsLeavesTheMap`, including the same keys in another order.
  - `ANewDefaultNeverTakesAChosenKey`: From({ToggleMute: ["N"]}) → N finds mute, ToggleNightMode has none and isn't changed.
  - `DamagedEntriesAreSkipped`: {ToggleMute: ["Nope"]} → default M; {ToggleMute: ["Escape","U"]} → [U]; two changed actions with U → the first in the catalog has it.
  - `UnknownNamesAreKept`: From({Future: ["J"]}).With(ToggleMute,[U]).Changes still has `Future`.
  - `RefusedKeys`: a theory with each refusal above, plus allowed: plain R in Player, Ctrl+Alt+R in Player, F6 and Ctrl+Shift+R in App.
- [ ] **Step 2:** Run; expected: compile failure.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `ShortcutSetTests`; expected: pass.
- [ ] **Step 5:** Commit `feat(shortcuts): one list of actions with matching and clashes`.

### Task 3: Key names, help rows and the live service

**Files:** Create `KeyNames.cs`, `ShortcutService.cs`, `ShortcutHelp.cs`, `Platform/Windows/WindowsKeyNames.cs`; modify `Win32.cs`. Test: `ShortcutNamesTests.cs`, `FakeKeyNames.cs` (US and Hungarian tables).

**Interfaces — Consumes:** Task 2. **Produces:**
```csharp
public interface IKeyNames { string? Typed(PhysicalKey key, bool shift); } // the character, or null
public sealed class UsKeyNames : IKeyNames;
public static class KeyNames { public static string Describe(this IKeyNames names, KeyChord chord); }
public sealed class ShortcutService(IKeyNames? names = null)
{
    public ShortcutSet Set { get; }               // Default until Use
    public event Action? Changed;
    public void Use(ShortcutSet set);             // raises Changed when it differs
    public void NamesChanged();                   // the layout changed: raises Changed
    public bool IsRecording { get; set; }         // the Settings page is waiting for a key
    public string Name(KeyChord chord);
    public string Tip(string text, params ReadOnlySpan<ShortcutAction> actions);
}
public sealed record PlayerKeyHelp(string Keys, string Action);  // moves here
public static class ShortcutHelp { public static IReadOnlyList<PlayerKeyHelp> Rows(ShortcutService shortcuts); }
[SupportedOSPlatform("windows")] public sealed class WindowsKeyNames : IKeyNames
{ public bool Refresh(nint layout = 0); /* 0: ask Windows; true when it changed */ public static void Watch(Window window, WindowsKeyNames names, ShortcutService service); }
```

Decisions:
- Fixed names win over the layout: Space, Backspace, Page Up, Page Down, Left, Right, Up, Down, Home, End, Insert, Delete, F-keys, "Num 4", "Num +", and today's media names and "Esc". Others: `Typed(key, false)` in upper case (invariant), else the US name.
- Order `Ctrl+Alt+Shift+`. Shift alone with `Typed(key, true) == "?"` reads "?".
- `Tip`: each action's first editable key, joined by " / ", in brackets after the text; no keys, just the text.
- `ShortcutHelp.Rows`: player actions with any key, catalog order. Jump actions, while none is changed and all ten keep both keys: "0–9" when the row types 0–9; "X, 1–9 / Num 0–9" when only the 0 key differs; otherwise the ten names, then "Num 0–9", joined by " / ". Action text "Jump to 0–90 %". Once one is changed or lost a key: a row each.
- `WindowsKeyNames`: an explicit `PhysicalKey` → scan code table for the character keys (0x02–0x0D, 0x10–0x1B, 0x1E–0x29, 0x2B–0x35, 0x56, 0x73, 0x7D), `MapVirtualKeyExW(sc, 3, hkl)`, then `ToUnicodeEx` with flag 4 (leaves the keyboard state alone). A negative result (an accent key) uses the character written. Control characters count as null.
- `Watch`: `WndProcHookChain` hook for `WM_INPUTLANGCHANGE` (0x0051, `lParam` is the layout), never marking it handled, plus `window.Activated`.

- [ ] **Step 1: Failing tests**
  - `NamesOnUsAndHungarian`: BracketLeft → "[" / "Ő"; M → "M" / "M"; Z → "Z" / "Y"; Shift+N → "Shift+N"; Shift+Slash → "?" / "Shift+-"; Shift+Comma → "Shift+," / "?"; NumPad4 → "Num 4"; Ctrl+Z → "Ctrl+Z" / "Ctrl+Y".
  - `TipShowsFirstKeys`: "Mute (M)"; "Play/pause (Space)"; "Playback speed ([ / ])"; "Video (C / W / D / P)"; with aspect unset "Video (W / D / P)"; with mute unset "Mute".
  - `HelpRows`: "Space / K / Media play/pause" → "Play / pause"; "0–9" on US; "Ö, 1–9 / Num 0–9" on Hungarian; after a change to Jump to 30 %, ten rows; an unset action has no row; Restart shows "Media previous".
  - `ChangedFiresOnUseAndNames`; `UseWithTheSameSetIsSilent`.
  - `WindowsNamesAreNeverEmpty` (skipped off Windows): Describe of every catalog default is non-blank and repeated calls agree.
- [ ] **Step 2:** Run; expected: compile failure.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run; expected: pass.
- [ ] **Step 5:** Commit `feat(shortcuts): key names that follow the keyboard layout`.

### Task 4: Key handling reads the profile's shortcuts

**Files:** Modify `AppServices.cs`, `App.axaml.cs`, `RootViewModel.cs`, `MainWindow.axaml.cs`, `ShellContext.cs`, `ShellViewModel.cs`, `ShellView.axaml(.cs)`, `PlayerViewModel.cs`, `PlayerViewModel.Controls.cs`, `PlayerOverlayWindow.cs`. Delete `PlayerKeys.cs` and `PlayerKeysTests.cs` (covered by Tasks 2 and 3). Tests: new `ShortcutRoutingTests.cs`; update `PlayerSpeedTests`, `PlayerMoreControlsTests`, `PlayerVideoOptionsTests`; extend `ProfilesTests`.

**Interfaces — Produces:**
- `bool PlayerViewModel.HandleKey(Key key, KeyModifiers modifiers, PhysicalKey physical = PhysicalKey.None)`; constructor gains `ShortcutService? shortcuts = null` (last); property `Shortcuts`; `KeyHelp` is recomputed on `Changed`; `KeyHelpHint` : string.
- `RootViewModel.Shortcuts`, `ShellContext.Shortcuts` (optional, last), `ShellViewModel.Shortcuts`, `AppServices.Shortcuts`: the same `ShortcutService`; a new default one where none is given.

Decisions:
- `AppServices`: every assignment to `_profileId` goes through one method that also calls `Shortcuts.Use(ShortcutSet.From(Settings.Load().Shortcuts))`; no profile means `ShortcutSet.Default`.
- `ShellView`: remove its three `KeyBinding`s; one handler on the view for tunnel and bubble. A chord with `BeatsTextEditing` runs on tunnel, any other on bubble if not handled. Same commands as today; "Go to the search box" elsewhere than Search stays unhandled.
- `MainWindow`: Back follows the same tunnel/bubble rule instead of Alt+Left. It returns early while `Shortcuts.IsRecording`, on both routes. Dialog and player checks stay first; Esc is unchanged.
- `App.axaml.cs`: on Windows, create `WindowsKeyNames` for the service and `Watch` every window through `WindowOpenedEvent`, as `WatchTheSession` does.
- The player unsubscribes from `Changed` when it closes.
- `KeyHelpHint`: "Press ? or Esc, or click, to close." with the key-list action's first key; without one, "Press Esc, or click, to close."

- [ ] **Step 1: Failing tests**
  - `PlayerUsesTheChangedKey`: Use(With(ToggleMute,[U])) → U mutes; M returns false.
  - `BracketPlacesChangeSpeedOnHungarian`: `HandleKey(Key.OemOpenBrackets, None, BracketLeft)` steps the speed down.
  - `MediaKeysStillGoThroughTheGate`: existing gate test passes with `PhysicalKey.None`.
  - `RefreshOnAnotherKey`: With(App.Refresh,[Ctrl+R]) → Ctrl+R reloads, F5 doesn't.
  - `BackOnAnotherKey`: With(App.Back,[Ctrl+B]) → Ctrl+B goes back, Alt+Left doesn't, Esc still does.
  - `TextEditingWinsOverAShortcut`: App.Back on Ctrl+A with the search box focused: selects all, page unchanged. Default Alt+Left in the box goes back.
  - `NothingRunsWhileRecording`: `IsRecording` true → Alt+Left and Ctrl+F leave the page.
  - `NothingRunsUnderADialog`: with a dialog open, F5 and Alt+Left do nothing.
  - `HelpFollowsAChange`: `KeyHelp` and `KeyHelpHint` update and raise `PropertyChanged`; after the player closes they no longer do.
  - `SwitchingProfileSwitchesShortcuts` (ProfilesTests): profile A has mute on U; after a switch to B the service has M; back to A, U.
- [ ] **Step 2:** Run; expected: failures.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `dotnet test tests/Matinee.App.Tests`; expected: all pass.
- [ ] **Step 5:** Commit `feat(shortcuts): the player and the app follow the profile's shortcuts`.

### Task 5: Tooltips and buttons name the current key

**Files:** Create `ShortcutTip.cs`; modify `PlayerOverlayView.axaml`, `ShellView.axaml`, `KeyHelpView.axaml`. Test: new `ShortcutTipTests.cs`; existing tooltip assertions stay unchanged and must pass.

**Interfaces — Produces:** attached properties on `ShortcutTip`: `Source` (`ShortcutService`, inherited; set once on each view's root by binding), `Actions` (comma-separated ids), `Tip` (text → sets `ToolTip.Tip`), `Text` (text → sets a button's `Content`). A control listens to the service only while it's in the visual tree.

- [ ] **Step 1: Failing tests**
  - `TooltipsFollowAChange`: with the overlay shown, Use(With(ToggleMute,[U])) → "Mute (U)"; with [] → "Mute".
  - `TooltipsFollowTheLayout`: fake names go US → Hungarian, `NamesChanged()` → "Playback speed (Ő / Ú)".
  - `SaveFrameButtonNamesItsKey`: with the Video menu open, "Save frame (P)" → after a change to J "Save frame (J)".
  - `RefreshTipFollowsAChange`: "Refresh (F5)" → "Refresh (Ctrl+R)".
  - `ADetachedControlStopsListening`: after the window closes, a change leaves its tooltip as it was.
  - `NoViewNamesAChangeableKeyByHand`: scan every `src/Matinee.App/**/*.axaml` for `ToolTip.Tip="…(…)"` and `Content="…(…)"` with literal text; only "Back (Esc)" is allowed.
- [ ] **Step 2:** Run; expected: failures.
- [ ] **Step 3:** Implement and convert the 15 literals: Keyboard shortcuts, Playback info, Video, Play/pause, Back, Forward, Previous chapter, Next chapter, Next episode, Playback speed, Night mode, Mute, Fullscreen, Save frame, Refresh. Bind the overlay's hint line to `KeyHelpHint`.
- [ ] **Step 4:** Run `dotnet test tests/Matinee.App.Tests`; expected: all pass.
- [ ] **Step 5:** Commit `feat(shortcuts): tooltips name the current key`.

### Task 6: The Shortcuts page

**Files:** Create `Features/Settings/ShortcutSettings.cs`, `ShortcutsPage.axaml(.cs)`; modify `SettingsViewModel.cs` (category `Shortcuts` after `AudioAndSubtitles`, property `Shortcuts`), `SettingsView.axaml`. Test: `ShortcutSettingsTests.cs`, `ShortcutsPageTests.cs`.

**Interfaces — Consumes:** `ShortcutService`, `ShortcutSet.With/Clashes`, `ShortcutRules.Refusal`, `ShellContext.Confirm`. **Produces:**
```csharp
public sealed partial class ShortcutSettings : ObservableObject
{
    public ShortcutSettings(ShortcutService shortcuts, Func<string, string, string, Task<bool>> confirm, Action<ShortcutSet> save);
    public IReadOnlyList<ShortcutSectionRows> Sections { get; }   // Title, Rows
    public ShortcutRow? Recording { get; }
    public Task RecordAsync(KeyChord chord);                      // a key pressed while recording
    public void Cancel();
    public IAsyncRelayCommand ResetAllCommand { get; }            // disabled when nothing changed
    public void Close();
}
// ShortcutRow: Action, Label, Keys (ShortcutKey: Chord, Name, ReplaceCommand, RemoveCommand, RemoveLabel), IsUnset,
//              IsRecording, Refusal, IsChanged, AddCommand, ResetCommand
```

Decisions:
- Each change calls `shortcuts.Use(set)` first, then saves `Changes` through the page's existing quiet save (its failure notice included).
- Clash question: title "{Key} is already used by {Label}", message "Use it for {Label} instead?", button "Use it". Reset with clashes: title "Reset {Label}?", message "This takes {Key} from {Label}" for each, joined by " and ", ending in a full stop; button "Reset". Reset all: title "Reset all shortcuts?", message "Every shortcut goes back to its default.", button "Reset".
- A modifier on its own keeps recording. A refused key sets `Refusal` and keeps recording. Replacing a key keeps its position.
- The page's code-behind handles `KeyDown`/`KeyUp` on the top level's tunnel route. While recording it marks every key handled; Esc cancels. After a recorded key it keeps swallowing that physical key until its `KeyUp`. A pointer press outside the recording row, the window losing focus, and the page being hidden or detached all cancel. After a change, focus goes to the row's **+**.
- Automation names: "Change {Key} for {Label}", "Remove {Key} from {Label}", "Add a key for {Label}", "Reset {Label}".

- [ ] **Step 1: Failing view-model tests**
  - `AddingAFreeKeySavesIt`: add J to mute → keys [M, J], stored `["M","J"]`.
  - `ReplacingKeepsThePlace`: replace Space by J on pause → [J, K].
  - `ATakenKeyAsksAndTakesIt`: K for mute, answer yes → the title is "K is already used by Play / pause"; pause has [Space]. Answer no → nothing changes, nothing is saved, recording ends.
  - `ARefusedKeyKeepsRecording`: R on Refresh → the "Add Ctrl or Alt…" text, still recording; then Ctrl+R is taken.
  - `ModifiersAloneKeepRecording`; `AKeyItAlreadyHasDoesNothing`; `RemovingTheLastKeyIsUnset`.
  - `ResetAsksWhenItsKeyWasTaken`: mute took N, reset night mode → the message names N and Mute; yes → mute loses N.
  - `ResetAllAsksAndClears`: disabled at first; after a change enabled; yes → `Changes` is empty and saved.
  - `RowsFollowTheLayout`: names go Hungarian → the row for Slower reads "Ő".
  - `EscapeHasNoRow`; `RestartIsNotSet`.
- [ ] **Step 2: Failing view tests**
  - `ClickThenKeyChangesIt`: click M's button on Mute, press U → "U" shown and saved.
  - `EscCancelsAndStaysOnThePage`; `AltLeftIsRecordedNotFollowed` (inside `MainWindow`, player's Close row).
  - `HeldKeyIsRecordedOnce`: KeyDown Space ×3 then KeyUp on Mute's **+**: the clash question opens once and isn't answered; no button was pressed.
  - `ClickingElsewhereCancels`; `LeavingThePageCancels`; `LosingTheWindowCancels`; after each, `IsRecording` is false.
  - `EveryButtonHasAName`; `TheCategoryIsPersonal`: page note "Jill's settings".
- [ ] **Step 3:** Run; expected: compile failure.
- [ ] **Step 4:** Implement, using the existing `settingsCard`, `settingsPage` and `settingRow` styles.
- [ ] **Step 5:** Run `dotnet test tests/Matinee.App.Tests`; expected: all pass.
- [ ] **Step 6:** Commit `feat(settings): change shortcuts on a Shortcuts page`.

### Task 7: README and the real app

**Files:** Modify `README.md`.

- [ ] **Step 1:** README: retitle "Player keys" to "Shortcuts" with "These are the defaults on a US keyboard; change them in Settings → Shortcuts. They follow the key's place, so other layouts show other names."; add the missing rows (`[`/`]`, Backspace, N, C, W, D, P, Alt+Left, Ctrl+F, Ctrl+L, F5); add shortcuts to the Settings feature line.
- [ ] **Step 2:** `dotnet test Matinee.slnx`; expected: 0 failed, no new build warnings.
- [ ] **Step 3:** With the `run-dev-build` skill (fresh data or a copy, never the installed data), check: change, clash, reset, restart keeps changes; switch US ↔ Hungarian on the Settings page, over a player tooltip and in the **?** overlay, with the video and then the controls in focus; a key with an accent; Alt+F4 while recording. Report anything that can't be checked here as unchecked.
- [ ] **Step 4:** Commit `docs(readme): shortcuts can be changed`.
