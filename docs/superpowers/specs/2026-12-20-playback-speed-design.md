# Playback speed

## Why
Slow-paced shows and talks are nicer at 1.25–2×; a hard scene or fast dialogue is easier at 0.5–0.75×. Matinee's
player has no speed control today. It came third in value for effort in the improvement-ideas regrade.

## Goals
- Speeds 0.5× to 2× in steps of 0.25: 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2.
- Keys: `[` slower, `]` faster, Backspace back to 1×. Each shows a notice over the video ("Speed 1.5×").
- A speed button in the bottom bar, just before mute, showing the current speed ("1.5×"); clicking it opens the list
  of steps with the current one checked.
- The playback info overlay gets a "Speed" row.
- The speed stays for every video played in a row and is back at 1× when the player is closed and opened again.

## Non-goals
- Not saved in settings, not per profile.
- No speeds outside 0.5–2×, no free-form value.
- Audio pitch correction is not touched: mpv's default (`audio-pitch-correction=yes`) stays on, so voices don't
  change pitch.
- No change to Windows' media controls (SMTC playback rate).
- The time display stays media time (12:04 / 45:10), not scaled to real time.

## Approaches
- **mpv holds the speed (picked).** `IPlayer.SetSpeed`, and `PlayerState.Speed` observed from mpv's `speed` the way
  volume is. The app keeps one mpv player for as long as the player is open and loads each episode into it; mpv keeps
  `speed` across `loadfile` (Matinee sets no `reset-on-next-file`), so "until the player closes" comes for free and
  the UI can never disagree with what plays.
- The view model holds it and re-applies after every load. Doesn't depend on mpv keeping it, but two copies of one
  value and another step at a busy moment (track restore, resume seek). Rejected.

## Design
- `Matinee.Core`: `PlaybackSpeed` — `Steps`, `Normal = 1`, `Min`/`Max`, `Step(current, direction)` (the next step up
  or down, clamped; an off-grid value snaps to the nearest step in that direction), `Label(speed)` → "1×", "1.5×",
  "0.75×" (invariant culture, real ×).
- `IPlayer.SetSpeed(double)`, clamped to 0.5–2. `PlayerState.Speed`, default 1. `MpvPlayer` sets `speed` and observes
  it; `FakePlayer` matches.
- `PlayerKeys`: `PlayerCommand.SpeedDown`, `SpeedUp`, `SpeedReset` on `OemOpenBrackets`, `OemCloseBrackets`, `Back`.
  `Map` also matches the typed symbol `[` / `]` (as it does for `?`), so layouts where they need AltGr (reported as
  Ctrl+Alt) work. Key help: "Slower", "Faster", "Normal speed"; `KeyName` gives "[", "]", "Backspace".
- `PlayerViewModel`: `Speed` / `SpeedLabel` from the player state; commands for the keys and for picking a step from
  the menu; a notice on every change ("Speed 1.5×", "Speed 1×", also at the ends: "Speed 2×").
- Overlay: a text button before mute with a flyout list of the steps (current checked), tooltip
  "Playback speed ([ / ])".
- `PlaybackInfo`: a "Speed" row with the label.
- Unchanged, checked: Jellyfin progress reports (position every 10 real seconds; resume points stay right), auto-skip
  (position based), the up-next countdown (10 real seconds regardless of speed).
- Tests: `PlaybackSpeed.Step`/`Label`; key map and symbol fallback; view-model commands set the player's speed and show
  the notice; speed survives an episode change in the session; info row.

## Left to the builder
- The flyout's exact look (reuse the tracks list style if it fits).
