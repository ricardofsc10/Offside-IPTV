# Privacy policy

Offside IPTV is a video player. It does not include channels, movies or series, and it has no
servers of its own: everything it plays comes from the IPTV provider you sign in to.

This page is about the Android TV, Fire TV and Windows versions. The Samsung TV version has
[its own](docs/privacy-samsung.md).

## What the app keeps, and where

- **Your provider account** (server address, username, password and the optional guide address)
  stays on your device, encrypted: with the Android Keystore on Android TV and Fire TV, and with
  your Windows user account (DPAPI) on Windows.
- **Channel lists, the TV guide, artwork and your favorites** are downloaded from your provider
  and kept on the device so the app opens quickly.
- **Diagnostics** are off by default. If you turn on *Keep diagnostics*, the app keeps playback
  sessions, a short event log and crash reports on the device, with addresses, IPs and account
  details removed. Turning diagnostics off deletes them.

## What the app sends

- The app connects only to your provider and to the guide address you enter. It has no
  analytics, no ads and no tracking.
- The app never sends diagnostics on its own. *Send diagnostics* shows you the exact text first,
  then opens it as an email or a GitHub issue that you send yourself.

## Removing your data

Remove the account in Settings, or uninstall the app. On Android TV, Fire TV and with the
Microsoft Store version, uninstalling deletes everything above. The portable Windows version keeps
it in `%APPDATA%\Offside IPTV` and `%LOCALAPPDATA%\Offside IPTV`: delete those two folders too.

## Contact

Questions about privacy: open an issue at https://github.com/ricardofsc10/Offside-IPTV/issues.
