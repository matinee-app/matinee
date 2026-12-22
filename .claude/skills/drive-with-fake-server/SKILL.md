---
name: drive-with-fake-server
description: Use when a change has to be checked in the running Matinee by an agent itself, not the owner - clicking and typing through pages past sign-in, the player, menus, focus, fullscreen, skip and up next, a lost connection - or when screenshots of the real app are needed without a Jellyfin server and without disturbing whoever uses the computer.
---

# Drive Matinee against a made-up server

`server.py` is a small Jellyfin with made-up titles. `drive.py` runs this checkout's build on a Windows desktop of its own,
which nobody sees: the owner's screen, focus, mouse and keyboard aren't touched, so there is no need to ask or to wait until
they are away. Don't drive the app any other way (computer use, SendInput, bringing it to the front).

To give the owner a build to try themselves, use `run-dev-build` instead.

## Start

Needs Python and ffmpeg on the PATH, and `lib/mpv` in the checkout for the player (CONTRIBUTING.md). WORK is a folder in your
scratchpad. From the checkout's root:

```bash
K=.claude/skills/drive-with-fake-server/scripts; WORK=<scratchpad>/matinee
mkdir -p $WORK; (python $K/server.py $WORK > $WORK/server.log 2>&1 &)
until grep -qE 'READY|Error' $WORK/server.log; do sleep 1; done; tail -1 $WORK/server.log   # the first time it makes two videos
dotnet build src/Matinee.App -c Debug --nologo -v q
python $K/drive.py $WORK start size:1280,760 shot:$WORK/home.png
```

- The app starts on Home, signed in. `python $K/drive.py` alone lists every step.
- Build with the configuration the owner isn't running (theirs is locked), and `start:Release` for Release. `stop` before you
  build again.
- A second session needs a port of its own: `server.py WORK --port 18097`.

## Drive

Put many steps in one call, with a picture where something should show, then read the pictures:

```bash
python $K/drive.py $WORK key:down key:enter wait:1.5 key:enter wait:3 key:space key:tab shot:$WORK/player.png
```

That opens the page of Next Up's episode from Home, plays it, pauses it and enters the controls. `click:x,y` takes pixels of
the last picture, at its full size.

- `pad:a`, `pad:x+down` and `padhold:left,2` press a made-up controller, through SDL as a real one. Debug builds only. The
  controllers connected to the PC aren't read meanwhile. It counts as an unknown brand; with `MATINEE_MADE_UP_PAD=054c:0ce6` set
  for `start` it is a PlayStation 5 one, with `057e:2009` a Switch Pro one.
- The player's controls hide while it plays, and `move:` doesn't bring them back: `key:space` (pause) keeps them up, and
  `key:tab` shows them. Pause before you click them.
- `key:esc` leaves the controls, then the player, then the page. A click on a Next Up card plays at once; Enter on it, or a click
  on a movie, opens its page.

| On the server | |
|---|---|
| Movies | 12, 10 minutes, 6 chapters, intro 0:20-1:20 |
| Test Show | 2 seasons of 6, 90 seconds, intro 0:05-0:30, credits 1:15-1:28, then up next |
| Tracks | English and Hungarian audio, both silent; English subtitles |
| Lost connection | `curl "http://127.0.0.1:18096/ctl?drop=1"`, back with `drop=0`. Seek past what is buffered (`key:9` in a movie) to notice it. "Try again" shows once it gives up, after about 40 seconds |
| `WORK/server.log` | playback reports, and `??` for a request it doesn't know: add an answer in `server.py` |

The server keeps nothing: no watched marks, favourites or positions. The app does, in `WORK/data` (tracks you picked, settings):
for a clean start use a new WORK.

## What this can't show

- The video: it is black in the pictures. The controls over it are real. `player:DIR` saves the video's frame and the controls
  apart (Debug builds).
- Hovering: the real pointer is elsewhere, so what shows only under it goes at once. `hover:0.6` shows the seek preview (Debug
  builds).
- Exactly what Alt+Tab does. `away:1.5` takes the focus from the app's window and gives it back, but no window here is ever
  "in front" as on the owner's desktop.

When the change is about one of these, say so and ask the owner to look at it.

## Afterwards

`python $K/drive.py $WORK stop; curl "http://127.0.0.1:18096/ctl?stop=1"`. Say what you checked this way and what you
didn't. Any video you make yourself has to be silent: it plays on the owner's speakers.
