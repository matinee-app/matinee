# Error tracing and reporting: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task by task. Steps use checkboxes for tracking.

**Goal:** a log that explains what went wrong, a notice after a crash, and a report that is easy and safe to share.

**Architecture:** a handler registered in `Program.Main` records fatal errors. At the next start, after the first frame,
`CrashWatch` combines that record with Windows' event log. Everything written goes through one masker. About gets a Help
card with two GitHub links and a report file.

**Spec:** [2026-12-23-error-reporting-design.md](../specs/2026-12-23-error-reporting-design.md)

## Global constraints

- `CLAUDE.md` and `tests/CLAUDE.md` win over the skills. So this plan names behaviours to prove, not test code or counts.
- **Don't commit, push or open a PR without the owner's yes.** Each task ends with its affected tests passing instead.
- Never touch `%LOCALAPPDATA%\Matinee` or a running Matinee. Build and test with `-c Release`.
- Nothing new before the first frame except registering the handler and starting the start line in the background.
- `Matinee.Core` references neither Avalonia nor `Matinee.Jellyfin`. Releases stay without `.pdb` files.
- Nothing is sent anywhere, except the version request to the user's own server. GitHub's address carries versions only.
- Logging, crash checks and reports never throw into the app.

## Review focus

Each is proved in the task named.

1. A crash before anyone is signed in: Settings doesn't exist, so the notice's button opens the bug form (task 7).
2. The event log entry arrives after its crash was already noticed: no second notice (task 3).
3. Two copies running, or a file held open: the crash record still gets written, or is skipped quietly (task 2).
4. An address inside an old log entry, with a port, a path or an IPv6 host: masked in the report (tasks 1 and 6).
5. `profiles.json` written by a newer or older Matinee, or locked: no account is lost (task 5).

## Task 1: Masking, start and exit lines

**Files:** create `src/Matinee.App/Diagnostics/LogMask.cs` and `Diagnostics/AppInfo.cs`; modify `Diagnostics/ErrorLog.cs`,
`AppServices.cs`, `App.axaml.cs`; tests in `ErrorLogTests.cs`.

**Produces:**
- `LogMask(string userProfileFolder)` with `void AddServer(Uri server)` (thread-safe) and `string Apply(string line)`,
  which also applies `MpvLog.Redact`. `ErrorLog` takes a `LogMask` and uses it in place of `Redact`.
- `AppInfo`: Matinee version, Windows version with build, .NET version, installed or portable, graphics card. The one
  place these are read; `SettingsViewModel.VersionLabel` uses it too. The graphics card is read only for a report.

- [ ] Prove: tokens still go; any http(s) host and port becomes `<server>`, except `github.com`, `api.github.com` and
  `*.githubusercontent.com`; an added server's host is masked without a scheme too, as in `(host:8096)`, but not inside a
  longer word; the profile folder becomes `%USERPROFILE%` in any letter case and with either slash.
- [ ] Implement. Add every saved account's server as `AppServices` reads the profiles, and each new one at sign-in, before
  its session is used.
- [ ] Write the `app` start line from a background task, and the exit line in `OnExit` with its reason: closed, setup, or
  Windows session ending. The exit line must not delay `InstallOnClose`.

## Task 2: Record fatal errors

**Files:** create `Diagnostics/CrashRecord.cs` and `Diagnostics/FatalErrors.cs`; modify `Program.cs`; test
`CrashRecordTests.cs`.

**Produces:**
- `CrashRecord(DateTimeOffset Time, int ProcessId, string Version, string? Module, string? Code, string? Error)`
- `FatalErrors.Register(string dataDirectory)`, called in `Main` before `BuildAvaloniaApp`, and
  `FatalErrors.Record(Exception, …)`, the testable part.

- [ ] Prove: a recorded error can be read back, masked, and is in the log; a folder that can't be written doesn't throw.
- [ ] Implement with `AppDomain.CurrentDomain.UnhandledException`. Write the record (`logs/crash-<copy>.json`) first, then the log
  entry, through an `ErrorLog` of its own, since `AppServices` may not exist. The process still ends as it does now, so
  Windows records the crash as well.

## Task 3: Find the last crash

**Files:** create `Diagnostics/CrashWatch.cs`, `Diagnostics/ICrashEvents.cs` and
`Platform/Windows/WindowsCrashEvents.cs`; modify `Directory.Packages.props` and `Matinee.App.csproj`; test
`CrashWatchTests.cs`.

**Produces:**
- `ICrashEvents.Since(DateTimeOffset time)`, returning raw entries: event id, time, process id, version, module, code,
  path, text.
- `CrashWatch(string dataDirectory, string exePath, ICrashEvents? events, TimeProvider time)` with `CrashRecord? Check()`,
  which returns a crash not noticed before, and `CrashRecord? Latest`, for the report.

- [ ] Prove: a native crash is found from event 1000; events 1000 and 1026 and our own record with the same process id are
  one crash, with the exception's text; another path's crash, a 1026 without its 1000, the first run and a failing reader
  give nothing; a crash is returned once, even if its event arrives after the record was noticed.
- [ ] Implement. Keep the last check's time, the last noticed crash's process id and time, and the latest crash in
  `logs/crash-watch-<copy>.json`. Update it through `AtomicJsonFile.ReadStrict`. Treat process ids as the same crash only when
  the times are within a minute, since Windows reuses them.
- [ ] Windows reader: query the Application log for ids 1000 and 1026 by provider and time, using
  `System.Diagnostics.EventLog`. Event 1000's process id is property 8 (hexadecimal) and its path is property 10; event
  1026's process id is the event's own. A missing property skips the entry. Check that the package needs no new entry in
  `THIRD-PARTY-NOTICES.md`, and note what it adds to the download.

## Task 4: Log handled errors

**Files:** modify `Features/Shell/ShellContext.cs`, `Navigation/PageViewModel.cs`, `AppServices.cs`,
`Matinee.Core/Playback/PlaybackSession.cs`, and the catches below; tests in the existing classes for pages and playback.

**Produces:** `ShellContext.LogError`, an `Action<string, Exception>?`; `PageViewModel.OnLoadFailed(Exception)`, protected
and virtual; an optional `Action<string, Exception>? logError` on `PlaybackSession`.

- [ ] Prove: a page that fails to load logs its cause under `page`; a cancelled or superseded load and an expired sign-in
  don't; a failed playback report is logged and playback goes on.
- [ ] `ServerPageViewModel` overrides `OnLoadFailed`. Pass `logError` to both `PlaybackReporter`s, whose `onError` nobody
  uses today.
- [ ] Also log: filter options, the random pick, the A–Z jump (`LibraryViewModel`), the playlist menu
  (`MediaCardViewModel`), whether a playlist can be edited (`PlaylistActions`), Quick Connect stopping (`LoginViewModel`),
  and the episode list in `PlaybackSession`.
- [ ] Leave silent, with a comment only where the reason isn't there yet: images (normal on a poor network), the rail's
  libraries (Home logs the same failure), and catches that rethrow. Go through the remaining catches by the spec's rule
  and list in chat any that were a close call.

## Task 5: Keep the Jellyfin version

**Files:** modify `Matinee.Core/Account/ServerAccount.cs`, `ProfilesFile.cs`, `ProfileStore.cs`,
`Matinee.Jellyfin/ServerProbe.cs`, `AppServices.cs`, `App.axaml.cs`; tests in `ProfileStoreTests.cs`,
`ServerProbeTests.cs`, `AccountsTests.cs`, `StartupTests.cs`.

**Produces:**
- `string? ServerVersion` on `ServerAccount`, `SignInCandidate` and `AccountFile` (`serverVersion` in the file).
- `ServerProbe.GetServerIdentityAsync(Uri, CancellationToken)`, returning `(string? Id, string? Version)`, in place of
  `GetServerIdAsync`.
- `ProfileStore.SetServerIdentityAsync(string accountId, string? serverId, string? version, CancellationToken)`, in place
  of `SetServerIdAsync`. Null leaves what is there.
- `AppServices.RefreshServerAsync()`, in place of `FillServerIdAsync`.

- [ ] Prove: sign-in saves the version; a start after a server update saves the new one; an unreachable server and an
  account without a version both leave the account working; an unchanged answer writes nothing; an answer that arrives
  after switching account doesn't touch the new account.
- [ ] Implement. The refresh runs after the first frame and after a switch of account. It fills in a missing server id but
  never replaces a known one, as today. The rebuilt `SignedIn` keeps everything else, so follow `CLAUDE.md`'s rule on
  `GatedAsync` for anything beyond what `FillServerIdAsync` already does.

## Task 6: Report file and Help card

**Files:** create `Diagnostics/ProblemReport.cs`, `Diagnostics/HelpLinks.cs` and `Diagnostics/IReportFilePicker.cs` with
its storage implementation; modify `ShellContext.cs`, `AppServices.cs`, `App.axaml.cs`, `SettingsViewModel.cs`,
`SettingsView.axaml`; tests `ProblemReportTests.cs` and `SettingsViewModelTests.cs`.

**Produces:**
- `HelpLinks.ReportProblem(string? matinee, string? windows, string? jellyfin)` and `HelpLinks.SuggestFeature`, both `Uri`.
- `ProblemReport.WriteAsync(Stream, CancellationToken)`: the four sections in the spec's order.

- [ ] Prove: the address has only the known versions, encoded; the report has the previous log before the current one,
  masks an old unmasked entry, and works with no log and no crash; a failed save shows a notice; cancelling shows none.
- [ ] Implement the report off the UI thread, reading the logs with sharing that lets Matinee keep writing.
- [ ] Add the Help card under About with the spec's exact text. The buttons wrap in a narrow window, and work by keyboard
  and gamepad. Links open through `ShellContext.OpenUrl`; when it returns false, the notice is "Couldn't open your
  browser."

## Task 7: The crash notice

**Files:** modify `AppServices.cs`, `App.axaml.cs`, `Features/Shell/ShellViewModel.cs`; tests in `StartupTests.cs`.

**Consumes:** `CrashWatch.Check()`, `HelpLinks.ReportProblem`.

- [ ] Prove: after a crash the notice shows once and its button opens Settings on About; signed out, or on the profile
  picker, it opens the bug form; while a video plays it waits until the player closes.
- [ ] Implement. `Check()` runs in the background after the first frame. Opening About sets the category in
  `SettingsMemory`, then selects `SettingsItem`. A change of screen clears notices, so show it only once the first screen
  is up.

## Task 8: Documents and the final check

**Files:** `PRIVACY.md`, `README.md`, `docs/guide.md`, `SECURITY.md` (masking is now in scope),
`.github/ISSUE_TEMPLATE/bug_report.yml`. Its field ids stay, because the link depends on them.

- [ ] Update the texts: what is masked and what can still show, the crash check that stays on the PC, the versions in the
  GitHub link, and Save report in place of hunting for the log.
- [ ] Run every test project once with `-c Release`. Repeat new tests with background work at least 20 times, some under
  load. Then a fresh review of the whole branch.
- [ ] In the real app, on a separate data folder: the Help card by mouse, keyboard and gamepad focus; a saved report; the
  notice after a forced managed crash and a forced native one. Force them from a debug-only switch or a debugger, never in
  a release build.
- [ ] Report the download size before and after, the checks left for the owner (the prefilled form on GitHub), and ask
  about committing. Suggested PR title: `feat: report a problem from Settings, and hear about a crash at the next start`.
