# Offside IPTV for Windows

The Windows version of Offside IPTV, for a PC with keyboard and mouse. It has the same features as
the TV app: live channels with low delay, favorites, the program guide, the "Live now" row,
movies and series with resume, several accounts, and English, Portuguese and Arabic.

It is a native app written in C# with WPF. Video is played by [mpv](https://mpv.io), decoded on the
graphics card and drawn with Direct3D 11.

![Live matches on the start screen](../docs/screenshots/windows-start.png)

## Install

Requires Windows 10 (version 1809 or later) or Windows 11, 64-bit.

1. Download `Offside-IPTV-windows-….zip` from the
   [Windows releases](https://github.com/ricardofsc10/Offside-IPTV/releases?q=windows&expanded=true).
2. Unzip it to any folder and run `Offside.exe`. There is no installer and nothing else to install.

The app isn't signed, so SmartScreen may show a warning. Choose **More info**, then
**Run anyway**. Each zip is built from this repository by
[GitHub Actions](https://github.com/ricardofsc10/Offside-IPTV/actions/workflows/windows.yml).

### Where your data is kept

| Folder | Contents |
| --- | --- |
| `%APPDATA%\Offside IPTV` | Accounts and settings. Accounts are encrypted with your Windows user account (DPAPI), so another user or another PC can't read them. |
| `%LOCALAPPDATA%\Offside IPTV` | Channel lists, guide, artwork cache and diagnostics. |

Updating means replacing the app's folder: your data stays where it is. To uninstall, delete the
app's folder and these two.

The Microsoft Store version keeps the same files in its own package folder, and Windows deletes
them when you uninstall it.

## Keyboard and mouse

| Action | Keys and mouse |
| --- | --- |
| Select | Click or Enter |
| Back | Esc, Backspace or the mouse's back button |
| Options (long press on the TV) | Right-click or the Menu key |
| Move around | Arrow keys and Tab |
| Next or previous channel | ↑ ↓, Page Up, Page Down |
| Volume | Mouse wheel, + and −. M mutes |
| Full screen | F, F11 or double-click |
| Channel information and stats | I |

In movies and series, Space pauses and ← → skip back and forward. Holding them skips further.
↓ or a right-click opens the picture, audio and subtitle options, and you can click the progress
bar to jump.

## Differences from the TV app

- **Refresh rate.** The monitor switches to a refresh rate that matches the channel, for example
  50 Hz for a 25 or 50 fps broadcast, and switches back when you leave the player. A PC can't
  switch without a brief blank screen, so the TV's "Only if seamless" option means "Off" here.
- **Hardware decoding** replaces the TV's tunneling option. Turn it off only if the picture shows
  glitches.
- **Minimizing** the window closes the stream, as pressing Home does on the TV, so it doesn't use
  one of your provider's connections. Restoring the window opens it again.
- **Diagnostic report.** Besides the QR code, the report can be opened in your email app or on
  GitHub, or copied.

## Performance

Video is decoded by the graphics card's video engine, so playback uses little CPU, and a single
player is reused when you change channel.

When another application is running full screen on any monitor, Offside reduces its own load until
that application closes or leaves full screen:

- mpv switches to its lightest scaling settings, so each frame needs less work from the graphics
  card.
- The monitor's refresh rate isn't changed, since a mode change makes Windows reconfigure every
  display.
- The process runs at normal priority instead of above normal.

## How live delay is kept low

The app reads the MPEG-TS stream itself instead of letting the player open the URL. When a channel
opens, the server sends what it has buffered as fast as it can. The app drops that backlog, keeps
only the last few seconds and passes them to mpv, so the picture starts near the live point. While
you watch, a low buffer slows playback down by 4% until it recovers, instead of stopping. If the
stream stalls anyway, the app reconnects to the live point.

## Building

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
pwsh windows/tools/get-mpv.ps1          # downloads libmpv-2.dll into windows/mpv (needs 7-Zip)
dotnet test windows/tests/Offside.Core.Tests
dotnet run --project windows/src/Offside.App
```

`dotnet publish windows/src/Offside.App -c Release` builds the self-contained `Offside.exe`.

The solution has three projects:

- `Offside.Core`: everything that isn't on screen, and runs anywhere .NET runs: the Xtream client,
  the database (the same SQLite schema as the Android app), the guide, the playback rules,
  diagnostics and the texts.
- `Offside.App`: the Windows app. `Mpv/` talks to libmpv, `Player/` has the live and on-demand
  playback, `Win32/` has the display modes and the video window, and `Screens/` has one folder per
  area of the app.
- `Offside.Core.Tests`: xUnit tests, ported from the Android unit tests.

The texts come from the Android app's `strings.xml` files. `windows/strings` only has the texts
that are different on a PC, such as the key names.

### Microsoft Store package

`windows/tools/make-msix.ps1` turns the published app into an unsigned MSIX package: the manifest
and the logos are in `windows/package`, and the Store signs the package when it publishes it. The
*Windows* workflow builds it on every run (artifact `offside-windows-store`), installs it in
developer mode and checks that the app starts. The package identity (`STORE_IDENTITY_NAME`,
`STORE_PUBLISHER` and `STORE_PUBLISHER_DISPLAY_NAME` in the workflow) is copied from Partner Center
(the app > Product identity). The logos are drawn by
`windows/tools/make-store-assets.py`, and the Store listing text is in
[`docs/store/listing.md`](../docs/store/listing.md).

`windows/tools/screenshots.ps1` takes the screenshots in this README with the synthetic data from
`tools/fake_xtream.py`. The *Windows screenshots* workflow runs it on GitHub Actions.
