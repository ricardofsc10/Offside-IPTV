# Third-party notices

Offside IPTV is licensed under the GNU General Public License v3.0 (see [LICENSE](LICENSE)).
It includes the following components, each under its own licence.

| Component | Licence |
| --- | --- |
| [Jellyfin Media3 FFmpeg decoder](https://github.com/jellyfin/jellyfin-androidx-media) (`org.jellyfin.media3:media3-ffmpeg-decoder`) | GPL-3.0 |
| [FFmpeg](https://ffmpeg.org), bundled inside the Jellyfin decoder | LGPL-2.1-or-later / GPL, depending on the build. The Jellyfin repository publishes the build configuration and source. |
| [AndroidX](https://developer.android.com/jetpack/androidx): Compose, Compose for TV, Activity, Lifecycle, DataStore, Room, Paging | Apache-2.0 |
| [AndroidX Media3](https://github.com/androidx/media): ExoPlayer, HLS, OkHttp data source | Apache-2.0 |
| [Kotlin](https://kotlinlang.org), [kotlinx.coroutines](https://github.com/Kotlin/kotlinx.coroutines), [kotlinx.serialization](https://github.com/Kotlin/kotlinx.serialization) | Apache-2.0 |
| [OkHttp](https://square.github.io/okhttp/) | Apache-2.0 |
| [Coil](https://coil-kt.github.io/coil/) | Apache-2.0 |
| [ZXing core](https://github.com/zxing/zxing) | Apache-2.0 |
| [Barlow Semi Condensed](https://github.com/jpt/barlow) font by Jeremy Tribby | SIL Open Font License 1.1, full text in [docs/OFL-Barlow.txt](docs/OFL-Barlow.txt) |

Test-only dependencies (JUnit, kXML2, MockWebServer, AndroidX Test) are not part of the app.

## Windows version

The Windows version (`windows/`) includes these components as well:

| Component | Licence |
| --- | --- |
| [mpv](https://mpv.io) (`libmpv-2.dll`, from the [shinchiro builds](https://github.com/shinchiro/mpv-winbuild-cmake)), with the FFmpeg, libplacebo and other libraries built into it | GPL-2.0-or-later. The build configuration and the sources are published in the shinchiro repository. |
| [.NET](https://github.com/dotnet/runtime) runtime and WPF | MIT |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) | MIT |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) | Apache-2.0 |
| [QRCoder](https://github.com/codebude/QRCoder) | MIT |
| Barlow Semi Condensed, the same font files as the Android app | SIL Open Font License 1.1 |

Test-only dependencies (xUnit, Microsoft.NET.Test.Sdk) are not part of the app.

## Samsung TV version

The Samsung TV version (`tizen/`) includes only the Barlow Semi Condensed font listed above, with its
licence. esbuild (MIT) is used to build it and is not part of the app.
