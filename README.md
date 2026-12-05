<p align="center"><img src="docs/icon.png" width="128" alt="SVEMSUN Video Downloader icon"></p>

<h1 align="center">SVEMSUN Video Downloader</h1>
<p align="center">视频下载仙器 · a portable batch video downloader for Windows · by SVEMSUN</p>

---

**English** | [简体中文](#简体中文)

> 💡 **Best used with Claude.** Install the free [`svemsun-download` skill](claude-skill/svemsun-download/SKILL.md) and set the size limit to **400 MB** – then just tell Claude what to download, and it queues, tracks and fetches the videos for you, already split into Claude-sized parts. [How it works ↓](#built-for-claude-)

## Built for Claude 🤖

SVEMSUN Video Downloader was made to work hand in hand with **[Claude](https://claude.ai)**, so creators can stay in one conversation instead of juggling tools.

**Let Claude drive the downloader** – add the free **`svemsun-download`** skill ([`claude-skill/svemsun-download/SKILL.md`](claude-skill/svemsun-download/SKILL.md)) to Claude, then just ask in plain words:

> *"Download these 5 videos in 720p to my research folder."*
> *"Grab 5:02–6:30 and 12:00–12:30 from this video."*
> *"Download the reference video and break down its editing rhythm."*

Claude writes a small task file into the app's **task inbox** (`Data\任务\`), the downloader picks it up within ~3 seconds and starts downloading, and Claude reads the live status file (`Data\任务\状态.txt`) to report progress, retry failures and fetch the finished files for analysis.

**Set it up in 2 minutes**

1. Download `svemsun-download.zip` from [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) (or the [`claude-skill`](claude-skill/svemsun-download) folder).
2. In Claude, open **Customize → Skills**, upload the zip and switch it on. (Code execution / file creation must be enabled in Settings → Capabilities.)
3. Use the Claude desktop app with your computer linked, so Claude can reach the app's folder.
4. In SVEMSUN Video Downloader: **⚙ Settings → Download → Size limit → 400 MB**, and keep the app open.

**The 400 MB setting is made for Claude** – Claude can take files from your computer up to **400 MB each**. Set *⚙ Settings → Download → Size limit* to **400 MB** (or write `大小上限=400` in a task file) and any finished video that is larger is **split losslessly into `[P1] [P2] …` parts, each under 400 MB** – ready to hand to Claude, with no manual cutting, re-encoding or waiting.

## Features

- **Paste + Download** – paste one or many links (YouTube, Bilibili, TikTok, Vimeo, X, Instagram, Twitch, …) or magnet links.
- **Smart mode** – up to 5 downloads at once, with a connection budget, staggered starts and an optional speed limit so your network stays usable.
- **Network watchdog** – if the connection drops, downloads pause automatically and resume (with fewer parallel downloads) once it is back.
- **Clips** – download only part of a video. *Pick clip…* opens a player with a timeline (e.g. 5:02 → 6:30).
  Exact cuts are encoded on your GPU (NVIDIA NVENC / Intel QSV / AMD AMF) with a CPU fallback.
- **Size limit + auto split** – with a limit of 100 / 200 / **400 MB (Claude-ready)**, finished files that are larger are split losslessly into `[P1] [P2] …` parts. Right-click → *Split manually…* splits by size or length.
- **Built-in browser** (WebView2) – search sites inside the app and click *+ Download this video*.
- **Multi-site search** – search several sites, keep only downloadable matches, download them and save a CSV table.
- **Persistent list** – the download list survives restarts; unfinished downloads resume.
- **Task inbox** – drop a `.txt` with links into `Data\任务\` and they are queued automatically (this is how the Claude skill controls the app; each file can set its own folder, quality and size limit).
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

> 💡 **强烈建议搭配 Claude 使用**：安装免费的 `svemsun-download` 技能（Releases 里下载 `svemsun-download.zip`，在 Claude 的 **Customize → Skills** 上传并开启），再把下载器设置里的大小上限选成 **400 MB**。之后只要在 Claude 里说要下载什么，Claude 就会自动排队、跟进、取回，并且已经分好 Claude 能直接处理的段落。

- 粘贴一条或多条链接（YouTube、B 站、TikTok 等）或磁力链接即可下载，智能模式同时下 5 条。
- 网络看门狗：断网自动暂停，恢复后自动继续并降低并发。
- 片段下载：时间轴选段（例如 5:02 → 6:30），精确切割优先用显卡（NVIDIA / Intel / AMD）。
- 大小上限 + 自动分段：设了 100 / 200 / 400 MB 上限时，下载完超过上限自动无损分段；右键可手动分段。
- 内置浏览器、多网站搜索、下载列表关掉再开还在、任务收件箱（`Data\任务\` 放 .txt 自动加入）。
- 界面 10 种语言，按系统语言自动切换，其他语言一律显示英文。

**专为 Claude 打造：**
- 配合 **`svemsun-download` 技能**（见 [`claude-skill/svemsun-download/SKILL.md`](claude-skill/svemsun-download/SKILL.md)），在 Claude 对话里直接说"把这 5 个视频下载到素材文件夹""下载这条视频 5:02–6:30 这一段"，Claude 会把任务写进收件箱 `Data\任务\`，下载器约 3 秒内自动开始下载，Claude 读取 `状态.txt` 跟进进度、失败重试、下载完直接取回分析。
- **大小上限选 400 MB 就是为 Claude 准备的**：Claude 从电脑读取文件单个上限 400 MB。设置里选 400 MB 后，超过的视频下载完自动无损分成 `[P1] [P2] …`，每段都在 400 MB 以内，直接交给 Claude 剪辑、分析，省掉手动切割的步骤和时间。


下载：到 [Releases](../../releases) 下载压缩包，解压后双击 `SVEMSUNVideoDownloader.exe`。

赞赏作者：https://paypal.me/lingyouliyu ☕

请只下载你有权下载的内容。
