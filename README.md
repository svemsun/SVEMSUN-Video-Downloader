<p align="center"><img src="docs/icon.png" width="128" alt="SVEMSUN Video Downloader icon"></p>

<h1 align="center">SVEMSUN Video Downloader</h1>
<p align="center">视频下载仙器 · a portable batch video downloader for Windows · by SVEMSUN</p>

---

**English** | [简体中文](#简体中文)

## Features

- **Paste + Download** – paste one or many links (YouTube, Bilibili, TikTok, Vimeo, X, Instagram, Twitch, …) or magnet links.
- **Smart mode** – up to 5 downloads at once, with a connection budget, staggered starts and an optional speed limit so your network stays usable.
- **Network watchdog** – if the connection drops, downloads pause automatically and resume (with fewer parallel downloads) once it is back.
- **Clips** – download only part of a video. *Pick clip…* opens a player with a timeline (e.g. 5:02 → 6:30).
  Exact cuts are encoded on your GPU (NVIDIA NVENC / Intel QSV / AMD AMF) with a CPU fallback.
- **Size limit + auto split** – with a limit of 100 / 200 / 400 MB, finished files that are larger are split losslessly into `[P1] [P2] …` parts. Right-click → *Split manually…* splits by size or length.
- **Built-in browser** (WebView2) – search sites inside the app and click *+ Download this video*.
- **Multi-site search** – search several sites, keep only downloadable matches, download them and save a CSV table.
- **Persistent list** – the download list survives restarts; unfinished downloads resume.
- **Task inbox** – drop a `.txt` with links into `Data\任务\` and they are queued automatically (handy for scripts and AI agents; each file can set its own folder, quality and size limit).
- **Portable** – unzip and run; everything lives in one folder. The download engine updates itself on every start.
- **10 languages, auto-detected** – English, 简体中文, Español, Português (Brasil), Deutsch, Français, 日本語, 한국어, Bahasa Melayu, Bahasa Indonesia. Any other system language falls back to English.

## Download

Get the latest zip from **[Releases](../../releases)**, extract it anywhere and run `SVEMSUNVideoDownloader.exe`.

Requirements: Windows 10/11 (64-bit) with .NET Framework 4.8 (built in) and the Microsoft Edge WebView2 Runtime (built in on Windows 11).

## Folder layout

```
SVEMSUNVideoDownloader.exe            launcher – double-click this
App\SVEMSUNVideoDownloader64\         program, components, lang\, licenses\
App\DefaultData\settings\             default settings copied on first run
Data\                                 created on first run: settings, cache, sign-in data, task inbox, temp files
```

## Building from source

```
cd src\SVEMSUNVideoDownloader
dotnet build -c Release
cd ..\Launcher
dotnet build -c Release
```

The repository contains only SVEMSUN's own code. To assemble a runnable package, put these third-party
binaries next to `SVEMSUNVideoDownloader.exe` (they are bundled in the release zip):

| File | Component | Source |
| --- | --- | --- |
| `SVEMSUN-core.exe` | yt-dlp (Windows build) | https://github.com/yt-dlp/yt-dlp |
| `SVEMSUN-ffmpeg.exe`, `SVEMSUN-ffprobe.exe` | FFmpeg (GPL build) | https://github.com/yt-dlp/FFmpeg-Builds |
| `SVEMSUN-js.exe` | Deno | https://github.com/denoland/deno |
| `SVEMSUN-bt.exe` | aria2 | https://github.com/aria2/aria2 |

Then lay the files out as shown above (see `App\AppInfo\Launcher\SVEMSUNVideoDownloader.ini` in the release zip).

Useful switches: `--selftest` runs the built-in logic tests, `--export-lang <file>` writes every UI string to a JSON template.

## Translations

UI strings are Simplified Chinese in the source. English is built in; other languages are
`lang\<code>.json` files mapping the Chinese string to the translation. To add a language,
copy `lang/_template.json`, translate the values and open a pull request.

## Support the project

If this app saves you time, you can buy the author a coffee: **https://paypal.me/lingyouliyu** ☕
(also in the app: ⚙ Settings → General → ☕ Donate)

## Legal

Only download content you have the right to download, and respect each site's terms of service.
SVEMSUN's code is released under the [MIT License](LICENSE). Bundled third-party components keep
their own licenses – see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

## 简体中文

**视频下载仙器**：Windows 便携版批量视频下载工具，作者 SVEMSUN。

- 粘贴一条或多条链接（YouTube、B 站、TikTok 等）或磁力链接即可下载，智能模式同时下 5 条。
- 网络看门狗：断网自动暂停，恢复后自动继续并降低并发。
- 片段下载：时间轴选段（例如 5:02 → 6:30），精确切割优先用显卡（NVIDIA / Intel / AMD）。
- 大小上限 + 自动分段：设了 100 / 200 / 400 MB 上限时，下载完超过上限自动无损分段；右键可手动分段。
- 内置浏览器、多网站搜索、下载列表关掉再开还在、任务收件箱（`Data\任务\` 放 .txt 自动加入）。
- 界面 10 种语言，按系统语言自动切换，其他语言一律显示英文。

下载：到 [Releases](../../releases) 下载压缩包，解压后双击 `SVEMSUNVideoDownloader.exe`。

赞赏作者：https://paypal.me/lingyouliyu ☕

请只下载你有权下载的内容。
