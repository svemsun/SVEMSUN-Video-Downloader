# Third-party notices

Release packages of SVEMSUN Video Downloader bundle the following unmodified third-party programs.
They are renamed (prefix `SVEMSUN-`) only so the app can find them; their copyrights belong to their
authors and they remain under their own licenses. The full license texts are in
`App\SVEMSUNVideoDownloader64\licenses\` in the release zip and in [`docs/licenses`](docs/licenses).

| Bundled file | Component | License | Source code |
| --- | --- | --- | --- |
| `SVEMSUN-core.exe` | yt-dlp | The Unlicense | https://github.com/yt-dlp/yt-dlp |
| `SVEMSUN-ffmpeg.exe`, `SVEMSUN-ffprobe.exe` | FFmpeg (GPL build from yt-dlp/FFmpeg-Builds) | GPL-3.0 | https://github.com/yt-dlp/FFmpeg-Builds , https://ffmpeg.org/download.html |
| `SVEMSUN-js.exe` | Deno | MIT | https://github.com/denoland/deno |
| `SVEMSUN-bt.exe` | aria2 1.37 | GPL-2.0 (with OpenSSL exception) | https://github.com/aria2/aria2 |
| `Microsoft.Web.WebView2.*.dll`, `WebView2Loader.dll` | Microsoft Edge WebView2 SDK | Microsoft license (see WebView2_LICENSE.txt) | https://www.nuget.org/packages/Microsoft.Web.WebView2 |

The GPL components are run as separate programs (mere aggregation). Their corresponding source code is
available from the links above; if a link stops working, open an issue and the source will be provided.
