# Contributing to Matinee

Thanks for your interest. Matinee is a one-person hobby project, so changes go like this:

1. **Open an issue first** and agree the change there. Pull requests without an agreed issue may be closed, however
   good they are: it keeps both of us from spending time on something that won't be merged.
2. Then send a pull request that links the issue, with tests for what it changes.

Bug reports and ideas are welcome any time through the [issue forms](https://github.com/matinee-app/matinee/issues/new/choose).
Security problems go through [SECURITY.md](SECURITY.md).

By contributing you agree your contribution is licensed under the GNU General Public License, version 3 or later, like
the rest of Matinee.

## Build and run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) (the version in `global.json`). To `publish` a
setup exe (the `installer` command) you also need [Inno Setup 7](https://jrsoftware.org/isinfo.php); the `publish` zip
needs nothing extra.

Fetch libmpv first (once, and again whenever the pin in `build/deps.json` changes; see [libmpv](#libmpv)):

```bash
dotnet run --project build/Matinee.Build -- fetch-deps
dotnet build Matinee.slnx
dotnet run --project src/Matinee.App
```

Run the tests (Core, the Jellyfin client, the mpv wrapper against the real libmpv, the build tool, the update logic, and
the app's view models plus headless UI tests):

```bash
dotnet test Matinee.slnx
```

Matinee keeps its local data in `%LOCALAPPDATA%\Matinee`: settings, the account (without the token), per-show track
memory, the token encrypted with DPAPI, the image cache, seek-bar previews and the error log. mpv never writes a log
file.

What makes a good test here, and which waits the build refuses, is in [tests/CLAUDE.md](tests/CLAUDE.md). It is written
for coding agents, but the rules are the same for people.

### Tests on Linux

Matinee ships for Windows only, but most tests also run on Linux, and CI runs them there (see
[CI and releases](#ci-and-releases)). The Mpv tests don't: they need the pinned libmpv, so they run only on Windows.
Tests marked `[WindowsFact]` skip themselves. From a Windows checkout through WSL, keep the Linux build out of the
Windows `bin`/`obj` folders:

```bash
dotnet test tests/Matinee.App.Tests --artifacts-path /tmp/matinee-linux
```

### Package

```bash
dotnet run --project build/Matinee.Build -- publish
```

This writes `artifacts/Matinee-<version>-win-x64.zip`: self-contained, ReadyToRun, with libmpv, `matinee-files.txt`
(the list of the package's files, which setup uses to remove files a new version no longer ships), the licence and the
third-party notices, and checks the result, including that the libmpv source copies from the deps release are in
`lib\mpv\source\` (`fetch-deps` puts them there).

```bash
dotnet run --project build/Matinee.Build -- installer
```

This compiles `build/installer/Matinee.iss` into `artifacts/Matinee-<version>-win-x64-setup.exe`. It needs Inno Setup 7
(Windows only): pass `--iscc <path to ISCC.exe>` or set the `ISCC` environment variable if it isn't in its default
folder. Run `publish` first; the setup is built from the published folder.

To try an update without a release, point `MATINEE_UPDATE_SOURCE` at a folder (or an `http(s)` base URL) that holds
`release.json`, `release.json.sig` and the setup exe, as the `release-assets` build step writes them, and start an
older setup-installed build. Only releases signed with the repository's key are accepted.

To run a second, throwaway Matinee next to your everyday one, set `MATINEE_DATA_DIR` to a folder: it keeps its
sign-in, settings, caches and logs there instead of `%LOCALAPPDATA%\Matinee`. The
[screenshot lab](build/screenshots/README.md) uses this.

`build/dev/run-dev.ps1` does this for you. It builds the checkout it sits in (the main checkout or any git worktree)
and starts it on a data folder of its own: a copy of your installed Matinee's data with `-Copy`, an empty one with
`-Fresh`, or whatever the last run left. For every option, run `Get-Help .\build\dev\run-dev.ps1 -Full`.

### Measuring

- `MATINEE_TRACE=1` writes the startup timings to `%LOCALAPPDATA%\Matinee\trace.log`.
- `Matinee.exe --perf-probe` measures startup, scrolling through the largest library and memory, writes
  `%LOCALAPPDATA%\Matinee\perf-probe.json`, and closes. It needs a saved sign-in.

Both files hold numbers only. See [the performance notes](docs/superpowers/notes/2026-11-18-perf-pass.md).

## libmpv

libmpv isn't in this repository. Matinee uses [shinchiro](https://github.com/shinchiro/mpv-winbuild-cmake)'s Windows
build, release `20261111`, mirrored unchanged into this repository's
[`deps-libmpv-20261111`](https://github.com/matinee-app/matinee/releases/tag/deps-libmpv-20261111) release next to mpv's
source and the build recipe. `fetch-deps` downloads it, checks every file against the SHA-256 in `build/deps.json`, and
puts `libmpv-2.dll` in `lib/mpv/` and the source archives in `lib/mpv/source/` (git-ignored). It uses `gh` when it's
installed and signed in, and plain HTTPS otherwise. Files already in place with the right hash are left alone.

To do it by hand instead: take the `mpv-dev-x86_64-20261111-git-bcde6b93cc.7z` asset from shinchiro's release
`20261111` and put its `libmpv-2.dll` in `lib/mpv/`.

The build looks for the DLL in `%MATINEE_MPV_DIR%` when that's set, otherwise in the nearest `lib\mpv\` at or above the
project folder (so git worktrees use the main checkout's copy). It stops with an error when the DLL is missing, or
when its SHA-256 isn't the `MpvDllSha256` pinned in `src/Matinee.Mpv/Matinee.Mpv.csproj`.

**To move to a newer shinchiro build:** add its `mpv-dev-x86_64-…7z`, mpv's source at its commit and the recipe at its
tag to a new `deps-libmpv-<date>` release; update `build/deps.json`, `MpvDllSha256` and the libmpv section of
`THIRD-PARTY-NOTICES.md`; then run the Mpv tests. `LibmpvCapabilityTests` compares the new DLL's decoders, demuxers and
protocols with `build/libmpv/baseline.json` (taken from the 20261111 build) and fails if any is missing, unless
`build/libmpv/dropped.json` lists it with a reason. mpv doesn't report its subtitle decoders, so check those by hand:
play a file with each of ASS (styled), SRT, WebVTT, PGS, DVD and DVB subtitles and an MP4 with `mov_text`, and compare
with the current DLL.

## CI and releases

Every PR, and every push to `main`, runs `.github/workflows/ci.yml`. It checks and never packages:

- `tests (linux)`: one `dotnet test Matinee.slnx`, every test except Matinee.Mpv.Tests (the App's are the bulk: view
  models plus headless UI tests).
- `tests (win-x64)`: the whole solution is built with warnings as errors and the pinned libmpv, then every test except
  the App's runs (Matinee.Mpv.Tests checks the shipped libmpv: playback, previews, capability baseline, publish layout),
  plus the App tests marked `[WindowsFact]`. Mark a test `[WindowsFact]` when it needs Windows: it skips elsewhere and
  carries the `Job=Windows` trait, so this job runs it even in the App project.
- `workflows`: actionlint over `.github/`.
- `ci`: green only when all of the above are; this is the one status to look at.

Versions come from the commit messages ([Conventional Commits](https://www.conventionalcommits.org/): `feat:`,
`fix:`, `perf:` …). Pull requests are squash-merged (the only method the repository allows): the PR title becomes the
one commit on `main`, with an empty body, so the PR title is what lands in the changelog and needs the conventional
type. Merge commits were turned off because release-please read both a merge commit's body (the PR title) and the PR's
own commits, listing each change twice. release-please keeps a release PR open that bumps the version in
`Directory.Build.props` (one version and product name for every project under `src`; `publish` fails if a shipped
`Matinee*.dll` or `Matinee.exe` says otherwise) and writes `CHANGELOG.md`. Merging it tags `v<x.y.z>` and creates the release;
the `release` workflow, the only one that builds a package, makes `Matinee-<x.y.z>-win-x64.zip` on Windows and then,
on Linux, waits for `ci` to pass on that commit and attaches the zip, the setup exe built from it, `release.json` and
`SHA256SUMS.txt`, each with its signature. To rebuild a release's package, run the `release` workflow from the Actions
tab with its tag.

The release PR is opened by github-actions[bot], so GitHub holds its own CI run for approval; the release job starts
`ci.yml` on the release PR's branch instead (`workflow_dispatch`), which gives it the `ci` check the `main` ruleset
requires.

Repository setting this needs: *Settings → Actions → General → "Allow GitHub Actions to create and approve pull
requests"*.

Dependency updates come from Renovate (`renovate.json`), on weekends: NuGet packages, the SDK in `global.json`,
GitHub Actions (pinned to commit digests) and the actionlint image. Patch updates merge themselves once `ci` passes.
Updates to what ships in the app (its packages and the SDK, whose runtime the self-contained package bundles) are
`fix(deps):`, so they cut a release; the rest are `chore(deps):`. Two pins are bumped by hand, because Renovate can't
update their hashes: Inno Setup (`INNO_URL` and `INNO_SHA256` in `release-please.yml`) and libmpv (see
[libmpv](#libmpv)). Add an app package to the `fix` rule in `renovate.json` when you add it to the app.

## Project layout

| Path | What it is |
|---|---|
| `src/Matinee.Core` | Models, track selection and memory, skip-segment detection, next-episode logic, playback session and reporting, settings. No UI or platform code. |
| `src/Matinee.Jellyfin` | The Jellyfin API client, behind an `IMediaServer` interface. |
| `src/Matinee.Mpv` | The libmpv binding and the mpv player (video surface, header auth, track mapping). |
| `src/Matinee.App` | The Avalonia app. |
| `src/Matinee.Update` | Update logic with no UI: the signed release manifest, update sources, the file list, package check and install kind. |
| `build/installer` | The Inno Setup script (`Matinee.iss`) and wizard images for the setup exe. |
| `build/Matinee.Build` | The build tool: fetch-deps, publish, installer (the Inno Setup exe), release assets and release notes. |
| `build/libmpv` | The libmpv capability baseline that a newer libmpv is checked against. |
| `Directory.Packages.props` | Every NuGet package version (projects reference packages without one). CI's NuGet cache is keyed on it. |
| `tests/` | xUnit (v3) tests for each project; `tests/Shared` holds helpers every test project compiles in (`[WindowsFact]`, `Wait.Until`). |
| `docs/guide.md` | The user guide: every feature, shortcut and gamepad button. Update it when one changes; the README only has the highlights. |
| `docs/superpowers/` | Designs, implementation plans, spike verdicts and notes (the spikes' code is in git history). |

The original design is in [docs/superpowers/specs/2026-11-17-matinee-design.md](docs/superpowers/specs/2026-11-17-matinee-design.md).
