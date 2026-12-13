# Offside IPTV for Windows

The same app as the TV version, for a Windows PC with keyboard and mouse: live channels with
the lowest delay the server allows, favourites, the programme guide, "Sport now", movies and
series with resume, several accounts, Portuguese, English and Arabic.

It's a native app (C# and WPF) with [mpv](https://mpv.io) as the video player. The video is decoded
on the graphics card and drawn with Direct3D 11, so it uses little CPU and plays smoothly at 50 or
60 frames per second.

## Install

Windows 10 (version 1809 or later) or Windows 11, 64-bit.

1. Download `Offside-IPTV-windows-….zip` from [Releases](../../../releases) (the releases named "Windows").
2. Unzip it into any folder and run `Offside.exe`. Nothing is installed.

Windows SmartScreen may warn that the app is unknown, because it isn't signed. Choose
**More info → Run anyway**. Every zip is built from this source code by
[GitHub Actions](../../../actions/workflows/windows.yml).

Your accounts are stored in `%APPDATA%\Offside IPTV`, encrypted with your Windows user account
(DPAPI): another user, or another PC, can't read them. The channel lists, artwork and diagnostics
are in `%LOCALAPPDATA%\Offside IPTV`. To remove the app, delete its folder and those two.

## Keyboard and mouse

| On the TV remote | On the PC |
| --- | --- |
| OK | Click, or Enter |
| Back | Esc, Backspace, or the mouse's back button |
| Long press | Right-click (or the Menu key) |
| Arrows | Arrows and Tab |
| Channel up and down | ↑ ↓, Page Up and Page Down |
| | Wheel or + and −: volume. M: mute |
| | F, F11 or double-click: full screen |
| | I: show the channel information and stats again |

In movies and series: Space pauses, ← and → skip (hold them to skip further), and ↓ or a
right-click opens picture, audio and subtitles. You can also click the progress bar.

## Differences from the TV version

- **Refresh rate:** the monitor switches to a rate that matches the channel (50 Hz for a 25 or
  50 fps match, for example) and switches back when you leave the player or minimise the window.
  "Only if seamless" isn't possible on a PC, so that option means "Off".
- **Hardware decoding** replaces the TV's "tunneling" option. Turn it off only if the picture has
  glitches.
- **Minimising** the window closes the stream, like pressing Home on the TV, so it doesn't count
  against your provider's connection limit. Restoring the window opens it again.
- **Diagnostic report:** besides the QR code, you can open the report directly in your email or on
  GitHub, or copy the text.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
pwsh windows/tools/get-mpv.ps1          # downloads libmpv-2.dll into windows/mpv (needs 7-Zip)
dotnet test windows/tests/Offside.Core.Tests
dotnet run --project windows/src/Offside.App
```

`dotnet publish windows/src/Offside.App -c Release` makes the self-contained `Offside.exe`.

The code is in three projects:

- `Offside.Core`: everything that isn't on screen, and runs anywhere .NET runs: the Xtream client,
  the database (the same SQLite schema as the Android app), the guide, the playback rules,
  diagnostics and the texts. The tests cover it.
- `Offside.App`: the Windows app. `Mpv/` talks to libmpv, `Player/` has the live and movie playback
  logic, `Win32/` has the display modes and the video window, `Screens/` has one folder per area.
- `Offside.Core.Tests`: xUnit tests, ported from the Android unit tests.

The texts come from the Android app's `strings.xml` files. `windows/strings` only has the texts
that are different on a PC, like the keys.

## How live delay is kept low

Like the TV app, the app reads the MPEG-TS stream itself instead of letting the player open the
URL. When a channel opens, the server sends what it has buffered as fast as it can. The app reads
that backlog, keeps only the last few seconds and gives those to mpv, so the picture starts near
the live point. While you watch, if the buffer gets low, playback slows down by 4% until it
recovers, instead of stopping. If it stops anyway, the app reconnects to the live point.

## Watching while you play a game

The app notices when another program, such as a game, fills a screen, and switches to a lighter
mode until that window closes:

- mpv uses its simplest scaling (its "fast" profile), so each frame needs less work from the
  graphics card and waits less behind the game. Video decoding already runs on the part of the card
  that is dedicated to video, which games don't use.
- The monitor's refresh rate isn't changed, because changing it makes Windows reconfigure every
  monitor and can make a full-screen game flicker or leave full screen.
- The app's process priority stays at Normal instead of Above normal, so the game keeps the CPU.

Clicking the app to change channel doesn't end the lighter mode. It ends when the game's window
closes or no longer fills its screen.
