<div align="center">

<img src="branding/matinee.svg" width="112" alt="">

# Matinee

**A calm, fast player for your own media server.**<br>
For [Jellyfin](https://jellyfin.org), on Windows 10 and 11.

[![Latest release](https://img.shields.io/github/v/release/matinee-app/matinee?label=release)](https://github.com/matinee-app/matinee/releases/latest)
[![CI](https://github.com/matinee-app/matinee/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/matinee-app/matinee/actions/workflows/ci.yml)
[![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-blue)](LICENSE)

**[Download](https://github.com/matinee-app/matinee/releases/latest)** · [Guide](docs/guide.md) ·
[Changelog](CHANGELOG.md) · [Report a problem](#reporting-a-problem)

</div>

Matinee always direct-plays through [mpv](https://mpv.io) and never asks the server to transcode. It's for people whose
server can't, or shouldn't, transcode (a small home server, say), and who want watching to feel like a good native app:
at home on Windows, and out of the way while you watch.

![Home: Next Up, Continue Watching and Recently added rows](docs/screenshots/home.png)

| | |
|---|---|
| ![A movie library's poster grid, with sort, filters and the A–Z jump bar](docs/screenshots/collection.png) | ![A show's page with its seasons](docs/screenshots/series.png) |
| ![The player, playing Sol Levante](docs/screenshots/player.png) | ![The player's controls, with a seek-bar preview](docs/screenshots/seek-preview.png) |
| ![Settings, with its categories beside the page](docs/screenshots/settings-1.png) | ![Subtitle style settings, with the preview beside them](docs/screenshots/settings-2.png) |

<sub>Video frame from *Sol Levante* © Netflix, CC BY 4.0. Posters and artwork belong to their owners and come from TMDB
through Jellyfin.</sub>

## Features

- **Plays the original file**, with hardware decoding and mpv's own GPU renderer, so picture quality and HDR are as good
  as plain mpv. When an item has several versions, choose which one to play.
- **Light and fast**: quick to open, smooth to browse, and easy on memory.
- **Remembers how you watch**: audio and subtitle tracks for each show, resume points and watched marks shared with
  Jellyfin, and the next episode by itself.
- **Skips intros and credits**, with a button or automatically, from the server's markers or chapter names.
- **Seek-bar previews**, even when the server has none.
- **Subtitles your way**: font, size, colours, position and delay, with a live preview in Settings.
- **Night mode, playback speed and volume boost** for late evenings, long talks and quiet films.
- **Reconnects by itself** when the connection drops, and carries on where it stopped.
- **Find something to watch**: search, filters by genre, year and rating, an A–Z bar, playlists, cast pages, "More like
  this", and a random pick.
- **Profiles** for everyone who shares the PC, each with their own servers, settings and Home page.
- **Works from the desk or the sofa**: mouse, keyboard with shortcuts you can change, or an Xbox-style gamepad with an
  on-screen keyboard, in a window or fullscreen, light or dark.

The [guide](docs/guide.md) has the full list, with every [shortcut](docs/guide.md#shortcuts) and
[gamepad button](docs/guide.md#gamepad). In a video, press **?** to see the keys.

## Requirements

- Windows 10 or 11, x64
- A Jellyfin server, version 10.10 or newer

## Install

Download from the [releases page](https://github.com/matinee-app/matinee/releases). Nothing else is needed: everything
is self-contained and includes mpv.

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

A setup install keeps itself up to date and never interrupts a video; the zip copy tells you when there's a new version.
See [Updates](docs/guide.md#updates).

## Uninstall

From Settings → Apps (if you used the setup exe), with Matinee closed (the uninstaller asks you to close it). An only-me
uninstall asks whether to remove your settings and sign-in too. A zip copy is just its folder: delete it, and
`%LOCALAPPDATA%\Matinee` if you want your settings gone.

## Privacy

Matinee talks only to the server you sign in to, and to GitHub to check for updates (unless you turn the automatic
check off in setup or Settings → About; "Check for updates" still works). Nothing else is sent anywhere.
The access token is sent only in the `Authorization` header, never in a URL, never written to logs, and stored
encrypted for your Windows account (DPAPI). Settings, the image cache and previews live in `%LOCALAPPDATA%\Matinee`.

## Reporting a problem

[Open an issue](https://github.com/matinee-app/matinee/issues/new/choose). The bug form asks for your Matinee, Windows and
Jellyfin versions and what happened.

Errors are written to `%LOCALAPPDATA%\Matinee\logs\matinee.log` (with one previous file beside it, about 2 MB in all).
Attaching it helps, but **look it over first**: tokens are removed, but it can still show your server's address, item
ids and Windows paths containing your user name.

Security problems: see [SECURITY.md](SECURITY.md) rather than opening a public issue.

## Known limits

- Jellyfin on Windows for now; Emby, Plex and Linux are planned. macOS isn't.
- No transcoding, by design: a file your PC can't decode won't play.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for building, testing and how changes are made. In short: open an issue and
agree the change before sending a pull request.

## License

Copyright (c) 2026 Mate Farkas. Matinee is free software, released under the
[GNU General Public License, version 3 or later](LICENSE).

The packages include libmpv (shinchiro's Windows build of mpv), also GPL-3.0-or-later; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for it, the other components, and where their source is.
