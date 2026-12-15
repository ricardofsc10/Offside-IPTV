The first Windows release of Offside IPTV, an IPTV player made for watching live sport as close to
real time as the stream allows. It plays live channels, movies and series from your own Xtream
account or M3U link. Free and open source (GPL-3.0), with no ads and no tracking.

Offside doesn't come with channels, playlists or accounts. You need a subscription from an IPTV
provider.

![Live matches on the start screen](https://raw.githubusercontent.com/ricardofsc10/Offside-IPTV/main/docs/screenshots/windows-start.png)

## What's included

The same features as the Android TV app 0.4.1, adapted to a PC:

- Live TV with low delay: three latency modes, buffer recovery and automatic reconnects.
- Movies and series, with continue watching, favorites, seasons and episodes, and audio and
  subtitle selection.
- Program guide (XMLTV), with a "Live now" row of current matches.
- Several accounts, each with its own favorites, progress, category order and guide.
- Xtream login or M3U link.
- English, Portuguese and Arabic.
- Optional diagnostics, off by default. A report opens in your email or on GitHub, with no account
  details.

On Windows specifically:

- Keyboard and mouse controls: ↑ ↓ change channel, the mouse wheel changes the volume, F or a
  double-click toggles full screen, Esc goes back. The full list is in the
  [Windows README](https://github.com/ricardofsc10/Offside-IPTV/blob/main/windows/README.md#keyboard-and-mouse).
- Video is played by mpv, decoded on the graphics card and drawn with Direct3D 11.
- The monitor's refresh rate follows the channel (50 Hz for a 50 fps broadcast, for example).
- When another application is running full screen, the player lowers its graphics card and CPU
  usage and leaves the refresh rate alone.
- Accounts are encrypted with your Windows user account.

## Install

Requires Windows 10 (version 1809 or later) or Windows 11, 64-bit.

1. Download `Offside-IPTV-windows-0.1.0.zip` below.
2. Unzip it to any folder and run `Offside.exe`. There is no installer.

The app isn't signed, so SmartScreen may show a warning. Choose **More info**, then
**Run anyway**. This zip was built from the source code in this repository by GitHub Actions.

## Problems and ideas

Email **offsideiptv@gmail.com**, no GitHub account needed, or open an issue here. Never send your
server address, username, password or M3U link.

---

*Em português:* a primeira versão do Offside IPTV para Windows 10 e 11, com as mesmas funções da
app para Android TV, controlada com teclado e rato. Descarrega o zip, extrai-o e abre o
`Offside.exe`. Problemas ou ideias: offsideiptv@gmail.com.
