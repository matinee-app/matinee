# Privacy

Matinee talks only to the server you sign in to, and to GitHub to check for updates. Nothing else is sent anywhere: no
analytics, no crash reports, no Matinee account.

- **Updates:** you can turn the automatic check off in setup or in Settings → About. "Check for updates" still works.
- **Trailers:** a web trailer opens in your browser, on YouTube, only when you click it.
- **Your sign-in:** the access token is sent only in the `Authorization` header, never in a URL, and never written to logs.
  It is stored encrypted for your Windows account (DPAPI).
- **On your PC:** settings, the image cache, seek previews and logs live in `%LOCALAPPDATA%\Matinee`. A log can show your
  server's address, item ids and Windows paths containing your user name, so look it over before you share it.
