# Matinee

[CONTRIBUTING.md](CONTRIBUTING.md) covers building, running, CI, releases and the project layout. This file holds only
what the code doesn't show and an agent would get wrong. Keep it short: every session pays for each line.

## Working with the owner

- Ask before you commit, push or open a PR. The owner merges.
- PRs are squash-merged and the title becomes the changelog line: a conventional commit that says what a user notices.
- Findings you leave unfixed, follow-ups and manual checks go in chat, never in a `*-deferred.md` note.
- The owner's Matinee is often running. Never stop it, never touch `%LOCALAPPDATA%\Matinee`, and build and test with
  `-c Release` (their dev build may lock Debug). To run the app, use the `run-dev-build` skill.

## Tests

Read [tests/CLAUDE.md](tests/CLAUDE.md) before you plan, write, change or review a test, and pass it on to any agent you
give such work to. A design or plan lists the behaviours to prove, not ready-made test code or a number of tests.

## Code rules

- `Matinee.Core` references neither Avalonia nor `Matinee.Jellyfin`.
- Every change of session or profile goes through `AppServices.GatedAsync`.
- Startup reads only small local files before the first frame, never the network.
- To update a saved file, read it with `AtomicJsonFile.ReadStrict`. `Read` returns null for a locked file, so writing
  back after it loses the user's data.
- A new setting goes in `AppSettings`, `SettingsStore`, `SettingsViewModel`, `SettingsView`, and every list in
  `SettingsMembers` for its kind (personal or application). One missing from the comparison there isn't saved.
- A new screen needs its line in `ViewLocator`.

## Already decided

Don't propose these again unless the owner brings them up: a macOS version, an SVG library or converter (artwork is
drawn by hand in `Theme/Branding.axaml`), our own libmpv build.

Emby, Plex and Linux support are planned for later, with no dates.

## Spend tokens where they matter

Everything read or printed stays in the context and is paid for again on each later step.

- Search first, then read the part you need. `AppServices.cs` is over 1,000 lines, and `docs/superpowers/` is history,
  not the current state: open one of its files only when the task is about it.
- Print failures and totals, not whole logs. Run the affected test class while you work, and everything once at the end.
- Put independent commands in one call. Don't re-read a file you just edited, or re-check what is already settled.
- Subagents are fine without asking where a fresh or separate look pays off, such as the review at the end of a branch.
  Do small or closely linked steps yourself: each subagent starts from nothing and reads the code again.
- Match the paperwork to the change: a small fix needs no design document or plan, and a plan doesn't repeat the code.
- Don't save on understanding the cause, proving a fix or running the final tests. Redoing wrong work costs the most.
- If the same approach has failed twice, stop, say what you know, and rethink it or ask.
