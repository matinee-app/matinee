# Version preference

## Why
Matinee plays files directly (no transcoding), so the version that plays decides whether a weak PC gets a 4K
HEVC/HDR file it can't decode. Card Play always takes the server's first version, which is often the 4K remux.
Multi-version items are rare, so when they do turn up the right one should play with no extra step.

## Goals
- Two personal (per-profile) settings on the Playback page: **Highest resolution**: Any / 4K / 1080p / 720p, and
  **Prefer SDR over HDR** (on/off). The defaults are Any and off, so nothing changes until someone sets them.
- Card Play, Play queue and the details page's default version all follow the setting.
- It is a preference, not a filter. When nothing fits, the nearest version still plays: the smallest one over the cap,
  or HDR when there's no SDR. No prompt, no refusal.

## Non-goals
- No codec preference (HEVC vs H.264).
- No per-show memory of the chosen version (regrade item 10, a follow-up).
- The details picker's list order and contents stay as the server sends them. Only the default selection changes.

## Rules
- Versions are ranked as follows. First come those at or under the cap; above the cap, the smaller the better. Then,
  with Prefer SDR on, SDR comes before HDR. Then, when a cap is set, the tallest one. Ties keep the server's order,
  so with the defaults the server's first still plays.
- The resolution bucket is by width, the same as the version label: ≥3200 is 4K, ≥1800 is 1080p, ≥1200 is 720p,
  otherwise by height. A frame taller than its width bucket counts by its height. So a 1920×800 scope file counts as
  1080p, while a 2560×1440 file counts as 1440p and is over a 1080p cap.
- When a version's size is unknown, it counts as fitting the cap. When its range is unknown, empty or "Unknown", it
  counts as SDR (as the label reads it). Anything else (HDR10, HDR10Plus, DOVI…, HLG) is HDR.
- **Next episode:** the carry-over from the episode just watched still wins (with Prefer SDR breaking a tie between
  versions of the same height) (`MediaVersions.Closest`: same name, then
  same height and range, then the tallest that isn't taller). The preference replaces only the "server's first"
  fallbacks, used when there's no hint or nothing to match on.
- The details page keeps a version you picked by hand across a reload while the server still lists it (unchanged).
  Otherwise it selects the preferred one.

## Approaches
- **The rule in Core (picked).** `VersionPreference` in settings, and `MediaVersions.Preferred(sources, preference)`
  does the ranking. `Closest` takes the preference and uses it for its fallbacks. `PlaybackPlanner` reads the
  preference fresh on each play, as it does for the track defaults. The details page calls `Preferred` for its
  default. The rule lives in one place and is unit-tested in Core.
- Reordering the versions as they come from the server: less code, but the picker would show a different order from
  the server, and a profile setting would leak into the server layer. Rejected.
- Hiding versions that don't fit: breaks "still plays when nothing fits" and hides versions from the picker. Rejected.

## Left to the builder
- How the setting is stored (`AppSettings`, `SettingsStore` file members, `SettingsMembers` profile overrides),
  following the existing personal settings such as `AutoSkip`.
- Wording of the caption under the two rows.
