# Lower-quality playback

Status: approved by the owner on 2026-12-27. No code before 1.0 is out.

## Why

Matinee always plays the original file. Someone whose connection is slower than the file's bitrate can't watch it, unless
the server happens to hold a smaller version. Asking the server for a lower quality fixes that, and also helps with a
file the PC can't decode. The owner doesn't need it themselves. It must fit other media servers (Emby and Plex are
planned), not only Jellyfin.

## Goals

- In the player, pick a lower quality and carry on from the same spot; pick Original to go back.
- A default quality for this PC, Original until someone changes it.
- The core and the interface know nothing about how a particular server transcodes. A new server is a new implementation
  of the same contract.
- With Original, nothing changes: same request, same speed, no work for the server.

## Non-goals

- No automatic quality, speed test or adaptive streaming.
- No choice of codec, encoder or audio bitrate.
- No Emby or Plex code in this work.

## What would make it a failure

- Matinee transcodes without the user having chosen it.
- A lower quality is chosen, but little bandwidth is saved, or the previews make the video stall.
- A slow server puts the player into an endless reconnect loop.
- Transcodes keep running on the server after the player has closed.
- The token ends up in a stream address, a log or an error message.

## What the user sees

**Player.** A Quality menu:

```
Quality
  ● Original      4K · 62 Mbps
  ○ 1080p         20 Mbps
  ○ 1080p         12 Mbps
  ○ 1080p         8 Mbps
  ○ 720p          4 Mbps
  ○ 480p          1.5 Mbps
```

- Choices that wouldn't make this file smaller are left out. The menu is hidden when the server or the account can't
  transcode, or when nothing but Original is left.
- The choice lasts until the player closes, next episodes included. Then the default applies again.
- A change shows the usual loading state and keeps position, pause, speed, tracks and delays.
- If it fails, Matinee returns to the previous quality at the same spot and says "The server couldn't provide this quality."

**Settings.** "Quality" on the Playback page: the same choices, for this PC and all its profiles, since the connection
belongs to the PC. The caption says that lower qualities make the server convert the video.

**When a file won't open.** The error offers "Try a lower quality", where the server allows it. It is never tried
unasked. A file that opens but shows a wrong or black picture can't be detected; the menu is the way out there.

**Playback info.** A "Delivery" row: "Original", or "Converted by the server · 1080p · 8 Mbps". The Video, Audio and HDR
rows describe what arrives, not the original.

## The contract

Names are suggestions; what each part carries is the point.

**Quality limit** (Core): a largest height and a largest total bitrate. Null means Original. Matinee owns the list of
choices; each server translates a limit into its own terms.

**Open a stream** (new on `IMediaServer`)

- In: the item and version, the limit, the chosen audio and subtitle tracks (server indexes), the start position.
- Out, a `PlaybackStream`:

| Part | Why |
|---|---|
| Address and request headers | As today: the token only ever in the headers |
| Delivery: original or converted | Info panel, time limits, how much the cache holds |
| Audio tracks in the stream | A converted stream usually carries one, so another needs a new stream |
| How each subtitle arrives: in the stream, as a separate file, burned in, or only with a new stream | Decides whether switching is instant or reopens |
| How to seek: in the stream, or by opening a new one | Servers differ |
| Media time at which the stream's own clock starts | A stream opened at an offset may count from zero |
| Session handle, opaque to the core | Reports and closing; may be empty |

- Failures say which kind: not allowed, the server can't, or unreachable. The interface words them.

**Close a stream**: ends the server's work for that handle. Safe to call twice, and a no-op for an original. A failure is
logged, never shown.

**Can this server and account transcode?** Known before the menu is drawn. When the server doesn't say, assume yes and
let opening fail with a message.

**Reports** carry the session handle and the delivery, so each server can fill in its own fields.

`PlaybackSource` keeps describing the version: its tracks, chapters, duration and trickplay. Those stay true for a
converted stream, so segments, chapters and track menus don't change. It also keeps the
original file's address, which the previews read; what the player loads comes from the `PlaybackStream`.

## How playback uses it

**One shared operation, "reopen at a position"**, in `PlaybackSession`: close the current stream, open one with the wanted
limit and tracks, load it, and restore pause, speed and delays. Used for:

- a quality change
- an audio or subtitle change the current stream can't make by itself
- a seek, where the stream says seeking needs a new one
- a reconnect

A newer request replaces one still running, so quick repeated changes load once, with the last choice. It counts as the
same viewing: no "stopped" that could mark the item watched, no up next, and a skipped intro stays skipped.

**All seeks go through the session.** Today the relative ones (`PlayerViewModel.SeekBy`) go straight to the player.

**Versions.** When Matinee picks the version itself and a limit is set, a version that already fits is preferred to
converting a bigger one. A version picked by hand is kept.

**Track mapping.** `TrackMap` assumes the stream holds every embedded track in order. For a converted stream it maps by
what the `PlaybackStream` says is there.

**Seek previews** work the same at every quality (the owner's call, 2026-12-27). Without server trickplay the hidden player
(`GrabberFrameSource`) keeps reading keyframes from the original file, never from the converted stream, where each jump
would restart the encoder. It read about 0.7 MB per thumbnail in the 2026-11-20 spike (a 3.8 Mbps file), so about 0.5 GB
for a two-hour film, against 7.2 GB for the film itself at 8 Mbps. Files with a higher bitrate read more; the test
measures it. The fill keeps giving way to playback (`PreviewGate`). Its "cache is full" check must use the bitrate of the
stream that plays, not the original's. The settings caption says that previews add some traffic; they can be switched
off there already.

**Slow servers.** Loading has 10 seconds during a reconnect (`TryTimeout`) and a stall counts as a dropped connection
after 20 (`StallTimeout`). A converted stream gets longer limits, set from the test below. When it keeps stalling,
Matinee gives up as it does today and also offers Original and the next lower quality.

**Closing.** Every way out closes the stream: leaving the player, the next episode, switching profile, quitting. If
Matinee crashes, the server's own idle limit cleans up.

## The three servers

Read from code and documentation on 2026-12-27, not tested. "To test" marks what the first step must settle.

| | Jellyfin | Emby | Plex |
|---|---|---|---|
| Open | `PlaybackInfo` with a device profile and `MaxStreamingBitrate`; use its `TranscodingUrl` | Same request family | `transcode/universal/decision`, then `start.m3u8`, with `maxVideoBitrate` and `videoResolution` |
| Height limit | Profile condition; to test | To test | Built in |
| Tracks | Indexes in the request; audio is ignored without `MediaSourceId` | Indexes in the request | Saved on the server first (`PUT /library/parts/{id}`), which changes the user's stored choice |
| Subtitles | Separate files where the profile allows, else burned in | To test | `subtitles=` burn, sidecar, embedded and others |
| Seeking | In the stream: the playlist covers the whole film and the encoder restarts | Docs say a new stream; to test for HLS | plex-mpv-shim seeks in the stream; to test |
| Close | `DELETE /Videos/ActiveEncodings` | Same | `transcode/universal/stop` |
| Token | In the returned address; strip it and use the header | To test | To test in headers, segments included |

Jellyfin also: ends an HLS transcode after 60 seconds without a request or report (Matinee reports every 10), and plays a
file under the limit as the original, which is what we want. Reports must send `PlaySessionId` and the real `PlayMethod`
in place of today's fixed `DirectPlay`.

## Approaches

- **A neutral "open a stream" step (picked).** The server's answer says what it delivers and what it can do; the core
  follows it. The first version is slightly larger, because the answer covers cases Jellyfin doesn't need.
- **Jellyfin's model in the core.** Quickest and close to Emby, but Plex would have to imitate device profiles.
- **The simplest way for every server:** always burn in subtitles and reopen on each seek. Uniform, but slow even where
  the server does better.

## Order of work

**1. A throwaway test, after 1.0.** Real servers in Podman on the owner's PC, never the owner's own server. Jellyfin
first, then Emby and Plex. Ask the owner before downloading images; Plex needs them to sign in. Answer, with
Matinee's libmpv:

- Do far seeks work inside the stream, forwards and backwards? How long do they take?
- Does the token work in the header alone, for playlists, segments and subtitles?
- Do text, styled (ASS, with fonts) and picture (PGS) subtitles arrive, in time with the picture?
- Is the position right when a stream opens in the middle?
- How long does a slow, software-only encode take to start, with 4K HDR among the files?
- Does closing end the server's work?
- How much do the previews of a 4K file with a high bitrate read, and does filling them on a limited connection make the
  video stall? If it does, fill more slowly at lower qualities before giving up the fill.

Correct the contract and the table above with the answers before building.

**2. PR one: the contract and Jellyfin.** Original goes through the new step with no visible change; converted streams
work underneath.

**3. PR two: the menu, the setting, the info row and the messages**, with the texts below.

## Behaviours to prove

- Original sends the server the same requests as today.
- Changing quality keeps position, pause, tracks and speed, and doesn't mark the item watched.
- A failed change returns to the previous quality.
- Quick repeated changes end on the last one, with no other stream left open.
- Every way out closes the stream, a change still under way included.
- A track the stream doesn't hold reopens it; one it holds doesn't.
- A stream that needs a new one to seek gets it, and one whose clock starts at zero shows the right position. A fake
  server proves this, since Jellyfin may never do it.
- Previews still fill while the stream is converted, from the original file, and give way when playback runs short.
- The token never shows in an address, log or message.

The fake server of `drive-with-fake-server` needs a converted stream, so the menu can be tried in the running app.

## Texts to change

"Never transcodes" is said in the README (introduction and known limits), the guide, the comments on `IMediaServer` and
`JellyfinServer`, and the website (`Ticket.astro`, `site.ts`, `docs/design.md`). The new line: Matinee plays the original
file unless you ask for a lower quality. The website changes when the release with this feature is out.

## Known limits

- The owner's server can't transcode, so their everyday use won't find problems here.
- Styled subtitles may lose their fonts, and burned-in ones ignore Matinee's subtitle size and delay.
- HDR converted to a lower quality depends on the server's tone mapping settings.

## Left to the builder

- Where the Quality menu sits in the player's bar, keeping keyboard and gamepad navigation.
- The exact quality steps, if the test suggests better ones.
- The longer time limits for converted streams.
