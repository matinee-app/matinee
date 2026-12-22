# Third-party notices

Matinee is released under the GNU General Public License, version 3 or later (see `LICENSE`). This package also contains the
third-party components below. Each one's full licence text is in the `licenses` folder next to this file.

| File in the package | Component | Licence | Licence text |
|---|---|---|---|
| `libmpv-2.dll` | libmpv (with FFmpeg and other libraries built in) | GPL-3.0-or-later | `LICENSE` |
| `Avalonia*.dll` | Avalonia | MIT | `licenses/Avalonia-MIT.txt` |
| `av_libglesv2.dll` | ANGLE | BSD-3-Clause | `licenses/ANGLE.txt` |
| `CommunityToolkit.Mvvm.dll` | CommunityToolkit.Mvvm | MIT | `licenses/CommunityToolkit.Mvvm-License.md`, `licenses/CommunityToolkit.Mvvm-ThirdPartyNotices.txt` |
| `SkiaSharp.dll` | SkiaSharp | MIT | `licenses/SkiaSharp-LICENSE.txt` |
| `libSkiaSharp.dll` | Skia and the libraries it includes | BSD-3-Clause and others | `licenses/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt` |
| `HarfBuzzSharp.dll` | HarfBuzzSharp | MIT | `licenses/HarfBuzzSharp-LICENSE.txt` |
| `libHarfBuzzSharp.dll` | HarfBuzz | MIT ("Old MIT") | `licenses/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt` |
| `MicroCom.Runtime.dll` | MicroCom | MIT | `licenses/MicroCom-MIT.txt` |
| `Tmds.DBus.Protocol.dll` | Tmds.DBus | MIT | `licenses/Tmds.DBus-MIT.txt` |
| `SDL3.dll` | SDL | zlib | `licenses/SDL3-LICENSE.txt` |
| `SDL3-CS.dll` | SDL3-CS | MIT | `licenses/SDL3-CS-MIT.txt` |
| `msquic.dll` | MsQuic (part of the .NET runtime) | MIT | `licenses/dotnet-THIRD-PARTY-NOTICES.txt` |
| `System.*.dll`, `Microsoft.*.dll`, `coreclr.dll`, … | .NET runtime | MIT | `licenses/dotnet-LICENSE.txt`, `licenses/dotnet-THIRD-PARTY-NOTICES.txt` |

## libmpv

- **What:** mpv's client library, built by [shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake),
  release `20261111` (asset `mpv-dev-x86_64-20261111-git-bcde6b93cc.7z`).
  - mpv `v0.42.0-38-gbcde6b93c`, commit `bcde6b93cc`.
  - FFmpeg `N-128766-gcd4e96eb3`.
  - Other libraries built in include x264, x265, dav1d, libass, libplacebo, rubberband, libdvdnav and libbluray.
- **Licence:** **GNU General Public License, version 3 or later.**
  - mpv is built in its GPL configuration.
  - The FFmpeg inside it is configured with `--enable-gpl --enable-version3`.

  The full text is in `LICENSE`, the same licence as Matinee's own.
- **What this means for this package:**
  - Matinee and libmpv are both GPL-3.0-or-later, so the package as a whole is too.
  - You may replace `libmpv-2.dll` with your own build.
- **Source code:**
  - mpv: <https://github.com/mpv-player/mpv>, commit `bcde6b93cc`.
  - The build recipe: <https://github.com/shinchiro/mpv-winbuild-cmake>, tag `20261111`. It names each bundled library's repository, but several are built from their main branch as of the build date rather than a fixed version.
  - FFmpeg: <https://git.ffmpeg.org/ffmpeg.git>, commit `cd4e96eb3`.
  - Copies of mpv's source at that commit and of the build recipe are kept next to the DLL in this repository's
    [`deps-libmpv-20261111`](https://github.com/matinee-app/matinee/releases/tag/deps-libmpv-20261111) release.
  - The other bundled libraries come from the repositories the recipe names. Several were built from their main branch
    as it stood on 2026-11-11, and the build doesn't record those exact revisions, so their source is available from
    those repositories rather than as an exact copy.

## Avalonia

Copyright (c) 2013-2026 The AvaloniaUI Project. MIT License, `licenses/Avalonia-MIT.txt`.

## ANGLE

Copyright 2018 The ANGLE Project Authors. BSD-3-Clause, `licenses/ANGLE.txt`. Shipped as Avalonia's
`av_libglesv2.dll`.

## CommunityToolkit.Mvvm

(c) .NET Foundation and Contributors. MIT License, `licenses/CommunityToolkit.Mvvm-License.md`, plus
`licenses/CommunityToolkit.Mvvm-ThirdPartyNotices.txt`.

## SDL

Copyright (C) 1997-2026 Sam Lantinga. zlib License, `licenses/SDL3-LICENSE.txt`. Reads gamepads; built by the SDL3-CS
project.

## SDL3-CS

Copyright (c) 2024 ppy Pty Ltd. MIT License, `licenses/SDL3-CS-MIT.txt`.

## SkiaSharp

Copyright (c) Microsoft Corporation. MIT License, `licenses/SkiaSharp-LICENSE.txt`.

## Skia

Skia (BSD-3-Clause, Copyright Google Inc.) and the libraries built into `libSkiaSharp.dll`. Their notices and licence
texts are in `licenses/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt`.

## HarfBuzzSharp

Copyright (c) Microsoft Corporation. MIT License, `licenses/HarfBuzzSharp-LICENSE.txt`.

## HarfBuzz

HarfBuzz, as built into `libHarfBuzzSharp.dll`. Its notice and licence text are in
`licenses/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt`.

## MicroCom

Copyright (c) 2021 Nikita Tsukanov. MIT License, `licenses/MicroCom-MIT.txt`.

## Tmds.DBus

Copyright (c) Tom Deseyn. MIT License, `licenses/Tmds.DBus-MIT.txt`.

## MsQuic

Copyright (c) Microsoft Corporation. MIT License. It ships as part of the .NET runtime; its notice is in
`licenses/dotnet-THIRD-PARTY-NOTICES.txt`.

## .NET runtime

Copyright (c) .NET Foundation and Contributors. MIT License, `licenses/dotnet-LICENSE.txt`. Third-party notices are
in `licenses/dotnet-THIRD-PARTY-NOTICES.txt`.
