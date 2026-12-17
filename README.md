# FotoZoom

A fast, borderless photo viewer for Windows by **Sandy Mind**.

Photos open with a smooth zoom-in animation on a transparent full-screen layer — no window chrome, just the photo. Scroll to zoom exactly where the pointer is, drag to pan, click outside the photo to close.

## Features

- **Borderless viewer** — transparent background (optional dim), soft shadow, opens on the monitor under the cursor.
- **Pointer-anchored zoom** — mouse wheel zooms around the pointer; double-click toggles fit / 100%.
- **Animated GIF** playback.
- **Toolbar** (appears when the cursor nears the bottom): zoom to ratio, zoom in/out, previous / slideshow / next, rotate left/right, star, delete, more options (print, open with, email, show in folder, settings).
- **Filmstrip** of thumbnails for the whole folder (uses the Windows thumbnail cache).
- **Non-destructive rotate and star** — stored in FotoZoom's own data, your files are never rewritten.
- **Delete to Recycle Bin** with an optional confirmation.
- **Slideshow styles**
  - *Normal* — in the viewer window
  - *Ken Burns* — full-screen slow zoom and pan with crossfades
  - *Photo Frame* — framed photo over a blurred backdrop of its own colours
  - *Photo Table* — prints tossed onto a wooden table, piling up
  - *Music Rhythm* — Ken Burns that changes photos on the beat of whatever music is playing
  - Optional background music: resumes your last YouTube / Spotify track and pauses it again when the slideshow ends.
  - Zoom stays within each photo's resolution (Sharp / Balanced / Fill screen), black or transparent background.
- **Windows screensaver** — any slideshow style over a folder of your choice (subfolders, shuffle, interval), with a black, live-desktop or wallpaper background. Installing it asks once for admin rights so it appears in Windows' Screen Saver settings.

## Keyboard

| Key | Action |
| --- | --- |
| Esc | Stop slideshow / close |
| → ↓ PgDn Space | Next photo |
| ← ↑ PgUp Backspace | Previous photo |
| + / − | Zoom in / out |
| 0 / 1 | Fit / 100% |
| Ctrl+R / Ctrl+Shift+R | Rotate clockwise / counter-clockwise |
| S | Star |
| F5 | Slideshow |
| D | Dim background |
| Delete | Move to Recycle Bin |
| Ctrl+P | Print |

## Install

Download `FotoZoom-Setup-x.y.z.exe` from [Releases](https://github.com/sandymind/fotozoom/releases). Requires Windows 10 (1803) or later — no extra runtime needed (.NET Framework 4.7.2 is built in).

The installer adds FotoZoom to *Open with* and the image right-click menu; pick it as the default photo viewer in *Settings → Apps → Default apps* if you like.

## Build

```powershell
.\installer\build.ps1
```

Needs the .NET SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php). Output: `installer\Output\FotoZoom-Setup-<version>.exe`.

---

© 2026 Sandy Mind
