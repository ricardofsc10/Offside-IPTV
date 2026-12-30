# Offside IPTV

An IPTV player for Android TV, Fire TV, Samsung TVs and Windows, made for watching live sport as close to real
time as the stream allows. It plays live channels, movies and series from your Xtream account or
M3U link.

Offside doesn't come with channels, playlists or accounts. You need a subscription from an IPTV
provider, and you should only use it with content you have the right to watch.

**Download:** [Android TV and Fire TV](#android-tv-and-fire-tv) · [Windows](#windows) ·
[Samsung TV](#samsung-tv)

*Em português:* um leitor IPTV para Android TV, Fire TV, TVs Samsung e Windows, feito para ver desporto em
direto com o mínimo de atraso. Não traz canais nem listas: usa a conta Xtream ou o link M3U do teu
fornecedor. Na TV, instala-se pelo Downloader com o código **9183430**. No Windows, descarrega o
zip das [versões para Windows](../../releases?q=windows&expanded=true). Nas TVs Samsung ainda só se
instala em [modo de programador](tizen/README.md).

## Screenshots

Every channel, match and title below is made up: the screenshots use the synthetic data from
[`tools/fake_xtream.py`](tools/fake_xtream.py).

**Windows**

| | |
| --- | --- |
| ![Live matches on the start screen](docs/screenshots/windows-start.png) | ![A live channel](docs/screenshots/windows-player.png) |
| ![Channels by category, with the guide](docs/screenshots/windows-channels.png) | ![Movies](docs/screenshots/windows-movies.png) |

**Android TV**

| | |
| --- | --- |
| ![Live matches on the start screen](docs/screenshots/live-now.png) | ![Movies by category](docs/screenshots/movies.png) |
| ![Signing in](docs/screenshots/sign-in.png) | ![Settings](docs/screenshots/settings.png) |

## Live delay

When a live channel opens, the server first sends the seconds it has buffered, and a player that
plays all of them starts behind the live point. Offside reads the MPEG-TS stream itself, drops that
backlog and starts playing near the live point.

While you watch, a low buffer slows playback down by 4% until it recovers, instead of stopping to
rebuffer. If the stream stalls anyway, the app reconnects to the live point. Three latency modes
let you trade delay for stability on weaker connections.

## Features

- Live TV, movies and series, with favorites, continue watching, seasons and episodes, and audio
  and subtitle selection.
- Program guide (XMLTV), with what's on now and next and a "Live now" row of current matches.
- Several accounts. Each one keeps its own favorites, progress, hidden and reordered categories,
  and guide.
- Sign in with server, username and password, or with your provider's M3U link.
- English, Portuguese and Arabic, with a right-to-left layout for Arabic.
  [Translations are welcome](CONTRIBUTING.md#translating-the-app).
- Optional diagnostics that you can send yourself when something goes wrong. See
  [Privacy](#privacy).

## Install

### Android TV and Fire TV

Requires Android 9 or later, for example an Nvidia Shield, a Chromecast with Google TV or a Xiaomi
Mi TV Stick. Fire TV devices on Fire OS 7 and 8 are supported: the app needs no Google services. It
has been tested on Android TV 11, which Fire OS 8 is based on, but not yet on a Fire TV device, so
reports are welcome.

1. Install **Downloader** from your TV's app store.
2. Open it and enter the code **`9183430`**, or **`is.gd/offsideiptv`**. Both download the latest
   version from [Releases](../../releases/latest).
3. Allow Downloader to install apps when Android asks.
4. Open Offside and sign in with your provider's details, or choose **M3U link** and paste your
   provider's link.

You can also download `offside-iptv.apk` from [Releases](../../releases/latest) and install it with
`adb install`.

Android may warn that the app is from an unknown source or that Play Protect hasn't scanned it.
This happens with any app installed outside the store. Choose **Install anyway**. Each release is
built from this repository by [GitHub Actions](../../actions/workflows/release.yml).

### Windows

Requires Windows 10 (version 1809 or later) or Windows 11, 64-bit.

1. Download `Offside-IPTV-windows-….zip` from the
   [Windows releases](../../releases?q=windows&expanded=true).
2. Unzip it to any folder and run `Offside.exe`. There is no installer.

The app isn't signed, so SmartScreen may show a warning. Choose **More info**, then
**Run anyway**. Each zip is built from this repository by
[GitHub Actions](../../actions/workflows/windows.yml).

The Windows version has the same features as the TV app, with keyboard and mouse controls and
video decoded and drawn on the graphics card through [mpv](https://mpv.io). See
[windows/README.md](windows/README.md) for the controls and the differences from the TV app.

### Samsung TV

Requires a Samsung TV from 2019 or later (Tizen 5.0). It isn't in the Samsung store yet: for now you
need a computer to install it in developer mode, as described in
[tizen/README.md](tizen/README.md#install-on-a-tv-in-developer-mode).

This is a lighter version: live channels with what's on now and next, movies, series, favorites,
search, continue watching, audio and subtitle selection, and reordered and hidden categories, for one
Xtream account, in English and Portuguese. It doesn't have the low-delay mode or the full guide.

## Privacy

- Account details stay on the device, encrypted: with the Android Keystore on the TV and with your
  Windows user account (DPAPI) on a PC. The Samsung TV version keeps them in its own storage on the
  TV, not encrypted, and has [its own privacy policy](docs/privacy-samsung.md).
- The app never logs server addresses or credentials.
- Diagnostics, on Android TV and Windows, are off by default. If you turn on *Keep diagnostics*, the app keeps playback
  sessions, a short event log and crash reports on the device, with addresses, IPs and account
  details removed. Turning diagnostics off deletes them.
- Nothing is sent unless you choose to. *Send diagnostics* shows the exact text first, then opens
  it as a prefilled email or GitHub issue.

## Reporting a problem

Turn on *Keep diagnostics* in Settings, reproduce the problem, then use *Send diagnostics*. On the
TV, a QR code opens the report on your phone. On Windows, the report opens in your email or on
GitHub.

You can also [open an issue](../../issues/new/choose) or email
[offsideiptv@gmail.com](mailto:offsideiptv@gmail.com) if you don't have a GitHub account.

Never send your server address, username, password or M3U link.

## Building

### Android

You need JDK 21 and the Android SDK. Set the SDK path in `local.properties`, then run:

```bash
./gradlew assembleDebug
```

Release builds are signed with the key described in `keystore.properties`. Both files stay out of
Git.

### Windows

See [windows/README.md](windows/README.md#building).

### Samsung TV

See [tizen/README.md](tizen/README.md#development).

### Commit hook

The repository has a commit hook that blocks credentials and local files. Turn it on with:

```bash
git config core.hooksPath .githooks
```

To also block your own details, add one value per line to `.githooks/denylist.local`, for example
your server or username. Git ignores that file.

## Tests

```bash
./gradlew testDebugUnitTest            # parsing and rules, on the computer
./gradlew connectedDebugAndroidTest    # database and sync, on a device connected by ADB
dotnet test windows/tests/Offside.Core.Tests
cd tizen && npm test && npm run test:app # Samsung version, the second one in a browser
```

[`tools/fake_xtream.py`](tools/fake_xtream.py) serves synthetic channels, movies, series and a
guide, so you can try the app without a real account. Usage is at the top of the file.
[`tools/sessions.py`](tools/sessions.py) summarizes the diagnostic session files copied from a
device.

## License

GPL-3.0. See [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## How this was built

Built with the help of an AI coding assistant (Claude Code).
