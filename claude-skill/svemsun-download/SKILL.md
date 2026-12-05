---
name: svemsun-download
description: "Download videos, clips or magnet links with SVEMSUN Video Downloader on Windows, track progress, and fetch the files for editing or analysis. Use together with the SVEMSUN app (视频下载仙器)."
---

# SVEMSUN Video Downloader – control it from Claude

> **Use this skill together with SVEMSUN Video Downloader.** The skill does not download anything by itself – it
> drives the free Windows app. Get the app from
> [Releases](https://github.com/svemsun/SVEMSUN-Video-Downloader/releases) (`SVEMSUN-Video-Downloader-v2.0-win64.zip`),
> extract it, run `SVEMSUNVideoDownloader.exe`, set ⚙ Settings → Download → Size limit to match Claude's upload
> limit, and keep it open. Then type `/svemsun-download` in Claude (or just ask for a download).
>
> If the user doesn't have the app yet, tell them this and link the Releases page before doing anything else.

SVEMSUN Video Downloader is a portable Windows downloader by SVEMSUN
(https://github.com/svemsun/SVEMSUN-Video-Downloader). It has a **task inbox**: while the app is open it checks
the inbox folder about every 3 seconds, queues every link in any `.txt` file it finds, and moves the processed
file to the `已处理` ("processed") subfolder. The inbox only accepts links (video links and `magnet:` links), time ranges and three
settings – it never runs commands.

This skill needs access to the user's computer (Claude desktop app with a linked computer / connected folders).

## 1. Find the app and its inbox

The user extracted the release zip somewhere, e.g. `D:\SVEMSUN-Video-Downloader\`. Recognise the install folder by:

- `SVEMSUNVideoDownloader.exe` (launcher – the user double-clicks this)
- `App\` and, after the first run, `Data\`

| What | Path inside the install folder |
|---|---|
| Task inbox | `Data\任务\` |
| Live status | `Data\任务\状态.txt` |
| Log | `Data\任务\日志.txt` |

If you don't know where it is, ask the user once, then confirm with `device_list_dir`.

1. Ask for access to the install folder **and** the folder the videos should be saved to in **one**
   `device_request_folder_access` call, so the user only sees one prompt.
2. Remind the user that **the app must be open** for the inbox to be processed. On start it first checks for a
   download-engine update (up to ~90 s) and only then starts downloading.

## 2. Write a task file

Plain UTF-8 text:

```
# lines starting with # are comments
保存到=D:\Videos\Research        # save folder
画质=720p                         # 1080p / 720p / 480p / 最佳 (= best, type it exactly)
大小上限=400                      # size limit in MB: 0 (none) / 100 / 200 / 400
https://www.youtube.com/watch?v=xxxx
https://www.youtube.com/watch?v=yyyy 5:00-8:00, 12:00-12:30
magnet:?xt=urn:btih:<40-char hash>&dn=name
```

The inbox folder `任务` ("tasks"), the files `状态.txt` ("status") and `日志.txt` ("log") and the setting keys keep their Chinese names – type them exactly as shown. The setting keys are (`保存到` = save to, `画质` = quality, `大小上限` = size limit),
whatever language the app's interface uses.

- One link per line, downloaded in file order. Files get a running number: `01_Title [ID].mp4`
  (continuing from the highest number already in the save folder).
- Time ranges after a link download only those parts, one file per range, named with `[05.00-08.00]`.
  Times can be `m:ss`, `h:mm:ss` or seconds. The cut mode follows the app setting (default: exact cut, GPU-accelerated).
- Magnet links are downloaded whole (no clips, no numbering, no size limit), first into `Data\Temp`, then moved to
  the save folder with the torrent's own file names.
- Setting lines apply to every link below them; without them the app's current settings are used.
- **For anything Claude should read back, set a size limit that fits Claude's transfer limit.** Claude can only take
  files from the computer up to a per-file limit: **400 MB by default, but it can be lower in some setups** (a 221 MB
  file has been refused). The `device_stage_files` error text states the active limit – trust that number.
  Use `大小上限=400` when the limit is 400 MB, `大小上限=200` when it is lower (e.g. 200–399 MB), `大小上限=100` when it is
  below 200 MB. If you don't know yet, use `200` – it is safe in almost every setup. Larger videos are not skipped:
  the app splits them losslessly into `<name> [P1].mp4`, `<name> [P2].mp4` … parts, each under the limit, and moves
  the original to the Recycle Bin (only the parts stay in the save folder). Fetch the parts in order and join
  them in your workspace if you need the whole video: `ffmpeg -f concat -safe 0 -i list.txt -c copy full.mp4`.

How to deliver it: write the file in your workspace as `task_<timestamp>.txt`, then copy it into the inbox
(`<install>\Data\任务\task_<timestamp>.txt`) with `device_commit_files`. Use a new timestamp for every file.

## 3. Check progress

- Poll: fetch `状态.txt` with `device_stage_files` about every 15 s (every 30–60 s for long videos and magnet links).
  If a row's status and note haven't changed for 5 minutes, read `日志.txt` and tell the user.
- Line 1 of `状态.txt` is a summary; each further line is
  `# | status | clip | link | title | file | note`, status = queued / running / paused / completed / failed.
  The note shows duration · size · format · resolution · fps · channel (in English when the UI is English).
- `日志.txt` holds errors (bad time range, invalid save folder), engine-update results and which GPU/CPU encoder
  exact cuts use.
- If the task file is still in the inbox after ~5 seconds, the app is closed (or still updating): ask the user to open it.
- Common failures:
  - Site asks to sign in / verify (often YouTube): ask the user to open ⚙ Settings → Account and sign in again,
    then right-click the row → Retry.
  - Skipped for size: only happens with older versions of the app when a task sets a smaller limit; current versions split instead.
  - No connection: ⚙ Settings → Connection → check the proxy and press Test.
  - Magnet stuck at "fetching metadata": no peers; rare torrents may never start.

## 4. Fetch videos for editing or analysis

1. `device_list_dir` on the save folder, then `device_stage_files` (per-file limit 400 MB by default, sometimes lower –
   the error text states the active limit; ≤500 MB per call – fetch big files one at a time).
   **Large transfers can also time out** (`wall-clock timeout`), usually above ~100–150 MB even when they are under
   the limit. If that happens: retry that one file alone; if it times out again, split it into ~90 MB parts
   (section 5, option A with *by size → 100 MB*, or option B with 90 instead of 0.9 × L) and fetch the parts one by one.
2. Copy into your workspace with a simple file name before processing.
3. Cut points: `ffmpeg -i v.mp4 -vf "scdet=threshold=5,metadata=print:file=-" -f null -` (score > 5 = hard cut).
4. Contact sheet:
   `ffmpeg -i v.mp4 -vf "fps=5,scale=150:-1,drawtext=text='%{pts\:flt}':x=2:y=2:fontsize=14:fontcolor=yellow:box=1:boxcolor=black,tile=8x5:padding=2" -frames:v 1 sheet.jpg`, then look at it.
5. Audio: convert to 16 kHz mono, measure loudness / onsets per 0.1 s, and transcribe with faster-whisper
   (`WhisperModel("small", compute_type="int8")`, word timestamps).
6. Report a timeline (what is on screen when, where the cuts and transitions are, where dialogue, sound effects
   and punchlines land), then the common patterns.

## 5. A file is over the transfer limit? Split it manually

Claude can only take files up to the per-file transfer limit (400 MB by default, sometimes lower – e.g. a 221 MB file
has been refused; the `device_stage_files` error states the active limit). A downloaded file can still be too big when:
- it came from a **magnet link** (torrents are never auto-split),
- it was downloaded with the size limit set to **No limit** (`大小上限=0`) or a limit above the active transfer limit,
- it is an older or existing video in the save folder.

Check sizes with `device_list_dir`. Call the active limit **L** (from the error text; 400 MB if you have not hit one).
For every file over L, offer the user these options (best first) and use
the one they pick:

**A. Split in the app (works everywhere)** – ask the user to right-click the file's row in SVEMSUN Video Downloader →
**Split manually…** → *by size* → **400 / 200 / 100 MB – the largest value below L** (or *by length*). The app splits losslessly into `[P1] [P2] …` next to
the original. Then fetch the parts in order.

**B. Split it yourself (only if you have a shell on the user's computer, e.g. `device_bash`)** – use the app's own
FFmpeg; it is a stream copy, so nothing is re-encoded and quality is unchanged:

```
set BIN=<the folder under <install>\App\ that holds SVEMSUN-ffmpeg.exe>
:: English release: App\SVEMSUNVideoDownloader64   Chinese release: App\视频下载仙器64
"%BIN%\SVEMSUN-ffprobe.exe" -v error -show_entries format=duration -of csv=p=0 "in.mp4"
:: part length (s) = duration * (0.9 * L) / size_in_MB   (aim ~10 % under L for headroom)
"%BIN%\SVEMSUN-ffmpeg.exe" -i "in.mp4" -map 0 -c copy -f segment -segment_time <part_seconds> ^
    -segment_start_number 1 -reset_timestamps 1 "in [P%d].mp4"
```

Write the parts next to the original and never delete the original. Check every part is under L; if one is
not, lower `part_seconds` and split again. Then fetch the parts in order.

Parts made in the app are named `<name> [P1].mp4`, `<name> [P2].mp4` …; the dialog lets the user choose whether the
original goes to the Recycle Bin.

**C. Download it again from its link** – for normal (non-magnet) links only: write a new task with the matching
`大小上限` (400 / 200 / 100, below L) and the app splits it automatically.

To work on the whole video in your workspace, fetch `[P1]`, `[P2]` … in order and join them:
`ffmpeg -f concat -safe 0 -i list.txt -c copy full.mp4`.

## Rules

- Don't modify, move or replace the app's components in `App\` (yt-dlp, FFmpeg, Deno, aria2, WebView2) – running its FFmpeg / FFprobe for a manual split (section 5) is fine – or its settings and sign-in
  data in `Data\settings\`, `Data\Firefox`, `Data\Browser`. Proxy, sign-in, size limit and language are changed by
  the user in ⚙ Settings. The download engine updates itself on every start.
- Only download what the user asked for and has the right to download. Before the user republishes downloaded
  footage, remind them about copyright / Content ID.
