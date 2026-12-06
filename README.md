<p align="center"><img src="docs/banner.png" alt="SVEMSUN Video Downloader – portable batch video downloader for Windows"></p>

<p align="center">
<b>SVEMSUN Video Downloader</b> · 视频下载仙器 · made by SVEMSUN<br>
A free, portable batch video downloader for Windows 10/11 — <b>built for Claude creators: save time, automate production</b>.
</p>

<p align="center">
<a href="../../releases/latest"><b>⬇ Download the latest release</b></a> ·
<a href="docs/SVEMSUN-Video-Downloader-demo.mp4">▶ Watch the 1-minute demo</a> ·
<a href="#简体中文">简体中文说明</a>
</p>

<p align="center"><img src="docs/SVEMSUN-Video-Downloader-demo.gif" width="720" alt="Animated demo"></p>

---

## Highlights

**The goal: let Claude do the busywork.** Pair the downloader with Claude and video collection → clipping → editing runs on its own — less clicking, less waiting, more production.

<img src="docs/feature-claude.png" alt="Built for Claude">

1. **Every platform, plus magnet links.** YouTube, Bilibili, TikTok, Douyin, Vimeo, X, Instagram, Facebook, Twitch, SoundCloud and more — and `magnet:` / BT links for whole releases.
2. **Fully automated with Claude.** Add the [`svemsun-download`](claude-skill/svemsun-download/SKILL.md) skill and just ask Claude, e.g. *"download these 5 clips to D:\\Project A"*. Claude writes a task file into the app's inbox, picks the save folder, and the downloader does the rest. Several Claude windows can work at once — each with its own folder and its own status file.
3. **400 MB limit → automatic split.** Claude reads files from your computer up to 400 MB each. Choose the **400 MB** limit in Settings: any finished video over it is split losslessly into `[P1] [P2] …` immediately, ready for Claude to edit. Choose **No limit** and nothing is split.
4. **Smart, accelerated downloads.** Up to 5 at once with full-speed chunked transfers, automatic bandwidth sharing, staggered starts and a network watchdog that pauses on a drop and resumes when the line is back.
5. **Exact clip download.** Grab only the part you need (e.g. 5:02 → 6:30) — exact cuts are encoded on your GPU (NVIDIA / Intel / AMD) with a CPU fallback.

**Ask Claude in plain words:**

> *"Download these 5 videos in 720p to my research folder."*
> *"Grab 5:02–6:30 and 12:00–12:30 from this video."*
> *"Download the reference video and break down its editing rhythm."*

Claude writes a small task file into the app's **task inbox** (`Data\任务\`), the downloader picks it up within ~3 seconds, and Claude reads its own status file to report progress, retry failures and fetch the finished files.

**Set it up in 2 minutes**

1. Download `svemsun-download.zip` from [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) (or use the [`claude-skill`](claude-skill/svemsun-download) folder).
2. In Claude, open **Customize → Skills**, upload the zip and switch it on (code execution / file creation must be enabled in Settings → Capabilities).
3. Use the Claude desktop app with your computer linked, so Claude can reach the app's folder.
4. In SVEMSUN Video Downloader: **⚙ Settings → Download → Size limit → 400 MB**, and keep the app open.

## Contents

- [Highlights](#highlights)
- [What it does](#what-it-does)
- [Quick start](#quick-start)
- [Feature tour](#feature-tour)
- [Settings](#settings)
- [Task inbox (automation)](#task-inbox-automation)
- [Folder layout](#folder-layout)
- [FAQ](#faq)
- [Building from source](#building-from-source)
- [Translations](#translations)
- [Support the project](#support-the-project)
- [Legal & licenses](#legal--licenses)

## What it does

| | |
| --- | --- |
| **Batch downloads** | Paste one or many links (YouTube, Bilibili, TikTok, Douyin, Vimeo, X, Instagram, Facebook, Twitch, SoundCloud, …) or magnet links. Smart mode runs up to 5 downloads at once. |
| **Clips** | Download only part of a video (e.g. 5:02 → 6:30). Exact cuts are encoded on your GPU (NVIDIA NVENC, Intel QSV, AMD AMF) with an automatic CPU fallback. |
| **Size limit & splitting** | With a limit of 100 / 200 / 400 MB the best quality is still downloaded, and any finished file over the limit is split losslessly into `[P1] [P2] …`. Right-click → *Split manually…* for custom sizes or lengths. |
| **Stable network** | Connection budget, staggered starts, optional speed limit and a network watchdog that pauses on a drop and resumes when the line is back. |
| **Built-in browser** | Search sites inside the app (WebView2), open a video and click *+ Download this video*. Sign in once for age- or login-restricted videos. |
| **Multi-site search** | Search several sites at once, keep only downloadable matches, download them and save a CSV table. |
| **Persistent list** | The list survives restarts; unfinished downloads resume from where they stopped. |
| **Portable** | Unzip and run. Settings, cache and sign-ins live next to the program. The download engine updates itself at every start. |
| **10 languages** | English, 简体中文, Español, Português (Brasil), Deutsch, Français, 日本語, 한국어, Bahasa Melayu, Bahasa Indonesia — picked from your Windows language, English otherwise. |

## Quick start

1. Download `SVEMSUN-Video-Downloader-v2.0-win64.zip` from [Releases](../../releases/latest).
2. Extract it anywhere (desktop, another drive, a USB stick).
3. Double-click **`SVEMSUNVideoDownloader.exe`**.
4. Copy a video link and click **Paste + Download**. Files go to `Videos\SVEMSUN Video Downloader` (change it with **Browse…**).

Requirements: Windows 10/11 64-bit, .NET Framework 4.8 (built in), Microsoft Edge WebView2 Runtime (built into Windows 11; [download](https://developer.microsoft.com/microsoft-edge/webview2/) for Windows 10 if the built-in browser does not open).

## Feature tour

### One list for everything
<img src="docs/feature-list.png" alt="Download list">

- Each row shows title, status and video info (length · size · MP4 · resolution · fps · channel).
- The ring on the thumbnail shows progress — click it to pause, resume, or play a finished video.
- Hover a row to highlight it; right-click or **⋯** for *Pause / Resume, Cancel, Show in folder, Copy link, Open in browser, View log, Retry, Split manually…, Remove from list*.
- Removing a downloaded item asks whether to keep the file or move it to the Recycle Bin.

### Download just a clip
- Type a range such as `0:00-3:00, 12:00-12:30`, use the presets (*First 1 / 3 / 5 min*), or click **✂ Pick clip…** to drag handles on a timeline while the video plays.
- **Exact cut (GPU)** re-encodes only the clip on your graphics card; **Exact cut (CPU only)** uses all cores; **Fast cut** does no re-encoding and starts at the nearest keyframe.
- When it is faster, the app downloads the whole video at full speed and cuts it locally instead of streaming the clip.

### Search inside the app
<img src="docs/feature-home.png" alt="Home page with site buttons">

- Click **⌂** for the site grid, pick a site, type keywords and press Enter.
- **🔍 Multi-site** searches several sites at once, filters by length, resolution and title, downloads the matches and saves a CSV table you can open in Excel.

### Big files, split losslessly
<img src="docs/feature-split.png" alt="Manual split dialog">

- Size limit set (100 / 200 / 400 MB): best quality is downloaded, then any file over the limit is split without re-encoding. *No limit* never splits.
- Right-click a finished video → **Split manually…** by size (MB) or length (minutes).

### Speaks your language
<img src="docs/feature-languages.png" alt="Japanese interface">

## Settings

<img src="docs/feature-settings.png" alt="Settings dialog">

| Page | What you can set |
| --- | --- |
| **General** | Language · ☕ Donate · start with Windows |
| **Download** | Size limit · download in order · numbered file names (`01_Title [id].mp4`) |
| **Account** | Sign-in: none / cookies file / Chrome / Edge / Firefox / built-in browser, and *Sign in to YouTube…* |
| **Connection** | Speed: Auto (≈70 % of your measured line) / unlimited / 2–20 MB/s · proxy (HTTP or SOCKS5) with a Test button |
| **About** | Version and license notices of the bundled open-source components |

## Task inbox (automation)

This is what the `svemsun-download` skill uses. Drop a UTF-8 `.txt` file into `Data\任务\` while the app is running and it is queued within ~3 seconds. Each file can set its own options:

```
# lines starting with # are comments
保存到=D:\Videos\Project A        # save folder
画质=1080p                        # 1080p / 720p / 480p / 最佳 (best)
大小上限=400                      # size limit in MB: 0 / 100 / 200 / 400
https://www.youtube.com/watch?v=xxxx
https://www.youtube.com/watch?v=yyyy 5:00-8:00, 12:00-12:30
magnet:?xt=urn:btih:...
```

Processed files move to `Data\任务\已处理\`. Live status: all tasks in `Data\任务\状态.txt`, and per task file in `Data\任务\状态\<task file>.txt` (so each Claude window sees only its own tasks); errors go to `Data\任务\日志.txt`.

## Folder layout

```
SVEMSUNVideoDownloader.exe              ← double-click this
App\SVEMSUNVideoDownloader64\           program and components
App\SVEMSUNVideoDownloader64\lang\      translations
App\SVEMSUNVideoDownloader64\licenses\  third-party licenses
Data\settings\                          settings, download list, engine options
Data\cache\                             video info and thumbnails
Data\任务\                              task inbox
Data\Temp\                              unfinished downloads
```

## FAQ

**YouTube says "Sign in to confirm you're not a bot".** Settings → Account → choose *Built-in browser* or *Firefox*, click *Sign in to YouTube…*, sign in once, then right-click the task → *Retry*.

**My network drops while downloading.** Set Settings → Connection → Speed to *Auto*. If you use a proxy client (e.g. hysteria2), set its download bandwidth to about 70–80 % of your real line speed. The watchdog pauses and resumes automatically after a drop.

**Exact cut is slow.** Cutting itself is fast on a GPU; streamed clips are limited by the site. Make sure *Exact cut (GPU)* is selected; the app downloads the whole video first when that is quicker.

**Where are the files?** `Videos\SVEMSUN Video Downloader` by default — right-click a row → *Show in folder*.

## Building from source

```
cd src\SVEMSUNVideoDownloader
dotnet build -c Release
cd ..\Launcher
dotnet build -c Release
```

C# / .NET Framework 4.8 WinForms. The repository contains only SVEMSUN's code; put these third-party binaries next to `SVEMSUNVideoDownloader.exe` (all bundled in the release zip):

| File | Component | Source |
| --- | --- | --- |
| `SVEMSUN-core.exe` | yt-dlp | https://github.com/yt-dlp/yt-dlp |
| `SVEMSUN-ffmpeg.exe`, `SVEMSUN-ffprobe.exe` | FFmpeg (GPL build) | https://github.com/yt-dlp/FFmpeg-Builds |
| `SVEMSUN-js.exe` | Deno | https://github.com/denoland/deno |
| `SVEMSUN-bt.exe` | aria2 | https://github.com/aria2/aria2 |

`--selftest` runs the built-in tests; `--export-lang <file>` writes every UI string to a JSON template.

## Translations

UI strings are Simplified Chinese in the source, English is built in, and other languages are `lang/<code>.json` files. To add one, copy [`_template.json`](src/SVEMSUNVideoDownloader/lang/_template.json), translate the values and open a pull request.

## Support the project

If the app saves you time, you can buy the author a coffee: **[paypal.me/lingyouliyu](https://paypal.me/lingyouliyu)** ☕ — also in the app under ⚙ Settings → General → ☕ Donate.

## Legal & licenses

Only download content you have the right to download and respect each site's terms of service.
SVEMSUN's code is released under the [MIT License](LICENSE). Bundled components keep their own licenses — see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

---

## 简体中文

**视频下载仙器**（SVEMSUN Video Downloader）是一款免费、免安装的 Windows 批量视频下载工具，作者 SVEMSUN，**为 Claude 创作者而生**。▶ [1 分钟演示视频](docs/SVEMSUN-Video-Downloader-demo.mp4)

### 亮点（先看这里）
**目的：配合 Claude 省心省时间，实现自动化生产。** 采集素材 → 切片段 → 剪辑，交给 Claude 和下载器自动完成。

1. **全网各平台 + 磁力链接**：YouTube、B 站、TikTok、抖音、Vimeo、X、Instagram、Facebook、Twitch、SoundCloud 等都能下，也支持磁力链接 / BT。
2. **配合 `/svemsun-download` 技能全自动**：给 Claude 装上 [`svemsun-download`](claude-skill/svemsun-download/SKILL.md) 技能，直接说「把这 5 个片段下到 D:\\项目A」，Claude 自动写任务文件、指定下载目录，下载器接手完成；多个 Claude 窗口可同时工作，各用各的目录和状态文件。
3. **Claude 上传上限 400 MB → 自动分段**：设置里选「上限 400 MB」，下载完超过就直接无损分段为 `[P1] [P2] …`，Claude 可直接读取剪辑；选「不限」就不分段。
4. **智能加速下载**：同时 5 条，分块全速下载、自动分配带宽、错开启动，断网自动暂停、恢复后自动继续。
5. **精准切割片段下载**：只下需要的段落（如 5:02 → 6:30），精确切割用显卡（NVIDIA / Intel / AMD）加速，失败自动改用 CPU。

**2 分钟装好技能**：到 [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) 下载 `svemsun-download.zip`，在 Claude 的 **Customize → Skills** 上传并开启；用 Claude 桌面版并连接你的电脑；下载器里 **⚙ 设置 → 下载 → 大小上限 → 400 MB**，保持下载器开着。之后在 Claude 里说「把这 5 个视频下载到素材文件夹」「下载这条视频 5:02–6:30」就行。

### 其他功能
- **批量下载**：粘贴一条或多条链接（YouTube、B 站、TikTok、抖音、Vimeo、X、Instagram 等）或磁力链接，智能模式同时下 5 条。
- **片段下载**：输入时间段或点「✂ 选择片段…」在时间轴上拖选（例如 5:02 → 6:30）；精确切割优先用显卡（NVIDIA / Intel / AMD），失败自动改用 CPU。
- **大小上限 + 自动分段**：选了 100 / 200 / 400 MB 上限时，照样下最高画质，下完超过上限就无损分段为 `[P1] [P2] …`；选「不限」不分段。右键「手动分段…」可按大小或时长分。
- **网络稳定**：连接数预算、错开启动、可选限速；断网自动暂停，恢复后自动继续。
- **内置浏览器 + 多网站搜索**：软件里直接搜，点「+ 下载此视频」；多网站搜索自动筛选、下载并保存表格。
- **列表一直保留**：关掉再打开还在，没下完的接着下；只有你手动清空或移出才删除。
- **10 种界面语言**：按系统语言自动切换，其他语言显示英文。

### 快速开始
1. 到 [Releases](../../releases/latest) 下载 `SVEMSUN-Video-Downloader-v2.0-win64.zip`。
2. 解压到任意位置，双击 `SVEMSUNVideoDownloader.exe`。
3. 复制视频链接，点「粘贴并下载」。

### 设置说明
- **常规**：界面语言、☕ 赞赏、开机启动。
- **下载**：大小上限、按顺序下载、文件名加序号。
- **账号**：登录方式（不登录 / Cookies 文件 / Chrome / Edge / Firefox / 内置浏览器）。
- **连接**：下载速度（自动 / 不限速 / 固定）和代理（HTTP / SOCKS5，可测试）。

### 任务收件箱
程序开着时，把 `.txt` 任务文件放进 `Data\任务\`，约 3 秒自动加入下载。可写 `保存到=`、`画质=`、`大小上限=`，每行一个链接，链接后可跟时间段。

### 赞赏
觉得好用可以请作者喝杯咖啡：[paypal.me/lingyouliyu](https://paypal.me/lingyouliyu) ☕

请只下载你有权下载的内容。
