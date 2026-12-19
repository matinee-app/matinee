# Profiles and the "Who's watching?" picker Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Several profiles (name, colour, optional picture) with a "Who's watching?" picker at start-up and from the
rail, switching without a restart, and a rail regrouped so the profile and server switchers are easy to tell apart.

**Architecture:** Core gains the palette and name rules and new `ProfileStore` operations (profiles.json stays
version 1, with two new optional members). The App keeps the current profile id in memory in `AppServices`, and every
profile change goes through the existing session gate. An `IProfiles` service (like `IAccounts`) feeds a new root
screen (the picker, with the editor as one of its states) and a new rail profile button. Pictures are cropped and
scaled with Avalonia in the App and stored as PNGs under `profiles\<profileId>\`.

**Tech Stack:** .NET / C#, Avalonia 12 (headless xUnit for view tests), CommunityToolkit.Mvvm, System.Text.Json source
generation.

**Spec:** `docs/superpowers/specs/2026-12-20-profiles-picker-design.md`

## Global Constraints
- `profiles.json` stays `"version": 1`. The new profile members are `color` (palette key) and `avatar` (file name),
  both optional text. Unknown members survive a rewrite (`[JsonExtensionData]`).
- `Matinee.Core` must not reference `Matinee.Jellyfin` or Avalonia. Picture decoding lives in `Matinee.App`.
- Every change of session or profile goes through `AppServices.GatedAsync`.
- Startup reads only local files before the first frame. The colour fill runs after it (like `FillServerIdAsync`).
- Artwork is drawn in XAML in `Theme/Branding.axaml`. No Svg.Skia, no SVG converter.
- Palette, in this order: `blue #4F6FA8`, `terracotta #B5603F`, `teal #2F8A84`, `plum #8A5A9E`, `moss #6E7F3A`,
  `rose #B0566F`, `ocean #2E7FA8`, `mauve #9A6A8A`, `sage #5E8A5A`, `indigo #5B5FB8`, `steel #5F6B7A`. An unknown key
  shows as `steel`.
- Names are trimmed, 1–30 characters, and unique ignoring case.
- Pictures: the largest centred square, scaled to 256 × 256 PNG. Inputs over 50 MB are refused. Accepted types: PNG,
  JPEG, WebP, BMP.
- Copy, verbatim:
  - Headings: "Who's watching?", "Servers", "Add profile", "Edit profile".
  - Buttons: "Manage profiles", "Done", "Manage profiles…", "Choose picture…", "Remove picture", "Remove profile",
    "Switch profile".
  - Name errors: "Enter a name", "Another profile is already called {name}".
  - Picture error: "Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file."
  - Remove note: "Switch to another profile to remove this one."
  - Confirm dialog: title "Remove {name}?", message "This signs {name} out of every server and forgets {name}'s choices
    on this PC.", button "Remove".
  - Tooltips: "Profile: {name}", "Server: {server}, signed in as {user}".
- No copy, icon or control suggests a profile is private (no locks, no PINs).
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Findings left over go in chat, never in
  a committed `*-deferred.md` note.

## Review Focus
- **`avatar` from a hand-edited or newer file containing a path** (`..\..\x.png`, an absolute path): it must never be
  read or deleted outside the profile's folder. Only `avatar-<32 hex>.png` is used; anything else reads as no picture
  and is kept as read. Test in Task 2.
- **Removing a profile while one of its tokens can't be revoked** (server offline, slow): removal must still finish
  within the 3 s timeout per account, all at once, and the profile must still go. Test in Task 5.
- **Switching profile while a sign-in's save for the old profile is still in flight**: the sign-in must land in the
  profile it was made for, not the newly picked one. Test in Task 5.
- **A picture that decodes to a huge bitmap** (a 20000 × 20000 PNG under 50 MB): decode at the target size
  (`Bitmap.DecodeToWidth`/`DecodeToHeight` on the short side), never at full size. Test in Task 3.
- **Two profiles left, the current one is removed by hand-editing the file, then Matinee starts**: `lastProfileId` points
  nowhere. With two or more profiles the picker shows; with one, that profile opens. Test in Task 5.

---

## File map

Core (`src/Matinee.Core/Account/`):
- `ProfilePalette.cs` (new): the colours, resolving a key, the default colour, filling missing colours.
- `ProfileNames.cs` (new): name checks.
- `ProfilesFile.cs`, `ProfileStore.cs` (modify): the new members and operations.

App (`src/Matinee.App/Features/Profiles/`, all new):
- `IProfiles.cs`: `ProfileEntry`, `PictureChange`, `IProfiles`, `IPictureFilePicker`.
- `AvatarPictures.cs`: crop, scale and encode.
- `AvatarStore.cs`: save, load (cached) and delete picture files.
- `ProfilePickerViewModel.cs`, `ProfileTileViewModel.cs`, `ProfileEditorViewModel.cs`, `ProfilesRequest.cs`.
- `ProfilePickerView.axaml(.cs)`, `ProfileEditorView.axaml(.cs)`, `AvatarView.axaml(.cs)`, `ProfileColorConverter.cs`.
- `StoragePictureFilePicker.cs`.

App (modify):
- `AppServices.cs` (with `AppProfiles` beside `AppAccounts`), `App.axaml.cs`.
- `Navigation/RootViewModel.cs`, `Navigation/ViewLocator.cs`, `MainWindow.axaml`.
- `Features/Login/LoginRequest.cs`, `LoginViewModel.cs`, `LoginView.axaml`.
- `Features/Shell/ShellView.axaml`, `ShellViewModel.cs`, `ShellContext.cs`, `AccountSwitcherViewModel.cs`, and the new
  `ProfileSwitcherViewModel.cs`.
- `Theme/Branding.axaml` (`ProfileGlyph`) and `Theme/Icons.axaml` (`IconServer`, `IconPlus`, `IconEdit`).

Tests:
- `tests/Matinee.Core.Tests`: `ProfilePaletteTests.cs`, `ProfileNamesTests.cs`, `ProfileStoreTests.cs` (extend).
- `tests/Matinee.App.Tests`: `AvatarPicturesTests.cs`, `AvatarStoreTests.cs`, `ProfilePickerViewModelTests.cs`,
  `ProfileEditorViewModelTests.cs`, `ProfilesTests.cs` (AppServices, modelled on `AccountsTests.cs`),
  `ProfileSwitcherTests.cs`, `ProfileViewsTests.cs`, and the existing `AccountSwitcherTests.cs`, `LoginViewModelTests.cs`
  and `RootViewModelTests.cs` (extend).

Run all tests with `dotnet test Matinee.slnx`. Run one class with
`dotnet test tests/Matinee.Core.Tests --filter FullyQualifiedName~ProfilePaletteTests`.

---

### Task 1: Palette and name rules (Core)

**Files:**
- Create: `src/Matinee.Core/Account/ProfilePalette.cs`, `src/Matinee.Core/Account/ProfileNames.cs`
- Test: `tests/Matinee.Core.Tests/ProfilePaletteTests.cs`, `tests/Matinee.Core.Tests/ProfileNamesTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record ProfileColor(string Key, string Hex)`
  - `public static class ProfilePalette`:
    - `IReadOnlyList<ProfileColor> Colors` (the 11 in Global Constraints order)
    - `const string FallbackKey = "steel"`
    - `ProfileColor Resolve(string? key)`
    - `string DefaultFor(IEnumerable<string?> usedKeys)`
    - `IReadOnlyList<(string ProfileId, string Color)> FillMissing(IReadOnlyList<Profile> profiles)`
  - `public enum ProfileNameError { Empty, TooLong, Taken }`
  - `public static class ProfileNames`:
    - `const int MaxLength = 30`
    - `string Clean(string? name)` (trims)
    - `ProfileNameError? Check(string? name, IEnumerable<Profile> profiles, string? exceptProfileId)`
- Also produces: `Profile` gains `string? Color = null, string? Avatar = null` (optional record parameters after
  `LastUsed`), added here so these tests compile. Task 2 fills them from the file. Write the tests with
  `new Profile(id, name, [], null, null, Color: "...")`.

- [ ] **Step 1: Write the failing tests**
  - `Colors` has 11 entries; the keys in order are `blue, terracotta, teal, plum, moss, rose, ocean, mauve, sage,
    indigo, steel`; `Colors[1].Hex == "#B5603F"`.
  - `Resolve("plum").Hex == "#8A5A9E"`; `Resolve(null).Key == "steel"`; `Resolve("chartreuse").Key == "steel"`.
  - `DefaultFor([]) == "blue"`; `DefaultFor(["blue", "teal"]) == "terracotta"`; `DefaultFor([null, "chartreuse"]) == "blue"`.
  - With all 11 used once plus `blue` a second time, `DefaultFor(...) == "terracotta"` (the least used, then palette
    order).
  - `FillMissing`: for profiles `[p1 Color=null, p2 Color="blue", p3 Color=null]` it returns
    `[("p1","terracotta"), ("p3","teal")]`. Each assignment counts as used for the next one. A profile with an unknown
    key isn't filled.
  - Names:
    - `Check("  ", …) == Empty`;
    - `Check(new string('a', 31), …) == TooLong`;
    - `Check(new string('a', 30), …) == null`;
    - `Check("jill", [Jill], null) == Taken`;
    - `Check("JILL", [Jill], Jill.Id) == null` (its own name in another case);
    - `Check(" Kids ", [Jill], null) == null`;
    - `Clean(" Kids ") == "Kids"`.

- [ ] **Step 2: Run them and see them fail** (compile errors: types not defined).
  Run: `dotnet test tests/Matinee.Core.Tests --filter "FullyQualifiedName~ProfilePaletteTests|FullyQualifiedName~ProfileNamesTests"`

- [ ] **Step 3: Implement both classes.** `DefaultFor` counts only known keys, then picks the minimum count, ties going to
  palette order. `Check` cleans first, and counts length after the trim.

- [ ] **Step 4: Run them and see them pass.**

- [ ] **Step 5: Commit** `feat(profiles): palette and name rules`

### Task 2: `ProfileStore` profile operations and the new members (Core)

**Files:**
- Modify: `src/Matinee.Core/Account/ProfilesFile.cs`, `src/Matinee.Core/Account/ProfileStore.cs`
- Test: `tests/Matinee.Core.Tests/ProfileStoreTests.cs`

**Interfaces:**
- Consumes: `ProfilePalette.DefaultFor` (Task 1).
- Produces:
  - `ProfileFile` gains `public string? Color { get; set; }` and `public string? Avatar { get; set; }`.
  - `Profile(..., string? Color = null, string? Avatar = null)`. `Avatar` is set only when it matches
    `^avatar-[0-9a-f]{32}\.png$`; otherwise it's null in the snapshot, but stays in the file as read.
  - `public static class AvatarFiles` in `ProfileStore.cs`:
    - `bool IsValid(string? fileName)`
    - `string NewName()`, which gives `"avatar-" + StorageIds.New() + ".png"`.
  - `SignInPlan(string ProfileId, string? NewProfileName, ServerAccount Account, string? NewProfileColor = null)`.
  - `SignInPlan ResolveSignIn(SignInCandidate candidate, string? profileId = null)`:
    - with a `profileId` that exists, it uses that profile;
    - with one that doesn't, it plans a new profile with that id;
    - with null, it uses `CurrentProfile`, as today;
    - a new profile gets `NewProfileColor = ProfilePalette.DefaultFor(existing colours)`.
  - `Commit` writes `Color` for a new profile.
  - New `ProfileStore` methods, all gated, strict-read, and leaving other elements as read:
    - `Task<string> CreateProfileAsync(string name, string color, CancellationToken ct)`: returns the new id, and does
      not change `lastProfileId`.
    - `Task<bool> UpdateProfileAsync(string profileId, string name, string color, string? avatar, CancellationToken ct)`:
      false when there's no such profile.
    - `Task<IReadOnlyList<ServerAccount>?> RemoveProfileAsync(string profileId, CancellationToken ct)`: null when there's
      no such profile; otherwise its usable accounts. It clears `lastProfileId` if that pointed at it.
    - `Task SetLastProfileAsync(string profileId, CancellationToken ct)`: nothing is written for an unknown id.
    - `Task FillColorsAsync(IReadOnlyList<(string ProfileId, string Color)> assignments, CancellationToken ct)`: sets
      `color` only where it's still missing, and writes nothing when no profile needs one.
  - `string ProfileDirectory(string profileId)` gives `{data}\profiles\{profileId}`. It throws `ArgumentException` for an
    id that isn't `StorageIds.IsValid`, the same guard as `AccountDirectory`.

- [ ] **Step 1: Write the failing tests** in `ProfileStoreTests`:
  - `CreateUpdateRemoveKeepOtherProfilesAndUnknownMembers`: seed the file by hand with two profiles, one unusable
    account and an unknown member `"x-future": 1` on each level. Create, update and remove. The unknown members and the
    untouched profile come back byte-for-byte as `JsonElement`s.
  - `ColorAndAvatarSurviveAndRoundTrip`: after `UpdateProfileAsync(id, "Jill", "teal", "avatar-<32hex>.png")`,
    `Load()` gives `Color == "teal"` and the same `Avatar`.
  - `AvatarThatIsNotAMatineeFileNameReadsAsNone`: `"avatar": "..\\..\\evil.png"` reads as `Avatar == null`, and after
    an unrelated `SetLastProfileAsync` the raw file still has `"..\\..\\evil.png"`.
  - `RemoveReturnsItsAccountsAndClearsLastProfile`.
  - `SetLastProfileIgnoresUnknownId` (the file is unchanged, so its bytes are equal).
  - `FillColorsSetsOnlyMissing`: a profile that gained a colour since the assignment was computed keeps its own.
  - `ResolveSignInIntoNamedProfile`: with profiles p1 (current) and p2, `ResolveSignIn(candidate, p2.Id).ProfileId ==
    p2.Id`, and the account is matched only against p2's accounts.
  - `FirstSignInGetsFirstColor`: an empty store, sign in, commit; `Load().Profiles[0].Color == "blue"`.
  - `LockedFileFailsProfileChangesWithoutWriting`: hold the file open with `FileShare.None`, as
    `LockedFileFailsTheUpdateWithoutWriting` does. Each new method throws `IOException`, and the file is unchanged.
  - `ProfileDirectoryRejectsBadIds`.

- [ ] **Step 2: Run them and see them fail.**
  Run: `dotnet test tests/Matinee.Core.Tests --filter FullyQualifiedName~ProfileStoreTests`

- [ ] **Step 3: Implement.**
  - Add the members to `ProfileFile`.
  - In `ToSnapshot` (the existing snapshot builder), pass `Color` through as is, and `Avatar` only when
    `AvatarFiles.IsValid`.
  - Write each new operation with the same find-by-id loop as `MarkUsedAsync`, through `UpdateAsync`.

- [ ] **Step 4: Run them and see them pass.** Also run every Core test (`dotnet test tests/Matinee.Core.Tests`), because
  `ResolveSignIn` gained a parameter.

- [ ] **Step 5: Commit** `feat(profiles): create, edit and remove profiles in profiles.json`

### Task 3: Pictures: prepare and store (App)

**Files:**
- Create: `src/Matinee.App/Features/Profiles/AvatarPictures.cs`, `src/Matinee.App/Features/Profiles/AvatarStore.cs`
- Test: `tests/Matinee.App.Tests/AvatarPicturesTests.cs`, `tests/Matinee.App.Tests/AvatarStoreTests.cs`

**Interfaces:**
- Consumes: `ProfileStore.ProfileDirectory`, `AvatarFiles.IsValid` and `AvatarFiles.NewName` (Task 2).
- Produces:
  - `public sealed class AvatarPictureException(string message) : Exception(message)`
  - `public static class AvatarPictures`:
    - `const int Size = 256`
    - `const long MaxBytes = 50L * 1024 * 1024`
    - `const string UnreadableMessage = "Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file."`
    - `byte[] Prepare(Stream source)`: PNG bytes, 256 × 256. It throws `AvatarPictureException(UnreadableMessage)` for
      an undecodable or oversized input.
    - `Bitmap Decode(byte[] png)`
  - `public sealed class AvatarStore(ProfileStore profiles, Action<string, Exception> log)`:
    - `string Save(string profileId, byte[] png)`: writes `NewName()` into `ProfileDirectory`, creating the folder, and
      returns the name.
    - `Bitmap? Load(string profileId, string? fileName)`: cached by file name. A missing or unreadable file gives null,
      logged once per name.
    - `void Delete(string profileId, string fileName)`: best effort. It does nothing for an invalid name.
    - `void DeleteProfile(string profileId)`: best effort, deletes the whole folder.

- [ ] **Step 1: Write the failing tests** (`[AvaloniaFact]`, because they need Avalonia's imaging):
  - `WideImageIsCroppedToItsMiddleSquareThenScaled`: build a 400 × 200 bitmap with the left 100 px red, the middle 200 px
    green and the right 100 px blue. `Prepare` gives 256 × 256, and the pixels at (5,128) and (250,128) are green (the
    red and blue bands were cropped off, not squashed in).
  - `TallImageIsCroppedToItsMiddleSquare`: the same, rotated.
  - `SmallImageIsScaledUp`: a 64 × 64 input gives 256 × 256.
  - `GarbageThrowsTheUnreadableMessage`: random bytes throw `AvatarPictureException` with that exact message.
  - `OversizedStreamIsRefusedBeforeDecoding`: a stream that reports a length of `MaxBytes + 1` (a fake stream, no real
    allocation) throws the same exception.
  - `HugeDimensionsDecodeAtTargetSize` (Review Focus): a 12000 × 6000 single-colour PNG prepares to 256 × 256 without
    decoding at full size. Assert the decode path by giving `Prepare` an internal seam
    `internal static Func<Stream, int, Bitmap>? DecodeShortSide` that the test spies on, and checking the width it was
    asked for is ≤ 1024.
  - Store:
    - `SaveWritesANewNameEachTime`;
    - `LoadCachesByName` (a second load returns the same instance);
    - `MissingFileLoadsNullAndLogsOnce`;
    - `DeleteIgnoresInvalidNames` (`..\\x.png` deletes nothing outside the folder; a sentinel file one level up still
      exists).

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Implement.**
  - Read the stream (refuse it when `CanSeek && Length > MaxBytes`, and also stop copying past `MaxBytes`).
  - Read the size from the header with `Bitmap` and decode at a width or height where the short side is at least 256,
    but no more than about 4 × 256.
  - Crop the middle square and draw it into a 256 × 256 `RenderTargetBitmap` with high-quality interpolation, then
    `Save` it as PNG.
  - Wrap every decode failure in `AvatarPictureException`.

- [ ] **Step 4: Run them and see them pass.**

- [ ] **Step 5: Commit** `feat(profiles): crop, scale and store profile pictures`

### Task 4: `IProfiles`, the picker and the editor (view models)

**Files:**
- Create in `src/Matinee.App/Features/Profiles/`: `IProfiles.cs`, `ProfilesRequest.cs`, `ProfileTileViewModel.cs`,
  `ProfilePickerViewModel.cs`, `ProfileEditorViewModel.cs`
- Test: `tests/Matinee.App.Tests/ProfilePickerViewModelTests.cs`, `tests/Matinee.App.Tests/ProfileEditorViewModelTests.cs`
  (with a `FakeProfiles : ObservableObject, IProfiles`, like the fake in `AccountSwitcherTests`)

**Interfaces:**
- Consumes: `ProfilePalette`, `ProfileNames` (Task 1); `AvatarPictures` and `AvatarStore` (Task 3).
- Produces:
  - `public sealed record ProfileEntry(string Id, string Name, string Color, string? Avatar, bool IsCurrent)`.
    `Color` is always a palette key, already resolved.
  - `public abstract record PictureChange { Keep; Remove; Replace(byte[] Png) }`, as nested sealed records
    `PictureChange.Keep`, `PictureChange.Remove` and `PictureChange.Replace`.
  - `public interface IPictureFilePicker { Task<Stream?> PickAsync(); }`
  - `public interface IProfiles : INotifyPropertyChanged`:
    - `IReadOnlyList<ProfileEntry> All` (file order)
    - `ProfileEntry? Current`
    - `bool IsBusy`
    - `Task SwitchToAsync(string profileId)`
    - `Task<string> CreateAsync(string name, string color, PictureChange picture)`
    - `Task UpdateAsync(string profileId, string name, string color, PictureChange picture)`
    - `Task RemoveAsync(string profileId)` (no confirmation; callers confirm)
    - `void ShowPicker()` (manage mode over the shell)
    - `Task<bool> ConfirmAsync(string title, string message, string confirmLabel)`
    - `Bitmap? PictureOf(ProfileEntry entry)`
    - `IPictureFilePicker? FilePicker`
  - `public sealed record ProfilesRequest(bool Manage, Action? Back)`
  - `ProfileTileViewModel(ProfileEntry entry, Bitmap? picture)`: `Entry`, `Picture`, `IsLastUsed`.
  - `ProfilePickerViewModel(IProfiles profiles, ProfilesRequest request) : ObservableObject, IBackNavigable, IClosable`:
    - `Tiles`
    - `IsManaging`
    - `ManageLabel`: "Manage profiles" or "Done"
    - `Editor` (`ProfileEditorViewModel?`)
    - `CanGoBack`
    - `PickCommand(tile)`: in manage mode it opens the editor; picking the current profile while over the shell runs
      `Back`; otherwise it switches.
    - `AddCommand`
    - `ToggleManageCommand`
    - `BackCommand`
    - `FocusedTile`: the current profile's tile, else the first.
  - `ProfileEditorViewModel(IProfiles profiles, ProfileEntry? editing, Action close)`:
    - `Title`: "Add profile" or "Edit profile"
    - `Name`, `NameError`
    - `Colors` (11 `ColorSwatchViewModel(Key, Hex, IsSelected)`) and `SelectedColor`
    - `Preview` (`Bitmap?`), `HasPicture`, `PictureError`
    - `CanRemove`, `ShowsRemoveNote`
    - `ChoosePictureCommand`, `RemovePictureCommand`, `SaveCommand`, `CancelCommand`, `RemoveProfileCommand`

- [ ] **Step 1: Write the failing tests:**
  - Picker:
    - `PickSwitches`;
    - `PickCurrentOverShellGoesBack`;
    - `PickCurrentAtStartupSwitches` (Back is null);
    - `ManageModeOpensEditorInsteadOfSwitching`, with `ManageLabel` going "Manage profiles" → "Done";
    - `AddOpensEmptyEditor`;
    - `BackOnlyWhenRequestHasBack`;
    - `TilesFollowProfilesChanges` (raising `All` rebuilds the tiles);
    - `FocusStartsOnCurrent`;
    - `CommandsWaitWhileBusy`.
  - Editor:
    - a new profile starts on `ProfilePalette.DefaultFor(all colours)`;
    - Save with an empty name sets `NameError == "Enter a name"` and doesn't call `CreateAsync`;
    - a duplicate name gives `"Another profile is already called Jill"`;
    - choosing a picture through a fake picker gives `HasPicture` and `Preview` not null, and Save passes
      `PictureChange.Replace`;
    - a picker stream that fails to prepare sets `PictureError` to the exact message and keeps the old preview;
    - `RemovePicture` then Save passes `PictureChange.Remove`;
    - untouched passes `Keep`;
    - Cancel calls `close` and writes nothing;
    - `CanRemove` is false and `ShowsRemoveNote` true for the current profile;
    - `RemoveProfile` asks `ConfirmAsync("Remove Jill?", "This signs Jill out of every server and forgets Jill's
      choices on this PC.", "Remove")`, and calls `RemoveAsync` only when that answers true.

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Implement.**
  - Editor Save trims with `ProfileNames.Clean`, checks the name, calls Create or Update, then `close()`.
  - `Editor` is closed by setting it back to null. The picker then rebuilds its tiles from `profiles.All`.

- [ ] **Step 4: Run them and see them pass.**

- [ ] **Step 5: Commit** `feat(profiles): picker and editor view models`

### Task 5: `AppServices`: current profile, start-up, switching, editing, login (App)

**Files:**
- Modify:
  - `src/Matinee.App/AppServices.cs` (with a new `AppProfiles : IProfiles` beside `AppAccounts`) and `src/Matinee.App/App.axaml.cs`
  - `src/Matinee.App/Navigation/RootViewModel.cs`
  - `src/Matinee.App/Features/Login/LoginRequest.cs`, `LoginViewModel.cs`, `LoginView.axaml`
- Test: `tests/Matinee.App.Tests/ProfilesTests.cs` (new, modelled on `AccountsTests`), plus `RootViewModelTests.cs` and
  `LoginViewModelTests.cs`

**Interfaces:**
- Consumes: Tasks 2–4.
- Produces:
  - `RootScreen.Profiles`.
  - `RootViewModel` gains:
    - an optional constructor parameter `Func<ProfilesRequest, ObservableObject>? createProfiles = null`, last, so the
      13 existing callers compile;
    - `ShowProfiles(ProfilesRequest)`;
    - `ShowProfilesOverShell(ProfilesRequest)` (uses `keepShell: true`, like `ShowLoginOverShell`).
  - `LoginRequest(string? Message, ServerAccount? Prefill, Action? Cancel = null, Action? SwitchProfile = null)`.
  - `LoginViewModel`: `CanSwitchProfile` and `SwitchProfileCommand`. The view shows a "Switch profile" text button
    beside Cancel.
  - `AppServices`:
    - `public IProfiles ProfileService { get; }` (`Profiles` is already the store).
    - `public IPictureFilePicker? FilePicker { get; set; }` (set by the app).
    - `public Task FillProfileColorsAsync()`, called from `App.axaml.cs` next to `FillServerIdAsync`.
    - `private string? _profileId`.

- [ ] **Step 1: Write the failing tests** in `ProfilesTests`. Seed through `ProfileStore` with `ResolveSignIn(candidate,
  profileId)` and `CreateProfileAsync`, as `AccountsTests.SeedAsync` does.
  - **Start-up:**
    - `OneProfileOpensItsAccountWithNoPicker` (`Root.Screen == Shell`);
    - `TwoProfilesShowThePickerAndMakeNoRequest` (`Screen == Profiles`, `StubHttpHandler` saw no request,
      `SignedInState == null`);
    - `NoProfilesShowLogin`;
    - `LastProfileMissingWithTwoLeftShowsPicker` (Review Focus).
  - **Switching:**
    - `SwitchProfileOpensItsMostRecentSignedInAccount`;
    - `SwitchRetiresTheOldGuard` (a late 401 from the old session does nothing);
    - `SwitchFlushesTheOldGridWrite`;
    - `SwitchToProfileWithNoAccountShowsLoginWithSwitchProfile` (`LoginRequest.SwitchProfile != null`, `Cancel == null`);
    - `NextStartShowsPickerAfterSwitch` (two profiles);
    - `ServerFlyoutListsOnlyCurrentProfilesAccounts`.
  - **Sign-in:**
    - `SignInLandsInPickedProfileEvenWhenLastProfileWriteFailed` (hold a lock on `profiles.json` during the switch, then
      release it before signing in);
    - `SignInStartedBeforeSwitchLandsInItsOwnProfile` (Review Focus: begin a sign-in on profile A's login, switch to B
      while `SignInSettled()` is pending, then assert the account is in A).
  - **Editing:**
    - `CreateAddsProfileWithItsColorAndPicture` (a file in `profiles\<id>\`);
    - `UpdateReplacingPictureDeletesTheOldFile`;
    - `UpdateRemovePictureDeletesTheFile`.
  - **Remove:**
    - `RemoveRevokesAndDeletesOnlyThatProfilesTokens` (stub logout requests counted per token);
    - `RemoveDeletesItsFolders`;
    - `RemoveOfflineFinishesWithinTimeout` (Review Focus: a handler that never answers, two accounts, the removal
      completes in under 5 s; reuse the `SilentHandler` pattern from `AccountsTests`, with a real clock);
    - `RemoveCurrentProfileIsRefused` (no change).
  - **Colours:** `FillProfileColorsGivesTheMigratedProfileAColorOnce` (a second call writes nothing; the file's
    timestamp is unchanged).
  - **Login:**
    - `ExpiryWithNoOtherAccountButOtherProfilesOffersSwitchProfile`;
    - `SingleProfileLoginHasNoSwitchProfile`.
  - **`RootViewModelTests`:**
    - `ShowProfilesOverShellKeepsShell`;
    - `RestoreShellAfterProfilesOverShell`.
  - **`LoginViewModelTests`:** `SwitchProfileRunsTheAction`.

- [ ] **Step 2: Run them and see them fail.**

- [ ] **Step 3: Implement.**
  - **The current profile:** `_profileId` replaces every `Profiles.Load().CurrentProfile` in `AppServices`. Add a helper
    `Profile? CurrentProfile(ProfileSnapshot s)` that looks the id up in the snapshot.
  - **`Start()`:** with two or more usable profiles, `Root.ShowProfiles(new(false, null))`. With one, set `_profileId`
    and keep today's flow. With none, show login.
  - **`SwitchProfileAsync(id)`:**
    - It's gated.
    - Call `EndSession()`, set `_profileId`, then `Profiles.SetLastProfileAsync` inside a try/catch that logs.
    - Then do the most recent signed-in account (`OpenAndRememberAsync`), else
      `Root.ShowLogin(new(null, profile.Accounts' last or null, SwitchProfile: ShowPickerAction))`.
  - **`SignedInAsync`:** capture the profile id when the login is created (in `CreateLogin`). Resolve with
    `ResolveSignIn(candidate, thatId)`, and set `_profileId` only if it's still that id.
  - **`ShowExpired` and the last sign-out:** pass `SwitchProfile` when the snapshot has another profile, and `Cancel` is
    null.
  - **Create, update and remove:** each is gated.
    - Pictures: `Replace` saves the new file first, then updates the store, then deletes the old file. `Remove` updates
      the store, then deletes the file.
    - Remove:
      - refuses the current profile;
      - revokes all its accounts' tokens with `Task.WhenAll(RevokeAsync…)`, using the existing `RevokeTimeout`;
      - deletes the tokens;
      - calls `RemoveProfileAsync`;
      - then deletes each account folder (`Profiles.AccountDirectory`, best effort) and the picture folder
        (`AvatarStore.DeleteProfile`).
  - **`AppProfiles`:** a snapshot list refreshed in `GatedAsync`'s finally (with `_accounts.Refresh()`), the same
    `IsBusy`, and `ShowPicker()` runs
    `Root.ShowProfilesOverShell(new(true, Root.RestoreShell))`.
  - **`CreateProfiles(ProfilesRequest)`** gives `new ProfilePickerViewModel(ProfileService, request)`.

- [ ] **Step 4: Run them and see them pass.** Then run all App tests: `dotnet test tests/Matinee.App.Tests`.
  `AccountsTests` must stay green unchanged.

- [ ] **Step 5: Commit** `feat(profiles): switch, add, edit and remove profiles without a restart`

### Task 6: The person icon, avatars, and the picker and editor views

**Files:**
- Modify: `src/Matinee.App/Theme/Branding.axaml` (`ProfileGlyph`), `src/Matinee.App/Theme/Icons.axaml` (`IconServer`,
  `IconPlus`, `IconEdit`), `src/Matinee.App/Navigation/ViewLocator.cs`
- Create in `src/Matinee.App/Features/Profiles/`: `AvatarView.axaml(.cs)`, `ProfileColorConverter.cs`,
  `ProfilePickerView.axaml(.cs)`, `ProfileEditorView.axaml(.cs)`, `StoragePictureFilePicker.cs`
- Modify: `src/Matinee.App/App.axaml.cs` (set `services.FilePicker` where `MediaControls` is set)
- Test: `tests/Matinee.App.Tests/ProfileViewsTests.cs`

**Interfaces:**
- Consumes: Task 4's view models.
- Produces:
  - `AvatarView` styled properties: `double Size` (24, 36 or 120), `string? ColorKey`, `Bitmap? Picture`. It's a circle
    filled with `ProfilePalette.Resolve(ColorKey).Hex`, showing `Picture` clipped to the circle, else `ProfileGlyph`.
  - `ProfileColorConverter.Instance`: a key to a `SolidColorBrush`.
  - `StoragePictureFilePicker(TopLevel)`: uses `StorageProvider.OpenFilePickerAsync` with one filter, "Pictures", for
    `*.png;*.jpg;*.jpeg;*.webp;*.bmp`.

- [ ] **Step 1: Draw `ProfileGlyph`.**
  - A `DrawingImage` on a 256 × 256 grid, `#ECEEF2` at 0.9 opacity.
  - Head: a circle centred at (128, 100), r 44.
  - Shoulders: a rounded bust from y 160 to past 256, about 176 wide, clipped to the 128-radius circle so it reads
    inside a round avatar.
  - Nothing thinner than 8 units.
  - Render it at 24, 36 and 120 px on three palette colours in a headless screenshot (`ProfileViewsTests` already
    captures frames the way the README screenshot lab does). Send the PNG to the owner with `SendUserFile` and **wait for
    their OK** before the next step.
- [ ] **Step 2: Write the failing view tests** (`[AvaloniaFact]`):
  - `AvatarShowsGlyphWithoutPicture`;
  - `AvatarShowsPictureWhenSet`;
  - `PickerShowsOneTilePerProfilePlusAdd`;
  - `PickerEnterOnFocusedTilePicks`;
  - `ArrowKeysMoveBetweenTiles`;
  - `EscOverShellGoesBack`;
  - `ManageButtonTextFollowsMode`;
  - `EditorShowsNameErrorInline`;
  - `EditorHidesRemoveForCurrentAndShowsNote`;
  - `ViewLocatorMapsPickerView`.
- [ ] **Step 3: Run them and see them fail.**
- [ ] **Step 4: Build the views.**
  - **Picker:** centred, heading "Who's watching?", a `WrapPanel` of tiles, each a 120 px `AvatarView` with the name
    under it. On hover or focus, a 3 px ring in the profile's colour. The Add tile is a dashed 120 px circle with
    `IconPlus`. In manage mode a pencil (`IconEdit`) sits over each tile. Under the tiles goes the
    "Manage profiles"/"Done" button. Back is the title bar's back, through `IBackNavigable`.
  - **Editor:** the layout from the spec. The swatches are a `ListBox` of 28 px circles, with the selected one ringed.
    "Remove profile" uses the existing danger button class, or the confirm dialog's danger style. The picker view hosts
    the editor in place when `Editor != null`.
- [ ] **Step 5: Run them and see them pass.**
- [ ] **Step 6: Commit** `feat(profiles): profile icon, avatars, picker and editor screens`

### Task 7: The rail: sections, the profile button, a clearer server button

**Files:**
- Create: `src/Matinee.App/Features/Shell/ProfileSwitcherViewModel.cs`
- Modify:
  - `src/Matinee.App/Features/Shell/AccountSwitcherViewModel.cs`, `ShellViewModel.cs`, `ShellContext.cs`, `ShellView.axaml`
  - `src/Matinee.App/AppServices.cs` (pass `ProfileService` into `ShellContext`)
- Test: `tests/Matinee.App.Tests/ProfileSwitcherTests.cs`, `AccountSwitcherTests.cs` (extend), `ShellViewModelTests.cs`
  or a view test for the layout

**Interfaces:**
- Consumes: `IProfiles` (Task 4), `AvatarView` (Task 6).
- Produces:
  - `ShellContext` gains `IProfiles? Profiles = null` as its last parameter.
  - `ShellViewModel.ProfileSwitcher` (`ProfileSwitcherViewModel?`).
  - `ProfileSwitcherViewModel(IProfiles)`:
    - `Rows` (`ProfileTileViewModel`s, the current one marked)
    - `Name`
    - `ColorKey`
    - `Picture`
    - `ToolTip`: "Profile: {name}"
    - `PickCommand`: nothing for the current profile
    - `ManageCommand`, which calls `ShowPicker()`
    - `Close()`
  - `AccountSwitcherViewModel` gains `ServerName` (the caption). Its `ToolTip` becomes
    "Server: {server}, signed in as {user}", and "Servers" while there's none.

- [ ] **Step 1: Write the failing tests:**
  - `ProfileSwitcherShowsCurrentNameColorAndTooltip`;
  - `PickOtherSwitches`;
  - `PickCurrentDoesNothing`;
  - `ManageShowsPicker`;
  - `FollowsProfileChanges`;
  - `WaitsWhileBusy`;
  - in `AccountSwitcherTests`: `ToolTipNamesServerAndUser` (the new format) and `ServerNameIsTheCaption`;
  - a headless `ShellView` test, `RailBottomSectionOrder`: in visual order from the bottom up, Settings, Refresh, a
    divider, the server button, the profile button, a divider. The page list is inside a `ScrollViewer`.
- [ ] **Step 2: Run them and see them fail.**
- [ ] **Step 3: Implement.**
  - **Rail `DockPanel`:** from the bottom up, Settings, Refresh, a divider, the server slot, the profile slot, a divider.
    Then a `ScrollViewer` (`VerticalScrollBarVisibility="Hidden"`) holding the page `ItemsControl` fills the rest. The
    system-title-bar back button stays at the top.
  - **Divider:** a `Border` 32 × 1 in `StrokeBrush`, margin `0,8`.
  - **Profile slot:** a button with a 36 px `AvatarView`, then an 11 px muted `TextBlock` (`TextTrimming=CharacterEllipsis`,
    `MaxWidth=64`). Its flyout has the heading "Who's watching?", rows of a 24 px avatar plus the name with a check on
    the current one, a separator, then "Manage profiles…".
  - **Server slot:** the badge becomes a 36 px rounded square (`CornerRadius="10"`), with a 16 px circular badge holding
    a 10 px `IconServer` at its bottom-right, and the caption. Its flyout gets the heading "Servers".
  - Neither slot uses the `selected` class.
- [ ] **Step 4: Run them and see them pass.** Then run all tests: `dotnet test Matinee.slnx`.
- [ ] **Step 5: Commit** `feat(shell): rail sections with profile and server switchers at the bottom`

### Task 8: Verify and hand over

- [ ] **Step 1:** Run `dotnet test Matinee.slnx`. Expected: every test passes, with nothing skipped beyond what is
  skipped today.
- [ ] **Step 2:** Run the app against a throwaway data folder (`$env:MATINEE_DATA_DIR`) and capture screenshots of: the
  picker with three profiles (one with a picture), the editor, the rail with both flyouts open, and login with "Switch
  profile". Send them to the owner.
- [ ] **Step 3:** List the owner's manual checks in chat (not in a file):
  - first run with an existing single-profile install (no picker, the profile gets `blue`);
  - adding a second profile and restarting (the picker shows);
  - switching mid-session from the rail;
  - picking a real photo;
  - removing a profile while offline.
