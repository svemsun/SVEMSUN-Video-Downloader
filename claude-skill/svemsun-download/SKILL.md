---
name: svemsun-download
description: "Download videos, clips or magnet links with SVEMSUN Video Downloader on Windows, track progress, and fetch the files for editing or analysis."
---

# SVEMSUN Video Downloader – control it from Claude

SVEMSUN Video Downloader (视频下载仙器) is a portable Windows downloader by SVEMSUN
(https://github.com/svemsun/SVEMSUN-Video-Downloader). It has a **task inbox**: while the app is open it checks
the inbox folder about every 3 seconds, queues every link in any `.txt` file it finds, and moves the processed
file to `任务\已处理\`. The inbox only accepts links (video links and `magnet:` links), time ranges and three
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
画质=720p                         # 1080p / 720p / 480p / 最佳 (best)
大小上限=400                      # size limit in MB: 0 (none) / 100 / 200 / 400
https://www.youtube.com/watch?v=xxxx
https://www.youtube.com/watch?v=yyyy 5:00-8:00, 12:00-12:30
magnet:?xt=urn:btih:<40-char hash>&dn=name
```

The setting keys are always the Chinese words above (`保存到` = save to, `画质` = quality, `大小上限` = size limit),
whatever language the app's interface uses.

- One link per line, downloaded in file order. Files get a running number: `01_Title [ID].mp4`
  (continuing from the highest number already in the save folder).
- Time ranges after a link download only those parts, one file per range, named with `[05.00-08.00]`.
  Times can be `m:ss`, `h:mm:ss` or seconds. The cut mode follows the app setting (default: exact cut, GPU-accelerated).
- Magnet links are downloaded whole (no clips, no numbering, no size limit), first into `Data\Temp`, then moved to
  the save folder with the torrent's own file names.
- Setting lines apply to every link below them; without them the app's current settings are used.
- **For anything Claude should read back, use `大小上限=400`.** Claude can take files from the computer up to
  400 MB each. Larger videos are not skipped: the app splits them losslessly into `[P1]`, `[P2]` … parts, each under
  400 MB. Fetch the parts in order and join them in your workspace if you need the whole video:
  `ffmpeg -f concat -safe 0 -i list.txt -c copy full.mp4`.

How to deliver it: write the file in your workspace as `task_<timestamp>.txt`, then copy it into the inbox
(`<install>\Data\任务\task_<timestamp>.txt`) with `device_commit_files`. Use a new timestamp for every file.

## 3. Check progress

- Fetch `状态.txt` with `device_stage_files`. Line 1 is a summary; each further line is
  `# | status | clip | link | title | file | note`, status = queued / running / paused / completed / failed.
  The note shows duration · size · format · resolution · fps · channel (in English when the UI is English).
- `日志.txt` holds errors (bad time range, invalid save folder), engine-update results and which GPU/CPU encoder
  exact cuts use.
- If the task file is still in the inbox after ~5 seconds, the app is closed (or still updating): ask the user to open it.
- Common failures:
  - Site asks to sign in / verify (often YouTube): ask the user to open ⚙ Settings → Account and sign in again,
    then right-click the row → Retry.
  - Skipped for size: only happens when a task sets a smaller limit (100 / 200). Use `大小上限=400`.
  - No connection: ⚙ Settings → Connection → check the proxy and press Test.
  - Magnet stuck at "fetching metadata": no peers; rare torrents may never start.

## 4. Fetch videos for editing or analysis

1. `device_list_dir` on the save folder, then `device_stage_files` (≤400 MB per file, ≤500 MB per call –
   fetch big files one at a time).
2. Copy into your workspace with a simple file name before processing.
3. Cut points: `ffmpeg -i v.mp4 -vf "scdet=threshold=5,metadata=print:file=-" -f null -` (score > 5 = hard cut).
4. Contact sheet:
   `ffmpeg -i v.mp4 -vf "fps=5,scale=150:-1,drawtext=text='%{pts\:flt}':x=2:y=2:fontsize=14:fontcolor=yellow:box=1:boxcolor=black,tile=8x5:padding=2" -frames:v 1 sheet.jpg`, then look at it.
5. Audio: convert to 16 kHz mono, measure loudness / onsets per 0.1 s, and transcribe with faster-whisper
   (`WhisperModel("small", compute_type="int8")`, word timestamps).
6. Report a timeline (what is on screen when, where the cuts and transitions are, where dialogue, sound effects
   and punchlines land), then the common patterns.

## Rules

- Don't touch the app's components in `App\` (yt-dlp, FFmpeg, Deno, aria2, WebView2) or its settings and sign-in
  data in `Data\settings\`, `Data\Firefox`, `Data\Browser`. Proxy, sign-in, size limit and language are changed by
  the user in ⚙ Settings. The download engine updates itself on every start.
- Only download what the user asked for and has the right to download. Before the user republishes downloaded
  footage, remind them about copyright / Content ID.
