# Security policy

## Reporting a problem

Please report security problems **privately**, through GitHub's
[private vulnerability reporting](https://github.com/matinee-app/matinee/security/advisories/new) for this repository,
not as a public issue. Include what you found, how to reproduce it, and which version you tried.

Matinee is a hobby project maintained by one person: expect an answer within a couple of weeks, and a fix as soon as
one can be made safely.

## What's in scope

- **The in-app update check and the setup exe**: the check, the background download, and the setup that installs
  (and uninstalls) Matinee. Releases are trusted only through their signed `release.json` and SHA-256 checks; anything
  that gets an unsigned or altered setup run, makes the app or setup act on arguments or files it shouldn't trust,
  deletes anything that isn't Matinee's, or runs Matinee with admin rights is in scope.
- **Your Jellyfin sign-in**: how the access token is stored (DPAPI, per Windows user), sent (only in the
  `Authorization` header) and kept out of logs.
- **The error log and saved reports**: a sign-in token, server address or Windows user folder that isn't hidden.

Bugs in mpv, FFmpeg or the other libraries built into libmpv are best reported to those projects; tell us too if
Matinee's build needs an update.

## Supported versions

Only the latest release. Updates come through Matinee's own update check and setup.
