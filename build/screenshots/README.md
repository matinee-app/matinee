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

1. Start a throwaway Matinee and sign in to `http://localhost:8096` as `demo`. `MATINEE_DATA_DIR` gives it its own
   sign-in, settings and caches in the lab folder, so your everyday Matinee is untouched (both can run at once):

   ```powershell
   $env:MATINEE_DATA_DIR = 'D:\matinee-screenshot-lab\app'
   dotnet run --project src/Matinee.App
   ```

   The lab prints these two lines with your paths when it's ready.
2. Size the window to 1600×1000 with `.\build\screenshots\size-window.ps1` (it only touches a Matinee run from this
   repo, never an installed one, and sizes the frame a window capture keeps). Matinee remembers the size in the
   throwaway's data folder, so this is once per lab. Stay out of fullscreen (F, double-click) for the player shots.
3. Capture the window (Alt+PrtScn, or Snipping Tool's window mode) and save each shot as a PNG in
   `docs/screenshots/`:

   | File | Screen |
   |---|---|
   | `home.png` | Home, with Continue Watching and Next Up |
   | `series.png` | A show's page (series or season) |
   | `player.png` | The player, paused on a colourful frame, with its controls showing |
   | `seek-preview.png` | The player with the mouse over the seek bar, showing a preview |
   | `settings-1.png` | Settings, on the Playback page |
   | `settings-2.png` | Settings, on Audio & subtitles with the subtitle preview |

4. Check that no shot shows anything personal (it should be `localhost` and `demo` everywhere).

## Remove it

```powershell
.\build\screenshots\lab.ps1 -Remove -LabRoot 'D:\matinee-screenshot-lab'
```

This deletes the container, Jellyfin's data, the throwaway Matinee's data and the lab folder. The library is hard
links, so your video file stays.
