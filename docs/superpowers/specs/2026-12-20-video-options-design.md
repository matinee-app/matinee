# Video options (aspect, fill, deinterlace, save frame) — design

**Why:** fix the odd file without leaving the player: a wrong aspect flag, a 4:3 or scope film on a screen of another
shape (an ultrawide most of all), combing on an old DVD rip; and keep a still of a scene.

## Behaviour

- **Menu:** a "Video" button in the top bar, next to audio and subtitles, opens a flyout with an Aspect list (Auto,
  16:9, 4:3, 1.85:1, 2.35:1, 2.39:1), a "Fill screen" switch, a "Deinterlace" switch and a "Save frame" button.
- **Keys:** C cycles the aspect, W toggles Fill screen, D toggles Deinterlace, P saves the frame. All in the key help.
- **Notices:** "Aspect 2.35:1" / "Aspect auto", "Fill screen on/off", "Deinterlace on/off", "Frame saved: <file>"
  (or "Couldn't save the frame").
- **mpv:** `video-aspect-override` (`-1` for auto), `panscan` (1 / 0), `deinterlace` (yes / no),
  `screenshot-to-file <path> video` (the decoded frame, no subtitles or controls), run off the UI thread.
- **Remembered:** Fill screen per profile, like night mode: `AppSettings.FillScreen`, applied when a player starts,
  saved when it closes, and a Settings › Playback switch ("Fill screen", "Crops the picture to fill the screen when
  their shapes differ."). Aspect and deinterlace aren't saved: they last for the videos played in a row (mpv keeps them
  across files) and reset in a new player.
- **Info overlay:** rows only when not the default: "Aspect: 2.35:1 (override)", "Fill screen: On",
  "Deinterlace: On".
- **Save frame:** PNG in `Pictures\Matinee` (created if missing), named `<title> <hh-mm-ss>.png` from the player's title
  and position, characters Windows won't take removed, ` (2)`, ` (3)`… on a clash.

## Approaches

- One "Video" flyout in the top bar plus keys (picked): room for four options; the bottom bar is full.
- Four bottom-bar buttons like night mode: crowds the bar, and aspect needs a list anyway.
- Keys only: undiscoverable.

## Non-goals

No zoom steps (`video-zoom`) for bars burned into the picture, no folder picker, no JPEG option.

## Left to the builder

The icon (hand-drawn path), the exact clash numbering, which thread the screenshot runs on.
