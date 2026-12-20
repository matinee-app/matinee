# Per-profile settings: design

Date: 2026-12-20. Second of the three profile PRs (the first, profiles and the "Who's watching?" picker, merged as #107;
the third removes a server account for good).

## Why
A household shares one Windows login. Since #107 each person has a profile, but every setting is still shared, so one
person's large yellow subtitles, volume 120 or "don't play the next episode" applies to everyone. Each profile should
keep its own taste. What describes the PC or the library stays shared.

## Goals
- Each profile keeps its own **personal settings**:
  - seek step;
  - play the next episode automatically;
  - seek-bar previews (on/off);
  - skip intro and credits automatically;
  - default audio and subtitle languages and subtitle mode;
  - subtitle size and subtitle style;
  - player volume (the volume the player remembers).
- **Application settings** stay shared by everyone on the PC:
  - hardware decoding;
  - the chapter names that mark intros and credits;
  - network cache size;
  - seek-bar preview storage;
  - automatic update checks.
- The Settings page shows at a glance which kind a setting is (see "The Settings page").
- Nothing changes for anyone on an existing install until someone changes a setting.

## Non-goals
- Per-profile window placement, grid choices or update checks. Grid choices and per-show track choices are already per
  server account, so they're already per person.
- Copying one profile's settings to another, or a "reset to shared" button.
- Removing a server account for good (PR 3).

## Anti-goals
- A change to an application setting must never look as if it only affects you, and a personal change must never reach
  another profile.
- Switching profile must never lose a setting someone just changed.

## Approaches
1. **A personal settings file in each profile's folder, behind the same settings store (picked).** `settings.json`
   keeps the application settings; `profiles\<profileId>\settings.json` holds that profile's personal settings. The
   store gives callers the same whole `AppSettings` as today and sends each member to the right file. The player and the
   page barely change.
2. Personal settings inline in `profiles.json`. Rejected: it mixes settings into the file every sign-in and switch
   rewrites, and the profile store's strict read-modify-write would gate the volume save behind session changes.
3. Split `AppSettings` into two records and change every caller. Rejected for now: far more churn for the same
   behaviour; the store can route members without it.

## Storage
- `settings.json` (data folder) keeps its format. From this PR on, only application members are written to it. The
  personal members already in it stay, untouched, as the **inherited values**: what every profile starts from.
- `profiles\<profileId>\settings.json` has the same sparse shape (same members, same clamping on read), with only
  personal members. A member is written only when it differs from the inherited value, so a profile pins only what its
  person changed.
- Reading a personal member: the profile's file, else the inherited value from `settings.json`, else the default.
  Reading an application member: `settings.json`, else the default.
- A profile added later starts from the same inherited values.
- With no profile in use (first start, the start-up picker before a pick), personal members read as the inherited values
  and personal changes are not saved. Nothing on screen can change them then: the Settings page and the player need a
  signed-in shell.
- Removing a profile deletes its folder, so its settings go with it (#107 already deletes the folder).
- The per-file writer rules stay as today: one writer at a time per file, a read-modify-write for each change, and a file
  that exists but can't be read drops the change rather than writing defaults over it.

## Behaviour
- The app's settings store knows the profile in use. `AppServices` sets it whenever the profile in use changes (start-up
  with one profile, a pick, a switch, the first sign-in that creates a profile).
- The player reads settings when a video starts, as today, so after a switch the next video uses the new person's
  settings. A switch ends the session, so no video is playing across it.
- The player's volume save goes to the profile the video was started in, even if it finishes after a switch.
- A Settings change already being saved when a switch starts finishes into the profile it was made in.

## The Settings page
The side list gets two headings. Each category keeps its own page.

```
PERSONAL SETTINGS
  Playback            seek step · play next automatically · seek-bar previews
                      "Skip intro and credits": skip automatically
  Audio & subtitles   languages · subtitle size and style (with the preview)
  Accounts            this profile's servers, sign out

APPLICATION SETTINGS
  Player              hardware decoding · intro & credits chapter names
  Network & storage   cache · seek-bar preview storage
  About               version · automatic update checks
```

- The headings read "Personal settings" and "Application settings", in the caption style. They aren't clickable.
- A personal page's subtitle names the profile, such as "Jill's settings". An application page's subtitle reads
  "Shared by everyone on this PC".
- Accounts moves from after Network & storage to the personal group. Its content is unchanged.
- **Player** is a new category. Hardware decoding moves there from Playback, and the intro and credits chapter names
  move there from Playback's "Skip intro and credits" section. Its caption about chapters having no server markers moves
  with them.
- Seek-bar previews stays in Playback. Seek-bar preview storage stays in Network & storage.
- The page reopens on the last category, as today. A remembered category that no longer exists opens Playback.

## Calls made while writing this up
- Writing an application setting must keep the personal members already in `settings.json` exactly as they are (today's
  writer rebuilds the whole file from `AppSettings`, which would drop or reset them).
- The player also reads settings after a video starts (the volume save, the seek-bar previews switch). Both stay with
  the profile the video was started in.
- A volume save that lands after its profile was removed is skipped; it never recreates the profile's folder.

## Left to the builder
- How the store learns the profile in use (a property, a method, or a profile-bound wrapper) and how the volume save
  pins its profile.
- The type name for the per-profile file and whether the sparse shape is shared with `settings.json`'s.
- The heading style in the side list, within the existing caption style.
