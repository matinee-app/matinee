# Screenshot lab

A throwaway Jellyfin server with a realistic-looking library, for taking the README's screenshots without a real
server or library in them.

`lab.ps1` builds a library from [`titles.json`](titles.json): every movie and episode is a hard link to one video
file, so the whole library takes no extra disk space. It runs Jellyfin in Podman on `http://localhost:8096`, sets it
up with a `demo` user, and scans the library. Jellyfin downloads the real posters, cast and episode names from TMDB.
Then it marks some titles watched or half-watched, so Home has Continue Watching and Next Up rows.

## You need

- [Podman](https://podman.io) with its machine set up (`podman machine init`).
- One video file. The README's player shot uses
  [*Sol Levante*](https://opencontent.netflix.com/) (Netflix, CC BY 4.0); credit whatever you use. The file stays
  where it is; it is never copied into the repo.
- The lab folder on the **same drive** as the video (hard links can't cross drives).

## Run it

```powershell
.\build\screenshots\lab.ps1 -Source 'D:\videos\Sol Levante.mov' -LabRoot 'D:\matinee-screenshot-lab'
```

It takes a few minutes the first time (image download and the scan). Running it again is safe: it reuses the
container, the library and the settings. The demo user's password is in `<LabRoot>\demo-password.txt`.

## Take the shots

```powershell
dotnet build src/Matinee.App -c Debug
python build/screenshots/shots.py 'D:\matinee-screenshot-lab'
```

This needs Python, ffmpeg on the PATH, `lib/mpv` in the checkout and a display at 100 % scaling. In about two minutes it
writes all six pictures to `docs/screenshots/`. `--only home,player` takes some of them, `--out` puts them elsewhere.

| File | Screen |
|---|---|
| `home.png` | Home, with the side rail open |
| `library.png` | The movie library, in the light theme |
| `movie.png` | A movie's page |
| `player.png` | The player, paused, with its controls and a seek preview |
| `profiles.png` | "Who's watching?", in Windows' own theme |
| `keyboard.png` | Search, with the on-screen keyboard |

Matinee runs on a Windows desktop of its own that nobody sees, so nothing appears on yours and your own Matinee is
untouched. It signs in as `demo` on a throwaway data folder, `<LabRoot>\app`, made anew for each picture. A picture is the
window alone, with round corners, a thin outline and a shadow, on transparency.

The video is black in a capture there, so the player's picture is put together from the window, mpv's own frame and the
controls (`PlayerPicture.Debug.cs`). Look at the pictures before you commit them: the script presses fixed places and
waits fixed times, so a changed layout or a slow server shows as a wrong page.

## Remove it

```powershell
.\build\screenshots\lab.ps1 -Remove -LabRoot 'D:\matinee-screenshot-lab'
```

This deletes the container, Jellyfin's data, the throwaway Matinee's data and the lab folder. The library is hard
links, so your video file stays.
