# Using Matinee

Everything Matinee does, and every key and button. For what it is and how to install it, see the [README](../README.md).

- [Features](#features)
- [Shortcuts](#shortcuts)
- [Gamepad](#gamepad)
- [Updates](#updates)

## Features

- **Sign in** with username and password, or with Quick Connect. Jellyfin's default port is tried if you leave it out.
- **Browse** your libraries from a sidebar: Home (Next Up, Continue Watching, Recently added), poster grids, series →
  season → episode pages, collections, and search. Sort and filter each library; each grid remembers its choice.
  - **Filter** a library or collection by genre (several at once), year or decade, and rating; the server does the
    filtering, so long lists still page quickly.
  - **A–Z jump bar** beside name-sorted grids.
  - **Play all / Shuffle** a show, a season or a collection (in its current sort and filters, shows expanded into
    their episodes). Autoplay, the next-episode button, Shift+N and the media "next" key move through the list.
  - **Random pick** opens one title from the grid as it's filtered now.
- **Search** movies, shows, episodes and people, with your recent searches kept.
- **Playlists**: browse, play, create, rename and delete them, add titles, and drag them into order.
- **Your own Home and side rail**: reorder or hide Home's rows, add a row of favorites for each library, and put the
  libraries in the side rail in your own order.
- **Profiles**: several people can share one Windows account, each with their own servers, settings, shortcuts and Home.
  With two or more, Matinee asks "Who's watching?" when it starts. A profile isn't a lock: there are no PINs.
- **Several servers**: a profile can sign in to more than one, and switch between them.
- **Rich details pages** for movies, shows and episodes: the tagline, audience and critic ratings, an "Ends at" time,
  genres and studios, and the cast and crew with photos. Click a person to see their other movies and shows in your
  library. A **Trailer** button plays a local trailer in the player, or opens the web trailer (YouTube) in your browser.
  Movies and shows get a "More like this" row.
- **Watched and favorites** from any poster (right-click) or an item's page. A show's or season's watched button
  marks every episode in it, and "Mark watched up to here" on an episode marks it and everything before it.
- **Direct play through mpv**, with hardware decoding and mpv's own GPU renderer, so picture quality and HDR are as
  good as plain mpv.
  - **Choose the version** when an item has several (a 4K HDR remux and a 1080p copy, say), labelled by name,
    resolution, HDR, codec and size. Matinee never transcodes, so this is the fix when one copy won't play; the next
    episode plays the same kind of version.
  - **Speed** from 0.5× to 2×, and **night mode**, which evens out loud and quiet passages, surround sound on two speakers
    included (in the audio and subtitle menu).
  - **Surround sound on two speakers** is mixed down to stereo. If voices are missing or too quiet (some sound drivers and
    virtual cables take surround sound and mix it badly), set **Speakers** to Stereo in the audio and subtitle menu or in
    Settings → Player: Matinee then always does the mixing. The choice is for everyone on the PC.
  - **Picture**: change the aspect ratio, fill the screen, deinterlace, or save the frame as a picture (into
    `Pictures\Matinee`).
  - Pause, seek, volume (boost up to 150 %; the slider sticks at 100 %, Shift drags freely, double-click resets to
    100 %, the wheel steps by 5), fullscreen; chapter and intro/credits marks on the progress bar.
  - Click the clock to see the **time left and when the video ends**, instead of the duration.
  - "Skip intro" / "Skip credits" from Jellyfin's media segments or chapter names, or **skipped automatically** (a
    setting: intros, or intros and credits) with an undo for a few seconds.
  - **Chapters** by name and start time in a menu that jumps to any of them, their names in the progress bar's preview,
    and keys and buttons for the previous and next one.
  - Number keys that jump to 0–90 %, and keys that cycle audio and subtitle tracks.
  - Press **?** (or the keyboard button) for the list of keys over the video.
  - Audio and subtitle switching while playing, **remembered per show** (by language and track title, not track
    number) and picked again on the next episode.
  - Next-episode autoplay after a short countdown, and a season/episode menu.
  - **Reconnects by itself** when the connection drops, and carries on where it stopped with the same tracks. If the
    server stays away, it offers "Try again". Esc closes the player at any point.
  - Progress, pause and stop are reported to the server, so resume points and watched marks match the web app.
  - **Seek-bar previews**: from the server's trickplay images when it has them, otherwise made by Matinee itself from
    the file's keyframes (no transcoding work for the server). They're kept on disk, so a rewatch has them at once.
    Turn them off in Settings on a metered connection.
  - Subtitle and audio delay for an out-of-sync file, and the subtitle size, in the audio and subtitles menu while
    the video plays (the delays have keys too).
  - **Playback info** (I, or the info button): container, codecs, resolution, HDR, frame rate, whether hardware
    decoding is on, dropped and delayed frames, audio channels and what
    is sent to the speakers, bitrate, cache and the version playing. Handy for
    telling whether your PC keeps up, and worth a screenshot in a bug report.
  - Windows doesn't sleep while a video plays.
  - **Windows media controls**: the media flyout and the lock screen show the title, the show and episode, and its
    picture, with play/pause, next episode and stop (Bluetooth headset buttons work through them too); the taskbar
    thumbnail has play/pause and next-episode buttons.
- **Settings**, in categories: light or dark theme (following Windows until you choose), seek step, autoplay, hardware
  decoding, speakers, preview storage, default audio and subtitle languages, subtitle size and style (font, colours, outline,
  shadow, background box, position, with a preview that stays in view as you change them; styled ASS subtitles keep
  their own look unless you choose otherwise), keyboard shortcuts, network cache, automatic skipping, the chapter names
  that count as intros and credits.
- **Light on the server**: images are requested resized, cached, and downloaded a few at a time.
- **Light and fast**: quick to open, smooth to browse, and easy on memory.

## Shortcuts

These are the defaults on a US keyboard; change them in **Settings → Shortcuts**, where each profile has its own. They
follow the key's place, so other layouts show other names. Esc, Enter and the media keys can't be
changed.

In the player:

| Key | Action |
|---|---|
| Space, K, media play/pause | Pause / resume |
| Shift+N, media next track | Next episode |
| Enter | Skip the intro or credits, play what's up next, or try again after a lost connection |
| Media previous track | Back to the start of this video |
| Media stop | Stop playback |
| Left / Right | Seek back / forward by the step |
| Page Up / Page Down | Previous / next chapter |
| 0–9 (main row or numpad) | Jump to 0 %, 10 %, … 90 % |
| [ / ] | Slower / faster |
| Backspace | Normal speed |
| Up / Down, mouse wheel | Volume up (also unmutes) / down, in steps of 5 |
| M | Mute |
| N | Night mode |
| S | Next subtitle track (Off included), remembered for the show |
| A | Next audio track, remembered for the show |
| Z / X | Subtitles 100 ms earlier / later (for this video) |
| Ctrl+Z / Ctrl+X | Audio 100 ms earlier / later (for this video) |
| C | Next aspect ratio |
| W | Fill screen |
| D | Deinterlace |
| P | Save the frame as a picture |
| F, F11, double-click | Fullscreen |
| I | Show / hide playback info |
| ? | Show the keys over the video |
| Alt+Left | Close the player |
| Esc | Close a menu, the key list or the playback info, then stop playback (at once while the connection is lost) |

Everywhere else:

| Key | Action |
|---|---|
| Ctrl+F | Search |
| Ctrl+L | Go to the search box (on the Search page) |
| F5 | Refresh |
| Alt+Left, Esc | Back |
| F11 | Fullscreen |

Fullscreen is for the whole app: switched in a video or in the library, it stays until you switch it again, also the
next time Matinee starts. Esc goes back and never leaves it.

A single click on the video never pauses.

## Gamepad

Gamepads work on every screen and in the player: connect one and press a button. A on a text box opens a keyboard on the
screen, with its buttons shown below the keys.

The table has the Xbox names. On a PlayStation or Switch controller, the buttons in the same places do the same, and Matinee
shows them as they are printed on yours: see **Settings → Shortcuts**.

| Button | Browsing | In a video |
|---|---|---|
| D-pad, left stick | Move | Left and right seek; up and down go to the buttons above and below |
| A | Select | Play or pause; skip, or play what's next, when that's offered |
| B | Back | Back |
| X | Held with up or down: move a row in a list you can sort. On a recent search: remove it | |
| Y | Search | Fullscreen |
| LB / RB | Previous / next part of the page | The same |
| LT / RT | Page up / down | Previous / next chapter |
| Menu (≡) | The menu of a title | |
| Right stick | | Volume |

To make Matinee fullscreen or to close it, open the profile menu at the side. If every press counts twice, Steam is
sending the controller as a keyboard too: turn off **Settings → Shortcuts → Use a gamepad**, or Steam's desktop layout
for it.

## Updates

A setup install checks GitHub for a newer release shortly after it starts and then every 24 hours (Settings → About has
"Check for updates", and a switch that turns the automatic check off; the setup's checkbox picks its starting
value), and downloads the new setup in the background (not on a metered connection, where the banner
offers a Download button instead). When it's ready the banner says "Matinee x is ready":

- **Restart to update** closes Matinee, installs the update and opens it again. An all-users install asks for admin
  rights here.
- **Later** hides the banner. For an only-me install, the update then installs by itself the next time you close
  Matinee, with no window.

A video that's playing is never cut off. Updates keep your settings and sign-in; files that a new version no longer
ships are removed, and nothing else in the folder is touched.

The zip copy doesn't update itself, but it checks too: its banner says "Matinee x is available", and **Download** opens
the release page so you can get the new zip.

## Reporting a problem

**Settings → About → Help** has what you need:

- **Report a problem** opens the bug form on GitHub with your Matinee, Windows and Jellyfin versions filled in.
- **Suggest a feature** opens the form for ideas.
- **Save report…** saves a text file to attach: the versions, your graphics card, the last crash and the error log. Look
  it over before you share it.

If Matinee crashed, it says so once at the next start, with a button that takes you there.
