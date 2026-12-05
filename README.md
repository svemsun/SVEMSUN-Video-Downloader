<p align="center"><img src="docs/icon.png" width="128" alt="SVEMSUN Video Downloader icon"></p>

<h1 align="center">SVEMSUN Video Downloader</h1>
<p align="center">视频下载仙器 · a portable batch video downloader for Windows · by SVEMSUN</p>
<p align="center"><b>Download from almost any site or magnet link — and let Claude run the whole download-to-edit pipeline for you.</b></p>

---

**English** | [简体中文](#简体中文)

> 💡 **Use it together with the [`/svemsun-download`](claude-skill/svemsun-download/SKILL.md) Claude skill.** Install the free skill and set the size limit to match Claude's upload limit (**400 MB**, or **200 MB** if your Claude refuses smaller files) — then type **`/svemsun-download`** in Claude (or just tell it what to download and where) and it handles the rest. [Set it up in 2 minutes ↓](#set-it-up-with-claude-in-2-minutes)

## ⭐ Highlights

### 1. Every major platform + magnet links
Paste links from **YouTube, Bilibili, TikTok / Douyin, X (Twitter), Instagram, Facebook, Vimeo, Twitch** and thousands of other sites supported by the bundled yt-dlp engine — or paste **`magnet:` links** and download torrents in the same list. One box, one click, any source. The engine updates itself on every start, so sites keep working.

### 2. Fully automated download → edit with Claude
With the **`/svemsun-download`** skill, Claude controls the downloader for you:

> *"Download these 5 videos in 720p to `D:\Research\Horror`."*
> *"Grab 5:02–6:30 and 12:00–12:30 from this video into my clips folder."*
> *"Download the reference video and break down its editing rhythm."*

Claude writes a task into the app's **task inbox** — including **which folder each job saves to**, quality and size limit — the app starts within ~3 seconds, and Claude reads the live status file to follow progress, retry failures and **fetch the finished files straight into your editing or analysis work**. No copying links, no picking folders, no waiting around.

### 3. Built around Claude's upload limit
Claude can only take files from your computer up to a per-file limit — **400 MB by default, lower in some setups** (if Claude says a ~220 MB file is too big, your limit is lower). So the app has a **size limit switch** you set to match:

| Setting | What happens |
|---|---|
| **400 MB / 200 MB / 100 MB** | Any finished video above the limit is **split automatically and losslessly** into `[P1] [P2] …` parts, each under the limit — ready to hand to Claude. |
| **No limit** | Files are kept whole, **never split**. |

Already have a file that is too big (a magnet download, or one saved with *No limit*)? Right-click it → **Split manually…**, or just ask Claude — the skill walks through splitting it for you.

No manual cutting, no re-encoding, no extra tools — the step that used to cost creators the most time is simply gone.

### 4. Smart accelerated downloading
**Smart mode** runs up to **5 downloads at once**, splits each download into parallel connections within a connection budget, staggers start times and (optionally) caps the speed so your network stays usable. Magnet links use a dedicated BitTorrent engine (aria2). A **network watchdog** pauses everything when the connection drops and resumes automatically when it is back.

### 5. Exact clip downloads
Only need a scene? *Pick clip…* opens a player with a timeline — set **5:02 → 6:30** and download just that part. **Exact cuts land on the exact second**, encoded on your GPU (**NVIDIA NVENC / Intel QSV / AMD AMF**) with a CPU fallback. A fast keyframe cut is available too. Several ranges from one video become separate files named `[05.02-06.30]`.

## Set it up with Claude in 2 minutes

1. Download **`svemsun-download.zip`** from [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) (or use the [`claude-skill`](claude-skill/svemsun-download) folder).
2. In Claude open **Customize → Skills**, upload the zip and switch it on (Code execution / file creation must be enabled in Settings → Capabilities).
3. Use the **Claude desktop app** with your computer linked, so Claude can reach the app's folder and your save folders.
4. In SVEMSUN Video Downloader choose **⚙ Settings → Download → Size limit → 400 MB** (pick **200 MB** if Claude refuses files around 200–400 MB), and keep the app open.

That's it — talk to Claude, and the downloads, folders and splitting take care of themselves.

From then on, start any download job by typing **`/svemsun-download`** in Claude.

## More features

- **Built-in browser** (WebView2) – search sites inside the app and click *+ Download this video*.
- **Multi-site search** – search several sites, keep only downloadable matches, download them and save a CSV table.
- **Persistent list** – the download list survives restarts; unfinished downloads resume.
- **Manual split** – right-click → *Split manually…* splits any file by size or length.
- **Task inbox** – drop a `.txt` with links into `Data\任务\`; each file can set its own folder, quality and size limit (this is what the Claude skill uses).
- **Portable** – unzip and run; everything lives in one folder.
- **10 languages, auto-detected** – English, 简体中文, Español, Português (Brasil), Deutsch, Français, 日本語, 한국어, Bahasa Melayu, Bahasa Indonesia. Any other system language falls back to English.

## Download

Get the latest zip from **[Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases)**, extract it anywhere and run `SVEMSUNVideoDownloader.exe`.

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

> 💡 **配合 `/svemsun-download` 技能使用**：在 Claude 里安装免费的 `/svemsun-download` 技能，再把下载器的大小上限选成和 Claude 上传上限匹配的值（一般 **400 MB**；如果 Claude 提示 200 多 MB 的文件也超限，就选 **200 MB**）。之后只要在 Claude 里说下载什么、存到哪，剩下的全部自动完成。

### ⭐ 五大亮点

1. **全网平台 + 磁力链接**：YouTube、B 站、抖音 / TikTok、X、Instagram、Facebook、Vimeo、Twitch 等数千个网站的链接直接粘贴就能下，**磁力链接**也在同一个列表里下载。下载核心每次启动自动更新。
2. **配合 Claude 全自动下载剪辑**：用 **`/svemsun-download` 技能**，在 Claude 里输入 `/svemsun-download` 或直接说"把这 5 个视频下到 `D:\素材\恐怖`""下载这条视频 5:02–6:30 这一段"，Claude 会把任务连同**保存目录**、画质、大小上限写进下载器的任务收件箱，约 3 秒内自动开始；Claude 读取 `状态.txt` 跟进进度、失败重试，下载完直接取回做剪辑和分析，全程不用手动复制链接、选文件夹。
3. **为 Claude 上传上限而设计**：Claude 从电脑读取单个文件有上限，默认 400 MB，部分环境更低（比如 221 MB 的文件也会提示超限）。软件设置里**选择和它匹配的上限（400 / 200 / 100 MB）**后，超过上限的视频下载完**自动无损分段**成 `[P1] [P2] …`，每段都在上限以内，直接交给 Claude；**选"不限"则不分段**，保留完整文件。已经下好的超限文件（比如磁力下载的、选了不限的），右键「手动分段」，或者直接让 Claude 通过技能帮你分段。省掉手动切割的步骤和时间。
4. **智能加速下载**：智能模式最多 5 个同时下载，每个下载多连接并行，连接数自动分配、错峰启动，可选限速保证网络不卡；磁力链接用专门的 BT 引擎（aria2）；断网自动暂停，恢复后自动继续。
5. **精准切割片段下载**：时间轴选段（例如 5:02 → 6:30），只下需要的那一段。**精确切割精确到秒**，优先用显卡编码（NVIDIA / Intel / AMD），没有显卡自动用 CPU；也可选快速切割。一条视频多段会分别存成带 `[05.02-06.30]` 的文件。

### 2 分钟配好 Claude

1. 到 [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) 下载 **`svemsun-download.zip`**。
2. 在 Claude 打开 **Customize → Skills**，上传这个 zip 并开启（需要在 Settings → Capabilities 里开启代码执行 / 文件创建）。
3. 用 **Claude 桌面版**并连接你的电脑，让 Claude 能访问下载器和你的素材文件夹。
4. 下载器里 **⚙ 设置 → 下载 → 大小上限 → 400 MB**（如果 Claude 提示 200 多 MB 也超限，选 **200 MB**），保持软件打开。

### 其他功能

- 内置浏览器、多网站搜索（可导出 CSV）、下载列表关掉再开还在、右键手动分段。
- 界面 10 种语言，按系统语言自动切换，其他语言一律显示英文。

下载：到 [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) 下载压缩包，解压后双击 `SVEMSUNVideoDownloader.exe`。

赞赏作者：https://paypal.me/lingyouliyu ☕

请只下载你有权下载的内容。
