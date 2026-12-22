# Light theme

## Intent

Matinee has only a dark theme. For 1.0 it gets a light one, chosen per profile in Settings and following the operating
system until the profile picks one. Adding another built-in theme later should be a small job.

## Goals

- A light palette that looks like the same app: cool grey, the same amber.
- A personal setting, **Theme**: *Same as system* (the default), *Light*, *Dark*. It applies at once.
- Every colour has one home and a name that says what it is for.
- Nothing specific to Windows.

**Non-goals:** more than two themes now, user-made themes, a colour picker, a theme button on the rail, a light player.

**It has failed if** the dark theme looks different from today, the wrong theme flashes at startup, or any text is hard to
read on light.

## Approaches

| Approach | Trade-off |
|---|---|
| **Avalonia theme variants (chosen)** | One resource file with a set of colours per theme. Follows the OS, switches live, and a new theme can inherit from light or dark. Colours still written into views must move to tokens first. |
| Swap the whole colour file at runtime | Our own code for switching and following the OS, and Fluent's stock controls would still need the variant set. |
| Work the light colours out from the dark ones | Little to maintain, but poor control: the amber needs different handling as a fill and as text. |

For the default, *Same as system* was chosen over copying the OS value once at first launch, which would go stale when
the OS setting changes.

## Behaviour

- **Settings:** a new page, **Appearance**, first under Personal settings, with a Theme dropdown and the caption "The
  player stays dark." Settings still opens on Playback the first time.
- **Settings subtitle:** "Changes apply from the next video." is untrue for the theme. It moves to the pages it fits.
- **Same as system** follows the OS live, while Matinee runs.
- **Switching profile** applies that profile's theme before its shell shows.
- **No profile in use** (the startup "Who's watching?", the first sign-in): follows the OS. The picker opened from
  a running profile keeps that profile's theme.
- **Startup with one profile:** its theme is set before the first frame, from the local settings file already read then.
- **Player:** always dark, with its menus and panels, in every theme.
- **Existing profiles** have no saved theme, so they start on *Same as system*. On a PC set to light, Matinee turns light
  after the update. The PR says so.

## Colours

Contrast on the light theme is at least 4.5:1 for text on every background it is used on, and 3:1 for selection bars.

| Token | Dark (as today) | Light | For |
|---|---|---|---|
| Bg | `#0F1115` | `#F3F4F7` | page |
| Rail | `#0B0C0F` | `#E9EBF0` | side rail |
| Surface | `#171A20` | `#FFFFFF` | cards, buttons |
| SurfaceHover | `#1F232B` | `#E6E9EF` | hover, controls on a card |
| Stroke | `#262A33` | `#D3D7DF` | dividers |
| Text | `#ECEEF2` | `#15181E` | text |
| TextMuted | `#9AA0AB` | `#575E6B` | secondary text, icons |
| Accent | `#F0B44C` | `#F0B44C` | fills: buttons, badges, switches, progress |
| AccentHover | `#F4C46E` | `#F4C46E` | those fills under the pointer |
| OnAccent | `#111318` | `#111318` | text and icons on Accent |
| AccentInk (new) | `#F0B44C` | `#8A5600` | links, accent text and icons |
| AccentInkHover (new) | `#F4C46E` | `#6B4200` | links under the pointer |
| AccentLine (new) | `#F0B44C` | `#BC7600` | the bar beside the open rail or settings entry |
| Danger (new) | `#E5806F` | `#B23A26` | errors, "Remove profile" |
| DangerHover (new) | `#F09A8B` | `#8C2B1B` | the same under the pointer |
| ProgressTrack | `#3A3F49` | `#3A3F49` | the track, which sits on artwork |

- Every theme defines all of them, the amber too, so a later theme can have another accent.
- The fade from a backdrop into the page ends in Bg, and starts in Bg fully transparent.
- Fluent's own accent keys and the switch colours point at these tokens. The light dictionary is keyed `Default`, as
  Fluent's is: under `Light`, Fluent's brushes don't find our accent and stay blue. Dark therefore sets every Fluent key
  that light changes.
- These stay fixed in every theme: the player's scrims, dialog backdrops, brand artwork, profile colours, the subtitle
  preview and its colour choices.
- The outline round the subtitle colour swatches is white today and disappears on light: it gets a token, SwatchOutline
  (dark `#66FFFFFF`, light `#66000000`).

## Saving

- The theme is a personal setting, in every list the project's rules name for one. A profile that never chose has nothing
  in its file.
- It is saved by name (`"Light"`), as the other choices are.
- An unknown name (from a newer version, or a hand edit) reads as *Same as system*. Today an unknown name in a choice
  makes the whole file unreadable, so the theme needs a reader of its own that costs the profile nothing else, as the
  shortcuts have. Saving another setting after that may drop the unknown name.

## Adding a theme later

1. Add its colours, inheriting from light or dark.
2. Add its name to the list the dropdown reads.
3. Look at every screen in it, and check its contrast.

No view changes. A note at the top of the colour file says this.

## To prove

- A profile's theme survives a restart, and two profiles keep their own.
- An unknown theme name leaves the rest of the settings as they were.
- Changing the setting, and switching profile, change the app's theme; with no profile in use it follows the OS.
- The player stays dark while the app is light.
- Every theme's text and background pairs meet the contrast above.

By eye, in both themes, before the PR: the screens not in the mockups (picker, profile editor, sign-in, menus, dialogs,
checkbox lists, shortcuts, library grid, update banner), the window's title bar, and the player opened from a light app.

## Left to the builder

- How the theme reaches Avalonia from the profile in use, as long as tests can run side by side without sharing it.
- The names of types and members, and the exact wording where the moved subtitle goes.
- Small shade changes on the screens not yet seen in light, kept within the contrast limits and reported.
