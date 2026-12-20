# Night mode (audio normalization) — design

**Why:** films mix whispered dialogue with loud action; at night, or at low volume, you keep riding the volume. Night
mode levels loud and quiet passages so dialogue stays audible and peaks stay down. It pairs with the 150 % boost:
level first, then raise the whole thing.

## Behaviour

- **Filter:** mpv `af`, two labelled filters: a fast `acompressor` (threshold -28 dB, 6:1, 2 ms attack, 200 ms
  release, makeup 2) that holds down short bangs, then `dynaudnorm=f=75:g=25:p=0.55:m=20` that lifts quiet stretches.
  `dynaudnorm` alone (the first try) mostly lifted quiet parts and left bangs as loud. Set as the whole `af` list; mpv
  keeps it across files in one player.
- **Toggle live:** the `N` key (plain `N`; Shift+N stays next episode) and a moon button in the bottom bar, between the
  speed menu and mute, highlighted (the `pinned` style) while on, tooltip "Night mode (N)". Each toggle shows a notice:
  "Night mode on" / "Night mode off". Key help lists "Night mode".
- **Remembered per profile**, like the volume: `AppSettings.NightMode` (default off), saved when toggled, applied when a
  player starts. Settings › Playback gets a "Night mode" switch with a caption ("Evens out loud and quiet passages.").
- **Info overlay:** an "Audio filter: Night mode" row while on; no row while off.

## Approaches

- `dynaudnorm` (picked): raises quiet passages and holds loud ones over a few seconds; the usual mpv night-mode recipe.
- `loudnorm` (EBU R128, one pass): targets an average loudness, barely evens swings within a film, resamples to 192 kHz.
- `acompressor` alone: tames peaks but doesn't lift whispers.

## Non-goals

No tunable strength, no per-item memory, no separate filter chain UI.

## Left to the builder

Exact wiring of the setting into the player (mirroring how `Volume` flows), the moon icon geometry (hand-drawn path,
like the other player icons), and checking the bundled libmpv has `dynaudnorm` (fail quietly if not: notice only).
