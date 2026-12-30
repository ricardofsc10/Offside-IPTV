# Offside IPTV for Samsung TVs (Tizen)

A player for your own Xtream Codes account: live channels, movies and series, with favorites, search,
what's on now and next, continue watching, audio and subtitle selection, and categories that you can
move and hide. It doesn't include any channels.

Needs Tizen 5.0 or later (TVs from 2019 on). It isn't in the Samsung store yet.

## Install on a TV in developer mode

About an hour the first time. You need:

- A Windows, macOS or Linux computer on the **same network** as the TV.
- A free Samsung account.
- [Tizen Studio](https://developer.samsung.com/smarttv/develop/getting-started/setting-up-sdk/installing-tv-sdk.html)
  with IDE, which includes Java.
  In its Package Manager, check that **Web CLI** is installed, and install the TV Extensions and the
  Samsung Certificate Extension (2.0.73 or later). If Tizen Studio shows a notice about being
  replaced, continue: it still works.
- `OffsideIPTV_unsigned.wgt`, from the `tizen-v*` release or from `npm run build` (see
  [Development](#development)).

Steps:

1. **TV:** open Apps → App Settings, type `12345`, turn Developer mode on, enter the computer's IP
   address and restart the TV
   ([Samsung's guide](https://developer.samsung.com/smarttv/develop/getting-started/using-sdk/tv-device.html)).
2. **Computer:** in Tizen Studio, open Tools → Device Manager → Remote Device Manager, add the TV by
   its IP address and turn the connection on.
3. **Certificate:** in Tools → Certificate Manager, create a **Samsung** → **TV** profile called
   `offside`. If it offers to migrate an old profile, choose **Cancel**. The privilege level is
   **Public**. It asks you to sign in to your Samsung account and for the TV's DUID: pick the connected TV, or
   type the *Unique Device ID* that the TV shows in Settings → Support → Contact Samsung. Typed, steps
   3 and the signing in step 5 can be done before going to the TV
   ([Samsung's guide](https://developer.samsung.com/smarttv/develop/getting-started/setting-up-sdk/creating-certificates.html)).
   Keep a backup of the author certificate: every update has to be signed with the same one.
4. In Device Manager, right-click the TV and choose **Permit to install applications**.
5. Sign the package and install it. In a terminal, in the folder with the `.wgt` file (Windows, with
   Tizen Studio in its usual folder):

   ```
   C:\tizen-studio\tools\sdb devices
   C:\tizen-studio\tools\ide\bin\tizen package -t wgt -s offside -- OffsideIPTV_unsigned.wgt
   C:\tizen-studio\tools\ide\bin\tizen install -t <TV name> -n OffsideIPTV_unsigned.wgt
   ```

   The first command shows the TV's name, in the last column. The second one signs the same file and
   keeps its name. On macOS and Linux, use `~/tizen-studio/tools/sdb` and
   `~/tizen-studio/tools/ide/bin/tizen`.

Then sign in and run **Settings → Connection test**. Its result has no account details, so it is
safe to share a photo of it.

Later:

- **Update:** repeat step 5 with the new file. You may have to sign in to your account again.
- **Uninstall:** in the TV's Apps, as with any other app.
- **Another TV:** add its DUID to the `offside` profile in Certificate Manager, with the same author
  certificate, and repeat all the steps with that TV.
- **The computer can't connect any more:** its IP address may have changed. Repeat step 1.

## Development

Needs Node 22 or later and Python 3.

```
npm install
npm test            # API, focus, player and progress
npm run test:app    # the whole app in a browser, with the remote's keys
python3 ../tools/fake_xtream.py --showcase   # in another terminal
npm run dev         # http://localhost:8097, server localhost:8097, test / test
npm run images      # the icon and the store images
node tests/monkey.mjs --seeds 1-20 --faults  # random keys and network failures, after a build
```

- `CHROME=/path/to/chrome npm run test:app` picks the browser. Chromium 63 is the engine of the
  2019 TVs.
- In a browser, `dev/avplay-mock.js` replaces Samsung's AVPlay. It isn't in the package.
- `npm run build` writes `dist/` and an unsigned `.wgt`. The version comes from `package.json`.
- The lists are kept in IndexedDB and read in a worker (`src/library-core.js`), so a list with 50,000
  movies doesn't block the screen. They update by themselves after 12 hours, or in Settings.

## Signing on GitHub

The *Samsung TV* workflow builds and tests every change. On a `tizen-v*` tag, or when started by hand,
it also signs the package if the repository has these secrets (Settings → Secrets and variables →
Actions):

| Secret | Value |
| --- | --- |
| `TIZEN_AUTHOR_P12` | `author.p12` in base64 |
| `TIZEN_AUTHOR_PASSWORD` | Its password |
| `TIZEN_DISTRIBUTOR_P12` | `distributor.p12` in base64 |
| `TIZEN_DISTRIBUTOR_PASSWORD` | Its password |

Certificate Manager creates both files with the `offside` profile, in the `SamsungCertificate/offside`
folder of your user folder. To copy one in base64 on Windows, in PowerShell:

```
[Convert]::ToBase64String([IO.File]::ReadAllBytes("$HOME\SamsungCertificate\offside\author.p12")) | Set-Clipboard
```

The store texts and images are in [`docs/store/samsung`](../docs/store/samsung/README.md).
