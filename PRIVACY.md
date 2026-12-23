# Privacy

Matinee talks only to the server you sign in to, and to GitHub to check for updates. Nothing else is sent anywhere: no
analytics, no crash reports, no Matinee account.

- **Updates:** you can turn the automatic check off in setup or in Settings → About. "Check for updates" still works.
- **Trailers:** a web trailer opens in your browser, on YouTube, only when you click it.
- **Your sign-in:** the access token is sent only in the `Authorization` header, never in a URL, and never written to logs.
  It is stored encrypted for your Windows account (DPAPI).
- **On your PC:** settings, the image cache, seek previews and logs live in `%LOCALAPPDATA%\Matinee`. Your server's
  address, sign-in tokens and your Windows user folder are hidden in the log. It can still show titles and item ids, so
  look it over before you share it.
- **After a crash:** when Matinee starts, it checks its own notes and Windows' event log on your PC for a crash of
  Matinee, and tells you. Nothing about it is sent.
- **Reporting a problem:** Settings → About → "Report a problem" opens GitHub in your browser with your Matinee, Windows and
  Jellyfin versions in the address, so GitHub sees those when the page opens. "Save report" only saves a file on your PC.
