# Error tracing and reporting

Status: approved by the owner on 2026-12-23.

## Why

When something goes wrong on someone's PC, the log should say what, and reporting it should take a minute. Today a crash
that closes Matinee leaves nothing in our log, many handled errors are dropped, and people must find the log and censor
it themselves. Settings has no link to GitHub.

**Goals:** a useful log; a crash noticed at the next start; a report file that is easy to make and safe to share; links
to report a problem and suggest a feature.

**Not goals:** sending anything automatically, memory dumps, a crash service, usage statistics, a "detailed logging"
switch, a log viewer, detecting hangs, debug symbols in releases.

**It would be a failure if** it slowed startup or playback, nagged, or put private data on GitHub.

## Approaches

- **A. Better log and links.** Smallest, but people still have to find the file, and nobody is told about a crash.
- **B. A, plus a crash notice and Save report.** Picked by the owner: a little more UI, much easier reports.
- **C. B, plus memory dumps.** Most detail for crashes inside mpv, but dumps are large and can hold the access token.

## The log

- **Start and exit lines:** version, installed or portable, Windows build and .NET version; at exit, whether it was a
  plain close, setup or the end of the Windows session.
- **Crashes:** a last-resort handler, in place before Avalonia starts, writes the exception to the log and leaves a small
  crash record for the next start. It works even when `AppServices` was never created, never throws, and lets the
  process end as it does now. Errors Matinee survives keep their current path.
- **Handled errors:** log those a user sees as a message or a missing part (a page or row that didn't load, a failed
  playback report). Leave out expected outcomes: cancellation, an expired sign-in, a missing optional file. Going through
  the catch blocks is part of the work, and each one left silent is a decision. Repeats stay under the log's existing
  limit per category.
- **No line numbers:** releases stay without debug symbols (the owner's call). A stack trace still names every method,
  and `Publish.cs` keeps refusing our `.pdb` files.

## Masking

It happens as an entry is written, on top of today's token removal, and again over everything that goes into a report
(older entries and Windows' own text were never masked).

- The host and port of every saved server, wherever they appear, and of any http(s) address except GitHub's:
  `<server>`.
- The user's Windows profile folder: `%USERPROFILE%`.

Item ids, paths outside the profile folder and media titles in mpv's messages can remain. That is why the UI and docs
still ask people to look the file over. Jellyfin user names are not searched for: a short name would garble other words.

## Noticing a crash

After the first frame, off the UI thread, Matinee looks for a crash of this install since the previous start:

1. the crash record its own handler left;
2. Windows' Application event log, which also has crashes inside native code such as mpv.

Checked on the owner's PC on 2026-12-23, without admin rights:

- `Application Error` (id 1000) gives the app's version, the failing module, the error code, the process id and the full
  path. The path tells this install from a dev build.
- `.NET Runtime` (id 1026) gives the exception and stack but no path. Its process id matches the one in event 1000. One
  with no matching event 1000 is ignored, since it could be another copy's.
- One crash can write event 1000 twice, so entries are grouped by process id.

A power cut or Windows shutdown writes neither, so neither raises a notice. The first run with this feature only
remembers the time. An unreadable event log means no notice from that source, never an error.

The notice uses the existing notice with a button: "Matinee closed unexpectedly last time." and **Report**, which opens
Settings → About, or the bug form when nobody is signed in, since Settings needs a session. It shows once per crash, and
waits until playback is over if a video is already playing.

## Settings → About: the Help card

A second card under About, reachable by keyboard and gamepad like the other settings:

```
Help
Something not working, or missing?
[Report a problem]  [Suggest a feature]  [Save report…]
A report is only saved on your PC. Look it over, then attach it to your issue.
Report a problem opens GitHub with your Matinee, Windows and Jellyfin versions filled in.
```

- **Report a problem** opens `issues/new?template=bug_report.yml` with the fields `matinee-version`, `windows-version`
  and `jellyfin-version`. An unknown version is left out. Nothing else ever goes into the address.
- **Suggest a feature** opens `issues/new?template=feature_request.yml`.
- **Save report…** asks where to save `Matinee-report-<date>.txt`, then says that it was saved, or why not.
- If the browser can't be opened, a notice says so.

## The Jellyfin version

It is kept with the account in `profiles.json`, beside the server id, so both the link and the report have it at once,
even with the server down.

- Sign-in already learns it, and now saves it.
- After the first frame, Matinee already asks the server for its id when an old account has none (`FillServerIdAsync`).
  That becomes one small request at every start, and on switching account, which refreshes the version and still fills in
  a missing id. The file is written only when something changed.
- When the request fails, the saved version stays. An account saved by an older Matinee has none until the first
  successful refresh; an unreadable value counts as none and never makes the account unusable.

## The report file

One plain text file, readable from top to bottom:

1. A line asking the reader to look it over before sharing it.
2. Versions of Matinee, Windows, .NET and Jellyfin; installed or portable; graphics card.
3. The latest crash, if any: time, version, failing module, error code, exception.
4. The log, previous file first, about 2 MB at most.

It has no settings, account names, server names or library contents of its own.

## Constraints

- Nothing new before the first frame, except registering the handler and writing the start line off the UI thread.
- Nothing new runs during playback unless an error is logged.
- Matinee itself sends nothing new to anyone but the user's own server (the version request). GitHub gets the
  versions only when the user clicks.
- The event log sits behind an interface, so everything around it is tested without Windows.
- Reading it needs Microsoft's `System.Diagnostics.EventLog` package or a small native call. Prefer the package unless it
  noticeably adds to the download.

## Behaviours to prove

- A fatal error reaches the log and is noticed once at the next start, and so is a native crash from the event log.
- No notice for another copy's crash, a normal exit, the first run, or an unreadable event log.
- The notice doesn't appear over a video.
- Saved server addresses, tokens and the profile folder never reach the log or a report, including through old entries.
- The GitHub address has only the known versions, correctly encoded.
- The Jellyfin version is saved at sign-in and refreshed at start; a failed refresh keeps the old one, and accounts saved
  without one still work.
- A page that fails to load logs its cause; a cancelled load doesn't.
- A failed save is reported and doesn't take Matinee down.

By hand: the prefilled form on GitHub and a forced native crash.

## Documents to change

`PRIVACY.md`, the README's "Reporting a problem", `docs/guide.md`, and the bug form's text for its log field, which should
ask for the report file.

## Left to the builder

Class names, where the last check's time and the crash record are kept, how the graphics card's name is read, and
final wording.
