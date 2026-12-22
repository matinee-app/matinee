# Matinee

A calm, fast Windows player for your [Jellyfin](https://jellyfin.org) server. It always direct-plays through
[mpv](https://mpv.io) and never asks the server to transcode.

Matinee is for people whose server can't, or shouldn't, transcode (a small home server, say), and who want watching
to feel like a good native app: quick to open, light on resources, out of the way while you watch.

> **Status: early.** Signing in, browsing, playback, settings and updating work on Windows 10/11 x64. It's a hobby
> project by one person; expect rough edges, and please [report them](#reporting-a-problem).

## Screenshots

![Home: Next Up, Continue Watching and Recently added rows](docs/screenshots/home.png)

| | |
|---|---|
| ![A movie library's poster grid, with sort, filters and the A–Z jump bar](docs/screenshots/collection.png) | ![A show's page with its seasons](docs/screenshots/series.png) |
| ![The player, playing Sol Levante](docs/screenshots/player.png) | ![The player's controls, with a seek-bar preview](docs/screenshots/seek-preview.png) |
| ![Settings, with its categories beside the page](docs/screenshots/settings-1.png) | ![Subtitle style settings, with the preview beside them](docs/screenshots/settings-2.png) |

<sub>Video frame from *Sol Levante* © Netflix, CC BY 4.0. Posters and artwork belong to their owners and come from TMDB
through Jellyfin.</sub>

## Features

- **Sign in** with username and password, or with Quick Connect. Jellyfin's default port is tried if you leave it out.
- **Browse** your libraries from a sidebar: Home (Next Up, Continue Watching, Recently added), poster grids, series →
  season → episode pages, collections, and search. Sort and filter each library; each grid remembers its choice.
  - **Filter** a library or collection by genre (several at once), year or decade, and rating; the server does the
    filtering, so long lists still page quickly.
  - **A–Z jump bar** beside name-sorted grids.
  - **Play all / Shuffle** a show, a season or a collection (in its current sort and filters, shows expanded into
    their episodes). Autoplay, the next-episode button, Shift+N and the media "next" key move through the list.
- **Rich details pages** for movies and episodes: the tagline, audience and critic ratings, an "Ends at" time, genres
  and studios, and the cast and crew with photos. Click a person to see their other movies and shows in your library.
  A **Trailer** button plays a local trailer in the player, or opens the web trailer (YouTube) in your browser. Movies
  get a "More like this" row.
- **Watched and favorites** from any poster (right-click) or an item's page. A show's or season's watched button
  marks every episode in it, and "Mark watched up to here" on an episode marks it and everything before it.
- **Direct play through mpv**, with hardware decoding and mpv's own GPU renderer, so picture quality and HDR are as
  good as plain mpv.
  - **Choose the version** when an item has several (a 4K HDR remux and a 1080p copy, say), labelled by name,
    resolution, HDR, codec and size. Matinee never transcodes, so this is the fix when one copy won't play; the next
    episode plays the same kind of version.
  - Pause, seek, volume (boost up to 150 %; the slider sticks at 100 %, Shift drags freely, double-click resets to
    100 %, the wheel steps by 5), fullscreen; chapter and intro/credits marks on the progress bar.
  - Click the clock to see the **time left and when the video ends**, instead of the duration.
  - "Skip intro" / "Skip credits" from Jellyfin's media segments or chapter names, or **skipped automatically** (a
    setting: intros, or intros and credits) with an undo for a few seconds.
  - **Chapter** keys and buttons, number keys that jump to 0–90 %, and keys that cycle audio and subtitle tracks.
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
    decoding is on, dropped and delayed frames, audio channels, bitrate, cache and the version playing. Handy for
    telling whether your PC keeps up, and worth a screenshot in a bug report.
  - Windows doesn't sleep while a video plays.
  - **Windows media controls**: the media flyout and the lock screen show the title, the show and episode, and its
    picture, with play/pause, next episode and stop (Bluetooth headset buttons work through them too); the taskbar
    thumbnail has play/pause and next-episode buttons.
- **Settings**, in categories: light or dark theme, seek step, autoplay, hardware decoding, preview storage, default audio and subtitle
  languages, subtitle size and style (font, colours, outline, shadow, background box, position, with a preview that
  stays in view as you change them; styled ASS subtitles keep their own look unless you choose otherwise), keyboard
  shortcuts, network cache, automatic skipping, the chapter names that count as intros and credits.
- **Light on the server**: images are requested resized, cached, and downloaded a few at a time.
- **Fast**: an interactive Home in under a second on a fast PC, using about 70 MB of memory while browsing.

## Gamepad

Xbox-style controllers work on every screen and in the player: connect one and press a button. A on a text box opens a
keyboard on the screen, with its buttons shown below the keys.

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

Fullscreen is for the whole app: switched in a video or in the library, it stays until you switch it again, also the next
time Matinee starts. Esc goes back and never leaves it.

A single click on the video never pauses.

## Requirements

- Windows 10 or 11, x64
- A Jellyfin server, version 10.10 or newer

## Install

Download from the [releases page](https://github.com/mtfarkas/matinee/releases). Nothing else is needed: everything is
self-contained and includes mpv.

- **Setup (recommended):** run `Matinee-<version>-win-x64-setup.exe`. It shows the license, then asks whether to
  install for **only me** (into `%LOCALAPPDATA%\Programs\Matinee`, no admin rights) or **all users** (into
  `C:\Program Files\Matinee`, with one admin prompt). You can pick another empty folder. It adds a Start menu
  shortcut (and a desktop one if you tick it) and an entry in Settings → Apps, and offers to open Matinee, which always
  runs as a normal user. Untick **Check for updates automatically** there if you don't want Matinee to contact GitHub
  by itself.
- **Zip (portable):** unzip `Matinee-<version>-win-x64.zip` anywhere and run `Matinee.exe`. Nothing is installed or
  registered, and this copy doesn't update itself: download the new zip when you want it.

**"Windows protected your PC":** Matinee isn't code-signed yet (signing certificates cost money every year, and this
is a hobby project), so Windows SmartScreen warns the first time you run the setup exe or `Matinee.exe`. Click **More
info**, then **Run anyway**. Every release lists its files' SHA-256 in `SHA256SUMS.txt`, and both that file and
`release.json` are signed with the project's key (`.sig` beside each). Matinee checks `release.json`'s signature and the
setup exe's SHA-256 in it before it runs anything.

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

## Uninstall

From Settings → Apps (if you used the setup exe), with Matinee closed (the uninstaller asks you to close it). An only-me
uninstall asks whether to remove your settings and sign-in too. A zip copy is just its folder: delete it, and `%LOCALAPPDATA%\Matinee` if you want your settings gone.

## Privacy

Matinee talks only to the server you sign in to, and to GitHub to check for updates (unless you turn the automatic
check off in setup or Settings → About; "Check for updates" still works). Nothing else is sent anywhere.
The access token is sent only in the `Authorization` header, never in a URL, never written to logs, and stored
encrypted for your Windows account (DPAPI). Settings, the image cache and previews live in `%LOCALAPPDATA%\Matinee`.

## Reporting a problem

[Open an issue](https://github.com/mtfarkas/matinee/issues/new/choose). The bug form asks for your Matinee, Windows and
Jellyfin versions and what happened.

Errors are written to `%LOCALAPPDATA%\Matinee\logs\matinee.log` (with one previous file beside it, about 2 MB in all).
Attaching it helps, but **look it over first**: tokens are removed, but it can still show your server's address, item
ids and Windows paths containing your user name.

Security problems: see [SECURITY.md](SECURITY.md) rather than opening a public issue.

## Known limits

- Windows only. Linux may come if there's demand; macOS isn't planned.
- Jellyfin only (the code keeps the server behind an interface, but no other server is supported).
- No transcoding, by design: a file your PC can't decode won't play.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for building, testing and how changes are made. In short: open an issue and
agree the change before sending a pull request.

## License

Copyright (c) 2026 Mate Farkas. Matinee is free software, released under the
[GNU General Public License, version 3 or later](LICENSE).

The packages include libmpv (shinchiro's Windows build of mpv), also GPL-3.0-or-later; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for it, the other components, and where their source is.
