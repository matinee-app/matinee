---
name: run-dev-build
description: Build and run a development build of Matinee from this checkout (the main checkout or any git worktree) on a data folder apart from the installed Matinee's, either a copy of the owner's real data or a fresh start. Use when asked to run, launch, try, or give the commands for a dev build, or to check a change in the real app.
---

# Run a dev build on its own data

Matinee reads its data folder (profiles, accounts, settings, sign-in tokens, caches) from `MATINEE_DATA_DIR`, falling
back to `%LOCALAPPDATA%\Matinee`, which the installed Matinee uses. A dev build always runs with `MATINEE_DATA_DIR` set,
so it never touches the installed copy's data.

`build/dev/run-dev.ps1` does it all: it builds the checkout the script sits in (so it works the same from the main
checkout and from a worktree under `.claude/worktrees/`), prepares the data folder and launches the app with the
variable set for that app only.

## Which start

| The owner wants | Run (from the checkout's root) |
|---|---|
| To try a change against their own profiles, accounts and settings | `.\build\dev\run-dev.ps1 -Copy` |
| A first run: no profiles, no accounts | `.\build\dev\run-dev.ps1 -Fresh` |
| To carry on where the last dev run left off | `.\build\dev\run-dev.ps1` |
| A folder of their choosing | add `-Data <path>` |

- The data folder defaults to `%LOCALAPPDATA%\Matinee-dev\<checkout folder name>`, so each worktree has its own.
- `-Copy` replaces that folder with a copy of `%LOCALAPPDATA%\Matinee`, leaving out the `images`, `trickplay`, `updates`
  and `logs` caches. `-Fresh` empties it.
- `-Configuration Release` builds and runs Release; `-NoBuild` runs the last build.

## Giving the owner the commands

When they ask for the commands, give the one line for their case, with the checkout's full path, in its own
`powershell` block, e.g.:

```powershell
& "D:\src\matinee\.claude\worktrees\<name>\build\dev\run-dev.ps1" -Copy
```

Say, with `-Copy`: the copy uses their real sign-ins (the tokens are files in the data folder), so signing out, or
removing a profile that has accounts, in the dev build ends those sign-ins for the installed Matinee too.

## Running it yourself

- Prefer `-Fresh`, or `-Data` on a folder in your scratchpad. Use `-Copy` only when the owner asks for their own data.
- The script stops if this checkout's build of that configuration is already running: its files are locked, and the
  running app is usually the owner's. Never stop it. Use the other configuration instead (`-Configuration Release`),
  and build and test in Release too (`dotnet test -c Release`) while it runs.
- Stop only the process the script started: it prints that process id.
- A screen past sign-in (the shell, Settings, the player) needs a Jellyfin server. With `-Fresh` there is none, so you
  can only reach the picker, the profile editor and sign-in. Say so rather than signing in to the owner's server.
