// 视频下载仙器 · by SVEMSUN
// 独立的 Windows 程序：不需要 PowerShell，用 Windows 自带的 .NET Framework 4.8 运行。
// 程序所在文件夹里放 yt-dlp.exe / ffmpeg.exe / ffprobe.exe / deno.exe，整个文件夹复制到哪里都能用。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace YtQueue
{
    static class Program
    {
        // 文件夹结构：
        //   视频下载仙器\视频下载仙器.exe      启动器
        //   视频下载仙器\App\视频下载仙器64\           主程序和组件（本程序在这里）
        //   视频下载仙器\Data\                          设置、缓存、登录信息、任务、临时文件
        // 启动器会传 --data；直接双击本程序时也会自动找到 ..\..\Data
        static string FindDataDir(string root, string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--data") return Path.GetFullPath(args[i + 1]).TrimEnd('\\', '/');
            var app = Directory.GetParent(root);
            if (app != null && string.Equals(app.Name, "App", StringComparison.OrdinalIgnoreCase) && app.Parent != null)
                return Path.Combine(app.Parent.FullName, "Data");
            return root;
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run();
            if (args.Length > 2 && args[0] == "--tr")
            {
                I18n.SetLanguage(int.Parse(args[1]), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang"));
                File.WriteAllText(args[3], I18n.L(args[2]), Encoding.UTF8);
                return 0;
            }
            if (args.Length > 1 && args[0] == "--export-lang")
            {
                // 导出翻译模板：中文原文 → 英文，翻译者照着改成自己的语言
                File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(I18n.EnglishTable), new UTF8Encoding(false));
                return 0;
            }
            string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            string data = FindDataDir(root, args);
            bool created;
            string key = Util.Key(data.ToLowerInvariant());
            using (var mutex = new Mutex(true, "svemsunDownloader_" + key, out created))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, "svemsunDownloaderShow_" + key))
            {
                if (!created)
                {
                    // 已经开着（可能缩在托盘里）：通知它把窗口显示出来
                    wake.Set();
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm.DemoMode = args.Length > 0 && args[0] == "--demo";
                var form = new MainForm(root, data);
                if (args.Length > 0 && args[0] == "--demo") form.Demo();
                var waiter = new Thread(() =>
                {
                    while (true)
                    {
                        wake.WaitOne();
                        try { form.BeginInvoke((Action)form.RestoreFromTray); } catch { return; }
                    }
                }) { IsBackground = true };
                waiter.Start();
                Application.Run(form);
            }
            return 0;
        }
    }


    // ---------------- 界面语言（简体中文 / English）----------------
    // 程序里的文字都用中文写，英文模式下用这张表翻译：整句先查表，查不到再按片段（长的优先）替换。视频标题、文件名不翻译。
    static class I18n
    {
        // 当前界面语言：zh = 简体中文（程序里的原文），en = English（下面这张表），其他语言从 lang\<代码>.json 读取，缺的词条用英文补
        public static string Lang = "zh";
        public static bool En { get { return Lang != "zh"; } }
        public static readonly string[] Codes = { "zh", "en", "", "es", "pt-BR", "de", "fr", "ja", "ko", "ms", "id" };
        public static readonly string[] Names = { "简体中文", "English", "跟随系统 / System", "Español", "Português (Brasil)", "Deutsch", "Français", "日本語", "한국어", "Bahasa Melayu", "Bahasa Indonesia" };
        static Dictionary<string, string> extra;

        // 跟随系统：认得的语言直接用，其他一律英文
        public static string SystemCode()
        {
            var c = CultureInfo.CurrentUICulture;
            string two = c.TwoLetterISOLanguageName.ToLowerInvariant();
            switch (two)
            {
                case "zh": return "zh";
                case "pt": return "pt-BR";
                case "in": return "id";
                case "es": case "de": case "fr": case "ja": case "ko": case "ms": case "id": return two;
            }
            return "en";
        }

        public static void SetLanguage(int index, string langDir)
        {
            string code = index >= 0 && index < Codes.Length ? Codes[index] : "";
            if (code == "") code = SystemCode();
            // 先把语言包读好再一次性换上，避免后台线程在中途把半成品的翻译缓存起来
            Dictionary<string, string> loaded = null;
            if (code != "zh" && code != "en")
            {
                try
                {
                    string file = Path.Combine(langDir, code + ".json");
                    if (File.Exists(file))
                        loaded = ParseFlatJson(File.ReadAllText(file, Encoding.UTF8));
                }
                catch { loaded = null; }
            }
            lock (Table)
            {
                extra = loaded;
                fragments = null;
                Lang = code;
            }
        }

        // 语言包是一层 {"中文": "译文"}；自己解析，保证键值前后的空格原样保留
        public static Dictionary<string, string> ParseFlatJson(string text)
        {
            var d = new Dictionary<string, string>();
            int i = 0;
            Func<string> str = () =>
            {
                var sb = new StringBuilder();
                i++; // 开头的 "
                while (i < text.Length && text[i] != '"')
                {
                    char c = text[i++];
                    if (c != '\\') { sb.Append(c); continue; }
                    char e = text[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u': sb.Append((char)Convert.ToInt32(text.Substring(i, 4), 16)); i += 4; break;
                        default: sb.Append(e); break;
                    }
                }
                i++; // 结尾的 "
                return sb.ToString();
            };
            string key = null;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '"')
                {
                    string v = str();
                    if (key == null) key = v; else { d[key] = v; key = null; }
                }
                else i++;
            }
            return d;
        }

        public static string F(string key, params object[] args) { return string.Format(L(key), args); }

        // 给翻译者用：导出所有词条（中文原文 → 英文）
        public static Dictionary<string, string> EnglishTable { get { return Table; } }
        static readonly Dictionary<string, string> Table = new Dictionary<string, string>
        {
            { "视频下载仙器已经打开了（看看任务栏）。", "SVEMSUN Video Downloader is already running (check the taskbar)." },
            { "时间格式不对：", "Invalid time format: " },
            { "片段格式不对：", "Invalid clip format: " },
            { "（例如 5:00-8:00）", " (e.g. 5:00-8:00)" },
            { "片段结束时间要晚于开始时间：", "Clip end must be later than its start: " },
            { "大小未知", "size unknown" },
            { "视频下载仙器", "SVEMSUN Video Downloader" },
            { "欢迎使用 ", "Welcome to " },
            { "粘贴并下载", "Paste + Download" },
            { "智能下载", "Smart mode" },
            { "画质", "Res" },
            { "登录方式", "Sign-in" },
            { "不用登录", "None" },
            { "Cookies 文件", "Cookies file" },
            { "内置浏览器", "Built-in browser" },
            { "保存到", "Save to" },
            { "浏览…", "Browse…" },
            { "下载好的视频保存在这里", "Downloaded videos are saved here" },
            { "开启后：直接入队（不弹选项），同时下载 5 条，并按\"带宽\"设置自动限速。关闭后：每条链接入队前可选择画质和保存目录，一次下几条由\"按顺序\"决定。", "On: links are queued directly (no dialog), 5 downloads at once, speed limited by the \"Bandwidth\" setting. Off: choose quality and folder for each link; how many run at once depends on \"In order\"." },
            { "选择 Cookies…", "Choose cookies…" },
            { "Chrome / Edge 的浏览器配置目录，可留空。例如 Default 或 Profile 3", "Chrome / Edge profile folder, optional. E.g. Default or Profile 3" },
            { "按顺序", "In order" },
            { "加序号", "Number files" },
            { "开启后一次只下一条，严格按粘贴顺序逐条下载。关闭后同时下载 3 条。", "On: one download at a time, strictly in the order pasted. Off: 3 at a time." },
            { "开启后文件名前加序号，例如 01_标题 [ID].mp4，文件夹里的顺序和粘贴顺序一致。", "On: file names start with a number, e.g. 01_Title [ID].mp4, so the folder keeps the order you pasted." },
            { "带宽", "Speed" },
            { "不限速", "Unlimited" },
            { "下载总速度上限。自动：按测到的网速最多用约 70%，你在上网、看视频时会自动让出带宽，不影响正常上网。", "Total download speed limit. Auto: uses at most ~70% of the measured line speed and backs off while you browse or stream, so normal internet use isn't affected." },
            { "大小上限", "Max size" },
            { "优先选择不超过上限的清晰度；无论如何都超过上限的视频会跳过不下载。", "Picks the best quality under the limit; videos that exceed it at every quality are skipped." },
            { "✂ 片段下载", "✂ Clip" },
            { "前1分钟", "First 1 min" },
            { "前3分钟", "First 3 min" },
            { "前5分钟", "First 5 min" },
            { "前10分钟", "First 10 min" },
            { "只下载 ", "Only download " },
            { "整段", "Whole" },
            { "清空片段，下载整个视频", "Clear the clip and download the whole video" },
            { "留空=整个视频 · 精确到秒 · 加入后自动清空", "Empty = whole video · exact to the second · clears after adding" },
            { "只下载其中一段，例如 0:00-3:00（前 3 分钟）、5:00-8:00；多段用逗号隔开，例如 1:20-2:00, 5:00-8:00。每段单独保存成一个文件，切点精确到秒。填好后再粘贴或添加链接，用完自动清空。", "Download only part of a video, e.g. 0:00-3:00 (first 3 minutes) or 5:00-8:00; separate several clips with commas, e.g. 1:20-2:00, 5:00-8:00. Each clip is saved as its own file, cut exactly to the second. Fill this in, then paste or add the link; it clears automatically after use." },
            { "例如 0:00-3:00", "e.g. 0:00-3:00" },
            { "全部暂停", "Pause all" },
            { "全部继续", "Resume all" },
            { "清空列表", "Clear list" },
            { "停止并移除列表里所有任务（包括正在下载和排队的）。已经下载好的视频文件不会删除。", "Stops and removes every task in the list (including running and queued). Downloaded video files are not deleted." },
            { "🔍 全网搜索", "🔍 Multi-site search" },
            { "🔍 全网", "🔍 All sites" },
            { "粘贴视频链接 / 磁力链接，或输入关键字搜索", "Paste a video / magnet link, or type keywords to search" },
            { "搜索", "Search" },
            { "添加链接", "Add link" },
            { "主页：选择网站并搜索；再点一次回到下载列表", "Home: pick a site and search; click again to return to the download list" },
            { "粘贴视频链接或磁力链接（magnet:）按回车 = 加入下载；输入关键字按回车 = 到左边选的网站搜索", "Paste a video or magnet link and press Enter to download; type keywords and press Enter to search the site on the left" },
            { "用左边选的网站搜索关键字（框里是链接时直接加入下载）", "Search the site on the left (if the box holds a link, it is added to downloads)" },
            { "登录 YouTube…", "Sign in to YouTube…" },
            { "＋ 下载此视频", "+ Download this video" },
            { "＋ 下载此页", "+ Download this page" },
            { "回到下载列表", "Back to downloads" },
            { "把当前页面的视频加入下载队列（用上面的画质、保存目录等设置）", "Add the video on this page to the download queue (uses the quality, folder and other settings above)" },
            { "已加入下载：", "Added to downloads: " },
            { "（点「回到下载列表」查看）", " (click \"Back to downloads\" to see it)" },
            { "内置浏览器启动失败（", "The built-in browser failed to start (" },
            { "），已改用外部浏览器打开。缺少 Edge WebView2 运行库时请安装：", "); opened in your external browser instead. If the Edge WebView2 runtime is missing, install it: " },
            { "输入关键词，例如 horror movie trailer 2026", "Keywords, e.g. horror movie trailer 2026" },
            { "每个网站", "Per site" },
            { "开始搜索", "Start" },
            { "停止", "Stop" },
            { "时长", "Length" },
            { "分钟（0 = 不限）", "min (0 = any)" },
            { "最低清晰度", "Min quality" },
            { "标题必须含关键词", "Title must contain keywords" },
            { "匹配后自动下载", "Download matches" },
            { "打开表格", "Open table" },
            { "标题里要包含关键词里的每个词（不分大小写），过滤掉不相关的推荐视频", "The title must contain every keyword (case-insensitive), which filters out unrelated recommendations" },
            { "符合条件的视频直接加入下载队列（按上面的画质、大小上限、保存目录）", "Matching videos go straight into the download queue (using the quality, size limit and folder above)" },
            { "用 Excel 打开匹配结果表格（保存在下载目录里）", "Open the results table in Excel (saved in the download folder)" },
            { "选好网站和条件，输入关键词后点「开始搜索」。只保留能下载且符合条件的视频，其余自动丢弃。", "Pick sites and filters, type keywords and click Start. Only downloadable videos that match are kept; everything else is discarded." },
            { "预计大小", "Est. size" },
            { "清晰度", "Quality" },
            { "帧率", "FPS" },
            { "频道", "Channel" },
            { "状态", "Status" },
            { "网站", "Site" },
            { "标题", "Title" },
            { "双击一行在内置浏览器里打开", "Double-click a row to open it in the built-in browser" },
            { "正在停止…", "Stopping…" },
            { "请先输入关键词", "Enter keywords first" },
            { "请至少勾选一个网站", "Tick at least one site" },
            { "全网搜索需要内置浏览器，但它在这台电脑上启动失败（缺少 Edge WebView2 运行库）", "Multi-site search needs the built-in browser, which failed to start on this PC (Edge WebView2 runtime missing)" },
            { "第 1 步：正在 ", "Step 1: searching " },
            { " 搜索页打不开，跳过", " search page didn't open, skipped" },
            { "没有在所选网站找到视频链接（网站可能需要登录或出现了验证）", "No video links found on the selected sites (they may need sign-in or showed a verification check)" },
            { "第 2 步：检查能否下载…  已检查 ", "Step 2: checking downloadability…  checked " },
            { "已加入下载", "Added" },
            { "已在队列中", "Already queued" },
            { "未下载", "Not downloaded" },
            { "全网搜索出错：", "Search error: " },
            { "表格保存失败：", "Couldn't save the table: " },
            { "已停止。", "Stopped. " },
            { "完成。", "Done. " },
            { "（已加入下载）", " (added to downloads)" },
            { "。表格：", ". Table: " },
            { "多个网站一起搜：自动判断能不能下载、筛选、下载并整理成表格", "Search several sites at once: checks what can be downloaded, filters, downloads and saves a table" },
            { "选择下面的服务并输入搜索查询", "Choose a service below and enter a search query" },
            { "：在软件里打开（下方搜索框有关键字时直接搜索）", ": open in the app (searches directly if the box below has keywords)" },
            { "正在检查下载核心更新…（检查完自动开始下载）", "Checking for download engine updates… (downloads start when done)" },
            { "下载核心已自动更新到最新版 ", "Download engine updated to " },
            { "下载核心已是最新版 ", "Download engine is up to date " },
            { "检查更新失败（网络或代理不通），先用当前版本", "Update check failed (network or proxy unreachable); using the current version" },
            { "检查更新超时，先用当前版本", "Update check timed out; using the current version" },
            { "程序文件夹里缺少 ", "Missing from the program folder: " },
            { "，请重新解压完整的压缩包", "; please extract the full zip again" },
            { "没有找到 Firefox：请先安装 Firefox（已打开官网下载页），装好后再点\"登录 YouTube…\"", "Firefox not found: install Firefox (download page opened), then click \"Sign in to YouTube…\"" },
            { "已打开专用 Firefox：点右上角\"登录\"登录 YouTube，登录完可以关掉它，然后就能下载了", "Dedicated Firefox opened: sign in to YouTube (top right), then you can close it and start downloading" },
            { "在内置浏览器里登录 YouTube，登录好就能下载了（如果 Google 提示此浏览器不安全，请改用 Firefox 登录方式）", "Sign in to YouTube in the built-in browser, then you can download (if Google says the browser isn't secure, use the Firefox sign-in option)" },
            { "选择已导出的 YouTube Cookies", "Choose exported YouTube cookies" },
            { "Cookies 文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*", "Cookies text file (*.txt)|*.txt|All files (*.*)|*.*" },
            { "请选择 Netscape 格式的 Cookies 文本文件", "Choose a Netscape-format cookies text file" },
            { "已选择 Cookies 文件", "Cookies file selected" },
            { "」：打开视频后点右上角「＋ 下载此视频」", "\": open a video, then click \"+ Download this video\" (top right)" },
            { " - 下载选项", " - Download options" },
            { "加入队列", "Add to queue" },
            { "取消", "Cancel" },
            { "正在下载 ", "Downloading " },
            { "    等待 ", "    Waiting " },
            { "    暂停 ", "    Paused " },
            { "    网速约 ", "    Line speed ~" },
            { "，下载最多用 ", ", downloads use up to " },
            { " - 下载日志", " - Download log" },
            { "保存目录尚未创建", "The save folder doesn't exist yet" },
            { "等待下载（重试）", "Waiting (retry)" },
            { "等待继续下载", "Waiting to resume" },
            { "等待下载", "Waiting" },
            { "下载中点一下暂停，暂停时点一下继续，下载完点一下播放", "Click to pause while downloading, to resume when paused, or to play when finished" },
            { "暂停 / 继续", "Pause / Resume" },
            { "取消任务", "Cancel task" },
            { "打开文件所在位置", "Show in folder" },
            { "复制链接", "Copy link" },
            { "在浏览器打开", "Open in browser" },
            { "查看下载日志", "View log" },
            { "重试（使用当前设置）", "Retry (current settings)" },
            { "移出列表", "Remove from list" },
            { "只有正在下载或排队中的任务可以暂停", "Only running or queued tasks can be paused" },
            { "这个已经下载完了，要从列表去掉请用「移出列表」", "This one is finished; use \"Remove from list\" to remove it" },
            { "已复制链接", "Link copied" },
            { "失败的任务可以重新下载", "Only failed tasks can be retried" },
            { "请先暂停，再移出列表", "Pause it first, then remove it" },
            { "文件已经不在了（可能被移动或删除）", "The file is gone (moved or deleted?)" },
            { "Cookies 文件不可用，请重新选择后重试", "The cookies file can't be used; choose it again and retry" },
            { "还没登录：到 ⚙ 设置 → 账号，点\"登录 YouTube…\"，在弹出的 Firefox 里登录后右键重试", "Not signed in: go to ⚙ Settings → Account, click \"Sign in to YouTube…\", sign in in the Firefox window, then right-click and retry" },
            { "还没登录：到 ⚙ 设置 → 账号，点\"登录 YouTube…\"在内置浏览器里登录，然后右键重试", "Not signed in: go to ⚙ Settings → Account, click \"Sign in to YouTube…\" and sign in in the built-in browser, then right-click and retry" },
            { "缺少 BT 下载组件 SVEMSUN-bt.exe，请重新解压完整的压缩包", "The BT component SVEMSUN-bt.exe is missing; please extract the full zip again" },
            { "正在获取种子信息（磁力链接需要先找到节点，可能要几十秒）…", "Fetching torrent info (magnet links need to find peers first; this can take a minute)…" },
            { "正在读取种子…", "Reading torrent…" },
            { "正在获取种子信息… · 已连接节点 ", "Fetching torrent info… · peers " },
            { " · 节点 ", " · peers " },
            { "已下载 · 超过上限 ", "Downloaded · over the limit of " },
            { "下载完了但移动文件失败：", "Downloaded, but moving the files failed: " },
            { " · 文件还在 ", " · files are still in " },
            { "磁盘空间不够 · 右键查看日志", "Not enough disk space · right-click to view the log" },
            { "BT 下载失败（可能没有可用节点）· 右键查看日志，可右键重试", "BT download failed (maybe no peers) · right-click to view the log or retry" },
            { "正在下载片段 ", "Downloading clip " },
            { "（精确剪切，稍慢）…", " (exact cut, a bit slower)…" },
            { "正在读取视频信息…", "Reading video info…" },
            { "已暂停    ", "Paused    " },
            { "已取消    ", "Cancelled    " },
            { "列表已经是空的", "The list is already empty" },
            { "清空列表会停止 ", "Clearing the list stops " },
            { " 个正在下载 / 排队 / 暂停的任务，并删掉它们没下完的临时文件。\n已经下载好的视频不会删除。\n\n确定清空？", " running / queued / paused tasks and deletes their unfinished temp files.\nVideos already downloaded are not deleted.\n\nClear the list?" },
            { " - 清空列表", " - Clear list" },
            { "列表已清空（已下载好的视频都还在）    ", "List cleared (downloaded videos are untouched)    " },
            { "请选择有效的保存目录", "Choose a valid save folder" },
            { "请先选择有效的 Cookies 文件", "Choose a valid cookies file first" },
            { "浏览器配置目录请填 Default 或 Profile 加编号，或者留空", "Browser profile must be Default or Profile + number, or left empty" },
            { "没有找到有效的视频链接，请先复制链接", "No valid video link found; copy a link first" },
            { " 条链接，将按顺序加入队列", " links, will be queued in order" },
            { " 条重复链接", " duplicate links" },
            { "处理视频…", "Processing video…" },
            { "超过大小上限 ", "Over the size limit of " },
            { " MB，已跳过 · 调高上限后右键重试", " MB, skipped · raise the limit and right-click to retry" },
            { "YouTube 要求登录 · 到 ⚙ 设置 → 账号 重新登录后右键重试", "YouTube requires sign-in · sign in again in ⚙ Settings → Account, then right-click to retry" },
            { "YouTube 要求验证 · 到 ⚙ 设置 → 账号 选择新 Cookies 后右键重试", "YouTube requires verification · choose new cookies in ⚙ Settings → Account, then right-click to retry" },
            { "下载失败 · 右键查看日志", "Download failed · right-click to view the log" },
            { "没有不超过 ", "No version under " },
            { " MB 的版本，下载时会跳过", " MB; it will be skipped" },
            { "信息读取失败（不影响下载）", "Couldn't read info (download unaffected)" },
            { "信息读取超时（不影响下载）", "Reading info timed out (download unaffected)" },
            { "磁力 / BT 下载", "Magnet / BT download" },
            { "画质只能是 1080p/720p/480p/最佳：", "Quality must be 1080p/720p/480p/Best: " },
            { "大小上限只能是 0/100/200/400：", "Max size must be 0/100/200/400: " },
            { "任务文件 ", "Task file " },
            { "正在读取下载状态…", "Reading download status…" },
            { " 个任务没下载完，退出会停止它们（已经下载好的视频不受影响）。确定退出？", " tasks are unfinished; quitting stops them (downloaded videos are unaffected). Quit?" },
            { "设置文件读取失败，已使用默认设置", "Couldn't read the settings file; using defaults" },
            { "已下载", "Downloaded" },
            { "已在 ", "Searched " },
            { " 搜索「", " for \"" },
            { "，匹配 ", ", matched " },
            { "，丢弃 ", ", discarded " },
            { " 个，匹配 ", ", matched " },
            { "，跳过 ", ", skipped " },
            { "还有 ", "" },
            { "检查 ", "Checked " },
            { "已加入 ", "Added " },
            { "最佳", "Best" },
            { "自动", "Auto" },
            { "不限", "Any" },
            { "抖音", "Douyin" },
            { "约 ", "~" },
            { "%下载", "% downloaded" },
            { "，共 ", " of " },
            { " 个文件", " files" },
            { " 项", " items" },
            { "    共 ", "    Total " },
            { "共 ", "" },
            { "条", "items" },
            { "到", "to" },
            { " 条，跳过 ", ", skipped " },
            { " 条", "" },
            { " 个", "" },
            { "」…", "\"…" },
            { "「", "\"" },
            { "」", "\"" },
            { "序号,网站,标题,链接,时长,预计大小,清晰度,帧率,频道,播放量,上传日期,下载状态", "No.,Site,Title,Link,Length,Est. size,Quality,FPS,Channel,Views,Upload date,Status" },
            { "（by ", " (by " },
            { "（", " (" }, { "）", ")" }, { "：", ": " }, { "，", ", " }, { "。", ". " }, { "、", ", " },
            { "界面语言 / Language", "Language / 界面语言" },
            { "跟随系统 / System", "System / 跟随系统" },
            { "还剩{0}", "{0} left" },
            { "☕ 赞赏", "☕ Donate" },
            { "手动分段…", "Split manually…" },
            { " - 手动分段", " - Split" },
            { "文件大小：", "File size: " },
            { "按大小：每段不超过", "By size: each part at most" },
            { "按时长：每段", "By length: each part" },
            { "分钟", "min" },
            { "分好后把原文件放进回收站", "Move the original to the Recycle Bin afterwards" },
            { "不重新编码，画质不变；文件名后面加 [P1] [P2]…", "No re-encoding, same quality; names get [P1] [P2]…" },
            { "开始分段", "Split" },
            { "正在分段…", "Splitting…" },
            { "已下载 · 已手动分成 {0} 段", "Downloaded · split into {0} parts" },
            { "文件没有超过设定的大小 / 时长，不用分段", "The file is within that size / length; nothing to split" },
            { "分段失败", "Split failed" },
            { "只有已下载好、文件还在的视频可以分段", "Only downloaded videos whose file still exists can be split" },
            { "已下载 · 超过上限，已分成 {0} 段（每段不超过 {1} MB）", "Downloaded · over the limit, split into {0} parts (each ≤ {1} MB)" },
            { "MB，正在分段…", "MB, splitting…" },
            { "超过上限 ", "Over the limit of " },
            { "（分段失败）", " (split failed)" },
            { "网络中断，等网络恢复后自动继续…", "Network down; will resume automatically when it's back…" },
            { "    网络中断，等网络恢复后自动继续", "    Network down; resuming automatically when it's back" },
            { "正在全速下载整段，下完用显卡切出片段…", "Downloading the full video at full speed, then cutting the clip with the GPU…" },
            { "正在全速下载整段，下完在本机切出片段…", "Downloading the full video at full speed, then cutting the clip locally…" },
            { "显卡切割中…", "Cutting with GPU…" },
            { "切割中…", "Cutting…" },
            { "显卡切割中 ", "Cutting with GPU " },
            { "切割中 ", "Cutting " },
            { " - 移出列表", " - Remove from list" },
            { "这个视频已经下载到本地：", "This video has already been downloaded:" },
            { "只移出列表（保留视频文件）", "Remove from list only (keep the file)" },
            { "同时删除本地文件（放进回收站）", "Also delete the file (to Recycle Bin)" },
            { "已移出列表，视频文件已放进回收站", "Removed from the list; the video file was moved to the Recycle Bin" },
            { "已移出列表（视频文件保留）", "Removed from the list (the video file was kept)" },
            { "删除文件失败：", "Could not delete the file: " },
            { "喜欢这个软件？请作者喝杯咖啡（PayPal）", "Like this app? Buy the author a coffee (PayPal)" },
            { "关闭窗口时", "When closing the window" },
            { "每次询问", "Ask every time" },
            { "最小化到托盘", "Minimize to tray" },
            { "退出程序", "Quit" },
            { " - 关闭", " - Close" },
            { "要最小化到托盘继续运行，还是完全退出？", "Minimize to the tray and keep running, or quit completely?" },
            { "还有 {0} 个任务没下完：最小化后会继续下载，退出会停止它们（已下载的视频不受影响）。", "{0} tasks are unfinished: minimizing keeps them downloading; quitting stops them (downloaded videos are unaffected)." },
            { "记住我的选择（可在 ⚙ 设置 → 常规 里修改）", "Remember my choice (change it in ⚙ Settings → General)" },
            { "显示主界面", "Show window" },
            { "退出", "Quit" },
            { "仍在后台运行，双击托盘图标可以打开", "Still running in the background; double-click the tray icon to open it" },
            { "{0} 小时 {1} 分", "{0} h {1} min" },
            { "{0} 分 {1} 秒", "{0} min {1} s" },
            { "{0} 秒", "{0} s" },
            { "⚙ 设置", "⚙ Settings" },
            { " - 设置", " - Settings" },
            { "确定", "OK" },
            { "常规", "General" }, { "下载", "Download" }, { "账号", "Account" },
            { "按顺序（关闭智能下载时：一次只下一条，严格按粘贴顺序）", "In order (when Smart mode is off: one at a time, in the order pasted)" },
            { "加序号（文件名前加 01_、02_…，文件夹里的顺序和粘贴顺序一致）", "Number files (prefix 01_, 02_… so the folder keeps the pasted order)" },
            { "开启主界面的「智能下载」时，同时下载 5 条，「按顺序」不起作用。", "With Smart mode on, 5 downloads run at once and \"In order\" has no effect." },
            { "浏览器配置目录（可留空）", "Browser profile (optional)" },
            { "不用登录：大部分视频可以直接下。\nFirefox / 内置浏览器：点右边按钮登录一次 YouTube，之后下载自动用这个账号，不会过期。\nCookies 文件：选择从浏览器导出的 cookies.txt。\nChrome / Edge：直接读浏览器的登录信息（浏览器开着时可能读不到）。", "None: most videos download fine without signing in.\nFirefox / Built-in browser: sign in to YouTube once with the button on the right; downloads then use that account and it doesn't expire.\nCookies file: choose a cookies.txt exported from your browser.\nChrome / Edge: reads the browser's sign-in directly (may fail while the browser is open)." },
            { "已选择：", "Selected: " },
            { "还没有选择 Cookies 文件", "No cookies file selected yet" },
            { "专用 Firefox 已登录过 ✓", "Dedicated Firefox is signed in ✓" },
            { "内置浏览器已登录 YouTube ✓", "Built-in browser is signed in to YouTube ✓" },
            { "还没登录：点「登录 YouTube…」", "Not signed in: click \"Sign in to YouTube…\"" }, { "连接", "Connection" }, { "关于", "About" },
            { "系统启动时自动启动", "Start with Windows" },
            { "退出时如果还有没下完的任务，先确认", "Ask before quitting with unfinished tasks" },
            { "速度", "Speed" },
            { "自动：按测到的网速最多用约 70%，你上网、看视频时会自动让出带宽，不影响正常上网。", "Auto: uses at most ~70% of the measured line speed and backs off while you browse or stream." },
            { "启用代理", "Use proxy" },
            { "测试", "Test" },
            { "下载、读取视频信息、网站图标、登录用的 Firefox 都走这个代理。改完后新的下载马上生效；内置浏览器要重新打开软件才生效。磁力 / BT 下载不走代理。", "Downloads, video info, site icons and the sign-in Firefox all use this proxy. New downloads use it right away; the built-in browser needs an app restart. Magnet / BT downloads don't use the proxy." },
            { "地址格式应为 主机:端口，例如 127.0.0.1:20122", "Address must be host:port, e.g. 127.0.0.1:20122" },
            { "正在连接…", "Connecting…" },
            { "代理可以连接 ✓", "Proxy reachable ✓" },
            { "连不上这个代理（代理软件没开，或者端口不对）", "Can't reach this proxy (proxy app not running, or wrong port)" },
            { "下载核心、音视频处理、BT 下载等组件是开源软件，版权归原作者，许可说明在程序文件夹的「许可说明」里。", "The download engine, media processing and BT components are open-source software owned by their authors; see the license notices in the program folder." },
            { "打开许可说明", "Open licenses" },
            { "开机启动设置失败：", "Couldn't change start-with-Windows: " },
            { "代理设置保存失败：", "Couldn't save proxy settings: " },
            { "设置已保存。代理改动对内置浏览器要重新打开软件后生效", "Settings saved. Restart the app for the built-in browser to use the new proxy" },
            { "设置已保存", "Settings saved" },
            { "设置（登录、大小上限、速度、代理、语言…）", "Settings (sign-in, max size, speed, proxy, language…)" },
            { "✂ 选择片段…", "✂ Pick clip…" },
            { "✂ 选片段", "✂ Clip" },
            { " - 选择片段", " - Pick clip" },
            { "视频链接", "Video link" },
            { "打开", "Open" },
            { "正在打开视频…", "Opening video…" },
            { "▶ 播放", "▶ Play" },
            { "⏸ 暂停", "⏸ Pause" },
            { "当前 ", "Now " },
            { "设为开始 ⟦", "Set start ⟦" },
            { "⟧ 设为结束", "⟧ Set end" },
            { "▶ 预览这一段", "▶ Preview clip" },
            { "＋ 再加一段", "+ Add another" },
            { "删除", "Delete" },
            { "这一段 ", "Clip length " },
            { "✂ 下载选中片段", "✂ Download clip" },
            { "请先选出开始和结束", "Pick a start and end first" },
            { "请先粘贴视频链接", "Paste a video link first" },
            { "先在上面粘贴视频链接，再点「打开」", "Paste a video link above, then click Open" },
            { "视频预览打不开（", "Video preview unavailable (" },
            { "），可以直接在下面输入开始和结束时间", "); you can still type the start and end times below" },
            { "已加入片段下载：", "Clip download added: " },
            { "拖动两端的滑块选出要下载的部分；点时间轴跳到那个位置", "Drag the two handles to select the part to download; click the timeline to jump there" },
            { "把视频当前播放到的位置设为开始", "Use the current playback position as the start" },
            { "把视频当前播放到的位置设为结束", "Use the current playback position as the end" },
            { "把当前选中的这一段加入列表，再选下一段（每段单独保存成一个文件）", "Add the current selection to the list and pick another (each clip is saved as its own file)" },
            { "打开视频，在时间轴上选出要下载的部分（例如 5:02 到 6:30），确认后只下载这一段", "Open the video and select the part to download on the timeline (e.g. 5:02 to 6:30); only that part is downloaded" },
            { "只下载这个视频的一部分：打开选择片段窗口", "Download only part of this video: open the clip picker" },
            { "软件设置：界面语言 / Language", "Settings: language / 界面语言" },
            { "精确切割（显卡加速）", "Exact cut (GPU)" },
            { "精确切割（仅 CPU）", "Exact cut (CPU only)" },
            { "快速切割（不重新编码）", "Fast cut (no re-encode)" },
            { "留空=整个视频 · 加入后自动清空", "Empty = whole video · clears after adding" },
            { "精确切割：切点精确到秒，需要重新编码这一段。显卡加速会自动用 NVIDIA / Intel / AMD 显卡的硬件编码器，没有可用显卡时用 CPU 多核快速编码。\n快速切割：不重新编码，几乎和直接下载一样快，但起点会落在最近的关键帧，可能比设定时间早几秒。", "Exact cut: cuts to the second but re-encodes the clip. GPU mode uses the NVIDIA / Intel / AMD hardware encoder automatically, or fast multi-core CPU encoding if no GPU is available.\nFast cut: no re-encoding, almost as fast as a normal download, but the start snaps to the nearest keyframe and may be a few seconds early." },
            { "精确切割加速：已检测到 ", "Exact-cut acceleration: detected " },
            { " 显卡硬件编码", " GPU hardware encoding" },
            { "精确切割加速：没有检测到可用的显卡编码器，使用 CPU 多核快速编码", "Exact-cut acceleration: no usable GPU encoder found; using fast multi-core CPU encoding" },
            { "（快速切割）…", " (fast cut)…" },
            { "显卡编码失败，改用 CPU 重新切割…", "GPU encoding failed, re-cutting on the CPU…" },
            { "（精确切割 · 显卡加速）…", " (exact cut · GPU)…" },
            { "（精确切割 · CPU）…", " (exact cut · CPU)…" },
        };
        static List<KeyValuePair<string, string>> fragments;

        public static string L(string s)
        {
            if (!En || string.IsNullOrEmpty(s)) return s;
            string hit;
            if (extra != null && extra.TryGetValue(s, out hit) && hit != null) return hit;
            if (Table.TryGetValue(s, out hit)) return hit;
            List<KeyValuePair<string, string>> frags;
            lock (Table)
            {
                if (fragments == null)
                {
                    var merged = new Dictionary<string, string>(Table);
                if (extra != null) foreach (var kv in extra) if (kv.Value != null) merged[kv.Key] = kv.Value;
                    fragments = merged.Where(p => !(p.Key.Length == 1 && p.Key[0] >= 0x4E00 && p.Key[0] <= 0x9FFF)).OrderByDescending(p => p.Key.Length).ToList();
                }
                frags = fragments;
            }
            var sb = new StringBuilder(s);
            foreach (var p in frags)
                if (sb.ToString().IndexOf(p.Key, StringComparison.Ordinal) >= 0) sb.Replace(p.Key, p.Value);
            return sb.ToString();
        }
    }

    // 会跟着界面语言翻译的标签：程序里照常写中文，显示时按当前语言翻译
    class LLabel : Label
    {
        string raw = "";
        public override string Text
        {
            get { return base.Text; }
            set { raw = value ?? ""; base.Text = I18n.L(raw); }
        }
        public void Relocalize() { base.Text = I18n.L(raw); }
    }

    // 选择片段用的时间轴：两个滑块（开始 / 结束）+ 红色播放位置线
    class RangeBar : Control
    {
        public double Duration, Start, End, Pos;
        public event Action Changed;
        public event Action<double> SeekRequested;
        int drag = -1;
        const int Pad = 12;

        public RangeBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.White;
            Cursor = Cursors.Hand;
        }

        float X(double t) { return Pad + (float)((Width - 2 * Pad) * (Duration > 0 ? Math.Max(0, Math.Min(1, t / Duration)) : 0)); }
        double T(int x) { return Duration <= 0 ? 0 : Math.Max(0, Math.Min(Duration, (x - Pad) / (double)Math.Max(1, Width - 2 * Pad) * Duration)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int mid = Height / 2 + 2;
            using (var track = new SolidBrush(Color.FromArgb(215, 222, 235))) g.FillRectangle(track, Pad, mid - 4, Width - 2 * Pad, 8);
            if (Duration > 0)
            {
                float a = X(Start), b = X(End);
                using (var sel = new SolidBrush(Color.FromArgb(38, 76, 177))) g.FillRectangle(sel, a, mid - 5, Math.Max(1, b - a), 10);
                using (var h = new SolidBrush(Color.FromArgb(20, 50, 130)))
                {
                    g.FillRectangle(h, a - 4, 6, 8, Height - 10);
                    g.FillRectangle(h, b - 4, 6, 8, Height - 10);
                }
                using (var f = new Font("Segoe UI", 8f))
                using (var br = new SolidBrush(Color.FromArgb(77, 92, 118)))
                {
                    g.DrawString("0:00", f, br, Pad - 4, 0);
                    string total = Util.FormatTime(Math.Round(Duration));
                    var sz = g.MeasureString(total, f);
                    g.DrawString(total, f, br, Width - Pad - sz.Width + 4, 0);
                }
                float p = X(Pos);
                using (var pen = new Pen(Color.FromArgb(220, 40, 40), 2)) g.DrawLine(pen, p, 4, p, Height - 2);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Duration <= 0) return;
            float a = X(Start), b = X(End);
            if (Math.Abs(e.X - a) <= 9 && Math.Abs(e.X - a) <= Math.Abs(e.X - b)) drag = 0;
            else if (Math.Abs(e.X - b) <= 9) drag = 1;
            else { drag = 2; if (SeekRequested != null) SeekRequested(T(e.X)); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag < 0) { float a = X(Start), b = X(End); Cursor = Math.Abs(e.X - a) <= 9 || Math.Abs(e.X - b) <= 9 ? Cursors.SizeWE : Cursors.Hand; return; }
            double t = T(e.X);
            if (drag == 0) Start = Math.Min(t, End - 0.5);
            else if (drag == 1) End = Math.Max(t, Start + 0.5);
            else { if (SeekRequested != null) SeekRequested(t); return; }
            Start = Math.Max(0, Start); End = Math.Min(Duration, End);
            Invalidate();
            if (Changed != null) Changed();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if ((drag == 0 || drag == 1) && SeekRequested != null) SeekRequested(drag == 0 ? Start : Math.Max(Start, End - 2));   // 松手后跳到这个位置，方便看画面
            drag = -1;
        }
    }

    // 4K 风格的下拉按钮：文字后面紧跟一个小 ⌄，鼠标移上去底色变浅灰，点开是菜单。
    // 背后仍然是原来的 ComboBox（隐藏），程序逻辑照旧读写它。
    class DropButton : Control
    {
        readonly ComboBox src;
        bool hover;
        public DropButton(ComboBox src)
        {
            this.src = src;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = src.Font;
            src.SelectedIndexChanged += (s, e) => { Fit(); Invalidate(); };
            src.EnabledChanged += (s, e) => { Enabled = src.Enabled; Invalidate(); };
        }
        string Display { get { return src.SelectedItem == null ? "" : I18n.L(src.SelectedItem.ToString()); } }
        public int MaxWidth = 400;
        public void Fit()
        {
            int w = TextRenderer.MeasureText(Display, Font).Width;
            Width = Math.Min(MaxWidth, w + (int)(Font.Height * 2.0));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // 和「前1分钟」那些按钮一样：白底 + 浅灰边框，鼠标移上去底色变浅蓝灰
            g.Clear(hover && Enabled ? Color.FromArgb(238, 242, 248) : Color.White);
            using (var border = new Pen(Color.FromArgb(214, 219, 227))) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            int pad = Font.Height / 2;
            var size = TextRenderer.MeasureText(Display, Font);
            int textW = Math.Min(size.Width, Width - Font.Height - pad);
            TextRenderer.DrawText(g, Display, Font, new Rectangle(pad, 0, textW, Height), Enabled ? Color.FromArgb(25, 30, 40) : Color.Gray,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            // ⌄ 小箭头，紧跟在文字后面
            float cx = pad + textW + Font.Height * 0.5f, cy = Height / 2f + 1, a = Font.Height * 0.22f;
            using (var pen = new Pen(Color.FromArgb(110, 118, 130), Math.Max(1.4f, Font.Height / 11f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - a, cy - a * 0.55f), new PointF(cx, cy + a * 0.45f), new PointF(cx + a, cy - a * 0.55f) });
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (!Enabled) return;
            var menu = new ContextMenuStrip { Font = Font, ShowImageMargin = false, ShowCheckMargin = true };
            for (int i = 0; i < src.Items.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(I18n.L(src.Items[i].ToString())) { Checked = i == src.SelectedIndex };
                item.Click += (s, ev) => src.SelectedIndex = index;
                menu.Items.Add(item);
            }
            menu.Closed += (s, ev) => BeginInvoke((Action)menu.Dispose);
            menu.Show(this, new Point(0, Height + 2));
        }
    }

    // 赞赏按钮：圆角胶囊底色，文字右边带一个点赞大拇指
    class PillButton : Control
    {
        bool hover;
        static Image thumb;
        static Image Thumb
        {
            get
            {
                if (thumb == null)
                    try { thumb = Image.FromStream(new MemoryStream(Convert.FromBase64String(ThumbPng))); } catch { }
                return thumb;
            }
        }
        const string ThumbPng = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAwCAYAAABXAvmHAAANEUlEQVR42s2aaWxc13XHf+fe996s5MxwZiiRFEXJ1r7YiiLbEuzasuM6CQI7jgHabgoE7oKmKdwgH4oucFFJKZqmEYqiRVy4bpumKFoZUpoPQVI0qB3Z9Za6VuJFkndLsqiNFBdxmeUt9/TDkJQoybBMyY0fcPFmBnhzz/+ec//nnP99wkdwKYiA/tn9LLhnC79ZzrMxbWg8/kzm+d0/advz2KHBU7oNIztwfNwuVUQV+e6X6Tn5KAf1PwPVpyqqT5d0+B869Hv3LTy287bK/QDbtmEudz5zpQHs2YMRQUvtfGJBj7eaQl9MfmFCujvp2FRNPn1ftnvtIm/XH91U/tSOHTi9TBBXHED/zB/HdIDv8H0hjiwaW22Kza9MxZs/nWVF2f7lGgjYjgLysQEwe1lyGGn9vwggrY0xqV5pTSq5dl1w7d03FO4UQXf3z9+OjwyAi42H8S6+tgaWbUjpskrwACD9a9CPDYAnD7RMHj2aWxBPeWAUPd+8WE2mw0q+KJv7l+UrsgOn8wyjK++BJ1u3yYnANJsBmLnWS4tnJbFoZ8Gv3NiXWgKwZ55hdOUBbG3dFhZttx9YQPS8HAECLkFdohxvuMrHiYVk63YSwNZit0Z9H/QioWGE5lRCWFdy+ctLZlcUQH8/BoGvbimtLuW8DUngK07thTBh5Fhs6g2lr8QAwIF5bmTvSgK4vYQRSB4pmocW9/l+tmoTYqyc74NE3eTxxEyG7q1/enP0iILIjvkBuGIe+Lvfwv/yo0Tf+mzHl/oqwf2LN/kOI+ZcBlIF8YXJwciNnXAkVvc+dZBJWhv4F+YB2XsL9tZHiXZ+pnzn8jbv79dvDVxxSUpoqsxZfQUsHNkf27FJx1DD7QLY84vaA9to1T23PkX8158rf+Wqdu/fN/5yNujZmBFtqnCe8eJBOBYnY4djmYjcCy9kh5/WbZgDe1rO+X8FsG0bZgc43Yj/3bsr317bmfrbLXfl/N7r0qohcn7cqwK+MPB6RGNcqeP+dc8ekj0HkR3gZIZhBVQxqljdi7d7N3a6ar0oQJm38Ttwv3ZTvvqpanb3kk5/68o70kllWWC0oRcYPzOTU/TF703JO2+HQ1/8vr8KBkb6wQ6uoDQ0SuPgEJPvu9ICT/wJ3pPgdpzTR8h8jP/Tr+O+dnO+8sly7r+WL/I2rPhMJir0+L7WFTEX73DwhYmToT77WF0y7Y2RrhUjz/UUWB4E+BN12jIpwlRAY2hUzpxp6PEgxZFihsMvvsdrdY9X7/pDPTqTFM9thj4sANF+jOzBfufu6o/X9aW2rrkzE+cqnqeN9zF+hn0CYejtkGf21Nl84whdaxtQmwZnoDHi8dYb7Vy9bIpsMYamwcXK6ASoTRqR6CuTTX700rv8471/xTFVRAT9UCy0ezdG7iV55K7KN5dXva0rbk9Fuar3/it/kWD1fSWMjR76WdadGfUlSQTrIycG0tqYEk4cNzi1ijWaKxiCjLHL1pPuWs71jAxfX87Xvrr36zwowmO6DXPJHtjdj713D8nOO8u3Lc/6j6+/OZ1cdVPGal3lg4yf8cDgWyEv/GAKPzAUi03aCyEuEWo1SxRZgkKa9k6f0gJDe9ngZywmaDneOVEUZ8YGvMnj481/e44Nv/0or1+qB+TAGnTzIjILPfvt7l5PFm9MGQ0/2PgL6MIJq9eOsXhpbTZ1aQJSWQCldrCuxUkJ4BRiABUjTjDGuGw1ypenUretTe5X2H5J02+7BbtjB+5XN1a+0l3wVi/dHCRexhiSD9nkOCGTTejuqRE1IWxC2IBYfMiV0MihNdCmQqzMNptylsYIAiHl6cICfZeUiXf3Y/vX4N5L8tWKZ/6ge5XnKlcHRpuXEPcXpwF0JqymSV9SGTCCqF5aZtJWrpgFoCDsvsij/ahIa50f+Vz2z/u6vc4lNwQOJyLzKF2MgXrdMnI6xYKuJmF4XgU0s+J6kcJIAWswUQOSSE6Mc2gGgAgo9148IPoXdfRsXZ/+/WWd7jeWb05cuugbDRWRD692gaJOePWlIklyhq6eBljQaJpPPQPqztEBpOWRmTzsnDI87I0e04E/3sXf6DaMB+jnbykUH/6VM790YozOKKazmJfe3jJdUUJldHhinddoFtu6VEsrugwR8zPeQFR3gNIMDf/zXIXuRXX6lk6RzcSk/CFMoQTGA1WippJEjmbNUZ9QJseU8cEmUjO6eJX1vnZnfIc8xGPy0k5ypSw/WbyY61s7/ryJFcjmE0pVi0nPq+pVB5IVDj9f4+UnmgQZoVxpEkWG2pSH5zlIIpwJEOuhqiQxCIpzkMoK+Q5Lqcen2mto1wGiiQYvH6bf+/lIefMDa+PrXbMZxxgRYxBrwPrg+UgqY0w6Y1uLPr/uTwSI4PSAw6nhquWTrFw1ThxDkghxKDT9ItpWwEzPIQaCtCGVM9igVYogQCK4+qLYTw7ZYjZ50Fu5NLveLWhXo2oCbbWEc8hb3WxczlfpxYPaSMLQ0YRcW8Ki3iniuMVE1ihemyXX1wG+xxwNxmlrzRxoY4ZWFeMHVv2ceIz3elvWpXvJqDCZJCDmbITMPCBweWIv4gnv7qvTmFKybaYVHmlwKpAotOVRUtCI58wn5yRAkbOfHaixTiPHiBmtSQkR3AXqgVye8Tod+3nhxKt13tyX0LukSRA43nmrDTst2qmCWINMT3fu4IKeQlux1Ww6wppJhKfN2GRSmM0KV/LyBcnCwL4GL/wwYmF3kw2bRlm24gyH383z2v42rFX8FEjcnMYsaCtJzRkzrZekLEjoTPO4N3jcvf7iIXZ61nwEhwwCE4Mxbz5XZ+hIxMo1da5ePoGq0rOoQe2aMfa/XOT0YIq+q2p0dDTJ5UeRcuFCklMgdIRTwtRIzcnwsJw40/jxE+/y67/7MCe8OMFe8UMOBydea9De6bP2RkN68hTRdNZ1Ds6MBhRLEdaDV35exPMcwfMRQe4MQUbOHvEAYSjgHMYagrTSW0XSgRT+e7+Oq2K8tpyMg+CuoMYiAiu25sC3MF4jHG7VB34A7x3OMTSU4uZbh8i3xUxOWKYmPGphhsjPzYaMMRCkwc8Y8iVDps0QFDzDeJIwMbF5xxd4UIRvetWSN4aAkflL3Bf1QgiECdgUJhXg6k3EwMhpn0o1pK09JmxANpuQzydI7wJoy82lbGWWRkkUDR3OK2DtsCumohsAzKFj4Sihu3y+vIgXRFoMY8vV2SLNekrYlJadIiQxxDaDmhw6kaCTenZMKdpQNGzlAwHECCrWWEMIYF4/FB7VUD+6w44kQfIFbKkDF8GCrgajoylOnkgTpKdzjRcgIojhwnEum4uAi51EkWJamqo5fro5EEeqCPKRAJCWlm4rnbggTbXSpG9JjZ/9b4njR9P4KfDdFJCAtDwzh0anvyNGnZjYTJ72mUrk2Tf5AYB3zZrM28ZIiJCatzx2ic2A7ewiHjjCumtGmZys8NNnyyzsDuntnaQcD5JdXEVydk5fAAJJDM2GmKlh78zJifo7J9l+z06e0m0Yb+8TU0NLysGxard/ldTdeWT0/jt7upm69J2TJJDK4lU7OLJvktGRgM4FTVwCBw8U0ZcTsoUzZIs+6bzBBpbAC7HaVImdBKkzh+su+ZeXj7Lrnm/x2rSs4gTg2A+X/Uf3qswdbjSJjRUPmW2JZHolZDbDyKxEDh5C1GrKL6nyEEGjmL3/PE6+LWTTDaMANGqGRhRQM1VqU5ao7oiiFpWm8tYtKE6ZqYnT+xb9jm4CRXdjZboB8wBOHRv+fnfOfdaoWmIP4hm12ydJhEQVh49TIRE4edgwPBDTs8pzC1en1M8ag0OItcUuOleJkHOU2DgSmqHHqt4xjECzaQh8R7a3jY5qAXS6oJt5SEUIBfYPfuLhB7husI992w+cDQyv5YrR77z0DbJLy3LjT19sy9caJq2iubCpeefEBFZLYZSoFYJsYArOiQA6PJB4p/YnlJdZSr2eK1aNk5QRrAgOaRU30xXb9N1vN5QWWo68m2Vhd1ONdSQJYkwGqSetEnpWbwE1BmJ16nCxtnTRc19RkLnCzQURHwDyxfWF7JRBNxQTb+vyQtr4KgD7jzc/WbD2PqPcUS7YjkrZkCtb8mWDn7d4OSGdFRVP8HwUBWeFsfcieeFHDVnSV2PVunF86xzlilLqEhcnQqsVVodgNHHUBryhNybf7vwG6/UwzelQ1TkAdDeWKsJWHKDWTGd1/eAm8gtbcp23VzPXuVBvKKbsJpSlnkdXW9YWrAVjhFSqJZmEDcGpYkQYm3T1tnxiVq9spnp6mnhdechmzm6oJILRUYaHGoeee50vff4veMad95aLXIKWNgfA9m1nf197sHXKfsFrMwvIPXRNofPaarbjjVNxNSEqS2ILqqg1LnaJObmow4zWaAyeOplJeZ656Zol8Za2jvqSzmq9lMu7HIaRXIpjA6M8/tQr7Pq9XZyeEXTPner/AGKa6VN+NlW7AAAAAElFTkSuQmCC";
        public PillButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            ForeColor = Color.FromArgb(70, 45, 0);
        }
        int IconSize { get { return (int)(Font.Height * 1.15); } }
        public void FitSize()
        {
            var t = TextRenderer.MeasureText(Text, Font);
            int h = Math.Max(t.Height, IconSize) + Font.Height / 2 + 4;
            Size = new Size(PillWidth(t.Width, h) + 8 + IconSize, h);
        }
        static int PillWidth(int textWidth, int h) { return h / 2 + textWidth + h / 2; }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            int h = Height - 1, r = h;
            var t = TextRenderer.MeasureText(Text, Font);
            int pw = PillWidth(t.Width, Height) - 1;
            using (var path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(0, 0, r, r, 90, 180);
                path.AddArc(pw - r, 0, r, r, 270, 180);
                path.CloseFigure();
                using (var b = new SolidBrush(hover ? Color.FromArgb(255, 212, 105) : Color.FromArgb(255, 196, 57))) g.FillPath(b, path);
            }
            int x = Height / 2;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, t.Width + 2, Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
            if (Thumb != null)
            {
                int s = IconSize;
                g.DrawImage(Thumb, new Rectangle(pw + 8, (Height - s) / 2, s, s));
            }
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    }

    // 设置按钮：画一个标准的齿轮图标（8 个齿 + 中间圆孔），鼠标移上去底色变浅
    class GearButton : Control
    {
        bool hover;
        public GearButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            if (hover)
                using (var b = new SolidBrush(Color.FromArgb(234, 237, 243))) g.FillEllipse(b, 1, 1, Width - 3, Height - 3);
            float cx = Width / 2f, cy = Height / 2f;
            float rOuter = Math.Min(Width, Height) * 0.36f, rInner = rOuter * 0.74f, rHole = rOuter * 0.36f;
            int teeth = 8;
            var pts = new List<PointF>();
            for (int i = 0; i < teeth; i++)
            {
                double a0 = Math.PI * 2 * i / teeth;
                double w = Math.PI * 2 / teeth;
                foreach (var f in new[] { -0.30, -0.18, 0.18, 0.30 })
                {
                    float rr = Math.Abs(f) < 0.25 ? rOuter : rInner;
                    double a = a0 + f * w;
                    pts.Add(new PointF(cx + (float)(rr * Math.Cos(a)), cy + (float)(rr * Math.Sin(a))));
                }
            }
            using (var pen = new Pen(Color.FromArgb(55, 62, 75), Math.Max(1.6f, Height / 22f)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
            {
                g.DrawPolygon(pen, pts.ToArray());
                g.DrawEllipse(pen, cx - rHole, cy - rHole, rHole * 2, rHole * 2);
            }
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    }

    // ---------------- 数据 ----------------
    class Section
    {
        public string Spec = "", Display = "", FileTag = "";
        public double Start, End;
        public double Length { get { return End - Start; } }
    }

    class DlSettings
    {
        public string Quality = "1080p", Folder = "", Cookie = "", Profile = "";
        public int Login, SizeMB, CutMode;
        public bool Numbered = true;
        public Section Section;
        public DlSettings Clone() { return (DlSettings)MemberwiseClone(); }
    }

    class InfoData
    {
        public double Dur, Size, W, H, Fps, FileBytes;
        public string Channel = "", Title = "";
        public long T;
        public InfoData Clone() { return (InfoData)MemberwiseClone(); }
    }

    // 启动一个 yt-dlp 进程，实时收集它的输出
    class Runner : IDisposable
    {
        public Process P;
        readonly object gate = new object();
        readonly StringBuilder log = new StringBuilder();
        public string Progress, Title, FilePath, Meta, Info, AriaFile, CutUs;

        public static Runner Start(string exe, IEnumerable<string> args, string workDir)
        {
            var r = new Runner();
            var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(Util.Quote)))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = workDir
            };
            r.P = new Process { StartInfo = psi };
            r.P.OutputDataReceived += (s, e) => r.OnLine(e.Data);
            r.P.ErrorDataReceived += (s, e) => r.OnLine(e.Data);
            r.P.Start();
            r.P.BeginOutputReadLine();
            r.P.BeginErrorReadLine();
            return r;
        }

        void OnLine(string line)
        {
            if (line == null) return;
            lock (gate)
            {
                if (line.StartsWith("QUEUE_PROGRESS=")) { Progress = line.Substring(15); return; }
                if (line.StartsWith("out_time_us=") || line.StartsWith("out_time_ms=")) { CutUs = line.Substring(line.IndexOf('=') + 1); return; }
                if (line.StartsWith("progress=") || line.StartsWith("frame=") || line.StartsWith("fps=") || line.StartsWith("bitrate=") || line.StartsWith("total_size=") || line.StartsWith("out_time=") || line.StartsWith("dup_frames=") || line.StartsWith("drop_frames=") || line.StartsWith("speed=") || line.StartsWith("stream_")) return;
                if (line.StartsWith("[#")) { Progress = line; return; }                       // aria2 进度
                if (line.StartsWith("FILE: ")) { AriaFile = line.Substring(6).Replace("[MEMORY]", "").Replace("[METADATA]", "").Trim(); return; }
                if (line.StartsWith(" *** Download Progress") || line.StartsWith("====") || line.StartsWith("----") || line.Length == 0) return;
                int dc = line.IndexOf("Download complete: ", StringComparison.Ordinal);
                if (dc >= 0 && line.IndexOf("[METADATA]", StringComparison.Ordinal) < 0) FilePath = line.Substring(dc + 19).Trim();
                if (line.StartsWith("QUEUE_TITLE=")) Title = line.Substring(12);
                else if (line.StartsWith("QUEUE_FILE=")) FilePath = line.Substring(11).Trim();
                else if (line.StartsWith("QUEUE_META=")) Meta = line.Substring(11);
                else if (line.StartsWith("QUEUE_INFO=")) Info = line.Substring(11);
                if (log.Length < 300000) log.AppendLine(line);
            }
        }

        public string Log { get { lock (gate) return log.ToString(); } }
        public bool Exited { get { try { return P.HasExited; } catch { return true; } } }
        public int Finish()
        {
            try { P.WaitForExit(); return P.ExitCode; } catch { return -1; }
        }
        public void Kill()
        {
            try
            {
                if (!P.HasExited)
                {
                    // /T 连同 yt-dlp 启动的 ffmpeg 一起结束
                    var k = Process.Start(new ProcessStartInfo("taskkill.exe", "/PID " + P.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true });
                    if (k != null) k.WaitForExit(5000);
                    P.WaitForExit(5000);
                }
            }
            catch { }
        }
        public void Dispose() { try { P.Dispose(); } catch { } }
    }

    class Job
    {
        public string Address, Prefix = "";
        public int Number;
        public DlSettings Settings;
        public Panel Row;
        public PictureBox Thumb;
        public Label Title, Detail, Info;
        public ProgressBar Progress;
        public Button More;
        public string State = "queued";
        public Runner Proc, InfoProc;
        public string Temp, Output, Log = "", ThumbStamp, InfoKey, InfoTemp, InfoState;
        public double Speed, Cap;
        public DateTime? StartedAt, InfoStarted;
        public InfoData Meta;
        public bool UsedGpu, GpuRetried;
        // 本地切割：先用 yt-dlp 分块全速下完整视频，再在本机用显卡切出这一段
        public bool LocalCut, Cutting, CutGpu;
        public string FullFile, CutTarget, DlMeta, DownloadLog;
        public DateTime? WaitInfoSince;
        public bool Hover;
    }

    // ---------------- 工具函数（和界面无关，可以单独测试） ----------------
    static class Util
    {
        public static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1).Append('"'); bs = 0; continue; }
                sb.Append('\\', bs).Append(c);
                bs = 0;
            }
            sb.Append('\\', bs * 2).Append('"');
            return sb.ToString();
        }

        public static string Key(string text)
        {
            using (var sha = SHA1.Create())
            {
                var hex = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
                return hex.Substring(0, 20).ToLowerInvariant();
            }
        }

        public static double Num(string v)
        {
            double n;
            if (!string.IsNullOrWhiteSpace(v) && double.TryParse(v.Trim(), NumberStyles.Float, CI, out n) && !double.IsNaN(n)) return n;
            return 0;
        }

        public static string FormatTime(double seconds, string sep = ":")
        {
            int s = (int)Math.Floor(seconds);
            string text = s >= 3600
                ? string.Format("{0}{3}{1:D2}{3}{2:D2}", s / 3600, (s % 3600) / 60, s % 60, sep)
                : string.Format("{0:D2}{2}{1:D2}", s / 60, s % 60, sep);
            string digits = (seconds - s).ToString("0.###", CI);
            if (digits.StartsWith("0.")) text += digits.Substring(1);
            return text;
        }

        public static double ParseTime(string value)
        {
            value = value.Trim();
            if (!Regex.IsMatch(value, @"^\d+(:\d{1,2}){0,2}(\.\d+)?$")) throw new Exception("时间格式不对：" + value);
            double total = 0;
            foreach (var part in value.Split(':')) total = total * 60 + double.Parse(part, CI);
            return total;
        }

        // 把 "5:00-8:00, 12:30-13:00" 解析成 yt-dlp 的 --download-sections 参数，每段单独下载成一个文件
        public static List<Section> ParseSections(string text)
        {
            var list = new List<Section>();
            text = Regex.Replace(Regex.Replace(Regex.Replace((text ?? "").Trim(), "[，、；;]", ","), "[～~—–至到]", "-"), "：", ":");
            if (text.Length == 0) return list;
            foreach (var raw in text.Split(','))
            {
                var piece = raw.Trim();
                if (piece.Length == 0) continue;
                var ends = Regex.Split(piece, @"\s*-\s*");
                if (ends.Length != 2) throw new Exception("片段格式不对：" + piece + "（例如 5:00-8:00）");
                double start = ParseTime(ends[0]), end = ParseTime(ends[1]);
                if (end <= start) throw new Exception("片段结束时间要晚于开始时间：" + piece);
                list.Add(new Section
                {
                    Start = start, End = end,
                    Spec = "*" + start.ToString(CI) + "-" + end.ToString(CI),
                    Display = FormatTime(start) + "-" + FormatTime(end),
                    FileTag = FormatTime(start, ".") + "-" + FormatTime(end, ".")
                });
            }
            return list;
        }

        // 视频链接和磁力链接（magnet:）都认；按出现顺序，去掉重复的
        public static List<string> GetLinks(string text)
        {
            var seen = new HashSet<string>();
            var list = new List<string>();
            foreach (Match m in Regex.Matches(text ?? "", "(?i)magnet:\\?[^\\s<>\"'\u2E80-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF]+|https?://[^\\s<>\"'\u2E80-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF]+"))
            {
                var value = m.Value.TrimEnd('.', ',', ';', ':', ')', ']', '}');
                if (value.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
                {
                    string hash = MagnetHash(value);
                    if (hash.Length > 0 && seen.Add("btih:" + hash)) list.Add(value);
                    continue;
                }
                Uri uri;
                if (Uri.TryCreate(value, UriKind.Absolute, out uri) && (uri.Scheme == "http" || uri.Scheme == "https") && seen.Add(uri.AbsoluteUri)) list.Add(uri.AbsoluteUri);
            }
            return list;
        }

        public static bool IsYouTube(string address)
        {
            try
            {
                string h = new Uri(address).Host.ToLowerInvariant();
                return h == "youtube.com" || h == "youtu.be" || h.EndsWith(".youtube.com");
            }
            catch { return false; }
        }

        // ---- 磁力 / BT ----
        public static bool IsBt(string address)
        {
            if (address.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) return true;
            try { return new Uri(address).AbsolutePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        public static string MagnetHash(string magnet)
        {
            var m = Regex.Match(magnet, @"(?i)xt=urn:bt[im]h:([0-9a-z]{32,64})");
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
        }

        public static string BtName(string address)
        {
            var m = Regex.Match(address, @"(?i)[?&]dn=([^&]+)");
            if (m.Success) { try { return Uri.UnescapeDataString(m.Groups[1].Value.Replace('+', ' ')); } catch { } }
            string hash = MagnetHash(address);
            if (hash.Length > 0) return "磁力链接 " + hash.Substring(0, 8);
            try { return Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(new Uri(address).AbsolutePath)); } catch { return "BT 任务"; }
        }

        public static double ParseSize(string v)
        {
            var m = Regex.Match(v ?? "", @"([\d.]+)\s*([KMGT]?)i?B");
            if (!m.Success) return 0;
            double n = Num(m.Groups[1].Value);
            switch (m.Groups[2].Value) { case "K": return n * 1024; case "M": return n * 1048576; case "G": return n * 1073741824; case "T": return n * 1099511627776; }
            return n;
        }

        public static double ParseEta(string v)
        {
            double total = 0; bool any = false;
            foreach (Match m in Regex.Matches(v ?? "", @"(\d+)([hms])")) { any = true; total += Num(m.Groups[1].Value) * (m.Groups[2].Value == "h" ? 3600 : m.Groups[2].Value == "m" ? 60 : 1); }
            return any ? total : -1;
        }

        // aria2 每秒一行的进度：[#ed3d3d 288KiB/2.3MiB(11%) CN:1 SD:3 DL:151KiB ETA:14s]
        public static bool ParseAria(string line, out double pct, out double done, out double total, out double speed, out double eta, out int peers)
        {
            pct = done = total = speed = 0; eta = -1; peers = 0;
            var m = Regex.Match(line ?? "", @"^\[#\w+\s+(?:SEED\([^)]*\)\s+)?([\d.]+[KMGT]?i?B)(?:/([\d.]+[KMGT]?i?B)\((\d+)%\))?");
            if (!m.Success) return false;
            done = ParseSize(m.Groups[1].Value);
            total = ParseSize(m.Groups[2].Value);
            pct = Num(m.Groups[3].Value);
            var d = Regex.Match(line, @"DL:([\d.]+[KMGT]?i?B)"); if (d.Success) speed = ParseSize(d.Groups[1].Value);
            var e = Regex.Match(line, @"ETA:(\w+)"); if (e.Success) eta = ParseEta(e.Groups[1].Value);
            var c = Regex.Match(line, @"CN:(\d+)"); if (c.Success) peers = (int)Num(c.Groups[1].Value);
            return true;
        }

        public static double ParseSpeed(string text)
        {
            var m = Regex.Match(text ?? "", @"([\d.]+)\s*([KMG]?)i?B/s");
            if (!m.Success) return 0;
            double v = Num(m.Groups[1].Value);
            switch (m.Groups[2].Value)
            {
                case "G": return v * 1073741824.0;
                case "M": return v * 1048576.0;
                case "K": return v * 1024.0;
            }
            return v;
        }

        public static string FormatRate(double bps)
        {
            return bps >= 1048576 ? (bps / 1048576).ToString("0.0", CI) + " MB/s" : (bps / 1024).ToString("0", CI) + " KB/s";
        }

        public static string FormatSize(double bytes)
        {
            return bytes >= 1073741824 ? (bytes / 1073741824).ToString("0.00", CI) + " GB" : (bytes / 1048576).ToString("0.0", CI) + " MB";
        }

        // 大小上限直接写进画质条件：在不超过上限的版本里挑最清晰的（大小未知的版本也允许，再由 --max-filesize 兜底）
        public static string FormatString(DlSettings s)
        {
            string v = "", t = "";
            // 大小上限不再影响选画质：优先 1080p（或你选的画质），下载好后按实际大小判断，超过上限就自动分段
            string format = "bv*" + v + "+ba/b" + t + (v != "" ? "/bv*+ba/b" : "");
            if (!string.IsNullOrEmpty(s.Quality) && s.Quality != "最佳")
            {
                string h = s.Quality.TrimEnd('p');
                format = "bv[height<=" + h + "][vcodec^=avc1]" + v + "+ba[acodec^=mp4a]/bv[height<=" + h + "]" + v + "+ba/b[height<=" + h + "]" + t;
                if (v != "") format += "/bv[height<=" + h + "][vcodec^=avc1]+ba[acodec^=mp4a]/bv[height<=" + h + "]+ba/b[height<=" + h + "]";
            }
            return format;
        }

        // 视频信息一行：时长 · 大小 · MP4 · 1080p · 30fps · 频道（和 4K Video Downloader 一样）
        public static string InfoLine(InfoData m, DlSettings s, bool completed, out bool warn)
        {
            warn = false;
            var parts = new List<string>();
            double whole = m.Dur;
            double cut = s != null && s.Section != null ? s.Section.Length : 0;
            double dur = cut > 0 ? cut : whole;
            if (dur > 0) parts.Add(FormatTime(Math.Round(dur)));
            if (m.FileBytes > 0) parts.Add(FormatSize(m.FileBytes));
            else if (m.Size > 0)
            {
                double bytes = cut > 0 && whole > 0 ? m.Size * Math.Min(1, cut / whole) : m.Size;
                parts.Add("约 " + FormatSize(bytes));
                if (cut <= 0 && s != null && s.SizeMB > 0 && bytes > s.SizeMB * 1048576.0) warn = true;
            }
            else if (!completed) parts.Add("大小未知");
            parts.Add("MP4");
            if (m.W > 0 && m.H > 0) parts.Add((int)Math.Min(m.W, m.H) + "p");
            else if (m.H > 0) parts.Add((int)m.H + "p");
            if (m.Fps > 0) parts.Add(Math.Round(m.Fps).ToString(CI) + "fps");
            if (!string.IsNullOrEmpty(m.Channel)) parts.Add(m.Channel);
            return string.Join(" · ", parts);
        }

        // 和 4K 一样："37%下载 · 12.3 MB，共 180.1 MB"，后面跟速度和剩余时间
        public static string ProgressLine(double percent, double done, double total, double estimate, double speed, double eta)
        {
            if (total <= 0) total = estimate;
            if (done <= 0 && total > 0) done = total * percent / 100;
            string text = ((int)percent).ToString(CI) + "%下载";
            if (total > 0) text += " · " + FormatSize(done) + "，共 " + FormatSize(total);
            if (eta >= 0 && speed > 0) text += " · " + I18n.F("还剩{0}", FormatEta(eta));
            if (speed > 0) text += " · " + (speed * 8 / 1e6 >= 10 ? (speed * 8 / 1e6).ToString("0", CI) : (speed * 8 / 1e6).ToString("0.0", CI)) + " Mbps";
            return text;
        }

        public static string FormatEta(double seconds)
        {
            int s = (int)Math.Round(seconds);
            if (s >= 3600) return I18n.F("{0} 小时 {1} 分", s / 3600, s % 3600 / 60);
            if (s >= 60) return I18n.F("{0} 分 {1} 秒", s / 60, s % 60);
            return I18n.F("{0} 秒", s);
        }

        public static string FixedNA(string v) { return v == null || v == "NA" ? "" : v; }

        public static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from))
            {
                try { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), false); } catch { }
            }
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }

    // ---------------- 主窗口 ----------------
    class MainForm : Form
    {
        readonly string root, data, confFile, inbox, inboxDone, inboxStatus, inboxLog, settingsFile, cacheDir, cacheFile, firefoxProfile;
        float scale = 1f;
        Button paste, pick, browse, pauseAll, resumeAll, clearAll, add, homeBtn, search;
        CheckBox smart, sequential, numbered;
        ComboBox quality, login, bandwidth, sizeLimit, site, cutMode;
        TextBox profile, cookie, folder, entry, sectionBox;
        Label status;
        Panel list, homePanel;
        ToolTip tip = new ToolTip();
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly List<Job> tasks = new List<Job>();
        int activeLimit = 1, tick;
        bool loadingSettings, bwDirty, infoDirty;
        double bwCapacity, bwOther;
        long bwLastBytes;
        DateTime? bwLastTime;
        readonly List<double> bwSamples = new List<double>();
        int bwProbeTick;
        readonly Dictionary<string, int> numberByFolder = new Dictionary<string, int>();
        readonly Dictionary<string, InfoData> infoCache = new Dictionary<string, InfoData>();
        public const string AppName = "视频下载仙器";
        public const string Signature = "SVEMSUN";
        const int InfoLimit = 2;
        const int RowH = 76;

        static readonly string[][] Sites =
        {
            new[] { "YouTube", "https://www.youtube.com/", "https://www.youtube.com/results?search_query=", "#E62117", "youtube.com" },
            new[] { "Bilibili", "https://www.bilibili.com/", "https://search.bilibili.com/all?keyword=", "#00A1D6", "bilibili.com" },
            new[] { "TikTok", "https://www.tiktok.com/", "https://www.tiktok.com/search?q=", "#111111", "tiktok.com" },
            new[] { "抖音", "https://www.douyin.com/", "https://www.douyin.com/search/", "#1C0B19", "douyin.com" },
            new[] { "Vimeo", "https://vimeo.com/", "https://vimeo.com/search?q=", "#1AB7EA", "vimeo.com" },
            new[] { "Facebook", "https://www.facebook.com/watch/", "https://www.facebook.com/search/videos/?q=", "#1877F2", "facebook.com" },
            new[] { "Instagram", "https://www.instagram.com/", "https://www.instagram.com/explore/search/keyword/?q=", "#C13584", "instagram.com" },
            new[] { "X / Twitter", "https://x.com/", "https://x.com/search?f=video&q=", "#222222", "x.com" },
            new[] { "SoundCloud", "https://soundcloud.com/", "https://soundcloud.com/search?q=", "#FF5500", "soundcloud.com" },
            new[] { "Twitch", "https://www.twitch.tv/", "https://www.twitch.tv/search?term=", "#9146FF", "twitch.tv" },
            new[] { "Dailymotion", "https://www.dailymotion.com/", "https://www.dailymotion.com/search/", "#0D5BE1", "dailymotion.com" },
            new[] { "Rumble", "https://rumble.com/", "https://rumble.com/search/video?q=", "#5DBA3B", "rumble.com" },
        };

        // 网络稳定：只走 IPv4、每次请求最多 10 MB 分块、卡住 20 秒自动重连并等待重试
        static readonly string[] StableArgs = { "--force-ipv4", "--socket-timeout", "20", "--retries", "20", "--fragment-retries", "20", "--retry-sleep", "exp=2:30", "--http-chunk-size", "10M" };

        int S(double v) { return (int)Math.Round(v * scale); }

        T Ctl<T>(Control parent, string text, int x, int y, int w, int h) where T : Control, new()
        {
            var c = new T { Text = text };
            c.SetBounds(S(x), S(y), S(w), S(h));
            parent.Controls.Add(c);
            return c;
        }

        ComboBox Combo(int x, int y, int w, params string[] items)
        {
            var c = Ctl<ComboBox>(this, "", x, y, w, 30);
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            HookCombo(c);
            c.Items.AddRange(items);
            c.SelectedIndex = 0;
            return c;
        }

        public MainForm(string root, string data)
        {
            this.root = root;
            this.data = data;
            bool portable = !string.Equals(root, data, StringComparison.OrdinalIgnoreCase);
            string settingsDir = portable ? Path.Combine(data, "settings") : root;
            try { Directory.CreateDirectory(settingsDir); } catch { }
            inbox = Path.Combine(data, "任务");
            inboxDone = Path.Combine(inbox, "已处理");
            inboxStatus = Path.Combine(inbox, "状态.txt");
            inboxLog = Path.Combine(inbox, "日志.txt");
            settingsFile = Path.Combine(settingsDir, "设置.json");
            cacheDir = Path.Combine(data, portable ? "cache" : "缓存");
            cacheFile = Path.Combine(cacheDir, "视频信息.json");
            firefoxProfile = Path.Combine(data, portable ? "Firefox" : "Firefox配置");
            confFile = Path.Combine(settingsDir, "代理设置.conf");
            if (portable) tempRoot = Path.Combine(data, "Temp");
            if (portable)
            {
                // 第一次运行：从 App\DefaultData\settings 复制默认设置
                try
                {
                    var defaults = Path.Combine(Directory.GetParent(root).FullName, "DefaultData", "settings");
                    if (Directory.Exists(defaults))
                        foreach (var f in Directory.GetFiles(defaults))
                        {
                            var to = Path.Combine(settingsDir, Path.GetFileName(f));
                            if (!File.Exists(to)) File.Copy(f, to);
                        }
                }
                catch { }
            }
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildUi();
            MigrateOldData();
            LoadInfoCache();
            LoadSettings();
            ApplyLanguage();
            UpdateLimit();
            status.Text = "欢迎使用 " + AppName + "（by " + Signature + "）    " + QueueSummary();
            try { Directory.CreateDirectory(inbox); } catch { }
            EnsureUtf8Bom(ConfFile);
            RestoreList();
            CheckTools();
            StartUpdate();
            DetectEncoder();
            timer.Interval = 800;
            timer.Tick += (s, e) => OnTick();
            timer.Start();
        }

        // ---------- 界面 ----------
        void BuildUi()
        {
            Text = I18n.L(AppName) + "  ·  by " + Signature;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 10f);
            ClientSize = new Size(S(980), S(650));
            MinimumSize = new Size(S(1000), S(450));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(240, 244, 250);
            KeyPreview = true;

            // 第一行：粘贴并下载 · 智能下载 · 画质 · 登录方式 · 保存到
            paste = Ctl<Button>(this, "粘贴并下载", 18, 15, 145, 42);
            paste.BackColor = Color.FromArgb(38, 76, 177);
            paste.ForeColor = Color.White;
            paste.FlatStyle = FlatStyle.Flat;
            smart = Ctl<CheckBox>(this, "智能下载", 177, 21, 103, 32);
            smart.Checked = true;
            Ctl<Label>(this, "画质", 285, 26, 42, 25);
            quality = Combo(327, 22, 92, "1080p", "720p", "480p", "最佳");
            // 登录方式、Cookies、按顺序、加序号、带宽、大小上限都放进「设置」里，主界面只留常用的
            login = Combo(503, 22, 112, "不用登录", "Cookies 文件", "Chrome", "Edge", "Firefox", "内置浏览器");
            login.Visible = false;
            Ctl<Label>(this, "保存到", 431, 26, 58, 25);
            folder = Ctl<TextBox>(this, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SVEMSUN Video Downloader"), 489, 23, 355, 28);
            folder.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            browse = Ctl<Button>(this, "浏览…", 850, 20, 70, 33);
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tip.SetToolTip(folder, "下载好的视频保存在这里");
            tip.SetToolTip(smart, "开启后：直接入队（不弹选项），同时下载 5 条，并按\"带宽\"设置自动限速。关闭后：每条链接入队前可选择画质和保存目录，一次下几条由\"按顺序\"决定。");

            // 这些控件不显示在主界面，由「设置」窗口读写
            pick = Ctl<Button>(this, "选择 Cookies…", 18, 66, 145, 32);
            cookie = Ctl<TextBox>(this, "", 176, 68, 200, 27);
            cookie.ReadOnly = true;
            cookie.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            profile = Ctl<TextBox>(this, "", 382, 68, 92, 27);
            profile.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            profile.Enabled = false;
            tip.SetToolTip(profile, "Chrome / Edge 的浏览器配置目录，可留空。例如 Default 或 Profile 3");
            sequential = Ctl<CheckBox>(this, "按顺序", 484, 66, 80, 32);
            sequential.Checked = true;
            sequential.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            numbered = Ctl<CheckBox>(this, "加序号", 566, 66, 86, 32);
            numbered.Checked = true;
            numbered.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tip.SetToolTip(sequential, "开启后一次只下一条，严格按粘贴顺序逐条下载。关闭后同时下载 3 条。");
            tip.SetToolTip(numbered, "开启后文件名前加序号，例如 01_标题 [ID].mp4，文件夹里的顺序和粘贴顺序一致。");
            var bwLabel = Ctl<Label>(this, "带宽", 660, 72, 44, 24);
            bwLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bandwidth = Combo(704, 68, 94, "自动", "不限速", "2 MB/s", "5 MB/s", "10 MB/s", "20 MB/s");
            bandwidth.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tip.SetToolTip(bandwidth, "下载总速度上限。自动：按测到的网速最多用约 70%，你在上网、看视频时会自动让出带宽，不影响正常上网。");
            var sizeLabel = Ctl<Label>(this, "大小上限", 806, 72, 72, 24);
            sizeLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            sizeLimit = Combo(878, 68, 84, "不限", "400 MB", "200 MB", "100 MB");
            sizeLimit.SelectedIndex = 1;
            sizeLimit.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tip.SetToolTip(sizeLimit, "优先选择不超过上限的清晰度；无论如何都超过上限的视频会跳过不下载。");

            foreach (var c in new Control[] { pick, cookie, profile, sequential, numbered, bwLabel, bandwidth, sizeLabel, sizeLimit }) c.Visible = false;

            // 第二行：精准片段下载（比如 10 分钟的视频只要前 3 分钟）
            var clipLabel = Ctl<Label>(this, "✂ 片段下载", 18, 72, 98, 24);
            clipLabel.ForeColor = Color.FromArgb(38, 76, 177);
            clipLabel.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            sectionBox = Ctl<TextBox>(this, "", 118, 68, 190, 28);
            var pickClip = Ctl<Button>(this, "✂ 选择片段…", 316, 66, 120, 32);
            pickClip.BackColor = Color.FromArgb(38, 76, 177); pickClip.ForeColor = Color.White; pickClip.FlatStyle = FlatStyle.Flat;
            pickClip.Click += (s, e) => Safe(() => ShowClipPicker(ClipSourceUrl(), false));
            tip.SetToolTip(pickClip, "打开视频，在时间轴上选出要下载的部分（例如 5:02 到 6:30），确认后只下载这一段");
            int qx = 444;
            foreach (var preset in new[] { new[] { "前1分钟", "0:00-1:00" }, new[] { "前3分钟", "0:00-3:00" }, new[] { "前5分钟", "0:00-5:00" } })
            {
                var value = preset[1];
                var b = Ctl<Button>(this, preset[0], qx, 66, preset[0].Length > 4 ? 84 : 76, 32);
                b.Click += (s, e) => { sectionBox.Text = value; sectionBox.Focus(); sectionBox.SelectionStart = sectionBox.Text.Length; };
                tip.SetToolTip(b, "只下载 " + value);
                qx += preset[0].Length > 4 ? 88 : 80;
            }
            var clipClear = Ctl<Button>(this, "整段", qx, 66, 60, 32);
            clipClear.Click += (s, e) => sectionBox.Clear();
            tip.SetToolTip(clipClear, "清空片段，下载整个视频");
            cutMode = Ctl<ComboBox>(this, "", qx + 68, 68, 160, 28);
            // 设置：只显示齿轮图标，放在第一行最右边（和 4K 一样）
            settingsBtn = new GearButton();
            settingsBtn.SetBounds(S(920), S(15), S(42), S(42));
            Controls.Add(settingsBtn);
            settingsBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            settingsBtn.Tag = "noloc";
            tip.SetToolTip(settingsBtn, "设置（登录、大小上限、速度、代理、语言…）");
            settingsBtn.Click += (s, e) => Safe(ShowSettingsDialog);
            cutMode.DropDownStyle = ComboBoxStyle.DropDownList;
            HookCombo(cutMode);
            cutMode.Items.AddRange(new object[] { "精确切割（显卡加速）", "精确切割（仅 CPU）", "快速切割（不重新编码）" });
            cutMode.SelectedIndex = 0;
            tip.SetToolTip(cutMode, "精确切割：切点精确到秒，需要重新编码这一段。显卡加速会自动用 NVIDIA / Intel / AMD 显卡的硬件编码器，没有可用显卡时用 CPU 多核快速编码。\n快速切割：不重新编码，几乎和直接下载一样快，但起点会落在最近的关键帧，可能比设定时间早几秒。");

            sectionBox.TextChanged += (s, e) =>
            {
                bool on = sectionBox.Text.Trim().Length > 0;
                sectionBox.BackColor = on ? Color.FromArgb(255, 244, 200) : SystemColors.Window;
                clipLabel.ForeColor = on ? Color.FromArgb(200, 110, 0) : Color.FromArgb(38, 76, 177);
            };
            tip.SetToolTip(sectionBox, "只下载其中一段，例如 0:00-3:00（前 3 分钟）、5:00-8:00；多段用逗号隔开，例如 1:20-2:00, 5:00-8:00。每段单独保存成一个文件，切点精确到秒。填好后再粘贴或添加链接，用完自动清空。");
            sectionBox.HandleCreated += (s, e) => SetCue(sectionBox, "例如 0:00-3:00");
            status = Ctl<LLabel>(this, "", 18, 113, 560, 32);
            status.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            status.ForeColor = Color.FromArgb(36, 60, 100);
            status.AutoEllipsis = true;

            pauseAll = Ctl<Button>(this, "全部暂停", 590, 110, 110, 32);
            pauseAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            resumeAll = Ctl<Button>(this, "全部继续", 706, 110, 110, 32);
            resumeAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            clearAll = Ctl<Button>(this, "清空列表", 822, 110, 140, 32);
            clearAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tip.SetToolTip(clearAll, "停止并移除列表里所有任务（包括正在下载和排队的）。已经下载好的视频文件不会删除。");
            list = Ctl<Panel>(this, "", 18, 149, 944, 438);
            list.BackColor = Color.White;
            list.AutoScroll = true;
            list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            // 底部：主页按钮 + 网站 + 搜索框（粘贴链接 = 加入下载；输入关键字 = 到所选网站搜索）
            homeBtn = Ctl<Button>(this, "⌂", 18, 603, 40, 34);
            homeBtn.Font = new Font("Segoe UI Symbol", 13f);
            homeBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            site = Combo(64, 606, 112, Sites.Select(x => x[0]).Concat(new[] { "🔍 全网" }).ToArray());
            site.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            entry = Ctl<TextBox>(this, "", 182, 606, 548, 28);
            entry.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            entry.HandleCreated += (s, e) => SetCue(entry, "粘贴视频链接 / 磁力链接，或输入关键字搜索");
            search = Ctl<Button>(this, "搜索", 738, 603, 92, 34);
            search.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            add = Ctl<Button>(this, "添加链接", 839, 602, 123, 34);
            add.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            tip.SetToolTip(homeBtn, "主页：选择网站并搜索；再点一次回到下载列表");
            tip.SetToolTip(entry, "粘贴视频链接或磁力链接（magnet:）按回车 = 加入下载；输入关键字按回车 = 到左边选的网站搜索");
            tip.SetToolTip(search, "用左边选的网站搜索关键字（框里是链接时直接加入下载）");

            // 事件
            login.SelectedIndexChanged += (s, e) =>
            {
                profile.Enabled = login.SelectedIndex == 2 || login.SelectedIndex == 3;
                pick.Text = I18n.L(login.SelectedIndex >= 4 ? "登录 YouTube…" : "选择 Cookies…");
            };
            browse.Click += (s, e) => { var v = PickFolder(this, folder.Text); if (v != null) folder.Text = v; };
            pick.Click += (s, e) => Safe(PickLogin);
            paste.Click += (s, e) => Safe(() => AddDownloads(Clipboard.GetText()));
            add.Click += (s, e) => Safe(EntryDownload);
            search.Click += (s, e) => Safe(SearchEntry);
            homeBtn.Click += (s, e) => ToggleHome();
            BuildHomePanel();
            BuildBrowserPanel();
            BuildSearchPanel();
            MakeDrop(netCount); MakeDrop(netMinHeight);
            entry.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Safe(SearchEntry); } };
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.V && !entry.Focused && !folder.Focused && !profile.Focused && !sectionBox.Focused)
                {
                    e.SuppressKeyPress = true;
                    Safe(() => AddDownloads(Clipboard.GetText()));
                }
            };
            sequential.CheckedChanged += (s, e) => { UpdateLimit(); PumpQueue(); };
            smart.CheckedChanged += (s, e) => { UpdateLimit(); PumpQueue(); };
            pauseAll.Click += (s, e) => { foreach (var t in tasks.ToList()) if (t.State == "running" || t.State == "queued") PauseTask(t); PumpQueue(); };
            resumeAll.Click += (s, e) => { foreach (var t in tasks.ToList()) ResumeTask(t); PumpQueue(); };
            clearAll.Click += (s, e) => Safe(ClearAllTasks);
            bandwidth.SelectedIndexChanged += (s, e) => { if (loadingSettings) return; try { Rebalance(true); } catch { } status.Text = QueueSummary(); };
            list.Resize += (s, e) => UpdateLayoutRows();
            foreach (var c in new[] { quality, login, sizeLimit, bandwidth, site, cutMode }) c.SelectedIndexChanged += (s, e) => SaveSettings();
            foreach (var c in new[] { sequential, numbered, smart }) c.CheckedChanged += (s, e) => SaveSettings();
            foreach (var c in new[] { cookie, profile, folder }) c.TextChanged += (s, e) => SaveSettings();
            FormClosing += OnClosing;
            StyleUi();
            ClientSize = new Size(S(1100), S(680));   // 控件按 980 宽排好后再放大，靠锚点拉伸
        }

        // ---------- 层次感（照 4K）：浅灰底 + 白色顶栏卡片 + 白色列表卡片 + 白色底栏，中间有柔和阴影 ----------
        static readonly Color PageGray = Color.FromArgb(242, 243, 246);
        static readonly Color LineGray = Color.FromArgb(214, 219, 227);

        class Shadow : Control
        {
            public bool Up;
            public Shadow() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 0 || Height <= 0) return;
                var r = new Rectangle(0, 0, Width, Height);
                using (var b = new System.Drawing.Drawing2D.LinearGradientBrush(r, Up ? PageGray : Color.FromArgb(214, 218, 226), Up ? Color.FromArgb(214, 218, 226) : PageGray, 90f))
                    e.Graphics.FillRectangle(b, r);
            }
        }

        void StyleUi()
        {
            BackColor = PageGray;
            // 顶栏：前三行（粘贴、设置、片段）放进一张白色卡片
            var header = Ctl<Panel>(this, "", 0, 0, 980, 106);
            header.BackColor = Color.White;
            header.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var bottomBar = Ctl<Panel>(this, "", 0, 592, 980, 58);
            bottomBar.BackColor = Color.White;
            bottomBar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            foreach (Control c in Controls.Cast<Control>().ToList())
            {
                if (c == header || c == bottomBar) continue;
                if (c.Bottom <= S(106)) { header.Controls.Add(c); }
                else if (c.Top >= S(596)) { int y = c.Top - bottomBar.Top; bottomBar.Controls.Add(c); c.Top = y; }
            }
            var shadowTop = new Shadow();
            shadowTop.SetBounds(0, S(106), S(980), S(7));
            shadowTop.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(shadowTop);
            var shadowBottom = new Shadow { Up = true };
            shadowBottom.SetBounds(0, S(585), S(980), S(7));
            shadowBottom.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(shadowBottom);
            header.SendToBack(); bottomBar.SendToBack();
            // 列表 / 主页 / 浏览器 / 全网搜索：白色卡片
            foreach (var p in new Control[] { list, homePanel, browserPanel, searchPanel }) if (p != null) p.BackColor = Color.White;
            FlatStyleAll(this);
            // 主界面上的下拉框换成 4K 风格（文字 + 紧跟的小箭头，悬停变色）
            foreach (var c in new[] { quality, cutMode, site }) MakeDrop(c);
        }

        void MakeDrop(ComboBox c)
        {
            var parent = c.Parent;
            var d = new DropButton(c) { MaxWidth = c.Width + S(24), Anchor = c.Anchor };
            d.SetBounds(c.Left, c.Top - S(2), c.Width, c.Height + S(4));
            parent.Controls.Add(d);
            d.BringToFront();
            d.Fit();
            c.Visible = false;
            string t = tip.GetToolTip(c);
            if (!string.IsNullOrEmpty(t)) tip.SetToolTip(d, t);
        }

        // 按钮、输入框统一成扁平的浅色边框（主界面、每一行、各个窗口都用）
        void FlatStyleAll(Control root)
        {
            Action<Control> flat = null;
            flat = parent =>
            {
                foreach (Control c in parent.Controls)
                {
                    if (c is ButtonBase) c.Cursor = Cursors.Hand;   // 鼠标移到按钮 / 勾选框上变成手形
                    var b = c as Button;
                    if (b != null && b.FlatStyle != FlatStyle.Flat)
                    {
                        b.FlatStyle = FlatStyle.Flat;
                        b.BackColor = Color.White;
                        b.FlatAppearance.BorderColor = LineGray;
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(238, 242, 248);
                    }
                    else if (b != null && b.BackColor == Color.FromArgb(38, 76, 177))
                    {
                        b.FlatAppearance.BorderSize = 0;
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 94, 200);
                    }
                    var cb = c as ComboBox;
                    if (cb != null) cb.FlatStyle = FlatStyle.Flat;
                    var tb = c as TextBox;
                    if (tb != null) tb.BorderStyle = BorderStyle.FixedSingle;
                    if (!(c is Button)) flat(c);
                }
            };
            flat(root);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        static readonly Dictionary<TextBox, string> cues = new Dictionary<TextBox, string>();
        static void SetCue(TextBox box, string text)
        {
            cues[box] = text;
            try { SendMessage(box.Handle, 0x1501, (IntPtr)1, I18n.L(text)); } catch { }   // 输入框里的灰色提示文字
        }

        // ---------- 界面语言 ----------
        GearButton settingsBtn;
        int closeAction;   // 关闭窗口时：0 = 每次询问，1 = 最小化到托盘，2 = 退出程序
        bool reallyExit;
        NotifyIcon tray;
        const string DonateUrl = "https://paypal.me/lingyouliyu";

        // ---------- 托盘 ----------
        void EnsureTray()
        {
            if (tray != null) return;
            tray = new NotifyIcon { Icon = Icon, Text = I18n.L(AppName), Visible = false };
            var menu = new ContextMenuStrip();
            var show = menu.Items.Add(I18n.L("显示主界面"));
            show.Click += (s, e) => RestoreFromTray();
            var quit = menu.Items.Add(I18n.L("退出"));
            quit.Click += (s, e) => { reallyExit = true; Close(); };
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => RestoreFromTray();
            menu.Opening += (s, e) => { show.Text = I18n.L("显示主界面"); quit.Text = I18n.L("退出"); };
        }

        public void RestoreFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            ShowInTaskbar = true;
            Activate();
            BringToFront();
            if (tray != null) tray.Visible = false;
        }

        bool trayHinted;
        void MinimizeToTray()
        {
            EnsureTray();
            tray.Text = I18n.L(AppName);
            tray.Visible = true;
            Hide();
            if (!trayHinted) { trayHinted = true; try { tray.ShowBalloonTip(3000, I18n.L(AppName), I18n.L("仍在后台运行，双击托盘图标可以打开"), ToolTipIcon.Info); } catch { } }
        }

        // 点 × 时：最小化到托盘还是完全退出（可以记住选择）
        int AskCloseAction(int unfinished)
        {
            using (var d = new Form())
            {
                d.Text = I18n.L(AppName + " - 关闭");
                d.StartPosition = FormStartPosition.CenterParent;
                d.FormBorderStyle = FormBorderStyle.FixedDialog;
                d.MaximizeBox = false; d.MinimizeBox = false; d.ShowInTaskbar = false;
                d.ClientSize = new Size(S(460), S(unfinished > 0 ? 220 : 180));
                d.Font = Font; d.BackColor = Color.White;
                var q = Ctl<Label>(d, "要最小化到托盘继续运行，还是完全退出？", 24, 20, 412, 48);
                q.Font = new Font("Microsoft YaHei UI", 11f);
                int y = 70;
                if (unfinished > 0)
                {
                    var warn = Ctl<LLabel>(d, "", 24, y, 412, 44);
                    warn.Text = I18n.F("还有 {0} 个任务没下完：最小化后会继续下载，退出会停止它们（已下载的视频不受影响）。", unfinished);
                    warn.ForeColor = Color.FromArgb(160, 110, 0);
                    y += 46;
                }
                var remember = Ctl<CheckBox>(d, "记住我的选择（可在 ⚙ 设置 → 常规 里修改）", 24, y, 412, 30);
                int result = 0;
                var min = Ctl<Button>(d, "最小化到托盘", 24, y + 46, 160, 38);
                min.BackColor = Color.FromArgb(38, 76, 177); min.ForeColor = Color.White; min.FlatStyle = FlatStyle.Flat;
                var quit = Ctl<Button>(d, "退出程序", 192, y + 46, 120, 38);
                var cancel = Ctl<Button>(d, "取消", 320, y + 46, 116, 38);
                min.Click += (s, e) => { result = 1; d.Close(); };
                quit.Click += (s, e) => { result = 2; d.Close(); };
                cancel.Click += (s, e) => { result = 0; d.Close(); };
                d.CancelButton = cancel;
                FlatStyleAll(d); Localize(d);
                d.ShowDialog(this);
                if (result != 0 && remember.Checked) { closeAction = result; SaveSettings(); }
                return result;
            }
        }
        int language = 2;   // 0 = 简体中文，1 = English，2 = 跟随系统（默认：中文系统显示中文，其他显示英文）
        static bool SystemIsChinese { get { return CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase); } }
        bool confirmClose = true;
        string proxyMemory = "127.0.0.1:7890", proxySchemeMemory = "http";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        // 开机自动启动：指向外层的启动器 视频下载仙器.exe
        string StartupTarget()
        {
            try
            {
                var app = Directory.GetParent(root);
                if (app != null && app.Parent != null)
                {
                    // 外层的启动器（中文包叫 视频下载仙器.exe，英文发布包叫 SVEMSUNVideoDownloader.exe）
                    foreach (var name in new[] { "SVEMSUNVideoDownloader.exe", "视频下载仙器.exe" })
                    {
                        string launcher = Path.Combine(app.Parent.FullName, name);
                        if (File.Exists(launcher)) return launcher;
                    }
                    foreach (var f in Directory.GetFiles(app.Parent.FullName, "*.exe")) return f;
                }
            }
            catch { }
            return Application.ExecutablePath;
        }

        bool AutoStartEnabled()
        {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(AppName) != null; } catch { return false; }
        }

        void SetAutoStart(bool on)
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(AppName, "\"" + StartupTarget() + "\"");
                else if (k.GetValue(AppName) != null) k.DeleteValue(AppName);
            }
        }

        // 旧版写的配置文件没有 BOM：启动时补上，否则中文系统下载核心读不了（'gbk' codec can't decode）
        static void EnsureUtf8Bom(string file)
        {
            try
            {
                if (!File.Exists(file)) return;
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return;
                string text;
                try { text = new UTF8Encoding(false, true).GetString(bytes); }
                catch { text = Encoding.GetEncoding(936).GetString(bytes); }   // 万一是 GBK 存的，也转成 UTF-8
                File.WriteAllText(file, text, new UTF8Encoding(true));
            }
            catch { }
        }

        // 代理写进 yt-dlp 配置文件（代理设置.conf）里的 --proxy 一行，其他行保留不动
        void WriteProxy(bool on, string scheme, string address)
        {
            string file = ConfFile;
            var lines = File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8).ToList() : new List<string> { "# " + AppName + " · 代理设置（by " + Signature + "）", "--no-playlist" };
            lines.RemoveAll(l => Regex.IsMatch(l.Trim(), "^--proxy(\\s|=|$)"));
            if (on) lines.Insert(Math.Min(1, lines.Count), "--proxy \"" + scheme + "://" + address + "\"");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            // 必须带 UTF-8 BOM：下载核心在中文 Windows 上默认按 GBK 读配置，没有 BOM 会读错中文注释而报错
            File.WriteAllText(file, string.Join("\r\n", lines) + "\r\n", new UTF8Encoding(true));
        }

        // 设置窗口（照 4K 的样子：左边分类，右边内容）
        void ShowSettingsDialog()
        {
            using (var d = new Form())
            {
                d.Text = I18n.L(AppName + " - 设置");
                d.StartPosition = FormStartPosition.CenterParent;
                d.FormBorderStyle = FormBorderStyle.FixedDialog;
                d.MaximizeBox = false; d.MinimizeBox = false;
                d.ClientSize = new Size(S(760), S(500));
                d.Font = Font;
                d.BackColor = Color.White;
                var nav = Ctl<Panel>(d, "", 0, 0, 200, 500);
                nav.BackColor = Color.FromArgb(245, 246, 248);
                var pages = new List<Panel>();
                var navButtons = new List<Button>();
                Func<string, string, Panel> page = (icon, title) =>
                {
                    var p = Ctl<Panel>(d, "", 200, 0, 560, 440);
                    p.BackColor = Color.White;
                    var t = Ctl<Label>(p, title, 28, 18, 400, 34);
                    t.Font = new Font("Microsoft YaHei UI", 14f);
                    var b = Ctl<Button>(nav, icon + "  " + title, 12, 16 + 46 * pages.Count, 176, 40);
                    b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.TextAlign = ContentAlignment.MiddleLeft;
                    b.FlatAppearance.MouseOverBackColor = Color.FromArgb(234, 237, 243);   // 鼠标移上去变色
                    b.Cursor = Cursors.Hand;
                    b.Font = new Font("Microsoft YaHei UI", 10.5f);
                    int index = pages.Count;
                    b.Click += (s, e) =>
                    {
                        for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == index; navButtons[i].BackColor = i == index ? Color.FromArgb(228, 232, 240) : nav.BackColor; }
                    };
                    pages.Add(p); navButtons.Add(b);
                    return p;
                };
                Func<Panel, int, Label> line = (p, y) => { var l = Ctl<Label>(p, "", 28, y, 504, 1); l.BackColor = Color.FromArgb(226, 230, 238); return l; };
                Func<Panel, string, int, int, Label> note = (p, text, y, h) => { var l = Ctl<Label>(p, text, 28, y, 504, h); l.ForeColor = Color.FromArgb(140, 148, 160); return l; };

                // 常规
                var general = page("🔧", "常规");
                Ctl<Label>(general, "界面语言 / Language", 28, 68, 300, 24);
                var langCombo = Ctl<ComboBox>(general, "", 28, 94, 200, 30);
                langCombo.DropDownStyle = ComboBoxStyle.DropDownList;
                langCombo.Items.AddRange(I18n.Names.Cast<object>().ToArray());
                langCombo.SelectedIndex = language;
                // 赞赏（语言右边）：打开作者的 PayPal
                var donate = new PillButton { Text = I18n.L("☕ 赞赏"), Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold) };
                donate.Tag = "noloc";
                donate.Location = new Point(S(244), S(93));
                general.Controls.Add(donate);
                donate.FitSize();
                donate.Click += (s, e) => { try { Process.Start(DonateUrl); } catch { } };
                tip.SetToolTip(donate, "喜欢这个软件？请作者喝杯咖啡（PayPal）");
                line(general, 146);
                Ctl<Label>(general, "关闭窗口时", 28, 160, 300, 24);
                var closeBox = Ctl<ComboBox>(general, "", 28, 186, 200, 30);
                closeBox.DropDownStyle = ComboBoxStyle.DropDownList;
                HookCombo(closeBox);
                closeBox.Items.AddRange(new object[] { "每次询问", "最小化到托盘", "退出程序" });
                closeBox.SelectedIndex = Math.Max(0, Math.Min(2, closeAction));
                var autoStart = Ctl<CheckBox>(general, "系统启动时自动启动", 28, 232, 480, 32);
                autoStart.Checked = AutoStartEnabled();
                var askClose = Ctl<CheckBox>(general, "退出时如果还有没下完的任务，先确认", 28, 268, 480, 32);
                askClose.Checked = confirmClose;

                // 下载
                var dl = page("⬇", "下载");
                Ctl<Label>(dl, "大小上限", 28, 68, 300, 24);
                var sizeBox = Ctl<ComboBox>(dl, "", 28, 94, 300, 30);
                sizeBox.DropDownStyle = ComboBoxStyle.DropDownList;
                HookCombo(sizeBox);
                sizeBox.Items.AddRange(sizeLimit.Items.Cast<object>().ToArray());
                sizeBox.SelectedIndex = sizeLimit.SelectedIndex;
                note(dl, "优先选择不超过上限的清晰度；无论如何都超过上限的视频会跳过不下载。", 132, 24);
                line(dl, 170);
                var seqBox = Ctl<CheckBox>(dl, "按顺序（关闭智能下载时：一次只下一条，严格按粘贴顺序）", 28, 184, 504, 32);
                seqBox.Checked = sequential.Checked;
                var numBox = Ctl<CheckBox>(dl, "加序号（文件名前加 01_、02_…，文件夹里的顺序和粘贴顺序一致）", 28, 220, 504, 32);
                numBox.Checked = numbered.Checked;
                note(dl, "开启主界面的「智能下载」时，同时下载 5 条，「按顺序」不起作用。", 258, 24);

                // 账号（登录 YouTube）
                var acct = page("👤", "账号");
                Ctl<Label>(acct, "登录方式", 28, 68, 300, 24);
                var loginBox = Ctl<ComboBox>(acct, "", 28, 94, 300, 30);
                loginBox.DropDownStyle = ComboBoxStyle.DropDownList;
                HookCombo(loginBox);
                loginBox.Items.AddRange(login.Items.Cast<object>().ToArray());
                loginBox.SelectedIndex = login.SelectedIndex;
                var loginAct = Ctl<Button>(acct, "", 196, 92, 180, 34);
                var cookieInfo = Ctl<LLabel>(acct, "", 28, 136, 504, 24);
                cookieInfo.AutoEllipsis = true;
                var profLabel = Ctl<Label>(acct, "浏览器配置目录（可留空）", 28, 170, 220, 24);
                var profBox = Ctl<TextBox>(acct, profile.Text, 250, 167, 140, 28);
                note(acct, "不用登录：大部分视频可以直接下。\nFirefox / 内置浏览器：点右边按钮登录一次 YouTube，之后下载自动用这个账号，不会过期。\nCookies 文件：选择从浏览器导出的 cookies.txt。\nChrome / Edge：直接读浏览器的登录信息（浏览器开着时可能读不到）。", 210, 110);
                Action syncLogin = () =>
                {
                    int li = loginBox.SelectedIndex;
                    loginAct.Visible = li == 1 || li >= 4;
                    loginAct.Text = I18n.L(li == 1 ? "选择 Cookies…" : "登录 YouTube…");
                    profLabel.Visible = profBox.Visible = li == 2 || li == 3;
                    cookieInfo.Text = li == 1 ? (cookie.Text.Length > 0 ? "已选择：" + cookie.Text : "还没有选择 Cookies 文件") : li == 4 ? (FirefoxLoggedIn() ? "专用 Firefox 已登录过 ✓" : "还没登录：点「登录 YouTube…」") : li == 5 ? (BrowserLoggedIn() ? "内置浏览器已登录 YouTube ✓" : "还没登录：点「登录 YouTube…」") : "";
                };
                loginBox.SelectedIndexChanged += (s, e) => syncLogin();
                loginAct.Click += (s, e) =>
                {
                    login.SelectedIndex = loginBox.SelectedIndex;
                    if (loginBox.SelectedIndex == 5) d.Close();   // 内置浏览器在主窗口里登录，先关掉设置
                    Safe(PickLogin);
                    syncLogin();
                };
                syncLogin();

                // 连接
                var conn = page("🌐", "连接");
                Ctl<Label>(conn, "速度", 28, 68, 300, 24);
                var speed = Ctl<ComboBox>(conn, "", 28, 94, 300, 30);
                speed.DropDownStyle = ComboBoxStyle.DropDownList;
                HookCombo(speed);
                speed.Items.AddRange(bandwidth.Items.Cast<object>().ToArray());
                speed.SelectedIndex = bandwidth.SelectedIndex;
                note(conn, "自动：按测到的网速最多用约 70%，你上网、看视频时会自动让出带宽，不影响正常上网。", 132, 44);
                line(conn, 186);
                var proxyOn = Ctl<CheckBox>(conn, "启用代理", 28, 200, 120, 32);
                var proxyType = Ctl<ComboBox>(conn, "", 152, 202, 96, 30);
                proxyType.DropDownStyle = ComboBoxStyle.DropDownList;
                proxyType.Items.AddRange(new object[] { "HTTP", "SOCKS5" });
                var proxyAddr = Ctl<TextBox>(conn, "", 254, 203, 190, 28);
                var proxyTest = Ctl<Button>(conn, "测试", 450, 200, 82, 34);
                var proxyResult = Ctl<LLabel>(conn, "", 28, 242, 504, 24);
                note(conn, "下载、读取视频信息、网站图标、登录用的 Firefox 都走这个代理。改完后新的下载马上生效；内置浏览器要重新打开软件才生效。磁力 / BT 下载不走代理。", 272, 66);
                var cur = ConfProxy();
                proxyOn.Checked = cur != null;
                proxyAddr.Text = cur != null ? cur[0] + ":" + cur[1] : proxyMemory;
                proxyType.SelectedIndex = (cur != null ? cur[2] : proxySchemeMemory).StartsWith("socks") ? 1 : 0;
                Action syncProxy = () => { proxyType.Enabled = proxyAddr.Enabled = proxyTest.Enabled = proxyOn.Checked; };
                proxyOn.CheckedChanged += (s, e) => syncProxy();
                syncProxy();
                proxyTest.Click += async (s, e) =>
                {
                    var m = Regex.Match(proxyAddr.Text.Trim(), @"^([\w.\-]+):(\d{1,5})$");
                    if (!m.Success) { proxyResult.ForeColor = Color.FromArgb(200, 40, 40); proxyResult.Text = "地址格式应为 主机:端口，例如 127.0.0.1:20122"; return; }
                    proxyResult.ForeColor = Color.FromArgb(77, 92, 118); proxyResult.Text = "正在连接…";
                    bool okConn = false;
                    try
                    {
                        using (var c = new System.Net.Sockets.TcpClient())
                        {
                            var t = c.ConnectAsync(m.Groups[1].Value, int.Parse(m.Groups[2].Value));
                            okConn = await System.Threading.Tasks.Task.WhenAny(t, System.Threading.Tasks.Task.Delay(3000)) == t && c.Connected;
                        }
                    }
                    catch { }
                    proxyResult.ForeColor = okConn ? Color.FromArgb(70, 150, 40) : Color.FromArgb(200, 40, 40);
                    proxyResult.Text = okConn ? "代理可以连接 ✓" : "连不上这个代理（代理软件没开，或者端口不对）";
                };

                // 关于
                var about = page("ℹ", "关于");
                var name = Ctl<Label>(about, AppName, 28, 70, 504, 34);
                name.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
                Ctl<Label>(about, "Made by " + Signature, 28, 108, 504, 26);
                note(about, "v" + Application.ProductVersion, 136, 24);
                line(about, 176);
                note(about, "下载核心、音视频处理、BT 下载等组件是开源软件，版权归原作者，许可说明在程序文件夹的「许可说明」里。", 190, 46);
                var licenses = Ctl<Button>(about, "打开许可说明", 28, 242, 150, 34);
                licenses.Click += (s, e) =>
                {
                    foreach (var dir in new[] { Path.Combine(root, "licenses"), Path.Combine(root, "许可说明"), Path.Combine(root, "组件", "许可说明") })
                        if (Directory.Exists(dir)) { Process.Start("explorer.exe", "\"" + dir + "\""); return; }
                };

                for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == 0; navButtons[i].BackColor = i == 0 ? Color.FromArgb(228, 232, 240) : nav.BackColor; }
                int demoPage;
                if (int.TryParse(Environment.GetEnvironmentVariable("YTQ_DEMO_SETTINGS") ?? "", out demoPage) && demoPage > 0 && demoPage < pages.Count)
                    for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == demoPage; navButtons[i].BackColor = i == demoPage ? Color.FromArgb(228, 232, 240) : nav.BackColor; }
                var ok = Ctl<Button>(d, "确定", 548, 452, 96, 34);
                ok.DialogResult = DialogResult.None;
                var cancel = Ctl<Button>(d, "取消", 652, 452, 96, 34);
                cancel.DialogResult = DialogResult.Cancel;
                d.CancelButton = cancel;
                ok.Click += (s, e) =>
                {
                    if (proxyOn.Checked && !Regex.IsMatch(proxyAddr.Text.Trim(), @"^[\w.\-]+:\d{1,5}$"))
                    {
                        navButtons[3].PerformClick();
                        proxyResult.ForeColor = Color.FromArgb(200, 40, 40);
                        proxyResult.Text = "地址格式应为 主机:端口，例如 127.0.0.1:20122";
                        return;
                    }
                    d.DialogResult = DialogResult.OK;
                };
                FlatStyleAll(d); Localize(d);
                // 设置里的下拉框也换成和主界面一样的按钮式下拉（悬停变色、手形光标）
                foreach (var c in new[] { langCombo, closeBox, sizeBox, loginBox, speed, proxyType }) MakeDrop(c);
                // 赞赏按钮紧跟在语言下拉框右边
                foreach (Control c in general.Controls)
                    if (c is DropButton && c.Top < donate.Bottom && c.Bottom > donate.Top) donate.Left = c.Right + S(16);
                if (d.ShowDialog(this) != DialogResult.OK) return;

                // 保存
                var problems = new List<string>();
                try { if (autoStart.Checked != AutoStartEnabled()) SetAutoStart(autoStart.Checked); } catch (Exception ex) { problems.Add(I18n.L("开机启动设置失败：") + ex.Message); }
                confirmClose = askClose.Checked;
                closeAction = closeBox.SelectedIndex;
                if (sizeBox.SelectedIndex != sizeLimit.SelectedIndex) sizeLimit.SelectedIndex = sizeBox.SelectedIndex;
                sequential.Checked = seqBox.Checked;
                numbered.Checked = numBox.Checked;
                if (loginBox.SelectedIndex != login.SelectedIndex) login.SelectedIndex = loginBox.SelectedIndex;
                if (profBox.Text.Trim() != profile.Text) profile.Text = profBox.Text.Trim();
                if (speed.SelectedIndex != bandwidth.SelectedIndex) bandwidth.SelectedIndex = speed.SelectedIndex;
                string scheme = proxyType.SelectedIndex == 1 ? "socks5" : "http";
                string addr = proxyAddr.Text.Trim();
                bool changedProxy = (cur != null) != proxyOn.Checked || (proxyOn.Checked && (cur == null || cur[0] + ":" + cur[1] != addr || cur[2] != scheme));
                if (proxyOn.Checked) { proxyMemory = addr; proxySchemeMemory = scheme; }
                if (changedProxy) { try { WriteProxy(proxyOn.Checked, scheme, addr); } catch (Exception ex) { problems.Add(I18n.L("代理设置保存失败：") + ex.Message); } }
                if (langCombo.SelectedIndex != language) { language = langCombo.SelectedIndex; ApplyLanguage(); }
                SaveSettings();
                status.Text = problems.Count > 0 ? string.Join("；", problems) : (changedProxy && webReady ? "设置已保存。代理改动对内置浏览器要重新打开软件后生效" : "设置已保存");
            }
        }
        readonly Dictionary<Control, string> origText = new Dictionary<Control, string>();
        readonly Dictionary<Control, string> origTip = new Dictionary<Control, string>();
        readonly HashSet<ComboBox> hooked = new HashSet<ComboBox>();

        void HookCombo(ComboBox c)
        {
            if (!hooked.Add(c)) return;
            c.FormattingEnabled = true;
            c.Format += (s, e) => { var v = e.ListItem as string; if (v != null) e.Value = I18n.L(v); };
        }

        // 下拉框的选项本身保持中文（程序按中文判断），只是显示翻译；切换语言后重新填一遍让显示刷新
        void RefreshCombo(ComboBox c)
        {
            HookCombo(c);
            var items = c.Items.Cast<object>().ToArray();
            int index = c.SelectedIndex;
            bool was = loadingSettings;
            loadingSettings = true;
            try { c.BeginUpdate(); c.Items.Clear(); c.Items.AddRange(items); c.SelectedIndex = Math.Min(index, items.Length - 1); c.EndUpdate(); }
            finally { loadingSettings = was; }
        }

        void Localize(Control root)
        {
            foreach (Control c in root.Controls)
            {
                var ll = c as LLabel;
                if (ll != null) ll.Relocalize();
                else if (c is ComboBox) RefreshCombo((ComboBox)c);
                else if (c is DataGridView)
                {
                    foreach (DataGridViewColumn col in ((DataGridView)c).Columns) { if (col.Tag == null) col.Tag = col.HeaderText; col.HeaderText = I18n.L((string)col.Tag); }
                }
                else if (!(c is TextBoxBase) && !(c is NumericUpDown) && !"noloc".Equals(c.Tag) && !(c is Button && siteButtons.Contains((Button)c)))
                {
                    string raw;
                    if (!origText.TryGetValue(c, out raw)) { raw = c.Text; origText[c] = raw; }
                    c.Text = I18n.L(raw);
                }
                string tt;
                if (!origTip.TryGetValue(c, out tt)) { tt = tip.GetToolTip(c); origTip[c] = tt; }
                if (!string.IsNullOrEmpty(tt)) tip.SetToolTip(c, I18n.L(tt));
                if (c.ContextMenuStrip != null) foreach (ToolStripItem it in c.ContextMenuStrip.Items) if (it.Tag is string) it.Text = I18n.L((string)it.Tag);
                if (!(c is TextBoxBase) && !(c is DataGridView)) Localize(c);
            }
        }

        void ApplyLanguage()
        {
            I18n.SetLanguage(language, Path.Combine(root, "lang"));
            SuspendLayout();
            Localize(this);
            Text = I18n.L(AppName) + "  ·  by " + Signature;
            pick.Text = I18n.L(login.SelectedIndex >= 4 ? "登录 YouTube…" : "选择 Cookies…");
            for (int i = 0; i < siteButtons.Count && i < Sites.Length; i++) if (siteButtons[i].Image == null) siteButtons[i].Text = I18n.L(Sites[i][0]);
            foreach (var kv in cues.ToList()) { try { SendMessage(kv.Key.Handle, 0x1501, (IntPtr)1, I18n.L(kv.Value)); } catch { } }
            foreach (var t in tasks) { if (t.Meta != null && t.State != "completed") ShowInfo(t); FitDetail(t); }
            FitHeaderText();
            ResumeLayout();
            status.Text = QueueSummary();
        }

        // 外语的字可能比中文长：顶部按钮/勾选框放不下时把字体缩小一点（最小 7.5 号），不截断
        readonly Dictionary<Control, float> baseFontSize = new Dictionary<Control, float>();
        void FitHeaderText()
        {
            foreach (Control c in Controls)
            {
                if (!(c is Button || c is CheckBox || c is Label) || c.Top > S(110) || c is DropButton) continue;
                float size;
                if (!baseFontSize.TryGetValue(c, out size)) baseFontSize[c] = size = c.Font.Size;
                float room = c.Width - S(c is CheckBox ? 24 : 10);
                float f = size;
                while (f > 7.5f && TextRenderer.MeasureText(c.Text, new Font(c.Font.FontFamily, f, c.Font.Style)).Width > room) f -= 0.5f;
                if (Math.Abs(c.Font.Size - f) > 0.01f) c.Font = new Font(c.Font.FontFamily, f, c.Font.Style);
            }
        }

        // ---------- 内置浏览器（和 4K 一样在软件窗口里搜索、看视频）----------
        // 用 Windows 10/11 自带的 Edge 内核（WebView2）。浏览数据放在 Data\Browser；代理和下载用的一样。
        // 打开视频页面后点「＋ 下载此视频」就加入下载队列。登录方式选「内置浏览器」时，下载直接用这里登录的 YouTube 账号。
        Panel browserPanel, webHost;
        WebView2 web;
        TextBox address;
        Button navBack, navForward, navReload, grab, closeBrowser;
        bool webReady, webFailed;
        string pendingUrl;
        DateTime lastCookieExport = DateTime.MinValue;
        string BrowserDir { get { return Path.Combine(data, string.Equals(root, data, StringComparison.OrdinalIgnoreCase) ? "浏览器数据" : "Browser"); } }
        string BrowserCookies { get { return Path.Combine(Path.GetDirectoryName(settingsFile), "内置浏览器cookies.txt"); } }

        internal static readonly Regex VideoPage = new Regex(@"(?i)(youtube\.com/(watch\?|shorts/|live/)|youtu\.be/|bilibili\.com/video/|b23\.tv/|tiktok\.com/@[^/]+/video/|douyin\.com/(video|note)/|vimeo\.com/\d+|twitch\.tv/(videos/|\w+/clip/)|clips\.twitch\.tv/|dailymotion\.com/video/|rumble\.com/v|(x|twitter)\.com/[^/]+/status/|instagram\.com/(reel|reels|p|tv)/|facebook\.com/(watch|reel|[^/]+/videos)|soundcloud\.com/[^/]+/[^/?]+)");

        void BuildBrowserPanel()
        {
            browserPanel = Ctl<Panel>(this, "", 18, 149, 944, 438);
            browserPanel.BackColor = Color.White;
            browserPanel.Anchor = list.Anchor;
            browserPanel.Visible = false;
            navBack = Ctl<Button>(browserPanel, "←", 6, 5, 38, 32);
            navForward = Ctl<Button>(browserPanel, "→", 48, 5, 38, 32);
            navReload = Ctl<Button>(browserPanel, "⟳", 90, 5, 38, 32);
            foreach (var b in new[] { navBack, navForward, navReload }) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.Font = new Font("Segoe UI Symbol", 12f); }
            address = Ctl<TextBox>(browserPanel, "", 134, 8, 324, 28);
            address.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            grab = Ctl<Button>(browserPanel, "＋ 下载此视频", 658, 4, 160, 34);
            grab.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            grab.FlatStyle = FlatStyle.Flat;
            grab.FlatAppearance.BorderSize = 0;
            grab.BackColor = Color.FromArgb(96, 178, 36);
            grab.ForeColor = Color.White;
            grab.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            closeBrowser = Ctl<Button>(browserPanel, "回到下载列表", 824, 4, 114, 34);
            var clipFromBrowser = Ctl<Button>(browserPanel, "✂ 选片段", 464, 4, 90, 34);
            clipFromBrowser.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            clipFromBrowser.Click += (s, e) => Safe(() =>
            {
                if (webReady) web.CoreWebView2.ExecuteScriptAsync("(()=>{const v=document.querySelector('video'); if(v) v.pause();})()");
                ShowClipPicker(webReady && web.Source != null ? web.Source.AbsoluteUri : address.Text, true);
            });
            tip.SetToolTip(clipFromBrowser, "只下载这个视频的一部分：打开选择片段窗口");
            var netFromBrowser = Ctl<Button>(browserPanel, "🔍 全网搜索", 560, 4, 92, 34);
            netFromBrowser.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            netFromBrowser.Click += (s, e) => OpenNetSearch(null);
            closeBrowser.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            webHost = Ctl<Panel>(browserPanel, "", 0, 42, 944, 356);
            webHost.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            tip.SetToolTip(grab, "把当前页面的视频加入下载队列（用上面的画质、保存目录等设置）");
            navBack.Click += (s, e) => { if (webReady && web.CanGoBack) web.GoBack(); };
            navForward.Click += (s, e) => { if (webReady && web.CanGoForward) web.GoForward(); };
            navReload.Click += (s, e) => { if (webReady) web.Reload(); };
            closeBrowser.Click += (s, e) => ShowView("list");
            address.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                string t = address.Text.Trim();
                if (t.Length == 0) return;
                if (!Regex.IsMatch(t, "^https?://", RegexOptions.IgnoreCase))
                    t = t.Contains(".") && !t.Contains(" ") ? "https://" + t : Sites[Math.Min(Sites.Length - 1, Math.Max(0, site.SelectedIndex))][2] + Uri.EscapeDataString(t);
                OpenInBrowser(t);
            };
            grab.Click += (s, e) => Safe(() =>
            {
                string url = webReady && web.Source != null ? web.Source.AbsoluteUri : address.Text;
                int before = tasks.Count;
                AddDownloads(url, null, null, false, true);
                if (tasks.Count > before) status.Text = "已加入下载：" + tasks[tasks.Count - 1].Title.Text.Trim() + "    " + QueueSummary() + "（点「回到下载列表」查看）";
            });
        }

        // 列表 / 主页 / 浏览器 三个视图切换（和 4K 一样共用中间这块区域）
        void ShowView(string which)
        {
            homePanel.Visible = which == "home";
            browserPanel.Visible = which == "browser";
            if (searchPanel != null) searchPanel.Visible = which == "search";
            if (which == "search") searchPanel.BringToFront();
            homeBtn.BackColor = which == "home" ? Color.FromArgb(214, 226, 248) : SystemColors.Control;
            if (which == "home") homePanel.BringToFront();
            if (which == "browser") browserPanel.BringToFront();
            if (which == "list") { status.Text = QueueSummary(); }
        }

        string[] BrowserProxyArgs()
        {
            var p = ConfProxy();
            return p == null ? new string[0] : new[] { "--proxy-server=" + p[2] + "://" + p[0] + ":" + p[1] };
        }

        async void OpenInBrowser(string url)
        {
            if (webFailed) { OpenSite(url); return; }
            ShowView("browser");
            address.Text = url;
            if (webReady) { web.CoreWebView2.Navigate(url); return; }
            if (web != null) { pendingUrl = url; return; }   // 正在初始化
            pendingUrl = url;
            try
            {
                web = new WebView2 { Dock = DockStyle.Fill };
                webHost.Controls.Add(web);
                Directory.CreateDirectory(BrowserDir);
                var options = new CoreWebView2EnvironmentOptions(string.Join(" ", BrowserProxyArgs())) { Language = "zh-CN" };
                var env = await GetWebEnv();
                await web.EnsureCoreWebView2Async(env);
                var core = web.CoreWebView2;
                core.Settings.IsStatusBarEnabled = false;
                core.NewWindowRequested += (s, e) => { e.Handled = true; core.Navigate(e.Uri); };   // 新窗口也在这里打开
                core.SourceChanged += (s, e) => UpdateBrowserBar();
                core.HistoryChanged += (s, e) => UpdateBrowserBar();
                core.NavigationCompleted += (s, e) => { UpdateBrowserBar(); ExportBrowserCookies(false); };
                core.DocumentTitleChanged += (s, e) => { if (browserPanel.Visible) Text = core.DocumentTitle + "  -  " + I18n.L(AppName); };
                webReady = true;
                core.Navigate(pendingUrl);
                pendingUrl = null;
            }
            catch (Exception ex)
            {
                webFailed = true;
                try { if (web != null) { webHost.Controls.Remove(web); web.Dispose(); } } catch { }
                web = null;
                ShowView("list");
                status.Text = "内置浏览器启动失败（" + ex.GetType().Name + "），已改用外部浏览器打开。缺少 Edge WebView2 运行库时请安装：https://go.microsoft.com/fwlink/p/?LinkId=2124703";
                OpenSite(pendingUrl ?? url);
            }
        }

        void UpdateBrowserBar()
        {
            if (!webReady) return;
            string url = web.Source != null ? web.Source.AbsoluteUri : "";
            if (!address.Focused) address.Text = url;
            navBack.Enabled = web.CanGoBack;
            navForward.Enabled = web.CanGoForward;
            bool video = VideoPage.IsMatch(url);
            grab.Text = I18n.L(video ? "＋ 下载此视频" : "＋ 下载此页");
            grab.BackColor = video ? Color.FromArgb(96, 178, 36) : Color.FromArgb(150, 170, 140);
        }

        // 把内置浏览器里 YouTube / Google 的登录 Cookies 导出成 yt-dlp 能用的 cookies.txt（登录方式选「内置浏览器」时使用）
        async void ExportBrowserCookies(bool force)
        {
            if (!webReady) return;
            if (!force && (DateTime.UtcNow - lastCookieExport).TotalSeconds < 20) return;
            lastCookieExport = DateTime.UtcNow;
            try
            {
                var all = new Dictionary<string, CoreWebView2Cookie>();
                foreach (var u in new[] { "https://www.youtube.com", "https://m.youtube.com", "https://accounts.google.com", "https://www.google.com" })
                    foreach (var c in await web.CoreWebView2.CookieManager.GetCookiesAsync(u))
                        all[c.Domain + "|" + c.Path + "|" + c.Name] = c;
                if (all.Count == 0) return;
                var lines = new List<string> { "# Netscape HTTP Cookie File", "# 视频下载仙器 · 由内置浏览器导出，请勿分享" };
                long far = (long)(DateTime.UtcNow.AddYears(1) - new DateTime(1970, 1, 1)).TotalSeconds;
                foreach (var c in all.Values)
                {
                    long exp = c.IsSession ? far : (long)(c.Expires.ToUniversalTime() - new DateTime(1970, 1, 1)).TotalSeconds;
                    string domain = c.Domain;
                    string prefix = c.IsHttpOnly ? "#HttpOnly_" : "";
                    lines.Add(prefix + domain + "\t" + (domain.StartsWith(".") ? "TRUE" : "FALSE") + "\t" + c.Path + "\t" + (c.IsSecure ? "TRUE" : "FALSE") + "\t" + exp + "\t" + c.Name + "\t" + c.Value);
                }
                File.WriteAllLines(BrowserCookies, lines, new UTF8Encoding(false));
            }
            catch { }
        }

        bool BrowserLoggedIn() { try { return File.Exists(BrowserCookies) && File.ReadAllText(BrowserCookies).Contains("youtube.com"); } catch { return false; } }

        // ---------- 全网搜索 ----------
        // 用内置浏览器依次打开所选网站的搜索页，收集视频链接；再用下载核心逐个检查能不能下载、符不符合筛选条件。
        // 符合的加入下载队列并整理成表格（CSV，Excel 可直接打开，保存在下载目录）；不符合的直接丢弃，不保留。
        Panel searchPanel;
        TextBox netKeyword;
        ComboBox netCount, netMinHeight;
        NumericUpDown netMinDur, netMaxDur;
        CheckBox netTitle, netAuto;
        readonly List<CheckBox> netSites = new List<CheckBox>();
        Button netStart, netStop, netOpenTable;
        Label netProgress;
        DataGridView netGrid;
        bool netRunning, netCancel;
        string netTableFile;
        readonly List<Runner> netRunners = new List<Runner>();

        internal class NetHit
        {
            public string Site, Url, Title, Channel, Uploaded, State = "";
            public double Dur, Size, W, H, Fps, Views;
        }

        void BuildSearchPanel()
        {
            searchPanel = Ctl<Panel>(this, "", 18, 149, 944, 438);
            searchPanel.BackColor = Color.White;
            searchPanel.Anchor = list.Anchor;
            searchPanel.Visible = false;
            var head = Ctl<Label>(searchPanel, "🔍 全网搜索", 10, 10, 110, 28);
            head.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            netKeyword = Ctl<TextBox>(searchPanel, "", 122, 9, 330, 28);
            netKeyword.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            netKeyword.HandleCreated += (s, e) => SetCue(netKeyword, "输入关键词，例如 horror movie trailer 2026");
            var cntLabel = Ctl<Label>(searchPanel, "每个网站", 462, 13, 70, 24);
            cntLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            netCount = Ctl<ComboBox>(searchPanel, "", 532, 9, 66, 28);
            netCount.DropDownStyle = ComboBoxStyle.DropDownList;
            HookCombo(netCount);
            netCount.Items.AddRange(new object[] { "5", "10", "20", "30", "50" });
            netCount.SelectedIndex = 1;
            netCount.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var cntUnit = Ctl<Label>(searchPanel, "条", 600, 13, 26, 24);
            cntUnit.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            netStart = Ctl<Button>(searchPanel, "开始搜索", 632, 6, 100, 34);
            netStart.BackColor = Color.FromArgb(38, 76, 177); netStart.ForeColor = Color.White; netStart.FlatStyle = FlatStyle.Flat;
            netStart.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            netStop = Ctl<Button>(searchPanel, "停止", 738, 6, 70, 34);
            netStop.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            netStop.Enabled = false;
            var back = Ctl<Button>(searchPanel, "回到下载列表", 814, 6, 122, 34);
            back.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            back.Click += (s, e) => ShowView("list");

            var siteRow = new FlowLayoutPanel { WrapContents = true, AutoScroll = false };
            siteRow.SetBounds(S(8), S(44), S(928), S(58));
            siteRow.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            searchPanel.Controls.Add(siteRow);
            for (int i = 0; i < Sites.Length; i++)
            {
                var cb = new CheckBox { Text = Sites[i][0], AutoSize = true, Checked = i <= 1, Tag = i, Margin = new Padding(S(2), S(2), S(4), 0) };
                netSites.Add(cb);
                siteRow.Controls.Add(cb);
            }

            Ctl<Label>(searchPanel, "时长", 10, 110, 40, 24);
            netMinDur = Ctl<NumericUpDown>(searchPanel, "", 50, 107, 60, 28);
            netMinDur.Maximum = 600;
            Ctl<Label>(searchPanel, "到", 114, 110, 22, 24);
            netMaxDur = Ctl<NumericUpDown>(searchPanel, "", 138, 107, 60, 28);
            netMaxDur.Maximum = 600;
            Ctl<Label>(searchPanel, "分钟（0 = 不限）", 202, 110, 130, 24);
            Ctl<Label>(searchPanel, "最低清晰度", 338, 110, 86, 24);
            netMinHeight = Ctl<ComboBox>(searchPanel, "", 424, 107, 80, 28);
            netMinHeight.DropDownStyle = ComboBoxStyle.DropDownList;
            HookCombo(netMinHeight);
            netMinHeight.Items.AddRange(new object[] { "不限", "480p", "720p", "1080p" });
            netMinHeight.SelectedIndex = 2;
            searchPanel.HandleCreated += (s, e) => { };
            netTitle = Ctl<CheckBox>(searchPanel, "标题必须含关键词", 514, 106, 150, 30);
            netTitle.Checked = true;
            netAuto = Ctl<CheckBox>(searchPanel, "匹配后自动下载", 668, 106, 136, 30);
            netAuto.Checked = true;
            netOpenTable = Ctl<Button>(searchPanel, "打开表格", 814, 104, 122, 32);
            netOpenTable.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            netOpenTable.Enabled = false;
            tip.SetToolTip(netTitle, "标题里要包含关键词里的每个词（不分大小写），过滤掉不相关的推荐视频");
            tip.SetToolTip(netAuto, "符合条件的视频直接加入下载队列（按上面的画质、大小上限、保存目录）");
            tip.SetToolTip(netOpenTable, "用 Excel 打开匹配结果表格（保存在下载目录里）");

            netProgress = Ctl<LLabel>(searchPanel, "选好网站和条件，输入关键词后点「开始搜索」。只保留能下载且符合条件的视频，其余自动丢弃。", 10, 142, 926, 24);
            netProgress.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            netProgress.ForeColor = Color.FromArgb(77, 92, 118);
            netProgress.AutoEllipsis = true;

            netGrid = new DataGridView
            {
                ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            netGrid.SetBounds(S(8), S(170), S(928), S(222));
            netGrid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            foreach (var col in new[] { "#|4", "网站|9", "标题|34", "时长|7", "预计大小|9", "清晰度|7", "帧率|6", "频道|14", "状态|10" })
            {
                var p = col.Split('|');
                netGrid.Columns.Add(p[0], p[0]);
                netGrid.Columns[netGrid.Columns.Count - 1].FillWeight = float.Parse(p[1], CultureInfo.InvariantCulture);
            }
            searchPanel.Controls.Add(netGrid);
            netGrid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var hit = netGrid.Rows[e.RowIndex].Tag as NetHit;
                if (hit != null) OpenInBrowser(hit.Url);
            };
            tip.SetToolTip(netGrid, "双击一行在内置浏览器里打开");

            netStart.Click += (s, e) => StartNetSearch();
            netKeyword.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; StartNetSearch(); } };
            netStop.Click += (s, e) =>
            {
                netCancel = true;
                lock (netRunners) foreach (var r in netRunners) r.Kill();
                netProgress.Text = "正在停止…";
            };
            netOpenTable.Click += (s, e) => Safe(() => { if (netTableFile != null && File.Exists(netTableFile)) Process.Start(netTableFile); });
        }

        void OpenNetSearch(string keyword)
        {
            ShowView("search");
            if (!string.IsNullOrWhiteSpace(keyword)) netKeyword.Text = keyword.Trim();
            netKeyword.Focus();
        }

        // 在内置浏览器里打开一个网址，等页面加载完（最多 25 秒）
        async System.Threading.Tasks.Task<bool> BrowseAndWait(string url)
        {
            if (!webReady) OpenInBrowser("about:blank");   // 第一次用：先把内置浏览器启动起来
            for (int i = 0; i < 100 && !webReady && !webFailed; i++) await System.Threading.Tasks.Task.Delay(200);
            if (!webReady) return false;
            ShowView("browser");
            address.Text = url;
            var done = new System.Threading.Tasks.TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = (s, e) => done.TrySetResult(e.IsSuccess);
            web.CoreWebView2.NavigationCompleted += handler;
            try
            {
                web.CoreWebView2.Navigate(url);
                var first = await System.Threading.Tasks.Task.WhenAny(done.Task, System.Threading.Tasks.Task.Delay(25000));
                return first == done.Task;
            }
            finally { web.CoreWebView2.NavigationCompleted -= handler; }
        }

        // 读取当前页面上所有链接（向下滚动几次，让网站加载更多结果）
        async System.Threading.Tasks.Task<List<string[]>> CollectLinks(int want)
        {
            var found = new List<string[]>();
            var seen = new HashSet<string>();
            const string js = "(() => { const out=[]; for (const a of document.querySelectorAll('a[href]')) { out.push([a.href, (a.getAttribute('title') || a.innerText || '').trim().slice(0,200)]); } return JSON.stringify(out); })()";
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            for (int round = 0; round < 6 && !netCancel; round++)
            {
                await System.Threading.Tasks.Task.Delay(round == 0 ? 2500 : 1800);
                string raw = await web.CoreWebView2.ExecuteScriptAsync(js);
                string inner = json.Deserialize<string>(raw);
                foreach (var item in json.Deserialize<List<List<string>>>(inner ?? "[]"))
                {
                    if (item.Count < 1) continue;
                    string url = NormalizeVideoUrl(item[0]);
                    if (url == null || !seen.Add(url)) continue;
                    found.Add(new[] { url, item.Count > 1 ? item[1] : "" });
                }
                if (found.Count >= want) break;
                await web.CoreWebView2.ExecuteScriptAsync("window.scrollTo(0, document.body.scrollHeight)");
            }
            return found;
        }

        // 只留视频页面，去掉播放列表、时间点等多余参数，方便去重
        internal static string NormalizeVideoUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || !VideoPage.IsMatch(url)) return null;
            try
            {
                var u = new Uri(url);
                string host = u.Host.ToLowerInvariant();
                if (host.EndsWith("youtube.com") && u.AbsolutePath == "/watch")
                {
                    var v = Regex.Match(u.Query, @"[?&]v=([\w-]{6,})");
                    return v.Success ? "https://www.youtube.com/watch?v=" + v.Groups[1].Value : null;
                }
                if (host.EndsWith("youtube.com") && u.AbsolutePath.StartsWith("/shorts/")) return "https://www.youtube.com" + u.AbsolutePath.TrimEnd('/');
                return u.GetLeftPart(UriPartial.Path).TrimEnd('/');
            }
            catch { return null; }
        }

        internal static bool HostMatches(string url, string domain)
        {
            try
            {
                string h = new Uri(url).Host.ToLowerInvariant();
                if (domain == "youtube.com" && h == "youtu.be") return true;
                if (domain == "x.com" && (h == "twitter.com" || h.EndsWith(".twitter.com"))) return true;
                return h == domain || h.EndsWith("." + domain);
            }
            catch { return false; }
        }

        async void StartNetSearch()
        {
            if (netRunning) return;
            string keyword = netKeyword.Text.Trim();
            if (keyword.Length == 0) { netProgress.Text = "请先输入关键词"; netKeyword.Focus(); return; }
            var picked = netSites.Where(c => c.Checked).Select(c => (int)c.Tag).ToList();
            if (picked.Count == 0) { netProgress.Text = "请至少勾选一个网站"; return; }
            var settings = CurrentSettings();
            string problem = TestSettings(settings);
            if (problem != null) { netProgress.Text = problem; return; }
            if (webFailed) { netProgress.Text = "全网搜索需要内置浏览器，但它在这台电脑上启动失败（缺少 Edge WebView2 运行库）"; return; }

            int want = int.Parse((string)netCount.SelectedItem);
            double minDur = (double)netMinDur.Value * 60, maxDur = (double)netMaxDur.Value * 60;
            int minH = new[] { 0, 480, 720, 1080 }[netMinHeight.SelectedIndex];
            var words = keyword.ToLowerInvariant().Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            netRunning = true; netCancel = false;
            netStart.Enabled = false; netStop.Enabled = true; netOpenTable.Enabled = false;
            netGrid.Rows.Clear();
            var hits = new List<NetHit>();
            int checkedCount = 0, dropped = 0;
            try
            {
                // 第 1 步：在内置浏览器里逐个网站搜索，收集视频链接
                var candidates = new List<string[]>();   // url, 网站名, 页面上的标题
                foreach (int i in picked)
                {
                    if (netCancel) break;
                    netProgress.Text = "第 1 步：正在 " + Sites[i][0] + " 搜索「" + keyword + "」…";
                    if (!await BrowseAndWait(Sites[i][2] + Uri.EscapeDataString(keyword))) { netProgress.Text = Sites[i][0] + " 搜索页打不开，跳过"; await System.Threading.Tasks.Task.Delay(800); continue; }
                    var links = (await CollectLinks(want * 2)).Where(l => HostMatches(l[0], Sites[i][4])).Take(want * 2).ToList();
                    foreach (var l in links) if (!candidates.Any(c => c[0] == l[0])) candidates.Add(new[] { l[0], Sites[i][0], l[1] });
                }
                ShowView("search");
                if (candidates.Count == 0 && !netCancel) { netProgress.Text = "没有在所选网站找到视频链接（网站可能需要登录或出现了验证）"; return; }

                // 第 2 步：用下载核心逐个检查（同时 3 个）：能不能下载 + 是否符合条件
                var format = Util.FormatString(settings);
                var perSite = new Dictionary<string, int>();
                var queue = new Queue<string[]>(candidates);
                var running = new List<Tuple<Runner, string[], string>>();
                while ((queue.Count > 0 || running.Count > 0) && !netCancel)
                {
                    while (running.Count < 3 && queue.Count > 0)
                    {
                        var c = queue.Dequeue();
                        int have; perSite.TryGetValue(c[1], out have);
                        if (have >= want) continue;   // 这个网站已经够数了
                        string temp = NewTemp("yt-dlp-check-");
                        var a = new List<string> { "--encoding", "utf-8", "--no-playlist", "--no-warnings", "--skip-download" };
                        a.AddRange(StableArgs);
                        a.AddRange(ToolArgs());
                        a.AddRange(new[] { "-f", format, "--print", "QUEUE_INFO=%(duration)s|%(filesize,filesize_approx)s|%(width)s|%(height)s|%(fps)s|%(channel,uploader)s|%(view_count)s|%(upload_date)s|%(is_live)s|%(title)s" });
                        var own = settings.Clone();
                        if (!Util.IsYouTube(c[0])) own.Login = 0;
                        try { a.AddRange(LoginArgs(own, temp)); } catch { }
                        a.Add("--"); a.Add(c[0]);
                        var r = Runner.Start(YtDlp, a, root);
                        lock (netRunners) netRunners.Add(r);
                        running.Add(Tuple.Create(r, c, temp));
                    }
                    netProgress.Text = "第 2 步：检查能否下载…  已检查 " + checkedCount + " / " + candidates.Count + "，匹配 " + hits.Count + "，丢弃 " + dropped;
                    await System.Threading.Tasks.Task.Delay(400);
                    foreach (var item in running.Where(x => x.Item1.Exited || (DateTime.UtcNow - x.Item1.P.StartTime.ToUniversalTime()).TotalSeconds > 60).ToList())
                    {
                        running.Remove(item);
                        var r = item.Item1; var c = item.Item2;
                        if (!r.Exited) r.Kill(); else r.Finish();
                        lock (netRunners) netRunners.Remove(r);
                        try { Directory.Delete(item.Item3, true); } catch { }
                        checkedCount++;
                        NetHit hit = null;
                        if (r.Info != null)
                        {
                            var f = r.Info.Split(new[] { '|' }, 10);
                            Func<int, string> at = k => f.Length > k ? Util.FixedNA(f[k]) : "";
                            hit = new NetHit { Site = c[1], Url = c[0], Dur = Util.Num(at(0)), Size = Util.Num(at(1)), W = Util.Num(at(2)), H = Util.Num(at(3)), Fps = Util.Num(at(4)), Channel = at(5), Views = Util.Num(at(6)), Uploaded = at(7), Title = at(9) };
                            bool live = at(8) == "True";
                            double shortSide = hit.W > 0 && hit.H > 0 ? Math.Min(hit.W, hit.H) : hit.H;
                            string title = (hit.Title ?? "").ToLowerInvariant();
                            if (live || (minDur > 0 && hit.Dur < minDur) || (maxDur > 0 && (hit.Dur <= 0 || hit.Dur > maxDur)) || (minH > 0 && shortSide < minH)
                                || (netTitle.Checked && !words.All(w => title.Contains(w)))) hit = null;
                            // 顺手存进信息缓存，加入队列后立刻显示大小 / 清晰度
                            if (hit != null)
                            {
                                infoCache[Util.Key(hit.Url + "|" + format)] = new InfoData { Dur = hit.Dur, Size = hit.Size, W = hit.W, H = hit.H, Fps = hit.Fps, Channel = hit.Channel, Title = hit.Title, T = DateTime.UtcNow.Ticks };
                                infoDirty = true;
                            }
                        }
                        r.Dispose();
                        if (hit == null) { dropped++; continue; }   // 不能下载或不符合条件：直接丢弃
                        int n; perSite.TryGetValue(hit.Site, out n);
                        if (n >= want) { dropped++; continue; }
                        perSite[hit.Site] = n + 1;
                        if (netAuto.Checked)
                        {
                            int before = tasks.Count;
                            try { AddDownloads(hit.Url, "", null, true, true); } catch { }
                            hit.State = tasks.Count > before ? "已加入下载" : "已在队列中";
                        }
                        else hit.State = "未下载";
                        hits.Add(hit);
                        AddNetRow(hits.Count, hit);
                    }
                }
            }
            catch (Exception ex) { netProgress.Text = "全网搜索出错：" + ex.Message; }
            finally
            {
                lock (netRunners) { foreach (var r in netRunners) r.Kill(); netRunners.Clear(); }
                netRunning = false;
                netStart.Enabled = true; netStop.Enabled = false;
                ShowView("search");
            }
            // 第 3 步：匹配成功的整理成表格
            if (hits.Count > 0)
            {
                try
                {
                    netTableFile = SaveNetTable(keyword, hits, settings.Folder);
                    netOpenTable.Enabled = true;
                }
                catch (Exception ex) { netProgress.Text = "表格保存失败：" + ex.Message; return; }
            }
            netProgress.Text = (netCancel ? "已停止。" : "完成。") + "检查 " + checkedCount + " 个，匹配 " + hits.Count + " 个" + (netAuto.Checked && hits.Count > 0 ? "（已加入下载）" : "") + "，丢弃 " + dropped + " 个"
                + (netTableFile != null && hits.Count > 0 ? "。表格：" + netTableFile : "");
            status.Text = QueueSummary();
        }

        void AddNetRow(int n, NetHit h)
        {
            string res = h.W > 0 && h.H > 0 ? (int)Math.Min(h.W, h.H) + "p" : h.H > 0 ? (int)h.H + "p" : "";
            int i = netGrid.Rows.Add(n, I18n.L(h.Site), h.Title, h.Dur > 0 ? Util.FormatTime(Math.Round(h.Dur)) : "", h.Size > 0 ? Util.FormatSize(h.Size) : "未知", res, h.Fps > 0 ? Math.Round(h.Fps).ToString(CultureInfo.InvariantCulture) : "", h.Channel, I18n.L(h.State));
            netGrid.Rows[i].Tag = h;
        }

        // 保存成 CSV（UTF-8 带 BOM，Excel 双击直接打开不乱码）
        internal static string SaveNetTable(string keyword, List<NetHit> hits, string folder)
        {
            Directory.CreateDirectory(folder);
            string safe = Regex.Replace(keyword, "[\\\\/:*?\"<>|]", "_");
            if (safe.Length > 40) safe = safe.Substring(0, 40);
            string file = Path.Combine(folder, "全网搜索_" + safe + "_" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv");
            Func<string, string> q = v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder();
            sb.AppendLine(I18n.L("序号,网站,标题,链接,时长,预计大小,清晰度,帧率,频道,播放量,上传日期,下载状态"));
            int n = 0;
            foreach (var h in hits)
            {
                n++;
                string res = h.W > 0 && h.H > 0 ? (int)Math.Min(h.W, h.H) + "p" : h.H > 0 ? (int)h.H + "p" : "";
                string date = h.Uploaded != null && h.Uploaded.Length == 8 ? h.Uploaded.Substring(0, 4) + "-" + h.Uploaded.Substring(4, 2) + "-" + h.Uploaded.Substring(6, 2) : h.Uploaded;
                sb.AppendLine(string.Join(",", n.ToString(CultureInfo.InvariantCulture), q(h.Site), q(h.Title), q(h.Url), q(h.Dur > 0 ? Util.FormatTime(Math.Round(h.Dur)) : ""),
                    q(h.Size > 0 ? Util.FormatSize(h.Size) : "未知"), q(res), q(h.Fps > 0 ? Math.Round(h.Fps).ToString(CultureInfo.InvariantCulture) : ""), q(h.Channel),
                    h.Views > 0 ? ((long)h.Views).ToString(CultureInfo.InvariantCulture) : "", q(date), q(I18n.L(h.State))));
            }
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            return file;
        }

        // ---------- 选择片段（副窗口：播放整段视频，在时间轴上选出要下载的部分）----------
        CoreWebView2Environment webEnv;

        async System.Threading.Tasks.Task<CoreWebView2Environment> GetWebEnv()
        {
            if (webEnv != null) return webEnv;
            Directory.CreateDirectory(BrowserDir);
            var options = new CoreWebView2EnvironmentOptions(string.Join(" ", BrowserProxyArgs())) { Language = I18n.Lang == "zh" ? "zh-CN" : I18n.Lang == "en" ? "en-US" : I18n.Lang };
            webEnv = await CoreWebView2Environment.CreateAsync(null, BrowserDir, options);
            return webEnv;
        }

        string ClipSourceUrl()
        {
            foreach (var text in new[] { entry.Text, SafeClipboard() })
            {
                var links = Util.GetLinks(text).Where(l => !Util.IsBt(l)).ToList();
                if (links.Count > 0) return links[0];
            }
            return "";
        }

        static string SafeClipboard() { try { return Clipboard.GetText(); } catch { return ""; } }

        void ShowClipPicker(string url, bool fromBrowser)
        {
            var d = new Form
            {
                Text = I18n.L(AppName + " - 选择片段"), StartPosition = FormStartPosition.CenterParent, Font = Font,
                ClientSize = new Size(S(980), S(640)), MinimumSize = new Size(S(760), S(560)), BackColor = Color.FromArgb(240, 244, 250)
            };
            Ctl<Label>(d, "视频链接", 12, 14, 76, 24);
            var urlBox = Ctl<TextBox>(d, url, 90, 10, 790, 28);
            urlBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var open = Ctl<Button>(d, "打开", 888, 8, 80, 32);
            open.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var host = Ctl<Panel>(d, "", 12, 46, 956, 400);
            host.BackColor = Color.Black;
            host.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            var note = Ctl<Label>(host, "正在打开视频…", 0, 170, 956, 40);
            note.ForeColor = Color.White; note.TextAlign = ContentAlignment.MiddleCenter;
            note.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            var bar = new RangeBar();
            bar.SetBounds(S(12), S(452), S(956), S(46));
            bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            d.Controls.Add(bar);
            var play = Ctl<Button>(d, "▶ 播放", 12, 506, 96, 34);
            var posLabel = Ctl<LLabel>(d, "当前 00:00 / --:--", 114, 512, 190, 24);
            var setStart = Ctl<Button>(d, "设为开始 ⟦", 310, 506, 112, 34);
            var startBox = Ctl<TextBox>(d, "0:00", 428, 509, 96, 28);
            Ctl<Label>(d, "→", 528, 512, 22, 24);
            var endBox = Ctl<TextBox>(d, "", 552, 509, 96, 28);
            var setEnd = Ctl<Button>(d, "⟧ 设为结束", 654, 506, 112, 34);
            var preview = Ctl<Button>(d, "▶ 预览这一段", 772, 506, 196, 34);
            var addSeg = Ctl<Button>(d, "＋ 再加一段", 12, 548, 112, 34);
            var segList = new ListBox { IntegralHeight = false };
            segList.SetBounds(S(130), S(548), S(380), S(80));
            d.Controls.Add(segList);
            var delSeg = Ctl<Button>(d, "删除", 516, 548, 70, 34);
            var lenLabel = Ctl<LLabel>(d, "", 596, 556, 180, 24);
            lenLabel.ForeColor = Color.FromArgb(77, 92, 118);
            var ok = Ctl<Button>(d, "✂ 下载选中片段", 782, 548, 186, 40);
            ok.BackColor = Color.FromArgb(38, 76, 177); ok.ForeColor = Color.White; ok.FlatStyle = FlatStyle.Flat;
            var cancel = Ctl<Button>(d, "取消", 868, 594, 100, 34);
            cancel.DialogResult = DialogResult.Cancel;
            d.CancelButton = cancel;
            foreach (var c in new Control[] { play, posLabel, setStart, startBox, endBox, setEnd, preview, addSeg, segList, delSeg, lenLabel, ok, cancel }) c.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            foreach (var c in new Control[] { preview, ok, cancel }) c.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            foreach (var c in d.Controls.OfType<Label>()) if (c.Text == "→") c.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            tip.SetToolTip(bar, "拖动两端的滑块选出要下载的部分；点时间轴跳到那个位置");
            tip.SetToolTip(setStart, "把视频当前播放到的位置设为开始");
            tip.SetToolTip(setEnd, "把视频当前播放到的位置设为结束");
            tip.SetToolTip(addSeg, "把当前选中的这一段加入列表，再选下一段（每段单独保存成一个文件）");
            FlatStyleAll(d);
            Localize(d);

            WebView2 view = null;
            bool ready = false, previewing = false;
            double cur = 0;
            var poll = new System.Windows.Forms.Timer { Interval = 250 };
            Action syncBoxes = () =>
            {
                if (!startBox.Focused) startBox.Text = Util.FormatTime(Math.Round(bar.Start, 1));
                if (!endBox.Focused) endBox.Text = bar.End > 0 ? Util.FormatTime(Math.Round(bar.End, 1)) : "";
                lenLabel.Text = bar.End > bar.Start ? "这一段 " + Util.FormatTime(Math.Round(bar.End - bar.Start, 1)) : "";
            };
            Func<string, System.Threading.Tasks.Task<string>> js = async code => ready ? await view.CoreWebView2.ExecuteScriptAsync(code) : "null";
            Action<double, bool> seek = async (t, andPlay) =>
            {
                cur = t; bar.Pos = t; bar.Invalidate();
                await js("(()=>{const v=document.querySelector('video'); if(!v) return; v.currentTime=" + t.ToString("0.###", CultureInfo.InvariantCulture) + ";" + (andPlay ? "v.play();" : "") + "})()");
            };
            bar.Changed += () => syncBoxes();
            bar.SeekRequested += t => { previewing = false; seek(t, false); };
            Func<TextBox, double> parse = box => { try { return Util.ParseTime(box.Text.Trim().Replace("：", ":")); } catch { return -1; } };
            EventHandler applyBoxes = (s, e) =>
            {
                double a = parse(startBox), b = parse(endBox);
                if (a >= 0) bar.Start = bar.Duration > 0 ? Math.Min(a, bar.Duration) : a;
                if (b > 0) { bar.End = bar.Duration > 0 ? Math.Min(b, bar.Duration) : b; if (bar.Duration <= 0) bar.Duration = Math.Max(b, bar.Duration); }
                if (bar.End <= bar.Start) bar.End = Math.Min(bar.Duration > 0 ? bar.Duration : bar.Start + 1, bar.Start + 1);
                bar.Invalidate(); syncBoxes();
            };
            startBox.Leave += applyBoxes; endBox.Leave += applyBoxes;
            startBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; applyBoxes(s, e); } };
            endBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; applyBoxes(s, e); } };
            setStart.Click += (s, e) => { bar.Start = Math.Min(cur, Math.Max(0, bar.End - 0.5)); if (bar.End <= bar.Start) bar.End = bar.Duration; bar.Invalidate(); syncBoxes(); };
            setEnd.Click += (s, e) => { bar.End = Math.Max(cur, bar.Start + 0.5); bar.Invalidate(); syncBoxes(); };
            play.Click += async (s, e) => { previewing = false; await js("(()=>{const v=document.querySelector('video'); if(!v) return; if(v.paused) v.play(); else v.pause();})()"); };
            preview.Click += (s, e) => { if (bar.End > bar.Start) { previewing = true; seek(bar.Start, true); } };
            addSeg.Click += (s, e) =>
            {
                if (bar.End <= bar.Start) return;
                string seg = Util.FormatTime(Math.Round(bar.Start, 1)) + "-" + Util.FormatTime(Math.Round(bar.End, 1));
                if (!segList.Items.Contains(seg)) segList.Items.Add(seg);
            };
            delSeg.Click += (s, e) => { if (segList.SelectedIndex >= 0) segList.Items.RemoveAt(segList.SelectedIndex); };
            poll.Tick += async (s, e) =>
            {
                if (!ready) return;
                try
                {
                    string raw = await js("(()=>{const v=document.querySelector('video'); return v ? JSON.stringify([v.currentTime, isFinite(v.duration)?v.duration:0, v.paused]) : '';})()");
                    var str = new JavaScriptSerializer().Deserialize<string>(raw);
                    if (string.IsNullOrEmpty(str)) return;
                    var vals = new JavaScriptSerializer().Deserialize<object[]>(str);
                    cur = Convert.ToDouble(vals[0], CultureInfo.InvariantCulture);
                    double dur = Convert.ToDouble(vals[1], CultureInfo.InvariantCulture);
                    bool paused = Convert.ToBoolean(vals[2]);
                    if (dur > 0 && Math.Abs(dur - bar.Duration) > 0.5)
                    {
                        bool fresh = bar.Duration <= 0 || bar.End <= 0;
                        bar.Duration = dur;
                        if (fresh || bar.End > dur) bar.End = dur;
                        if (bar.Start > dur) bar.Start = 0;
                        syncBoxes();
                    }
                    bar.Pos = cur; bar.Invalidate();
                    play.Text = I18n.L(paused ? "▶ 播放" : "⏸ 暂停");
                    posLabel.Text = "当前 " + Util.FormatTime(Math.Round(cur, 1)) + " / " + (bar.Duration > 0 ? Util.FormatTime(Math.Round(bar.Duration)) : "--:--");
                    if (previewing && !paused && cur >= bar.End - 0.05) { previewing = false; await js("(()=>{const v=document.querySelector('video'); if(v) v.pause();})()"); }
                }
                catch { }
            };
            Action load = async () =>
            {
                string u = urlBox.Text.Trim();
                var links = Util.GetLinks(u);
                if (links.Count == 0) { note.Text = I18n.L("先在上面粘贴视频链接，再点「打开」"); return; }
                u = links[0];
                urlBox.Text = u;
                // 先用信息缓存里的时长（没打开视频也能手动输入时间）
                InfoData hit;
                if (infoCache.TryGetValue(Util.Key(u + "|" + Util.FormatString(CurrentSettings())), out hit) && hit.Dur > 0) { bar.Duration = hit.Dur; if (bar.End <= 0) bar.End = hit.Dur; syncBoxes(); }
                try
                {
                    if (view == null)
                    {
                        view = new WebView2 { Dock = DockStyle.Fill };
                        host.Controls.Add(view);
                        view.BringToFront();
                        await view.EnsureCoreWebView2Async(await GetWebEnv());
                        view.CoreWebView2.NewWindowRequested += (s, e) => e.Handled = true;
                        ready = true;
                    }
                    view.CoreWebView2.Navigate(u);
                    poll.Start();
                }
                catch (Exception ex)
                {
                    note.Text = I18n.L("视频预览打不开（" + ex.GetType().Name + "），可以直接在下面输入开始和结束时间");
                    if (view != null) { host.Controls.Remove(view); view.Dispose(); view = null; }
                    ready = false;
                }
            };
            open.Click += (s, e) => load();
            urlBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; load(); } };
            d.Shown += (s, e) => { if (urlBox.Text.Trim().Length > 0) load(); else { note.Text = I18n.L("先在上面粘贴视频链接，再点「打开」"); urlBox.Focus(); } };
            ok.Click += (s, e) =>
            {
                applyBoxes(s, e);
                var segs = segList.Items.Cast<string>().ToList();
                if (segs.Count == 0)
                {
                    if (bar.End <= bar.Start) { lenLabel.Text = "请先选出开始和结束"; return; }
                    segs.Add(Util.FormatTime(Math.Round(bar.Start, 1)) + "-" + Util.FormatTime(Math.Round(bar.End, 1)));
                }
                var links = Util.GetLinks(urlBox.Text);
                if (links.Count == 0) { lenLabel.Text = "请先粘贴视频链接"; return; }
                d.DialogResult = DialogResult.OK;
                d.Tag = links[0] + "\n" + string.Join(", ", segs);
            };
            try
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var parts = ((string)d.Tag).Split('\n');
                int before = tasks.Count;
                AddDownloads(parts[0], parts[1], null, false, fromBrowser);
                if (tasks.Count > before) status.Text = "已加入片段下载：" + parts[1] + "    " + QueueSummary();
            }
            finally
            {
                poll.Stop(); poll.Dispose();
                if (view != null) view.Dispose();   // 关掉窗口时停止播放
                d.Dispose();
            }
        }

        // 主页：一排网站按钮（和 4K 一样先选网站，再在下面输入关键字搜索）
        void BuildHomePanel()
        {
            homePanel = Ctl<Panel>(this, "", 18, 149, 944, 438);
            homePanel.BackColor = Color.White;
            homePanel.Anchor = list.Anchor;
            homePanel.Visible = false;
            var netBtn = Ctl<Button>(homePanel, "🔍 全网搜索", 10, 8, 130, 34);
            netBtn.FlatStyle = FlatStyle.Flat;
            netBtn.BackColor = Color.FromArgb(38, 76, 177); netBtn.ForeColor = Color.White;
            netBtn.Click += (s, e) => OpenNetSearch(entry.Text.Trim());
            tip.SetToolTip(netBtn, "多个网站一起搜：自动判断能不能下载、筛选、下载并整理成表格");
            var head = Ctl<Label>(homePanel, "选择下面的服务并输入搜索查询", 0, 40, 944, 40);
            head.Font = new Font("Microsoft YaHei UI", 16f);
            head.TextAlign = ContentAlignment.MiddleCenter;
            head.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var close = Ctl<Button>(homePanel, "✕", 896, 8, 40, 34);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.FlatStyle = FlatStyle.Flat;
            close.FlatAppearance.BorderSize = 0;
            close.Click += (s, e) => ToggleHome();
            // 和 4K 一样：白底、只显示网站图标（图标是各网站自己的网站图标，第一次打开时下载并缓存）
            var grid = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = false, BackColor = Color.White };
            grid.SetBounds(S(167), S(96), S(612), S(276));
            grid.Anchor = AnchorStyles.Top;
            homePanel.Controls.Add(grid);
            for (int i = 0; i < Sites.Length; i++)
            {
                int index = i;
                var b = new Button { Text = Sites[i][0], Width = S(112), Height = S(82), Margin = new Padding(S(5), S(3), S(5), S(3)), FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = ColorTranslator.FromHtml(Sites[i][3]), Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold), Cursor = Cursors.Hand };
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(238, 242, 248);
                b.Tag = Sites[i][4];
                siteButtons.Add(b);
                LoadSiteIcon(b, Sites[i][4]);
                b.Click += (s, e) =>
                {
                    site.SelectedIndex = index;
                    if (entry.Text.Trim().Length > 0) Safe(SearchEntry);
                    else Safe(() => OpenInBrowser(Sites[index][1]));
                };
                tip.SetToolTip(b, Sites[i][0] + "：在软件里打开（下方搜索框有关键字时直接搜索）");
                grid.Controls.Add(b);
            }
            var sign = Ctl<Label>(homePanel, AppName + "  ·  Made by " + Signature, 0, 362, 944, 28);
            sign.TextAlign = ContentAlignment.MiddleCenter;
            sign.ForeColor = Color.FromArgb(150, 160, 175);
            sign.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            homePanel.BringToFront();
        }

        readonly List<Button> siteButtons = new List<Button>();
        readonly HashSet<string> iconLoading = new HashSet<string>();
        string IconDir { get { return Path.Combine(cacheDir, "icons"); } }

        void SetSiteIcon(Button b, string file)
        {
            try
            {
                int size = S(52);
                var bmp = new Bitmap(size, size);
                using (var src = Image.FromFile(file))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(src, 0, 0, size, size);
                }
                b.Image = bmp;
                b.Text = "";
                b.BackColor = Color.White;
                b.ImageAlign = ContentAlignment.MiddleCenter;
            }
            catch { }   // 图标坏了就保留彩色文字按钮
        }

        // 图标没缓存时在后台下载（走代理），下载不到就显示彩色文字按钮
        void LoadSiteIcon(Button b, string domain)
        {
            string file = Path.Combine(IconDir, domain + ".png");
            if (File.Exists(file) && new FileInfo(file).Length > 100) { SetSiteIcon(b, file); return; }
            if (!iconLoading.Add(domain)) return;
            var proxy = ConfProxy();
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create("https://www.google.com/s2/favicons?sz=128&domain=" + domain);
                    req.Timeout = 15000;
                    req.UserAgent = "Mozilla/5.0";
                    if (proxy != null && proxy[2] == "http") req.Proxy = new System.Net.WebProxy(proxy[0], int.Parse(proxy[1]));
                    using (var resp = req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        stream.CopyTo(ms);
                        if (ms.Length < 100) return;
                        Directory.CreateDirectory(IconDir);
                        File.WriteAllBytes(file, ms.ToArray());
                    }
                    BeginInvoke((Action)(() => SetSiteIcon(b, file)));
                }
                catch { }
                finally { try { BeginInvoke((Action)(() => iconLoading.Remove(domain))); } catch { } }
            });
        }

        void ToggleHome()
        {
            ShowView(homePanel.Visible ? "list" : "home");
            if (homePanel.Visible)
            {
                entry.Focus();
                foreach (var b in siteButtons) if (b.Image == null) LoadSiteIcon(b, (string)b.Tag);   // 上次没下载到的图标再试一次
            }
        }

        void Safe(Action a)
        {
            try { a(); } catch (Exception ex) { status.Text = ex.Message; }
        }

        static string PickFolder(IWin32Window owner, string current)
        {
            using (var d = new FolderBrowserDialog())
            {
                if (Directory.Exists(current)) d.SelectedPath = current;
                return d.ShowDialog(owner) == DialogResult.OK ? d.SelectedPath : null;
            }
        }

        // 组件都在 程序文件夹\组件\（改名后的 yt-dlp / FFmpeg / Deno，原作者的许可说明在 组件\许可说明\）
        string Pick(string branded, string original)
        {
            foreach (var c in new[] { Path.Combine(root, branded), Path.Combine(root, "组件", branded), Path.Combine(root, original) })
                if (File.Exists(c)) return c;
            return Path.Combine(root, branded);
        }
        string YtDlp { get { return Pick("SVEMSUN-core.exe", "yt-dlp.exe"); } }
        string Aria2 { get { return Pick("SVEMSUN-bt.exe", "aria2c.exe"); } }
        string Ffmpeg { get { return Pick("SVEMSUN-ffmpeg.exe", "ffmpeg.exe"); } }
        string JsRuntime { get { return Pick("SVEMSUN-js.exe", "deno.exe"); } }
        string ConfFile { get { return File.Exists(confFile) ? confFile : Pick("代理设置.conf", "yt-dlp.conf"); } }

        // ---------- 每次打开自动更新下载核心 ----------
        // 启动时运行 yt-dlp -U（走 代理设置.conf 里的代理），检查完之前先不开始下载，最多等 90 秒。
        Runner updater;
        DateTime updateStarted;
        string updateNote = "";

        void StartUpdate()
        {
            try
            {
                if (!File.Exists(YtDlp)) return;
                var a = new List<string> { "-U" };
                if (File.Exists(ConfFile) && !string.Equals(Path.GetFileName(ConfFile), "yt-dlp.conf", StringComparison.OrdinalIgnoreCase)) { a.Add("--config-locations"); a.Add(ConfFile); }
                updater = Runner.Start(YtDlp, a, root);
                updateStarted = DateTime.UtcNow;
                status.Text = "正在检查下载核心更新…（检查完自动开始下载）";
            }
            catch { updater = null; }
        }

        void CheckUpdateDone()
        {
            if (updater == null) return;
            bool done = updater.Exited;
            if (!done && (DateTime.UtcNow - updateStarted).TotalSeconds < 90) return;
            if (done) updater.Finish(); else updater.Kill();
            string log = updater.Log;
            updater.Dispose();
            updater = null;
            var m = Regex.Match(log, @"Updated yt-dlp to (?:\w+@)?(\S+)");
            var u = Regex.Match(log, @"up to date \((?:\w+@)?([^\s)]+)");
            if (m.Success) updateNote = "下载核心已自动更新到最新版 " + m.Groups[1].Value;
            else if (u.Success) updateNote = "下载核心已是最新版 " + u.Groups[1].Value;
            else updateNote = done ? "检查更新失败（网络或代理不通），先用当前版本" : "检查更新超时，先用当前版本";
            WriteInboxLog(updateNote);
            PumpQueue();
            status.Text = updateNote + "    " + QueueSummary();
        }

        // ---------- 精确切割加速：检测可用的显卡硬件编码器 ----------
        string hwEncoder;   // h264_nvenc / h264_qsv / h264_amf，没有就是 null（用 CPU）

        // 码率：平时 6 Mbps（上限 8 Mbps，接近 YouTube 1080p60 原片）；任务设了大小上限时，按"上限 ÷ 片段时长"再压低，保证切出来不超过上限
        static string EncoderArgs(string encoder) { return EncoderArgs(encoder, 0, 0); }
        static string EncoderArgs(string encoder, int sizeMB, double seconds)
        {
            double kbps = 6000, max = 8000;
            if (sizeMB > 0 && seconds > 0)
            {
                double fit = sizeMB * 8.0 * 1024 * 0.92 / seconds - 160;   // 留 8% 余量，减去音频
                if (fit < max) { max = Math.Max(500, fit); kbps = Math.Min(kbps, max * 0.85); }
            }
            string b = "-b:v " + (int)kbps + "k -maxrate " + (int)max + "k -bufsize " + (int)(max * 2) + "k";
            switch (encoder)
            {
                case "h264_nvenc": return "-c:v h264_nvenc -preset p4 -rc vbr -cq 23 " + b + " -forced-idr 1 -pix_fmt yuv420p -c:a aac -b:a 160k";
                case "h264_qsv": return "-c:v h264_qsv -preset faster -global_quality 24 " + b + " -pix_fmt nv12 -c:a aac -b:a 160k";
                case "h264_amf": return "-c:v h264_amf -quality speed -rc vbr_peak " + b + " -pix_fmt nv12 -c:a aac -b:a 160k";
            }
            return "-c:v libx264 -preset veryfast -crf 22 -maxrate " + (int)max + "k -bufsize " + (int)(max * 2) + "k -threads 0 -pix_fmt yuv420p -c:a aac -b:a 160k";
        }

        void DetectEncoder()
        {
            string ff = Ffmpeg;
            if (!File.Exists(ff)) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var enc in new[] { "h264_nvenc", "h264_qsv", "h264_amf" })
                {
                    try
                    {
                        var psi = new ProcessStartInfo(ff, "-hide_banner -loglevel error -f lavfi -i color=c=black:s=320x240:d=0.3 -c:v " + enc + " -f null -") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                        using (var p = Process.Start(psi))
                        {
                            p.StandardError.ReadToEnd();
                            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } continue; }
                            if (p.ExitCode == 0) { hwEncoder = enc; break; }
                        }
                    }
                    catch { }
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        string name = hwEncoder == "h264_nvenc" ? "NVIDIA" : hwEncoder == "h264_qsv" ? "Intel" : hwEncoder == "h264_amf" ? "AMD" : null;
                        tip.SetToolTip(cutMode, I18n.L(name != null ? "精确切割加速：已检测到 " + name + " 显卡硬件编码" : "精确切割加速：没有检测到可用的显卡编码器，使用 CPU 多核快速编码"));
                        WriteInboxLog(name != null ? "精确切割使用 " + name + " 显卡硬件编码（" + hwEncoder + "）" : "精确切割使用 CPU 编码（libx264 veryfast）");
                    }));
                }
                catch { }
            });
        }

        void CheckTools()
        {
            var missing = new[] { YtDlp, Ffmpeg }.Where(f => !File.Exists(f)).Select(Path.GetFileName).ToList();
            if (missing.Count > 0) status.Text = "程序文件夹里缺少 " + string.Join("、", missing) + "，请重新解压完整的压缩包";
        }

        // 第一次在新位置打开时，把旧版（D:\YT_dlp）的设置、Firefox 登录和信息缓存带过来
        void MigrateOldData()
        {
            const string old = @"D:\YT_dlp";
            try
            {
                if (string.Equals(old.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(old)) return;
                if (!File.Exists(settingsFile) && File.Exists(Path.Combine(old, "设置.json"))) File.Copy(Path.Combine(old, "设置.json"), settingsFile);
                if (!Directory.Exists(firefoxProfile) && Directory.Exists(Path.Combine(old, "Firefox配置"))) Util.CopyDir(Path.Combine(old, "Firefox配置"), firefoxProfile);
                if (!Directory.Exists(cacheDir) && Directory.Exists(Path.Combine(old, "缓存"))) Util.CopyDir(Path.Combine(old, "缓存"), cacheDir);
            }
            catch { }
        }

        // ---------- Firefox 登录 ----------
        // 用一个专用的 Firefox 配置目录（程序文件夹\Firefox配置）登录 YouTube，下载时 yt-dlp 现场读取里面最新的 Cookies，不会过期。
        string FindFirefox()
        {
            var pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? "";
            var pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "";
            var local = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
            foreach (var p in new[] { Path.Combine(root, @"Firefox\firefox.exe"), Path.Combine(root, @"FirefoxPortable\App\Firefox64\firefox.exe"),
                Path.Combine(pf, @"Mozilla Firefox\firefox.exe"), Path.Combine(pf86, @"Mozilla Firefox\firefox.exe"), Path.Combine(local, @"Mozilla Firefox\firefox.exe") })
                if (File.Exists(p)) return p;
            return null;
        }

        string[] ConfProxy()
        {
            try
            {
                var m = Regex.Match(File.ReadAllText(ConfFile), "(?m)^\\s*--proxy[\\s=]+\"?(?:(https?|socks5h?|socks4a?)://)?([^\"\\s:/]+):(\\d+)");
                if (m.Success) return new[] { m.Groups[2].Value, m.Groups[3].Value, m.Groups[1].Success && m.Groups[1].Value.StartsWith("socks") ? "socks5" : "http" };
            }
            catch { }
            return null;
        }

        bool FirefoxLoggedIn() { return File.Exists(Path.Combine(firefoxProfile, "cookies.sqlite")); }

        void OpenFirefoxLogin()
        {
            var exe = FindFirefox();
            if (exe == null)
            {
                status.Text = "没有找到 Firefox：请先安装 Firefox（已打开官网下载页），装好后再点\"登录 YouTube…\"";
                Process.Start("https://www.firefox.com/");
                return;
            }
            Directory.CreateDirectory(firefoxProfile);
            var prefs = new List<string> { "user_pref(\"browser.shell.checkDefaultBrowser\", false);", "user_pref(\"browser.aboutwelcome.enabled\", false);", "user_pref(\"datareporting.policy.firstRunURL\", \"\");" };
            var proxy = ConfProxy();
            if (proxy != null && proxy[2] == "socks5")
            {
                prefs.Add("user_pref(\"network.proxy.type\", 1);");
                prefs.Add("user_pref(\"network.proxy.socks\", \"" + proxy[0] + "\");");
                prefs.Add("user_pref(\"network.proxy.socks_port\", " + proxy[1] + ");");
                prefs.Add("user_pref(\"network.proxy.socks_version\", 5);");
                prefs.Add("user_pref(\"network.proxy.socks_remote_dns\", true);");
            }
            else if (proxy == null) prefs.Add("user_pref(\"network.proxy.type\", 0);");
            else
            {
                // 和 yt-dlp 用同一个代理，保证这个 Firefox 能打开 YouTube
                prefs.Add("user_pref(\"network.proxy.type\", 1);");
                prefs.Add("user_pref(\"network.proxy.http\", \"" + proxy[0] + "\");");
                prefs.Add("user_pref(\"network.proxy.http_port\", " + proxy[1] + ");");
                prefs.Add("user_pref(\"network.proxy.ssl\", \"" + proxy[0] + "\");");
                prefs.Add("user_pref(\"network.proxy.ssl_port\", " + proxy[1] + ");");
                prefs.Add("user_pref(\"network.proxy.share_proxy_settings\", true);");
            }
            File.WriteAllLines(Path.Combine(firefoxProfile, "user.js"), prefs, new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo(exe, "-no-remote -profile " + Util.Quote(firefoxProfile) + " https://www.youtube.com/") { UseShellExecute = false });
            status.Text = "已打开专用 Firefox：点右上角\"登录\"登录 YouTube，登录完可以关掉它，然后就能下载了";
        }

        static bool TestCookieFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                return File.ReadLines(path, Encoding.UTF8).Take(5).Any(l => Regex.IsMatch(l, @"^# (Netscape HTTP Cookie File|HTTP Cookie File)\s*$"));
            }
            catch { return false; }
        }

        void PickLogin()
        {
            if (login.SelectedIndex == 4) { OpenFirefoxLogin(); return; }
            if (login.SelectedIndex == 5)
            {
                OpenInBrowser("https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F");
                status.Text = "在内置浏览器里登录 YouTube，登录好就能下载了（如果 Google 提示此浏览器不安全，请改用 Firefox 登录方式）";
                return;
            }
            using (var d = new OpenFileDialog())
            {
                d.Title = I18n.L("选择已导出的 YouTube Cookies");
                d.Filter = I18n.L("Cookies 文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*");
                d.InitialDirectory = File.Exists(cookie.Text) ? Path.GetDirectoryName(cookie.Text) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (!TestCookieFile(d.FileName)) { status.Text = "请选择 Netscape 格式的 Cookies 文本文件"; return; }
                cookie.Text = d.FileName;
                login.SelectedIndex = 1;
                status.Text = "已选择 Cookies 文件";
            }
        }

        void OpenSite(string url)
        {
            // 登录方式是 Firefox 时，用已登录的专用 Firefox 打开；否则用默认浏览器
            var exe = login.SelectedIndex == 4 ? FindFirefox() : null;
            if (exe != null && Directory.Exists(firefoxProfile))
                Process.Start(new ProcessStartInfo(exe, "-profile " + Util.Quote(firefoxProfile) + " -new-tab " + Util.Quote(url)) { UseShellExecute = false });
            else Process.Start(url);
        }

        void SearchEntry()
        {
            string text = entry.Text.Trim();
            if (Util.GetLinks(text).Count > 0) { EntryDownload(); return; }
            if (site.SelectedIndex >= Sites.Length) { OpenNetSearch(text); if (text.Length > 0) StartNetSearch(); return; }
            var pair = Sites[Math.Max(0, site.SelectedIndex)];
            if (text.Length == 0) { OpenInBrowser(pair[1]); return; }
            OpenInBrowser(pair[2] + Uri.EscapeDataString(text));
            status.Text = "已在 " + pair[0] + " 搜索「" + text + "」：打开视频后点右上角「＋ 下载此视频」";
        }

        bool ShowDownloadOptions(string address, DlSettings settings)
        {
            using (var dialog = new Form())
            {
                dialog.Text = I18n.L(AppName + " - 下载选项");
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.ClientSize = new Size(S(520), S(170));
                dialog.Font = Font;
                dialog.MaximizeBox = false;
                dialog.MinimizeBox = false;
                var lbl = Ctl<Label>(dialog, address, 14, 12, 490, 24);
                lbl.AutoEllipsis = true;
                var combo = Ctl<ComboBox>(dialog, "", 14, 44, 112, 29);
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.Items.AddRange(new object[] { "1080p", "720p", "480p", "最佳" });
                combo.SelectedItem = settings.Quality;
                var path = Ctl<TextBox>(dialog, settings.Folder, 14, 80, 390, 28);
                var pf = Ctl<Button>(dialog, "浏览…", 414, 77, 90, 32);
                pf.Click += (s, e) => { var v = PickFolder(dialog, path.Text); if (v != null) path.Text = v; };
                var ok = Ctl<Button>(dialog, "加入队列", 292, 125, 100, 31);
                ok.DialogResult = DialogResult.OK;
                var cancel = Ctl<Button>(dialog, "取消", 404, 125, 100, 31);
                cancel.DialogResult = DialogResult.Cancel;
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                FlatStyleAll(dialog); Localize(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                settings.Quality = (string)combo.SelectedItem;
                settings.Folder = path.Text.Trim();
                return true;
            }
        }

        // ---------- 列表 ----------
        void UpdateLayoutRows()
        {
            list.SuspendLayout();
            int offset = -list.AutoScrollPosition.Y;
            list.AutoScrollPosition = new Point(0, 0);
            int y = 0;
            foreach (var t in tasks)
            {
                t.Row.SetBounds(0, y, Math.Max(S(400), list.ClientSize.Width - S(20)), S(RowH));
                FitDetail(t);
                y += S(RowH);
            }
            list.AutoScrollMinSize = new Size(0, y);
            list.AutoScrollPosition = new Point(0, offset);
            list.ResumeLayout();
        }

        string QueueSummary()
        {
            int running = tasks.Count(t => t.State == "running"), waiting = tasks.Count(t => t.State == "queued"), paused = tasks.Count(t => t.State == "paused");
            string text = "正在下载 " + running + " / " + RunLimit + "    等待 " + waiting + "    暂停 " + paused + "    共 " + tasks.Count + " 项";
            if (bandwidth.SelectedIndex == 0 && bwCapacity > 0)
                text += "    网速约 " + Util.FormatRate(bwCapacity) + "，下载最多用 " + Util.FormatRate(TotalCap());
            if (netDown) text += "    网络中断，等网络恢复后自动继续";
            return text;
        }

        void ShowTaskLog(Job t)
        {
            using (var d = new Form())
            {
                d.Text = I18n.L(AppName + " - 下载日志");
                d.StartPosition = FormStartPosition.CenterParent;
                d.ClientSize = new Size(S(760), S(400));
                var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, Text = t.Proc != null ? t.Proc.Log : t.Log, Font = new Font("Consolas", 9.5f) };
                d.Controls.Add(box);
                d.ShowDialog(this);
            }
        }

        void OpenTaskLocation(Job t)
        {
            if (!string.IsNullOrEmpty(t.Output) && File.Exists(t.Output)) Process.Start("explorer.exe", "/select,\"" + t.Output + "\"");
            else if (Directory.Exists(t.Settings.Folder)) Process.Start("explorer.exe", "\"" + t.Settings.Folder + "\"");
            else status.Text = "保存目录尚未创建";
        }

        Job NewTask(string address, DlSettings settings, int number)
        {
            string prefix = number > 0 ? "#" + number.ToString("D2") + "   " : "";
            if (settings.Section != null) prefix += "[" + settings.Section.Display + "]   ";
            var row = Ctl<Panel>(list, "", 0, 0, 900, RowH);
            row.BackColor = Color.White;
            var thumb = Ctl<PictureBox>(row, "", 12, 9, 103, 58);
            thumb.BackColor = Color.FromArgb(34, 38, 46);
            thumb.SizeMode = PictureBoxSizeMode.Zoom;
            thumb.Cursor = Cursors.Hand;
            var title = Ctl<Label>(row, prefix + (Util.IsBt(address) ? "🧲 " + Util.BtName(address) : address), 129, 12, 695, 25);
            title.AutoEllipsis = true;
            title.Tag = "noloc";   // 视频标题不翻译
            title.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var detail = Ctl<LLabel>(row, "等待下载", 129, 41, 695, 23);
            detail.AutoEllipsis = true;
            detail.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            detail.ForeColor = Color.FromArgb(77, 92, 118);
            // 视频信息（时长 · 大小 · MP4 · 1080p · 30fps · 频道），紧跟在状态文字后面
            var info = Ctl<LLabel>(row, "", 400, 41, 420, 23);
            info.AutoEllipsis = true;
            info.ForeColor = Color.FromArgb(128, 128, 128);
            info.Visible = false;
            // 进度不再用下面的进度条，改成画在缩略图上的圆环（和 4K Video Downloader 一样）
            var progress = Ctl<ProgressBar>(row, "", 129, 64, 695, 8);
            progress.Visible = false;
            var more = Ctl<Button>(row, "⋯", 838, 20, 42, 35);
            more.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var line = Ctl<Label>(row, "", 12, RowH - 1, 868, 1);
            line.BackColor = Color.FromArgb(226, 232, 242);
            line.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var job = new Job { Address = address, Number = number, Prefix = prefix, Settings = settings, Row = row, Thumb = thumb, Title = title, Detail = detail, Info = info, Progress = progress, More = more };
            detail.TextChanged += (s, e) => { try { FitDetail(job); thumb.Invalidate(); } catch { } };
            thumb.Paint += (s, e) => { try { DrawOverlay(job, e.Graphics, thumb.ClientRectangle); } catch { } };
            thumb.Click += (s, e) => Safe(() => ThumbClick(job));
            tip.SetToolTip(thumb, "下载中点一下暂停，暂停时点一下继续，下载完点一下播放");

            var menu = new ContextMenuStrip();
            foreach (var label in new[] { "暂停 / 继续", "取消任务", "打开文件所在位置", "复制链接", "在浏览器打开", "查看下载日志", "重试（使用当前设置）", "手动分段…", "移出列表" })
            {
                var item = menu.Items.Add(I18n.L(label));
                item.Tag = label;
                item.Click += (s, e) => Safe(() => RowAction(job, label));
            }
            foreach (Control c in new Control[] { row, thumb, title, detail, info, progress, more }) c.ContextMenuStrip = menu;
            // 鼠标移到这一行：底色变浅蓝、鼠标变成小手（和 4K 一样）
            foreach (Control c in new Control[] { row, title, detail, info, line })
            {
                c.Cursor = Cursors.Hand;
                c.MouseEnter += (s2, e2) => { job.Hover = true; PaintRow(job); };
                c.MouseLeave += (s2, e2) =>
                {
                    try { job.Hover = row.ClientRectangle.Contains(row.PointToClient(Cursor.Position)); } catch { job.Hover = false; }
                    PaintRow(job);
                };
            }
            foreach (Control c in new Control[] { thumb, more })
            {
                c.MouseEnter += (s2, e2) => { job.Hover = true; PaintRow(job); };
                c.MouseLeave += (s2, e2) =>
                {
                    try { job.Hover = row.ClientRectangle.Contains(row.PointToClient(Cursor.Position)); } catch { job.Hover = false; }
                    PaintRow(job);
                };
            }
            more.Click += (s, e) => menu.Show(more, new Point(0, more.Height));
            tasks.Add(job);
            FlatStyleAll(row);
            if (I18n.En) Localize(row);
            UpdateLayoutRows();
            return job;
        }

        void RowAction(Job job, string label)
        {
            switch (label)
            {
                case "暂停 / 继续":
                    if (job.State == "paused") { ResumeTask(job); PumpQueue(); }
                    else if (job.State == "running" || job.State == "queued") { PauseTask(job); PumpQueue(); }
                    else status.Text = "只有正在下载或排队中的任务可以暂停";
                    break;
                case "取消任务":
                    if (job.State == "completed") status.Text = "这个已经下载完了，要从列表去掉请用「移出列表」";
                    else { CancelTask(job); PumpQueue(); }
                    break;
                case "打开文件所在位置": OpenTaskLocation(job); break;
                case "复制链接": Clipboard.SetText(job.Address); status.Text = "已复制链接"; break;
                case "在浏览器打开": Process.Start(job.Address); break;
                case "查看下载日志": ShowTaskLog(job); break;
                case "手动分段…":
                    if (job.State != "completed" || string.IsNullOrEmpty(job.Output) || !File.Exists(job.Output)) { status.Text = "只有已下载好、文件还在的视频可以分段"; break; }
                    ManualSplit(job);
                    break;
                case "重试（使用当前设置）":
                    if (job.State == "failed") RetryTask(job); else status.Text = "失败的任务可以重新下载";
                    break;
                case "移出列表":
                    if (job.State == "running") { status.Text = "请先暂停，再移出列表"; break; }
                    if (job.State == "paused" || job.State == "queued") CleanTemp(job);
                    if (job.State == "completed" && !string.IsNullOrEmpty(job.Output) && (File.Exists(job.Output) || Directory.Exists(job.Output)))
                    {
                        int choice = AskRemoveDownloaded(job);
                        if (choice == 0) break;
                        if (choice == 2)
                        {
                            try
                            {
                                if (Directory.Exists(job.Output))
                                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(job.Output, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                                else
                                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(job.Output, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                            }
                            catch (Exception ex) { status.Text = "删除文件失败：" + ex.Message; break; }
                            try { File.Delete(ThumbCachePath(job)); } catch { }
                            RemoveRow(job);
                            status.Text = "已移出列表，视频文件已放进回收站    " + QueueSummary();
                            SaveList();
                            break;
                        }
                        try { File.Delete(ThumbCachePath(job)); } catch { }
                        RemoveRow(job);
                        status.Text = "已移出列表（视频文件保留）    " + QueueSummary();
                        SaveList();
                        break;
                    }
                    try { File.Delete(ThumbCachePath(job)); } catch { }
                    RemoveRow(job);
                    status.Text = QueueSummary();
                    SaveList();
                    break;
            }
        }

        // 移出已下载的任务：问一下只删记录，还是连本地文件一起删（放进回收站，可以找回）
        int AskRemoveDownloaded(Job job)
        {
            using (var d = new Form())
            {
                d.Text = I18n.L(AppName + " - 移出列表");
                d.StartPosition = FormStartPosition.CenterParent;
                d.FormBorderStyle = FormBorderStyle.FixedDialog;
                d.MaximizeBox = false; d.MinimizeBox = false; d.ShowInTaskbar = false;
                d.ClientSize = new Size(S(500), S(200));
                d.Font = Font; d.BackColor = Color.White;
                var q = Ctl<LLabel>(d, "", 24, 18, 452, 30);
                q.Text = "这个视频已经下载到本地：";
                q.Font = new Font("Microsoft YaHei UI", 11f);
                var file = Ctl<Label>(d, Path.GetFileName(job.Output.TrimEnd('\\', '/')), 24, 52, 452, 50);
                file.Tag = "noloc";
                file.ForeColor = Color.FromArgb(77, 92, 118);
                file.AutoEllipsis = true;
                int result = 0;
                var keep = Ctl<Button>(d, "只移出列表（保留视频文件）", 24, 106, 452, 40);
                keep.BackColor = Color.FromArgb(38, 76, 177); keep.ForeColor = Color.White; keep.FlatStyle = FlatStyle.Flat;
                var del = Ctl<Button>(d, "同时删除本地文件（放进回收站）", 24, 152, 452, 40);
                del.ForeColor = Color.FromArgb(200, 40, 40);
                var cancel = Ctl<Button>(d, "取消", 24, 198, 452, 36);
                keep.Click += (s, e) => { result = 1; d.Close(); };
                del.Click += (s, e) => { result = 2; d.Close(); };
                cancel.Click += (s, e) => { result = 0; d.Close(); };
                d.CancelButton = cancel;
                d.ClientSize = new Size(S(500), S(252));
                FlatStyleAll(d); Localize(d);
                del.ForeColor = Color.FromArgb(200, 40, 40);
                d.ShowDialog(this);
                return result;
            }
        }

        void FitDetail(Job t)
        {
            // 状态文字（已下载 / 进度）在左，视频信息紧跟其后，一直排到 ⋯ 按钮前
            if (t == null || t.Info == null) return;
            int right = t.Row.Width - S(74);
            int left = t.Detail.Left;
            if (string.IsNullOrEmpty(t.Info.Text) || t.State == "running")
            {
                t.Info.Visible = false;
                t.Detail.Width = Math.Max(S(60), right - left);
                return;
            }
            int w = TextRenderer.MeasureText(t.Detail.Text, t.Detail.Font).Width + S(4);
            w = Math.Max(S(40), Math.Min(w, Math.Min(S(380), right - left - S(160))));
            t.Detail.Width = w;
            int x = left + w + S(10);
            t.Info.SetBounds(x, S(41), Math.Max(S(40), right - x), S(23));
            t.Info.Visible = true;
        }

        // 缩略图上的浮层：下载中 = 进度圆环 + ■；暂停 = 圆环 + ▶；排队 = 空圆环；下载完 = ▶（点一下播放）；失败 = !
        void DrawOverlay(Job t, Graphics g, Rectangle r)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (t.Thumb.Image == null && Util.IsBt(t.Address))
                using (var f = new Font("Segoe UI", S(9), FontStyle.Bold, GraphicsUnit.Pixel))
                using (var br = new SolidBrush(Color.FromArgb(200, 255, 255, 255)))
                    g.DrawString("BT", f, br, S(4), S(2));
            int d = Math.Min(S(40), Math.Min(r.Width, r.Height) - S(14));
            var c = new RectangleF(r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
            float pw = Math.Max(2f, S(3));
            var ring = RectangleF.Inflate(c, -pw / 2, -pw / 2);
            using (var bg = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillEllipse(bg, c);
            using (var white = new SolidBrush(Color.White))
            {
                float cx = c.X + d / 2f, cy = c.Y + d / 2f;
                Action triangle = () =>
                {
                    float a = d * 0.36f;
                    g.FillPolygon(white, new[] { new PointF(cx - a * 0.38f, cy - a / 2), new PointF(cx - a * 0.38f, cy + a / 2), new PointF(cx + a * 0.55f, cy) });
                };
                switch (t.State)
                {
                    case "completed":
                        using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), pw)) g.DrawEllipse(pen, ring);
                        triangle();
                        break;
                    case "failed":
                        using (var pen = new Pen(Color.FromArgb(230, 90, 80), pw)) g.DrawEllipse(pen, ring);
                        using (var f = new Font("Segoe UI", d * 0.32f, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString("!", f, white, c, sf);
                        break;
                    default:
                        using (var track = new Pen(Color.FromArgb(110, 255, 255, 255), pw)) g.DrawEllipse(track, ring);
                        int pct = t.Progress.Value;
                        if (pct > 0)
                            using (var pen = new Pen(Color.FromArgb(120, 210, 90), pw) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                                g.DrawArc(pen, ring, -90, Math.Max(4, pct * 3.6f));
                        if (t.State == "paused") triangle();
                        else if (t.State == "running") { float q = d * 0.26f; g.FillRectangle(white, cx - q / 2, cy - q / 2, q, q); }
                        else { float q = d * 0.09f; for (int k = -1; k <= 1; k++) g.FillEllipse(white, cx + k * q * 2.2f - q / 2, cy - q / 2, q, q); }
                        break;
                }
            }
        }

        void ThumbClick(Job t)
        {
            switch (t.State)
            {
                case "running": case "queued": PauseTask(t); PumpQueue(); break;
                case "paused": ResumeTask(t); PumpQueue(); break;
                case "completed":
                    if (!string.IsNullOrEmpty(t.Output) && File.Exists(t.Output)) Process.Start(t.Output);
                    else status.Text = "文件已经不在了（可能被移动或删除）";
                    break;
                case "failed": ShowTaskLog(t); break;
            }
            t.Thumb.Invalidate();
        }

        void SetThumb(Job t, string path)
        {
            if (!File.Exists(path)) return;
            string stamp = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
            if (t.ThumbStamp == stamp) return;
            try
            {
                Bitmap copy;
                using (var img = Image.FromFile(path)) copy = new Bitmap(img);
                var old = t.Thumb.Image;
                t.Thumb.Image = copy;
                if (old != null) old.Dispose();
                t.ThumbStamp = stamp;
            }
            catch { }
        }

        // ---------- 下载 ----------
        IEnumerable<string> LoginArgs(DlSettings s, string tempDir)
        {
            if (s.Login == 1)
            {
                if (!TestCookieFile(s.Cookie)) throw new Exception("Cookies 文件不可用，请重新选择后重试");
                string copied = Path.Combine(tempDir, "cookies.txt");
                File.Copy(s.Cookie, copied, true);
                return new[] { "--cookies", copied };
            }
            if (s.Login == 4)
            {
                // 还没登录（比如换了新文件夹）：先不带账号下载，大部分视频不用登录；真要登录时会提示「YouTube 要求登录」
                if (!FirefoxLoggedIn()) return new string[0];
                return new[] { "--cookies-from-browser", "firefox:" + firefoxProfile };
            }
            if (s.Login == 5)
            {
                ExportBrowserCookies(true);
                if (!BrowserLoggedIn()) return new string[0];
                string copied = Path.Combine(tempDir, "cookies.txt");
                File.Copy(BrowserCookies, copied, true);
                return new[] { "--cookies", copied };
            }
            if (s.Login >= 2)
            {
                string src = new[] { "chrome", "edge", "firefox" }[s.Login - 2];
                if (!string.IsNullOrEmpty(s.Profile)) src += ":" + s.Profile;
                return new[] { "--cookies-from-browser", src };
            }
            return new string[0];
        }

        // FFmpeg、Deno（YouTube 需要的 JS 运行环境）和代理设置都在 组件\ 里
        IEnumerable<string> ToolArgs()
        {
            var a = new List<string>();
            // FFmpeg 给的是文件路径：yt-dlp 会按同样的命名找到旁边的 SVEMSUN-ffprobe.exe
            if (File.Exists(Ffmpeg)) { a.Add("--ffmpeg-location"); a.Add(Ffmpeg); }
            if (File.Exists(JsRuntime)) { a.Add("--js-runtimes"); a.Add("deno:" + JsRuntime); }
            if (File.Exists(ConfFile) && !string.Equals(Path.GetFileName(ConfFile), "yt-dlp.conf", StringComparison.OrdinalIgnoreCase)) { a.Add("--config-locations"); a.Add(ConfFile); }
            return a;
        }

        string tempRoot;
        string NewTemp(string kind)
        {
            // 下载中的半成品放在 Data\Temp，清空列表 / 取消时只删这里的
            return Directory.CreateDirectory(Path.Combine(tempRoot ?? Path.GetTempPath(), kind + Guid.NewGuid().ToString("N"))).FullName;
        }

        void CleanTemp(Job t)
        {
            if (string.IsNullOrEmpty(t.Temp)) return;
            try { Directory.Delete(t.Temp, true); } catch { }
            t.Temp = null;
        }

        // 磁力 / 种子下载：用 aria2（SVEMSUN-bt.exe）。先下到 Data\Temp，完成后整体移到保存目录；暂停后继续会断点续传。
        void StartBt(Job t)
        {
            var s = t.Settings;
            try
            {
                if (!File.Exists(Aria2)) throw new Exception("缺少 BT 下载组件 SVEMSUN-bt.exe，请重新解压完整的压缩包");
                if (string.IsNullOrEmpty(t.Temp) || !Directory.Exists(t.Temp)) t.Temp = NewTemp("bt-");
                Directory.CreateDirectory(s.Folder);
                t.Cap = TaskCap();
                var a = new List<string> { "--dir=" + t.Temp, "--continue=true", "--summary-interval=1", "--show-console-readout=false", "--enable-color=false",
                    "--console-log-level=notice", "--file-allocation=none", "--seed-time=0", "--follow-torrent=mem",
                    "--bt-save-metadata=true", "--bt-load-saved-metadata=true", "--bt-max-peers=60",
                    // 上传限速：BT 默认会边下边传，上传占满会让整条宽带卡顿，这里限制在 100 KB/s
                    "--max-upload-limit=100K", "--max-overall-upload-limit=100K",
                    "--dht-file-path=" + Path.Combine(Path.GetDirectoryName(settingsFile), "dht.dat"),
                    "--enable-dht6=false", "--check-certificate=true", "--auto-file-renaming=false", "--allow-overwrite=true" };
                if (t.Cap > 0) a.Add("--max-download-limit=" + ((long)t.Cap).ToString(CultureInfo.InvariantCulture));
                a.Add(t.Address);
                t.Proc = Runner.Start(Aria2, a, root);
                t.State = "running";
                t.StartedAt = DateTime.UtcNow;
                t.Speed = 0;
                t.Detail.Text = t.Address.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ? "正在获取种子信息（磁力链接需要先找到节点，可能要几十秒）…" : "正在读取种子…";
            }
            catch (Exception ex)
            {
                t.State = "failed";
                t.Log = ex.Message;
                t.Detail.Text = ex.Message;
                t.Detail.ForeColor = Color.FromArgb(200, 40, 40);
            }
        }

        // 下载完把临时目录里的文件 / 文件夹移到保存目录（同名时自动加 (1)）
        static string MoveBtResult(string temp, string folder, out long bytes, out int files)
        {
            string first = null; bytes = 0; files = 0;
            foreach (var path in Directory.GetFileSystemEntries(temp))
            {
                string name = Path.GetFileName(path);
                if (name.EndsWith(".aria2", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(name, "^[0-9a-f]{40}\\.torrent$", RegexOptions.IgnoreCase)) continue;
                string dest = Path.Combine(folder, name);
                for (int i = 1; File.Exists(dest) || Directory.Exists(dest); i++)
                    dest = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
                if (Directory.Exists(path))
                {
                    foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) { bytes += new FileInfo(f).Length; files++; }
                    try { Directory.Move(path, dest); }
                    catch { Util.CopyDir(path, dest); }   // 跨盘时改成复制
                }
                else
                {
                    bytes += new FileInfo(path).Length; files++;
                    File.Move(path, dest);
                }
                if (first == null) first = dest;
            }
            return first;
        }

        void RefreshBt(Job t)
        {
            var p = t.Proc;
            if (!string.IsNullOrEmpty(p.AriaFile))
            {
                string name = p.AriaFile;
                if (!string.IsNullOrEmpty(t.Temp) && name.StartsWith(t.Temp, StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(t.Temp.Length).TrimStart('\\', '/').Split('\\', '/')[0];
                else name = Path.GetFileName(name);
                if (name.Length > 0 && !Regex.IsMatch(name, "^[0-9a-f]{40}$", RegexOptions.IgnoreCase)) t.Title.Text = t.Prefix + "🧲 " + name;
            }
            double pct, done, total, speed, eta; int peers;
            if (Util.ParseAria(p.Progress, out pct, out done, out total, out speed, out eta, out peers))
            {
                t.Speed = speed;
                if (total > 0)
                {
                    t.Progress.Value = Math.Min(100, Math.Max(0, (int)pct));
                    t.Detail.Text = Util.ProgressLine(pct, done, total, 0, speed, eta) + " · 节点 " + peers;
                }
                else t.Detail.Text = "正在获取种子信息… · 已连接节点 " + peers;
            }
            if (!p.Exited) return;
            int code = p.Finish();
            t.Log = p.Log;
            p.Dispose();
            t.Proc = null;
            if (code == 0)
            {
                try
                {
                    long bytes; int files;
                    t.Output = MoveBtResult(t.Temp, t.Settings.Folder, out bytes, out files);
                    t.State = "completed";
                    t.Progress.Value = 100;
                    t.Detail.Text = "已下载";
                    t.Meta = new InfoData { FileBytes = bytes };
                    t.Info.Text = Util.FormatSize(bytes) + " · BT" + (files > 1 ? " · " + files + " 个文件" : "");
                    t.Info.ForeColor = Color.FromArgb(128, 128, 128);
                    FitDetail(t);
                }
                catch (Exception ex)
                {
                    t.State = "failed";
                    t.Detail.Text = "下载完了但移动文件失败：" + ex.Message + " · 文件还在 " + t.Temp;
                    t.Detail.ForeColor = Color.FromArgb(200, 40, 40);
                    return;   // 不清理临时目录，文件还在里面
                }
            }
            else
            {
                t.State = "failed";
                t.Detail.ForeColor = Color.FromArgb(200, 40, 40);
                t.Detail.Text = Regex.IsMatch(t.Log, "(?i)no space|disk full") ? "磁盘空间不够 · 右键查看日志" : "BT 下载失败（可能没有可用节点）· 右键查看日志，可右键重试";
                return;   // 保留临时目录，重试时接着下
            }
            CleanTemp(t);
        }

        void StartTask(Job t)
        {
            if (Util.IsBt(t.Address)) { StartBt(t); return; }
            var s = t.Settings;
            try
            {
                // 暂停后继续时沿用原来的临时目录，yt-dlp 会接着 .part 文件继续下载
                if (string.IsNullOrEmpty(t.Temp) || !Directory.Exists(t.Temp)) t.Temp = NewTemp("yt-dlp-queue-");
                Directory.CreateDirectory(s.Folder);
                var a = new List<string> { "--encoding", "utf-8", "--newline", "--progress", "--no-playlist", "--windows-filenames", "--no-overwrites" };
                a.AddRange(StableArgs);
                a.AddRange(ToolArgs());
                a.AddRange(new[] { "-P", s.Folder, "-P", "temp:" + t.Temp, "-f", Util.FormatString(s), "--merge-output-format", "mp4", "--remux-video", "mp4",
                    "--write-thumbnail", "--convert-thumbnails", "jpg", "-o", "thumbnail:" + Path.Combine(t.Temp, "thumb.%(ext)s"),
                    "--print", "before_dl:QUEUE_TITLE=%(title)s", "--print", "after_move:QUEUE_FILE=%(filepath)s",
                    "--print", "after_move:QUEUE_META=%(duration)s|%(width)s|%(height)s|%(fps)s|%(channel,uploader)s",
                    "--progress-template", "download:QUEUE_PROGRESS=%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s|%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s|%(progress.eta)s|%(progress.speed)s" });
                t.LocalCut = s.Section != null && ShouldLocalCut(t);
                t.Cutting = false;
                if (t.LocalCut)
                {
                    // 整个视频先下到临时目录（yt-dlp 自己分块下载，速度快、限速有效），下完再在本机切
                    for (int k = 0; k < a.Count - 1; k++) if (a[k] == "-P" && !a[k + 1].StartsWith("temp:")) a[k + 1] = Path.Combine(t.Temp, "full");
                }
                else if (s.Section != null)
                {
                    a.AddRange(new[] { "--download-sections", s.Section.Spec });
                    if (s.CutMode != 2)
                    {
                        // 精确切割要重新编码这一段：优先用显卡硬件编码，其次 CPU 多核快速预设（默认的 medium 预设很慢）
                        a.Add("--force-keyframes-at-cuts");
                        string enc = s.CutMode == 0 && !t.GpuRetried ? hwEncoder : null;
                        t.UsedGpu = enc != null;
                        a.AddRange(new[] { "--downloader-args", "ffmpeg_o:-progress pipe:2 -nostats " + EncoderArgs(enc) });
                    }
                }
                // 超过大小上限不再跳过：先尽量挑不超过上限的画质，实在没有就照常下，下完自动分段
                string name = "%(title).150B [%(id)s]";
                if (s.Section != null) name += " [" + s.Section.FileTag + "]";
                if (s.Numbered && t.Number > 0) name = t.Number.ToString("D2") + "_" + name;
                if (s.Section != null || (s.Numbered && t.Number > 0)) a.AddRange(new[] { "-o", name + ".%(ext)s" });
                a.AddRange(LoginArgs(s, t.Temp));
                t.Cap = TaskCap(1);
                if (t.Cap > 0) a.AddRange(new[] { "--limit-rate", ((long)t.Cap).ToString(CultureInfo.InvariantCulture) });
                // 片段下载走 ffmpeg，--limit-rate 管不到它：用 -readrate 把读取速度压到限速以内，避免几个片段一起把网络占满导致断网
                if (s.Section != null && !t.LocalCut && t.Cap > 0)
                {
                    double bytesPerSec = t.Meta != null && t.Meta.Size > 0 && t.Meta.Dur > 0 ? t.Meta.Size / t.Meta.Dur
                        : s.Quality == "480p" ? 160 * 1024.0 : s.Quality == "720p" ? 350 * 1024.0 : 900 * 1024.0;
                    double rate = Math.Max(1.5, Math.Min(40, t.Cap / bytesPerSec));
                    a.AddRange(new[] { "--downloader-args", "ffmpeg_i:-readrate " + rate.ToString("0.0", CultureInfo.InvariantCulture) });
                }
                a.Add("--");
                a.Add(t.Address);
                t.Proc = Runner.Start(YtDlp, a, root);
                t.State = "running";
                t.StartedAt = DateTime.UtcNow;
                t.Speed = 0;
                t.Detail.Text = t.LocalCut ? (s.CutMode == 0 && hwEncoder != null ? "正在全速下载整段，下完用显卡切出片段…" : "正在全速下载整段，下完在本机切出片段…") : s.Section != null ? "正在下载片段 " + s.Section.Display + (s.CutMode == 2 ? "（快速切割）…" : s.CutMode == 0 && hwEncoder != null ? "（精确切割 · 显卡加速）…" : "（精确切割 · CPU）…") : "正在读取视频信息…";
            }
            catch (Exception ex)
            {
                t.State = "failed";
                t.Log = ex.Message;
                t.Detail.Text = ex.Message;
                t.Detail.ForeColor = Color.FromArgb(200, 40, 40);
                CleanTemp(t);
            }
        }

        DateTime lastTaskStart = DateTime.MinValue;

        void PaintRow(Job t)
        {
            Color bg = t.Hover ? (t.State == "running" ? Color.FromArgb(255, 240, 200) : Color.FromArgb(234, 241, 252))
                               : (t.State == "running" ? Color.FromArgb(255, 248, 225) : Color.White);
            if (t.Row.BackColor != bg) t.Row.BackColor = bg;
        }

        // ---------- 超过大小上限：自动无损分段 ----------
        // 用 ffmpeg 直接复制（不重新编码），每段不超过上限，文件名加 [P1] [P2]…；分好后原文件放进回收站
        void StartSplit(Job t)
        {
            string input = t.Output;
            int limitMB = t.Settings.SizeMB;
            t.Detail.Text = "超过上限 " + limitMB + " MB，正在分段…";
            t.Detail.ForeColor = Color.FromArgb(160, 110, 0);
            string ff = Ffmpeg, fp = Ffprobe;
            System.Threading.Tasks.Task.Run(() => SplitBySize(ff, fp, input, (long)(limitMB * 1048576.0 * 0.95))).ContinueWith(task =>
            {
                var parts = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? task.Result : null;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (parts != null && parts.Count > 1)
                        {
                            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(input, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); } catch { }
                            t.Output = parts[0];
                            t.Detail.Text = I18n.F("已下载 · 超过上限，已分成 {0} 段（每段不超过 {1} MB）", parts.Count, limitMB);
                            t.Detail.ForeColor = Color.FromArgb(77, 92, 118);
                            WriteInboxLog("超过大小上限，已分成 " + parts.Count + " 段：" + string.Join("  ", parts.Select(Path.GetFileName)));
                        }
                        else
                        {
                            t.Detail.Text = "已下载 · 超过上限 " + limitMB + " MB（分段失败）";
                            t.Detail.ForeColor = Color.FromArgb(200, 120, 0);
                        }
                        SaveList();
                    }));
                }
                catch { }
            });
        }

        // 右键「手动分段…」：按每段大小或每段时长，无损切开
        void ManualSplit(Job t)
        {
            using (var d = new Form())
            {
                d.Text = I18n.L(AppName + " - 手动分段");
                d.StartPosition = FormStartPosition.CenterParent;
                d.FormBorderStyle = FormBorderStyle.FixedDialog;
                d.MaximizeBox = false; d.MinimizeBox = false; d.ShowInTaskbar = false;
                d.ClientSize = new Size(S(460), S(290));
                d.Font = Font; d.BackColor = Color.White;
                var file = Ctl<Label>(d, Path.GetFileName(t.Output), 24, 16, 412, 24);
                file.Tag = "noloc"; file.AutoEllipsis = true; file.ForeColor = Color.FromArgb(77, 92, 118);
                long bytes = new FileInfo(t.Output).Length;
                var info = Ctl<LLabel>(d, "", 24, 42, 412, 24);
                info.Text = "文件大小：" + Util.FormatSize(bytes);
                var bySize = Ctl<RadioButton>(d, "按大小：每段不超过", 24, 80, 200, 30);
                var sizeNum = Ctl<NumericUpDown>(d, "", 230, 80, 90, 30);
                sizeNum.Minimum = 10; sizeNum.Maximum = 4000; sizeNum.Increment = 50;
                sizeNum.Value = t.Settings.SizeMB > 0 ? t.Settings.SizeMB : 400;
                Ctl<Label>(d, "MB", 326, 84, 60, 26);
                var byTime = Ctl<RadioButton>(d, "按时长：每段", 24, 120, 200, 30);
                var timeNum = Ctl<NumericUpDown>(d, "", 230, 120, 90, 30);
                timeNum.Minimum = 1; timeNum.Maximum = 600; timeNum.Value = 5;
                Ctl<Label>(d, "分钟", 326, 124, 80, 26);
                bySize.Checked = true;
                var recycle = Ctl<CheckBox>(d, "分好后把原文件放进回收站", 24, 164, 412, 30);
                recycle.Checked = true;
                var note = Ctl<LLabel>(d, "", 24, 196, 412, 24);
                note.Text = "不重新编码，画质不变；文件名后面加 [P1] [P2]…";
                note.ForeColor = Color.FromArgb(128, 128, 128);
                bool go = false;
                var ok = Ctl<Button>(d, "开始分段", 220, 236, 120, 36);
                ok.BackColor = Color.FromArgb(38, 76, 177); ok.ForeColor = Color.White; ok.FlatStyle = FlatStyle.Flat;
                var cancel = Ctl<Button>(d, "取消", 346, 236, 90, 36);
                ok.Click += (s, e) => { go = true; d.Close(); };
                cancel.Click += (s, e) => d.Close();
                d.AcceptButton = ok; d.CancelButton = cancel;
                FlatStyleAll(d); Localize(d);
                ok.BackColor = Color.FromArgb(38, 76, 177); ok.ForeColor = Color.White;
                d.ShowDialog(this);
                if (!go) return;
                long limit = bySize.Checked ? (long)((double)sizeNum.Value * 1048576.0 * 0.97) : 0;
                double seg = bySize.Checked ? 0 : (double)timeNum.Value * 60;
                bool del = recycle.Checked;
                string input = t.Output, ff = Ffmpeg, fp = Ffprobe, oldDetail = t.Detail.Text;
                t.Detail.Text = "正在分段…";
                t.Detail.ForeColor = Color.FromArgb(160, 110, 0);
                System.Threading.Tasks.Task.Run(() => SplitFile(ff, fp, input, limit, seg)).ContinueWith(task =>
                {
                    var parts = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion ? task.Result : null;
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            t.Detail.ForeColor = Color.FromArgb(77, 92, 118);
                            if (parts != null && parts.Count > 1)
                            {
                                if (del) { try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(input, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); } catch { } t.Output = parts[0]; }
                                t.Detail.Text = I18n.F("已下载 · 已手动分成 {0} 段", parts.Count);
                                WriteInboxLog("手动分段 " + parts.Count + " 段：" + string.Join("  ", parts.Select(Path.GetFileName)));
                            }
                            else if (parts != null && parts.Count == 1)
                            {
                                try { File.Delete(parts[0]); } catch { }
                                t.Detail.Text = oldDetail;
                                status.Text = "文件没有超过设定的大小 / 时长，不用分段";
                            }
                            else { t.Detail.Text = oldDetail; status.Text = "分段失败"; }
                            SaveList();
                        }));
                    }
                    catch { }
                });
            }
        }

        string Ffprobe { get { return Pick("SVEMSUN-ffprobe.exe", "ffprobe.exe"); } }

        static double ProbeDuration(string ffprobe, string file)
        {
            try
            {
                var psi = new ProcessStartInfo(ffprobe, "-v error -show_entries format=duration -of default=nw=1:nk=1 " + Util.Quote(file)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(30000);
                    return Util.Num(o.Trim());
                }
            }
            catch { return 0; }
        }

        static List<string> SplitBySize(string ffmpeg, string ffprobe, string input, long limitBytes) { return SplitFile(ffmpeg, ffprobe, input, limitBytes, 0); }

        // 无损分段：limitBytes > 0 按大小（每段不超过），segSeconds > 0 按时长
        static List<string> SplitFile(string ffmpeg, string ffprobe, string input, long limitBytes, double segSeconds)
        {
            var parts = new List<string>();
            double total = ProbeDuration(ffprobe, input);
            if (total <= 0) return null;
            string dir = Path.GetDirectoryName(input), name = Path.GetFileNameWithoutExtension(input), ext = Path.GetExtension(input);
            double start = 0;
            for (int k = 1; k <= 99 && start < total - 1; k++)
            {
                string outFile = Path.Combine(dir, name + " [P" + k + "]" + ext);
                string args = "-hide_banner -nostdin -loglevel error -y -ss " + start.ToString("0.###", CultureInfo.InvariantCulture) + " -i " + Util.Quote(input)
                    + " -map 0:v:0? -map 0:a:0? -c copy " + (limitBytes > 0 ? "-fs " + limitBytes : "-t " + segSeconds.ToString("0.###", CultureInfo.InvariantCulture)) + " -avoid_negative_ts make_zero -movflags +faststart " + Util.Quote(outFile);
                var psi = new ProcessStartInfo(ffmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                using (var p = Process.Start(psi)) { p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) return null; }
                double d = ProbeDuration(ffprobe, outFile);
                if (d < 1) { try { File.Delete(outFile); } catch { } break; }
                parts.Add(outFile);
                start += d;
            }
            return parts;
        }

        // ---------- 网络看门狗（参考 4K 的 NetworkReachability）----------
        // 下载时每 5 秒通过代理试连一次 YouTube。连续 2 次连不上 = 断网：立刻暂停所有下载让网络恢复，
        // 恢复后自动继续，并把同时下载的数量减半；之后网络一直正常，每 2 分钟再加回 1 条。
        bool netDown, netProbing;
        string netHost = "www.youtube.com";
        int netFails, netOks, netLimit = 99;
        DateTime netLastRaise = DateTime.UtcNow;
        int RunLimit { get { return Math.Max(1, Math.Min(activeLimit, netLimit)); } }

        void NetWatch()
        {
            bool busy = tasks.Any(t => t.State == "running" && !Util.IsBt(t.Address));
            if (!busy && !netDown) { netFails = 0; return; }
            if (tick % 6 != 0 || netProbing) return;
            netProbing = true;
            var proxy = ConfProxy();
            var first = tasks.FirstOrDefault(t => t.State == "running" && !Util.IsBt(t.Address));
            if (first != null) { try { netHost = new Uri(first.Address).Host; } catch { } }
            string host = netHost;
            System.Threading.Tasks.Task.Run(() => ProbeSite(proxy, host)).ContinueWith(task =>
            {
                bool ok = task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && task.Result;
                try { BeginInvoke((Action)(() => { netProbing = false; OnProbe(ok); })); } catch { netProbing = false; }
            });
        }

        void OnProbe(bool ok)
        {
            int running = tasks.Count(t => t.State == "running");
            if (!ok)
            {
                netOks = 0;
                netFails++;
                if (netFails >= 2 && !netDown)
                {
                    netDown = true;
                    netLimit = Math.Max(1, Math.Min(RunLimit, Math.Max(1, running)) / 2);
                    foreach (var t in tasks.Where(x => x.State == "running" && !x.Cutting && !Util.IsBt(x.Address)).ToList())
                    {
                        StopProcess(t);          // 断点续传：临时文件留着，恢复后接着下
                        t.State = "queued";
                        t.Detail.Text = "网络中断，等网络恢复后自动继续…";
                        t.Detail.ForeColor = Color.FromArgb(160, 110, 0);
                    }
                    WriteInboxLog("网络中断：已自动暂停下载，恢复后同时下载数降为 " + netLimit);
                    status.Text = QueueSummary();
                }
                return;
            }
            netFails = 0;
            if (netDown)
            {
                if (++netOks < 2) return;
                netDown = false;
                netOks = 0;
                netLastRaise = DateTime.UtcNow;
                foreach (var t in tasks.Where(x => x.State == "queued")) { t.Detail.ForeColor = Color.FromArgb(77, 92, 118); if (t.Detail.Text.StartsWith("网络中断")) t.Detail.Text = "等待下载"; }
                WriteInboxLog("网络已恢复，继续下载（同时 " + RunLimit + " 条）");
                PumpQueue();
                return;
            }
            if (netLimit < activeLimit && running >= RunLimit && (DateTime.UtcNow - netLastRaise).TotalSeconds > 120)
            {
                netLimit++;
                netLastRaise = DateTime.UtcNow;
                if (netLimit >= activeLimit) netLimit = 99;
            }
        }

        // 通过代理（或直连）建立到正在下载的网站（比如 www.youtube.com）443 端口的连接，6 秒内成功算网络正常
        static bool ProbeSite(string[] proxy, string host)
        {
            try
            {
                using (var c = new System.Net.Sockets.TcpClient())
                {
                    string h = proxy != null ? proxy[0] : host;
                    int port = proxy != null ? int.Parse(proxy[1]) : 443;
                    var ar = c.BeginConnect(h, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(6000)) return false;
                    c.EndConnect(ar);
                    if (proxy == null) return true;
                    var st = c.GetStream();
                    st.ReadTimeout = 6000; st.WriteTimeout = 6000;
                    var buf = new byte[512];
                    if (proxy[2] == "socks5")
                    {
                        st.Write(new byte[] { 5, 1, 0 }, 0, 3);
                        if (st.Read(buf, 0, 2) < 2 || buf[1] != 0) return false;
                        var hb = Encoding.ASCII.GetBytes(host);
                        var req = new List<byte> { 5, 1, 0, 3, (byte)hb.Length };
                        req.AddRange(hb); req.Add(443 >> 8); req.Add(443 & 255);
                        st.Write(req.ToArray(), 0, req.Count);
                        return st.Read(buf, 0, 10) >= 2 && buf[1] == 0;
                    }
                    var q = Encoding.ASCII.GetBytes("CONNECT " + host + ":443 HTTP/1.1\r\nHost: " + host + ":443\r\n\r\n");
                    st.Write(q, 0, q.Length);
                    int n = st.Read(buf, 0, buf.Length);
                    return n > 12 && Encoding.ASCII.GetString(buf, 0, n).Substring(9, 3) == "200";
                }
            }
            catch { return false; }
        }

        static double CutLength(Job t)
        {
            var sec = t.Settings.Section;
            double end = sec.End;
            if (t.Meta != null && t.Meta.Dur > 0 && (double.IsInfinity(end) || end <= 0 || end > t.Meta.Dur)) end = t.Meta.Dur;
            return Math.Max(0.1, end - sec.Start);
        }

        // 片段用 ffmpeg 边下边切时，YouTube 对这种长连接限速，基本只能按播放速度下（5 分钟的片段要下 5 分钟），显卡再快也等网络。
        // 估算一下：整段视频用 yt-dlp 分块全速下完 + 本机显卡切割更快，就走本地切割。
        bool ShouldLocalCut(Job t)
        {
            var m = t.Meta;
            if (m == null || m.Size <= 0 || m.Dur <= 0 || Util.IsBt(t.Address)) return false;
            if (m.Size > 3.0 * 1024 * 1024 * 1024) return false;
            double rate = TaskCap(1);
            if (rate <= 0) rate = bwCapacity > 0 ? bwCapacity * 0.6 : 3 * 1048576.0;
            double fullSeconds = m.Size / rate + 5;
            double streamSeconds = CutLength(t) * 1.5;    // 边下边切实测比播放速度还慢（5 分钟片段要 7~10 分钟）
            return fullSeconds < streamSeconds;
        }

        void StartLocalCut(Job t)
        {
            var s = t.Settings;
            t.DownloadLog = t.DownloadLog ?? t.Log;
            Directory.CreateDirectory(s.Folder);
            t.CutTarget = Path.Combine(s.Folder, Path.GetFileNameWithoutExtension(t.FullFile) + ".mp4");
            if (File.Exists(t.CutTarget))
                t.CutTarget = Path.Combine(s.Folder, Path.GetFileNameWithoutExtension(t.FullFile) + " (" + DateTime.Now.ToString("HHmmss") + ").mp4");
            string start = s.Section.Start.ToString("0.###", CultureInfo.InvariantCulture);
            string len = CutLength(t).ToString("0.###", CultureInfo.InvariantCulture);
            var a = new List<string> { "-hide_banner", "-nostdin", "-y", "-nostats", "-progress", "pipe:1" };
            string enc = s.CutMode == 0 && !t.GpuRetried ? hwEncoder : null;
            t.CutGpu = enc != null && s.CutMode != 2;
            if (t.CutGpu) a.AddRange(new[] { "-hwaccel", "auto" });     // 解码也尽量交给显卡
            a.AddRange(new[] { "-ss", start, "-i", t.FullFile, "-t", len, "-map", "0:v:0?", "-map", "0:a:0?" });
            if (s.CutMode == 2) a.AddRange(new[] { "-c", "copy", "-avoid_negative_ts", "make_zero" });
            else a.AddRange(EncoderArgs(enc).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            a.AddRange(new[] { "-movflags", "+faststart", t.CutTarget });
            t.Cutting = true;
            t.Progress.Value = 0;
            t.Detail.Text = t.CutGpu ? "显卡切割中…" : "切割中…";
            t.Proc = Runner.Start(Ffmpeg, a, root);
            t.State = "running";
            t.Speed = 0;
        }
        int ConnBudget { get { return Math.Max(activeLimit, 4); } }
        static int ConnWeight(Job t) { return t.Settings.Section != null && !Util.IsBt(t.Address) ? 2 : 1; }

        void PumpQueue()
        {
            if (updater != null) { status.Text = "正在检查下载核心更新…（检查完自动开始下载）    " + QueueSummary(); return; }
            if (netDown) { status.Text = QueueSummary(); return; }
            int running = tasks.Count(t => t.State == "running");
            // 和 4K Video Downloader 一样给网络连接定一个总预算（4K 全局最多 4 个下载连接）：
            // 普通任务一次只占 1 个连接（视频、音频先后下）；片段任务 ffmpeg 同时拉视频 + 音频，算 2 个
            int used = tasks.Where(t => t.State == "running").Sum(t => ConnWeight(t));
            foreach (var t in tasks.ToList())
            {
                if (running >= RunLimit) break;
                if (t.State != "queued") continue;
                // 一次只启动一个任务、隔 3 秒再启动下一个：一下子开很多连接容易把代理 / 路由器冲断
                if ((DateTime.UtcNow - lastTaskStart).TotalSeconds < 3) break;
                if (used + ConnWeight(t) > ConnBudget) continue;
                // 片段任务先等视频信息读到（最多 40 秒），才能判断"整段下完本机切"还是"边下边切"哪个快
                if (t.Settings.Section != null && t.Meta == null && t.InfoState != "failed" && !Util.IsBt(t.Address))
                {
                    if (!t.WaitInfoSince.HasValue) t.WaitInfoSince = DateTime.UtcNow;
                    if ((DateTime.UtcNow - t.WaitInfoSince.Value).TotalSeconds < 40) continue;
                }
                StartTask(t);
                if (t.State == "running") { running++; used += ConnWeight(t); lastTaskStart = DateTime.UtcNow; }
            }
            status.Text = QueueSummary();
        }

        void StopProcess(Job t)
        {
            if (t.Proc == null) return;
            t.Log = t.Proc.Log;
            t.Proc.Kill();
            t.Proc.Dispose();
            t.Proc = null;
            t.Speed = 0;
        }

        void PauseTask(Job t)
        {
            if (t.State == "running") StopProcess(t);
            else if (t.State != "queued") return;
            t.State = "paused";
            t.Detail.Text = "已暂停    " + t.Progress.Value + "%";
            t.Detail.ForeColor = Color.FromArgb(160, 110, 0);
        }

        void ResumeTask(Job t)
        {
            if (t.State != "paused") return;
            t.State = "queued";
            t.Detail.Text = "等待继续下载";
            t.Detail.ForeColor = Color.FromArgb(77, 92, 118);
        }

        void RemoveRow(Job t)
        {
            StopInfo(t);
            tasks.Remove(t);
            list.Controls.Remove(t.Row);
            if (t.Thumb.Image != null) t.Thumb.Image.Dispose();
            t.Row.Dispose();
            UpdateLayoutRows();
        }

        void CancelTask(Job t)
        {
            // 取消单个任务：停止下载、删掉它没下完的临时文件、从列表移除；保存目录里已有的文件不动
            if (t.State == "running") StopProcess(t);
            if (t.State != "completed") CleanTemp(t);
            RemoveRow(t);
            status.Text = "已取消    " + QueueSummary();
        }

        void ClearAllTasks()
        {
            if (tasks.Count == 0) { status.Text = "列表已经是空的"; return; }
            int active = tasks.Count(t => t.State == "running" || t.State == "queued" || t.State == "paused");
            if (active > 0 && MessageBox.Show(this, I18n.L("清空列表会停止 ") + active + I18n.L(" 个正在下载 / 排队 / 暂停的任务，并删掉它们没下完的临时文件。\n已经下载好的视频不会删除。\n\n确定清空？"), I18n.L(AppName + " - 清空列表"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            list.SuspendLayout();
            foreach (var t in tasks.ToList())
            {
                if (t.State == "running") StopProcess(t);
                StopInfo(t);
                if (t.State != "completed") CleanTemp(t);   // 只删系统临时目录里的半成品，保存目录里的成品不动
                list.Controls.Remove(t.Row);
                if (t.Thumb.Image != null) t.Thumb.Image.Dispose();
                t.Row.Dispose();
            }
            tasks.Clear();
            list.ResumeLayout();
            UpdateLayoutRows();
            status.Text = "列表已清空（已下载好的视频都还在）    " + QueueSummary();
            SaveList();
        }

        // ---------- 按带宽限速 ----------
        // 读取网卡（有网关的有线 / 无线网卡，排除虚拟网卡和代理 TUN 网卡）的总接收速度，估算线路速度；
        // 自动模式下载最多用约 70%，并让出正在被其他程序（浏览器、视频）使用的带宽。
        static long NetBytes()
        {
            long sum = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    var type = nic.NetworkInterfaceType;
                    if (type != NetworkInterfaceType.Ethernet && type != NetworkInterfaceType.Wireless80211 && type != NetworkInterfaceType.GigabitEthernet &&
                        type != NetworkInterfaceType.FastEthernetT && type != NetworkInterfaceType.FastEthernetFx && type != NetworkInterfaceType.Ethernet3Megabit) continue;
                    if (Regex.IsMatch(nic.Description + " " + nic.Name, "(?i)virtual|vmware|hyper-v|vethernet|tap|tun|wintun|sing|clash|meta|vpn|loopback|bluetooth|wsl|zerotier|tailscale")) continue;
                    if (nic.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    sum += nic.GetIPStatistics().BytesReceived;
                }
                catch { }
            }
            return sum;
        }

        // 每条任务的限速（字节/秒），0 = 不限速。总速度按"实际在跑的任务数"平分，
        // 不再按 5 条固定平分：片段任务占 2 个连接名额时只跑得了 3 条，固定平分会白白浪费 2/5 的带宽
        double TaskCap() { return TaskCap(0); }
        double TaskCap(int extra)
        {
            double total = TotalCap();
            if (total <= 0) return 0;
            int n = Math.Max(1, Math.Min(RunLimit, tasks.Count(x => x.State == "running" && !Util.IsBt(x.Address)) + extra));
            return Math.Max(150 * 1024.0, total / n);
        }

        double TotalCap()
        {
            double total;
            switch (bandwidth.SelectedIndex)
            {
                case 1: return 0;
                case 2: total = 2 * 1048576.0; break;
                case 3: total = 5 * 1048576.0; break;
                case 4: total = 10 * 1048576.0; break;
                case 5: total = 20 * 1048576.0; break;
                default:
                    double c = bwCapacity > 0 ? bwCapacity : 4 * 1048576.0;   // 还没测到网速时先按 4 MB/s 估
                    total = Math.Max(0.25 * c, Math.Min(0.7 * c, 0.9 * c - 1.2 * bwOther));
                    break;
            }
            return total;
        }

        void UpdateBandwidth()
        {
            var now = DateTime.UtcNow;
            long bytes = NetBytes();
            if (bwLastTime.HasValue && bytes >= bwLastBytes)
            {
                double dt = (now - bwLastTime.Value).TotalSeconds;
                if (dt > 0.2)
                {
                    bwSamples.Add((bytes - bwLastBytes) / dt);
                    while (bwSamples.Count > 5) bwSamples.RemoveAt(0);
                    double avg = bwSamples.Average();
                    double ours = 0, capSum = 0;
                    foreach (var t in tasks.Where(x => x.State == "running")) { ours += t.Speed; if (t.Cap > 0) capSum += t.Cap; }
                    bwOther = Math.Max(0, avg - ours);
                    if (bwSamples.Count >= 5 && avg > bwCapacity) { bwCapacity = avg; bwDirty = true; }
                    // 下载都顶在限速上、别的程序也没怎么用网：说明线路可能更快，逐步把估计调高 20%
                    bwProbeTick++;
                    if (capSum > 0 && ours >= 0.85 * capSum && bwOther < 0.15 * Math.Max(1, bwCapacity) && bwProbeTick >= 20)
                    {
                        bwCapacity = Math.Max(bwCapacity, capSum / 0.7) * 1.2; bwProbeTick = 0; bwDirty = true;
                    }
                }
            }
            bwLastBytes = bytes;
            bwLastTime = now;
        }

        void Rebalance(bool force)
        {
            // 限速只能在启动 yt-dlp 时设定：目标速度变化较大时，暂停再继续（断点续传）来换成新的限速
            double target = TaskCap();
            foreach (var t in tasks.Where(x => x.State == "running").ToList())
            {
                if (t.Settings.Section != null || t.Progress.Value >= 95) continue;
                if (!force && t.StartedAt.HasValue && (DateTime.UtcNow - t.StartedAt.Value).TotalSeconds < 25) continue;
                double old = t.Cap;
                bool changed = target == 0 || old == 0 ? target != old : Math.Abs(target - old) / old > 0.5;
                if (!changed) continue;
                StopProcess(t);
                t.State = "queued";
                StartTask(t);
            }
        }

        // ---------- 加入队列 ----------
        // 序号接着目标文件夹里已有的最大序号往下排（例如已有 08_xxx，新文件从 09_ 开始），避免不同批次撞号
        int NextNumber(string dir)
        {
            string key = dir.TrimEnd('\\').ToLowerInvariant();
            int highest;
            numberByFolder.TryGetValue(key, out highest);
            try
            {
                if (Directory.Exists(dir))
                    foreach (var f in Directory.EnumerateFiles(dir))
                    {
                        var m = Regex.Match(Path.GetFileName(f), @"^(\d{2,4})_");
                        if (m.Success) highest = Math.Max(highest, int.Parse(m.Groups[1].Value));
                    }
            }
            catch { }
            highest++;
            numberByFolder[key] = highest;
            return highest;
        }

        DlSettings CurrentSettings()
        {
            return new DlSettings
            {
                Quality = (string)quality.SelectedItem, Folder = folder.Text.Trim(), Login = login.SelectedIndex, Cookie = cookie.Text, Profile = profile.Text.Trim(),
                Numbered = numbered.Checked, CutMode = Math.Max(0, cutMode.SelectedIndex), SizeMB = new[] { 0, 400, 200, 100 }[Math.Max(0, sizeLimit.SelectedIndex)]
            };
        }

        string TestSettings(DlSettings s)
        {
            if (!Path.IsPathRooted(s.Folder) || s.Folder.Contains("\"")) return "请选择有效的保存目录";
            if (s.Login == 1 && !TestCookieFile(s.Cookie)) return "请先选择有效的 Cookies 文件";
            if ((s.Login == 2 || s.Login == 3) && s.Profile.Length > 0 && !Regex.IsMatch(s.Profile, "^(Default|Profile [0-9]+)$")) return "浏览器配置目录请填 Default 或 Profile 加编号，或者留空";
            return null;
        }

        // 一次可以粘贴多条链接（中间夹着别的文字也行），按出现顺序依次排队，每条分配一个序号
        void AddDownloads(string text, string sectionText = null, Dictionary<string, object> overrides = null, bool silent = false, bool stayInBrowser = false)
        {
            var links = Util.GetLinks(text);
            if (links.Count == 0) { status.Text = "没有找到有效的视频链接，请先复制链接"; return; }
            var settings = CurrentSettings();
            if (overrides != null)
            {
                object v;
                if (overrides.TryGetValue("Folder", out v)) settings.Folder = (string)v;
                if (overrides.TryGetValue("Quality", out v)) settings.Quality = (string)v;
                if (overrides.TryGetValue("SizeMB", out v)) settings.SizeMB = (int)v;
            }
            string label = links.Count == 1 ? links[0] : "共 " + links.Count + " 条链接，将按顺序加入队列";
            if (!silent && !smart.Checked && !ShowDownloadOptions(label, settings)) return;
            string problem = TestSettings(settings);
            if (problem != null) { status.Text = problem; if (silent) throw new Exception(problem); return; }
            bool fromBox = sectionText == null;
            if (fromBox) sectionText = sectionBox.Text;
            List<Section> sections;
            try { sections = Util.ParseSections(sectionText); }
            catch (Exception ex) { status.Text = ex.Message; if (silent) throw; return; }
            if (sections.Count == 0) sections.Add(null);
            int added = 0, skipped = 0;
            foreach (var address in links)
            {
                if (Util.IsBt(address))
                {
                    // 磁力 / 种子：整个下载，不分片段、不需要登录，文件名用种子里的名字
                    if (tasks.Any(t => t.Address == address && (t.State == "queued" || t.State == "running" || t.State == "paused"))) { skipped++; continue; }
                    var bt = settings.Clone();
                    bt.Section = null; bt.Login = 0;
                    NewTask(address, bt, 0);
                    added++;
                    continue;
                }
                foreach (var sec in sections)
                {
                    string tag = sec == null ? null : sec.Spec;
                    // 同一个视频、同一段、同一个保存目录才算重复；不同目录（比如不同的 Claude 窗口各自的任务）可以各下一份
                    if (tasks.Any(t => t.Address == address && (t.State == "queued" || t.State == "running") && (t.Settings.Section == null ? null : t.Settings.Section.Spec) == tag
                        && string.Equals((t.Settings.Folder ?? "").TrimEnd('\\', '/'), (settings.Folder ?? "").TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))) { skipped++; continue; }
                    var own = settings.Clone();
                    own.Section = sec;
                    if (!Util.IsYouTube(address)) own.Login = 0;
                    NewTask(address, own, NextNumber(own.Folder));
                    added++;
                }
            }
            if (fromBox && added > 0 && sections[0] != null) sectionBox.Clear();
            PumpQueue();
            if (!stayInBrowser && !silent && (homePanel.Visible || browserPanel.Visible)) ShowView("list");
            status.Text = (skipped > 0 ? "已加入 " + added + " 条，跳过 " + skipped + " 条重复链接" : "已加入 " + added + " 条") + "    " + QueueSummary();
        }

        void RetryTask(Job job)
        {
            var s = CurrentSettings();
            s.Section = job.Settings.Section;
            string problem = TestSettings(s);
            if (problem != null) { status.Text = problem; return; }
            if (!Util.IsYouTube(job.Address)) s.Login = 0;
            job.Settings = s;
            job.State = "queued";
            job.Output = null;
            job.Log = "";
            job.Progress.Value = 0;
            StopInfo(job);
            job.InfoState = null;
            job.Detail.Text = "等待下载（重试）";
            job.Detail.ForeColor = Color.FromArgb(77, 92, 118);
            PumpQueue();
        }

        void EntryDownload()
        {
            int before = tasks.Count;
            AddDownloads(entry.Text);
            if (tasks.Count > before) entry.Clear();
        }

        void UpdateLimit()
        {
            // 智能下载：同时 5 条（按带宽限速）；否则由"按顺序"决定 1 条还是 3 条
            activeLimit = smart.Checked ? 5 : !sequential.Checked ? 3 : 1;
            sequential.Enabled = !smart.Checked;
        }

        // ---------- 刷新下载进度 ----------
        void RefreshTask(Job t)
        {
            if (Util.IsBt(t.Address)) { RefreshBt(t); return; }
            var p = t.Proc;
            if (p.Title != null) t.Title.Text = t.Prefix + p.Title;
            string prog = p.Progress;
            if (prog != null)
            {
                var f = prog.Split('|');
                var m = Regex.Match(f[0], @"([\d.]+)%");
                if (m.Success && f.Length >= 3)
                {
                    double percent = Util.Num(m.Groups[1].Value);
                    t.Progress.Value = Math.Min(100, Math.Max(0, (int)percent));
                    double speed = f.Length > 6 ? Util.Num(f[6]) : 0;
                    if (speed <= 0) speed = Util.ParseSpeed(f[1]);
                    t.Speed = percent >= 100 ? 0 : speed;
                    t.Detail.Text = percent >= 100 ? "处理视频…" : Util.ProgressLine(percent, f.Length > 3 ? Util.Num(f[3]) : 0, f.Length > 4 ? Util.Num(f[4]) : 0, t.Meta != null ? t.Meta.Size : 0, speed, f.Length > 5 ? Util.Num(f[5]) : -1);
                }
            }
            if (!t.Cutting && !t.LocalCut && p.CutUs != null && t.Settings.Section != null)
            {
                // 边下边切：用 ffmpeg 的进度（已处理到第几秒）算百分比
                double done = Util.Num(p.CutUs) / 1e6, len = Math.Max(0.1, CutLength(t));
                int pct = Math.Max(0, Math.Min(99, (int)(done / len * 100)));
                t.Progress.Value = pct;
                t.Detail.Text = "正在下载片段 " + t.Settings.Section.Display + "    " + pct + "%";
            }
            if (t.Cutting && p.CutUs != null && t.Settings.Section != null)
            {
                double done = Util.Num(p.CutUs) / 1e6, len = Math.Max(0.1, CutLength(t));
                int pct = Math.Max(0, Math.Min(99, (int)(done / len * 100)));
                t.Progress.Value = pct;
                t.Detail.Text = (t.CutGpu ? "显卡切割中 " : "切割中 ") + pct + "%";
            }
            if (t.Temp != null) SetThumb(t, Path.Combine(t.Temp, "thumb.jpg"));
            if (!p.Exited) return;
            int code = p.Finish();
            t.Log = p.Log;
            if (!string.IsNullOrEmpty(p.FilePath)) t.Output = p.FilePath;
            if (t.LocalCut)
            {
                if (!t.Cutting)
                {
                    if (code == 0 && !string.IsNullOrEmpty(t.Output) && File.Exists(t.Output))
                    {
                        t.FullFile = t.Output;
                        t.DlMeta = p.Meta;
                        p.Dispose();
                        t.Proc = null;
                        StartLocalCut(t);
                        return;
                    }
                }
                else
                {
                    t.Log = (t.DownloadLog ?? "") + "\r\n---- 本地切割 ----\r\n" + p.Log;
                    if (code == 0 && File.Exists(t.CutTarget)) t.Output = t.CutTarget;
                    else
                    {
                        try { if (File.Exists(t.CutTarget)) File.Delete(t.CutTarget); } catch { }
                        if (t.CutGpu && !t.GpuRetried)
                        {
                            t.GpuRetried = true;
                            p.Dispose();
                            t.Proc = null;
                            WriteInboxLog("显卡切割失败，改用 CPU 重新切割：" + t.Address);
                            StartLocalCut(t);
                            return;
                        }
                        t.Output = null;
                        code = 1;
                    }
                    if (p.Meta == null && t.DlMeta != null) p.Meta = t.DlMeta;
                }
            }
            if (code == 0 && !string.IsNullOrEmpty(t.Output) && File.Exists(t.Output))
            {
                t.State = "completed";
                t.Progress.Value = 100;
                long bytes = new FileInfo(t.Output).Length;
                t.Detail.Text = "已下载";
                if (t.Settings.SizeMB > 0 && bytes / 1048576.0 > t.Settings.SizeMB && !Util.IsBt(t.Address))
                    StartSplit(t);
                // 用下载结果里的真实分辨率 / 帧率 / 时长，加上硬盘上的真实文件大小
                var info = t.Meta != null ? t.Meta.Clone() : new InfoData();
                if (p.Meta != null)
                {
                    var parts = p.Meta.Split(new[] { '|' }, 5);
                    double n;
                    if (parts.Length > 0 && (n = Util.Num(parts[0])) > 0) info.Dur = n;
                    if (parts.Length > 1 && (n = Util.Num(parts[1])) > 0) info.W = n;
                    if (parts.Length > 2 && (n = Util.Num(parts[2])) > 0) info.H = n;
                    if (parts.Length > 3 && (n = Util.Num(parts[3])) > 0) info.Fps = n;
                    if (parts.Length > 4 && Util.FixedNA(parts[4]).Length > 0) info.Channel = parts[4];
                }
                info.FileBytes = bytes;
                t.Meta = info;
                t.InfoState = "done";
                ShowInfo(t);
            }
            else if (t.UsedGpu && !t.GpuRetried)
            {
                // 显卡编码失败（驱动 / 显卡不支持这种视频）：自动改用 CPU 再切一次
                t.GpuRetried = true;
                t.State = "queued";
                t.Progress.Value = 0;
                t.Detail.Text = "显卡编码失败，改用 CPU 重新切割…";
                WriteInboxLog("显卡编码失败，已改用 CPU 重试：" + t.Address);
            }
            else
            {
                t.State = "failed";
                t.Detail.ForeColor = Color.FromArgb(200, 40, 40);
                string log = t.Log;
                if (Regex.IsMatch(log, "(?i)larger than max-filesize")) t.Detail.Text = "超过大小上限 " + t.Settings.SizeMB + " MB，已跳过 · 调高上限后右键重试";
                else if (Regex.IsMatch(log, "(?i)cookies are no longer valid|sign in to confirm.{0,35}not a bot|login required"))
                    t.Detail.Text = t.Settings.Login == 4 ? "YouTube 要求登录 · 到 ⚙ 设置 → 账号 重新登录后右键重试" : "YouTube 要求验证 · 到 ⚙ 设置 → 账号 选择新 Cookies 后右键重试";
                else t.Detail.Text = "下载失败 · 右键查看日志";
            }
            p.Dispose();
            t.Proc = null;
            CleanTemp(t);
        }

        // ---------- 视频信息（预读 + 缓存）----------
        // 排队中的视频提前用 yt-dlp 只读信息不下载（同时 2 条），读到的时长 / 大小 / 分辨率 / 帧率 / 频道和缩略图
        // 缓存在 程序文件夹\缓存\，同一个链接再次加入时直接显示，不用重新读取。
        void ShowInfo(Job t)
        {
            if (t.Meta == null) return;
            bool warn;
            t.Info.Text = Util.InfoLine(t.Meta, t.Settings, t.State == "completed", out warn);
            t.Info.ForeColor = warn ? Color.FromArgb(200, 120, 0) : Color.FromArgb(128, 128, 128);
            FitDetail(t);
        }

        void InfoNote(Job t, string text)
        {
            if (t.Meta != null) return;
            t.Info.Text = text;
            t.Info.ForeColor = Color.FromArgb(160, 160, 160);
            FitDetail(t);
        }

        void ApplyInfo(Job t, InfoData info)
        {
            t.Meta = info.Clone();
            if (!string.IsNullOrEmpty(info.Title) && t.Title.Text == t.Prefix + t.Address) t.Title.Text = t.Prefix + info.Title;
            if (t.Thumb.Image == null) SetThumb(t, Path.Combine(cacheDir, Util.Key(t.Address) + ".jpg"));
            ShowInfo(t);
        }

        void LoadInfoCache()
        {
            try
            {
                if (!File.Exists(cacheFile)) return;
                var data = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, Dictionary<string, object>>>(File.ReadAllText(cacheFile, Encoding.UTF8));
                long oldest = DateTime.UtcNow.AddDays(-30).Ticks;
                foreach (var kv in data)
                {
                    var v = kv.Value;
                    Func<string, double> d = k => v.ContainsKey(k) && v[k] != null ? Convert.ToDouble(v[k], CultureInfo.InvariantCulture) : 0;
                    Func<string, string> s = k => v.ContainsKey(k) && v[k] != null ? Convert.ToString(v[k], CultureInfo.InvariantCulture) : "";
                    long tt = (long)d("T");
                    if (tt < oldest) continue;
                    infoCache[kv.Key] = new InfoData { Dur = d("Dur"), Size = d("Size"), W = d("W"), H = d("H"), Fps = d("Fps"), Channel = s("Channel"), Title = s("Title"), T = tt };
                }
            }
            catch { }
        }

        void SaveInfoCache()
        {
            if (!infoDirty) return;
            infoDirty = false;
            try
            {
                Directory.CreateDirectory(cacheDir);
                var data = new Dictionary<string, object>();
                foreach (var kv in infoCache.OrderByDescending(x => x.Value.T).Take(3000))
                {
                    var i = kv.Value;
                    data[kv.Key] = new Dictionary<string, object> { { "Dur", i.Dur }, { "Size", i.Size }, { "W", i.W }, { "H", i.H }, { "Fps", i.Fps }, { "Channel", i.Channel }, { "Title", i.Title }, { "T", i.T } };
                }
                File.WriteAllText(cacheFile, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(data), new UTF8Encoding(false));
            }
            catch { }
        }

        void StopInfo(Job t)
        {
            if (t.InfoProc != null) { t.InfoProc.Kill(); t.InfoProc.Dispose(); t.InfoProc = null; }
            if (!string.IsNullOrEmpty(t.InfoTemp)) { try { Directory.Delete(t.InfoTemp, true); } catch { } t.InfoTemp = null; }
            if (t.InfoState == "loading") t.InfoState = null;
        }

        void StartInfo(Job t)
        {
            try
            {
                var s = t.Settings;
                string format = Util.FormatString(s);
                t.InfoKey = Util.Key(t.Address + "|" + format);
                InfoData hit;
                if (infoCache.TryGetValue(t.InfoKey, out hit)) { ApplyInfo(t, hit); t.InfoState = "done"; return; }
                Directory.CreateDirectory(cacheDir);
                t.InfoTemp = NewTemp("yt-dlp-info-");
                string thumbBase = Path.Combine(cacheDir, Util.Key(t.Address));
                // 只读信息不下载视频；--no-simulate 让缩略图照样写进缓存
                var a = new List<string> { "--encoding", "utf-8", "--no-playlist", "--no-warnings", "--no-simulate", "--skip-download" };
                a.AddRange(StableArgs);
                a.AddRange(ToolArgs());
                a.AddRange(new[] { "-f", format, "--print", "QUEUE_INFO=%(duration)s|%(filesize,filesize_approx)s|%(width)s|%(height)s|%(fps)s|%(channel,uploader)s|%(title)s" });
                if (!File.Exists(thumbBase + ".jpg")) a.AddRange(new[] { "--write-thumbnail", "--convert-thumbnails", "jpg", "-o", "thumbnail:" + thumbBase + ".%(ext)s" });
                a.AddRange(LoginArgs(s, t.InfoTemp));
                a.Add("--");
                a.Add(t.Address);
                t.InfoProc = Runner.Start(YtDlp, a, root);
                t.InfoState = "loading";
                t.InfoStarted = DateTime.UtcNow;
                InfoNote(t, "正在读取视频信息…");
            }
            catch
            {
                StopInfo(t);
                t.InfoState = "failed";
                InfoNote(t, "");
            }
        }

        void FinishInfo(Job t)
        {
            var p = t.InfoProc;
            p.Finish();
            if (p.Info != null)
            {
                var parts = p.Info.Split(new[] { '|' }, 7);
                Func<int, string> at = i => parts.Length > i ? parts[i] : "";
                var info = new InfoData { Dur = Util.Num(at(0)), Size = Util.Num(at(1)), W = Util.Num(at(2)), H = Util.Num(at(3)), Fps = Util.Num(at(4)), Channel = Util.FixedNA(at(5)), Title = Util.FixedNA(at(6)), T = DateTime.UtcNow.Ticks };
                infoCache[t.InfoKey] = info;
                infoDirty = true;
                t.InfoState = "done";
                if (t.State != "completed") ApplyInfo(t, info);
                else if (t.Thumb.Image == null) SetThumb(t, Path.Combine(cacheDir, Util.Key(t.Address) + ".jpg"));
            }
            else
            {
                t.InfoState = "failed";
                InfoNote(t, Regex.IsMatch(p.Log, "(?i)requested format is not available") ? "没有不超过 " + t.Settings.SizeMB + " MB 的版本，下载时会跳过" : "信息读取失败（不影响下载）");
            }
            string keep = t.InfoState;
            StopInfo(t);
            t.InfoState = keep;
        }

        void PumpInfo()
        {
            if (updater != null) return;
            int busy = 0;
            foreach (var t in tasks.ToList())
            {
                if (t.InfoState != "loading") continue;
                if (t.InfoProc == null || t.InfoProc.Exited) FinishInfo(t);
                else if (t.InfoStarted.HasValue && (DateTime.UtcNow - t.InfoStarted.Value).TotalSeconds > 90) { StopInfo(t); t.InfoState = "failed"; InfoNote(t, "信息读取超时（不影响下载）"); }
                else busy++;
            }
            foreach (var t in tasks.ToList())
            {
                if (busy >= (tasks.Any(x => x.State == "running") ? 1 : InfoLimit)) break;   // 下载时只留 1 个读取信息，少占连接
                if (t.InfoState != null || t.State == "completed" || t.State == "failed") continue;
                if (Util.IsBt(t.Address)) { t.InfoState = "done"; InfoNote(t, "磁力 / BT 下载"); continue; }
                StartInfo(t);
                if (t.InfoState == "loading") busy++;
            }
        }

        // ---------- 任务收件箱 ----------
        // 把 .txt 任务文件放进 程序文件夹\任务\，程序开着时会自动读取并加入队列，处理完移到 任务\已处理\。
        // 每行一条链接，链接后面可以跟时间段（例如 5:00-8:00, 12:00-12:30）。# 开头的行是注释。
        // 可选设置行：保存到=D:\某目录   画质=1080p/720p/480p/最佳   大小上限=0/100/200/400
        // 下载状态实时写在 任务\状态.txt。这里只接受视频链接和时间段，不会执行其他命令。
        void WriteInboxLog(string message)
        {
            try { File.AppendAllText(inboxLog, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8); } catch { }
        }

        void WriteStatus()
        {
            try
            {
                var lines = new List<string> { "# " + AppName + " · by " + Signature + "    更新时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "    " + QueueSummary(), "# 序号 | 状态 | 片段 | 链接 | 标题 | 文件 | 说明" };
                foreach (var t in tasks)
                {
                    string sec = t.Settings.Section != null ? t.Settings.Section.Display : "整段";
                    lines.Add(string.Join(" | ", t.Number.ToString("D2"), t.State, sec, t.Address, t.Title.Text, t.Output ?? "", t.Detail.Text + (t.Info.Text.Length > 0 ? "    " + t.Info.Text : "")));
                }
                File.WriteAllLines(inboxStatus, lines, new UTF8Encoding(false));
            }
            catch { }
        }

        void CheckInbox()
        {
            if (!Directory.Exists(inbox)) return;
            foreach (var file in Directory.GetFiles(inbox, "*.txt").Where(f => { var n = Path.GetFileName(f); return n != "状态.txt" && n != "日志.txt"; }).OrderBy(f => f, StringComparer.Ordinal))
            {
                string[] content;
                try { content = File.ReadAllLines(file, Encoding.UTF8); } catch { continue; }   // 文件可能还在写入，下次再读
                var overrides = new Dictionary<string, object>();
                int count = 0;
                foreach (var raw in content)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    try
                    {
                        var m = Regex.Match(line, "^(保存到|画质|大小上限)\\s*[=＝:：]\\s*(.+)$");
                        if (m.Success)
                        {
                            string v = m.Groups[2].Value.Trim();
                            switch (m.Groups[1].Value)
                            {
                                case "保存到": overrides["Folder"] = v; break;
                                case "画质":
                                    if (!new[] { "1080p", "720p", "480p", "最佳" }.Contains(v)) throw new Exception("画质只能是 1080p/720p/480p/最佳：" + v);
                                    overrides["Quality"] = v; break;
                                case "大小上限":
                                    int mb; int.TryParse(Regex.Replace(v, "[^0-9]", ""), out mb);
                                    if (!new[] { 0, 100, 200, 400 }.Contains(mb)) throw new Exception("大小上限只能是 0/100/200/400：" + v);
                                    overrides["SizeMB"] = mb; break;
                            }
                            continue;
                        }
                        string rest = Regex.Replace(line, @"(?i)(https?://|magnet:\?)\S+", "").Trim();
                        int before = tasks.Count;
                        AddDownloads(line, rest, overrides, true);
                        count += tasks.Count - before;
                    }
                    catch (Exception ex) { WriteInboxLog(Path.GetFileName(file) + "：" + ex.Message + "    行：" + raw); }
                }
                try
                {
                    Directory.CreateDirectory(inboxDone);
                    File.Move(file, Path.Combine(inboxDone, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + Path.GetFileName(file)));
                }
                catch { try { File.Delete(file); } catch { } }
                WriteInboxLog(Path.GetFileName(file) + "：加入 " + count + " 项");
                status.Text = "任务文件 " + Path.GetFileName(file) + " 已加入 " + count + " 项    " + QueueSummary();
            }
        }

        // ---------- 定时刷新 ----------
        void OnTick()
        {
            tick++;
            if (tick % 4 == 0) { try { CheckInbox(); } catch (Exception ex) { WriteInboxLog(ex.Message); } }
            try { CheckUpdateDone(); } catch { updater = null; }
            try { UpdateBandwidth(); } catch { }
            try { PumpInfo(); } catch { }
            try { NetWatch(); } catch { }
            if (tick % 10 == 0) SaveInfoCache();
            if (tick % 25 == 0 && bandwidth.SelectedIndex != 1) { try { Rebalance(false); } catch { } }
            if (tick % 40 == 0 && bwDirty) { bwDirty = false; SaveSettings(); }
            if (tick % 4 == 0 && updater == null && !tasks.Any(t => t.State == "running")) status.Text = (updateNote.Length > 0 && tick < 40 ? updateNote + "    " : "") + QueueSummary();
            bool changed = false;
            foreach (var t in tasks.ToList())
            {
                if (t.State != "running" || t.Proc == null) continue;
                try { RefreshTask(t); } catch { t.Detail.Text = "正在读取下载状态…"; }
                if (t.State != "running") changed = true;
            }
            if (changed) PumpQueue();
            else if ((DateTime.UtcNow - lastTaskStart).TotalSeconds >= 3 && !netDown && tasks.Any(x => x.State == "queued") && tasks.Count(x => x.State == "running") < RunLimit)
            {
                int before = tasks.Count(x => x.State == "running");
                string keep = status.Text;
                PumpQueue();
                if (tasks.Count(x => x.State == "running") == before) status.Text = keep;   // 没启动新任务就别覆盖状态栏
            }
            foreach (var t in tasks)
            {
                PaintRow(t);
                t.Thumb.Invalidate();
            }
            if (changed || tick % 4 == 0) WriteStatus();
            if (changed || tick % 12 == 0) SaveList();
        }

        // ---------- 下载列表：关掉再打开还在（和 4K 一样） ----------
        // 存在 Data\settings\下载列表.json；没下完的半成品留在 Data\Temp，重新打开后接着下
        string ListFile { get { return Path.Combine(Path.GetDirectoryName(settingsFile), "下载列表.json"); } }
        string lastListJson;
        public static bool DemoMode;
        bool restoring;

        void SaveList()
        {
            if (restoring || DemoMode) return;
            try
            {
                var items = new List<Dictionary<string, object>>();
                foreach (var t in tasks)
                {
                    var s = t.Settings;
                    string state = t.State == "running" ? "queued" : t.State;
                    var d = new Dictionary<string, object>
                    {
                        { "Address", t.Address }, { "Number", t.Number }, { "State", state },
                        { "Output", t.Output ?? "" }, { "Temp", t.Temp ?? "" }, { "Detail", t.Detail.Text ?? "" },
                        { "Title", t.Title.Text ?? "" }, { "Percent", t.Progress.Value },
                        { "Quality", s.Quality }, { "Folder", s.Folder }, { "Cookie", s.Cookie }, { "Profile", s.Profile },
                        { "Login", s.Login }, { "SizeMB", s.SizeMB }, { "CutMode", s.CutMode }, { "Numbered", s.Numbered },
                    };
                    // 缩略图存一份到 Data\cache\thumbs，下次打开列表还能看到
                    string thumbFile = ThumbCachePath(t);
                    if (t.Thumb.Image != null && !File.Exists(thumbFile))
                        try { Directory.CreateDirectory(Path.GetDirectoryName(thumbFile)); using (var bmp = new Bitmap(t.Thumb.Image)) bmp.Save(thumbFile, System.Drawing.Imaging.ImageFormat.Jpeg); } catch { }
                    if (s.Section != null)
                    {
                        d["SecSpec"] = s.Section.Spec; d["SecDisplay"] = s.Section.Display; d["SecTag"] = s.Section.FileTag;
                        d["SecStart"] = s.Section.Start; d["SecEnd"] = s.Section.End;
                    }
                    items.Add(d);
                }
                string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(items);
                if (json == lastListJson) return;
                string tmp = ListFile + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(ListFile)) File.Delete(ListFile);
                File.Move(tmp, ListFile);
                lastListJson = json;
            }
            catch { }
        }

        string ThumbCachePath(Job t)
        {
            return Path.Combine(cacheDir, "thumbs", Util.Key(t.Address + "|" + (t.Settings.Section != null ? t.Settings.Section.Spec : "")) + ".jpg");
        }

        void RestoreList()
        {
            List<Dictionary<string, object>> items;
            if (DemoMode) return;
            try
            {
                if (!File.Exists(ListFile)) return;
                items = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(File.ReadAllText(ListFile, Encoding.UTF8));
            }
            catch { return; }
            if (items == null) return;
            restoring = true;
            try
            {
                foreach (var d in items)
                {
                    try
                    {
                        Func<string, string> str = k => d.ContainsKey(k) && d[k] != null ? Convert.ToString(d[k], CultureInfo.InvariantCulture) : "";
                        Func<string, int> num = k => d.ContainsKey(k) && d[k] != null ? Convert.ToInt32(d[k], CultureInfo.InvariantCulture) : 0;
                        Func<string, double> dbl = k => d.ContainsKey(k) && d[k] != null ? Convert.ToDouble(d[k], CultureInfo.InvariantCulture) : 0;
                        string address = str("Address");
                        if (address == "") continue;
                        var s = new DlSettings
                        {
                            Quality = str("Quality"), Folder = str("Folder"), Cookie = str("Cookie"), Profile = str("Profile"),
                            Login = num("Login"), SizeMB = num("SizeMB"), CutMode = num("CutMode"),
                            Numbered = !d.ContainsKey("Numbered") || Convert.ToBoolean(d["Numbered"]),
                        };
                        if (s.Quality == "") s.Quality = "1080p";
                        if (str("SecSpec") != "")
                            s.Section = new Section { Spec = str("SecSpec"), Display = str("SecDisplay"), FileTag = str("SecTag"), Start = dbl("SecStart"), End = dbl("SecEnd") };
                        var t = NewTask(address, s, num("Number"));
                        string title = str("Title");
                        if (title != "") t.Title.Text = title;
                        string thumbFile = ThumbCachePath(t);
                        if (File.Exists(thumbFile))
                            try { using (var fs = new FileStream(thumbFile, FileMode.Open, FileAccess.Read)) t.Thumb.Image = new Bitmap(Image.FromStream(fs)); } catch { }
                        string temp = str("Temp");
                        if (temp != "" && Directory.Exists(temp)) t.Temp = temp;
                        t.Output = str("Output") == "" ? null : str("Output");
                        int pct = Math.Max(0, Math.Min(100, num("Percent")));
                        t.Progress.Value = pct;
                        string state = str("State");
                        if (state == "completed")
                        {
                            t.State = "completed";
                            t.Progress.Value = 100;
                            t.Detail.Text = str("Detail") != "" ? str("Detail") : "已下载";
                        }
                        else if (state == "failed")
                        {
                            t.State = "failed";
                            t.Detail.Text = str("Detail");
                            t.Detail.ForeColor = Color.FromArgb(200, 40, 40);
                        }
                        else if (state == "paused")
                        {
                            t.State = "paused";
                            t.Detail.Text = "已暂停    " + pct + "%";
                            t.Detail.ForeColor = Color.FromArgb(160, 110, 0);
                        }
                        // queued：保持「等待下载」，检查完下载核心更新后自动接着下
                    }
                    catch { }
                }
            }
            finally { restoring = false; }
            foreach (var t in tasks) { try { if (t.State == "completed" && t.Output != null && File.Exists(t.Output)) ShowInfo(t); } catch { } }
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            var active = tasks.Where(t => t.State == "running" || t.State == "queued" || t.State == "paused").ToList();
            bool askedAlready = false;
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                int action = closeAction;
                if (action == 0) { action = AskCloseAction(active.Count); askedAlready = true; }
                if (action == 0) { e.Cancel = true; return; }                   // 取消
                if (action == 1) { e.Cancel = true; MinimizeToTray(); return; }  // 最小化到托盘，下载继续
            }
            if (active.Count > 0 && confirmClose && !askedAlready && MessageBox.Show(this, I18n.L("还有 ") + active.Count + I18n.L(" 个任务没下载完，退出会停止它们（已经下载好的视频不受影响）。确定退出？"), I18n.L(AppName), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            timer.Stop();
            ExportBrowserCookies(true);
            if (updater != null) { updater.Kill(); updater.Dispose(); updater = null; }
            SaveList();   // 先记下列表（正在下载的记成等待），下次打开接着下
            foreach (var t in active) { if (t.State == "running") StopProcess(t); }
            foreach (var t in tasks.ToList()) StopInfo(t);
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            SaveInfoCache();
            SaveSettings();
        }

        // 演示数据（--demo），只用来检查界面排版
        public void Demo()
        {
            var s = CurrentSettings();
            var a = NewTask("https://www.youtube.com/watch?v=demo1", s.Clone(), 27);
            a.Title.Text = a.Prefix + "Onyxia's Lair | QUICK GUIDE | WoW Classic"; a.State = "completed"; a.Progress.Value = 100; a.Detail.Text = "已下载"; a.InfoState = "done";
            a.Meta = new InfoData { Dur = 793, W = 1920, H = 1080, Fps = 30, Channel = "Survival Gear", FileBytes = 54.5 * 1048576 }; ShowInfo(a);
            var b = NewTask("https://www.youtube.com/watch?v=demo2", s.Clone(), 28);
            b.State = "running"; b.Progress.Value = 37; b.Detail.Text = Util.ProgressLine(17.8, 0, 0, 180.1 * 1048576, 14.5e6, 10); b.InfoState = "done";
            ApplyInfo(b, new InfoData { Dur = 1404, Size = 39.5 * 1048576, W = 640, H = 360, Fps = 30, Channel = "Shirrako", Title = "P.T. SILENT HILLS Gameplay Walkthrough" });
            var c = NewTask("https://www.youtube.com/watch?v=demo3", s.Clone(), 29);
            c.InfoState = "done";
            ApplyInfo(c, new InfoData { Dur = 7278, Size = 904.4 * 1048576, W = 1280, H = 720, Fps = 60, Channel = "Valve", Title = "Half-Life 2 20th Anniversary Documentary" });
            var p = NewTask("https://www.youtube.com/watch?v=demo5", s.Clone(), 31);
            p.InfoState = "done"; p.Progress.Value = 62; PauseTask(p);
            ApplyInfo(p, new InfoData { Dur = 213, Size = 11.8 * 1048576, W = 640, H = 360, Fps = 30, Channel = "Filipe Henrique", Title = "EVE Online The Battle of B-R5RB" });
            var d = NewTask("https://www.youtube.com/watch?v=demo4", s.Clone(), 30);
            d.InfoState = "loading"; InfoNote(d, "正在读取视频信息…"); d.InfoState = "x";
            status.Text = QueueSummary();
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_HOME") == "1") ToggleHome();
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_SPLIT") == "1") Shown += (s3, e3) => BeginInvoke((Action)(() => { var j = tasks.FirstOrDefault(x => x.State == "completed"); if (j != null) { j.Output = "/tmp/full.mp4"; ManualSplit(j); } }));
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_REMOVE") == "1") Shown += (s2, e2) => BeginInvoke((Action)(() => { var j = tasks.FirstOrDefault(x => x.State == "completed"); if (j != null) { j.Output = j.Output ?? "/tmp/Onyxia's Lair - QUICK GUIDE [demo1].mp4"; AskRemoveDownloaded(j); } }));
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_CLOSE") == "1") Shown += (s, e) => BeginInvoke((Action)(() => AskCloseAction(2)));
            var dl = Environment.GetEnvironmentVariable("YTQ_DEMO_LANG");
            if (!string.IsNullOrEmpty(dl)) { language = int.Parse(dl); ApplyLanguage(); }
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_EN") == "1") { language = 1; ApplyLanguage(); }
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_CLIP") == "1")
            {
                string du = "https://www.youtube.com/watch?v=demoClip01";
                infoCache[Util.Key(du + "|" + Util.FormatString(CurrentSettings()))] = new InfoData { Dur = 760, T = DateTime.UtcNow.Ticks };
                entry.Text = du;
                Shown += (s, e) => BeginInvoke((Action)(() => ShowClipPicker(du, false)));
            }
            if ((Environment.GetEnvironmentVariable("YTQ_DEMO_SETTINGS") ?? "") != "") Shown += (s, e) => BeginInvoke((Action)ShowSettingsDialog);
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_SEARCH") == "1")
            {
                OpenNetSearch("horror trailer");
                AddNetRow(1, new NetHit { Site = "YouTube", Title = "Horror Trailer 2026 Official", Dur = 151, Size = 42.3 * 1048576, W = 1920, H = 1080, Fps = 24, Channel = "Studio A", State = "已加入下载" });
                AddNetRow(2, new NetHit { Site = "Bilibili", Title = "2026 最新恐怖片预告 horror trailer 合集", Dur = 312, Size = 88.0 * 1048576, W = 1920, H = 1080, Fps = 30, Channel = "UP主B", State = "已加入下载" });
                netProgress.Text = "完成。检查 37 个，匹配 2 个（已加入下载），丢弃 35 个。表格：D:\\下载素材\\全网搜索_horror trailer_20261205-1530.csv";
            }
            if (Environment.GetEnvironmentVariable("YTQ_DEMO_BROWSER") == "1") { ShowView("browser"); address.Text = "https://www.youtube.com/results?search_query=horror+trailer"; }
        }

        // ---------- 记住设置 ----------
        // 界面设置保存在 程序文件夹\设置.json，下次打开自动恢复。
        void SaveSettings()
        {
            if (loadingSettings) return;
            try
            {
                var data = new Dictionary<string, object>
                {
                    { "Quality", (string)quality.SelectedItem }, { "Login", login.SelectedIndex }, { "Cookie", cookie.Text }, { "Profile", profile.Text },
                    { "Folder", folder.Text }, { "SizeLimit", sizeLimit.SelectedIndex }, { "Sequential", sequential.Checked }, { "Numbered", numbered.Checked },
                    { "Smart", smart.Checked }, { "Bandwidth", bandwidth.SelectedIndex }, { "BandwidthBps", (long)bwCapacity }, { "Site", (string)site.SelectedItem }, { "Language", language }, { "ConfirmClose", confirmClose }, { "CloseAction", closeAction }, { "ProxyMemory", proxyMemory }, { "ProxyScheme", proxySchemeMemory }, { "CutMode", cutMode.SelectedIndex }
                };
                File.WriteAllText(settingsFile, new JavaScriptSerializer().Serialize(data), new UTF8Encoding(false));
            }
            catch { }
        }

        void LoadSettings()
        {
            loadingSettings = true;
            try
            {
                if (!File.Exists(settingsFile)) { login.SelectedIndex = FindFirefox() != null ? 4 : 1; return; }
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(settingsFile, Encoding.UTF8));
                Func<string, bool> has = k => d.ContainsKey(k) && d[k] != null;
                Func<string, int> i = k => Convert.ToInt32(d[k], CultureInfo.InvariantCulture);
                Func<string, string> s = k => Convert.ToString(d[k], CultureInfo.InvariantCulture);
                Action<ComboBox, string> idx = (c, k) => { if (has(k)) { int v = i(k); if (v >= 0 && v < c.Items.Count) c.SelectedIndex = v; } };
                if (has("Quality") && quality.Items.Contains(s("Quality"))) quality.SelectedItem = s("Quality");
                idx(login, "Login");
                if (has("Cookie")) cookie.Text = s("Cookie");
                if (has("Profile")) profile.Text = s("Profile");
                if (has("Folder") && s("Folder").Length > 0) folder.Text = s("Folder");
                idx(sizeLimit, "SizeLimit");
                if (has("Sequential")) sequential.Checked = Convert.ToBoolean(d["Sequential"]);
                if (has("Numbered")) numbered.Checked = Convert.ToBoolean(d["Numbered"]);
                if (has("Smart")) smart.Checked = Convert.ToBoolean(d["Smart"]);
                idx(bandwidth, "Bandwidth");
                if (has("BandwidthBps")) bwCapacity = Convert.ToDouble(d["BandwidthBps"], CultureInfo.InvariantCulture);
                if (has("Site") && site.Items.Contains(s("Site"))) site.SelectedItem = s("Site");
                if (has("Language")) language = Math.Max(0, Math.Min(I18n.Names.Length - 1, i("Language")));
                if (has("ConfirmClose")) confirmClose = Convert.ToBoolean(d["ConfirmClose"]);
                if (has("CloseAction")) closeAction = Math.Max(0, Math.Min(2, i("CloseAction")));
                if (has("ProxyMemory")) proxyMemory = s("ProxyMemory");
                if (has("ProxyScheme")) proxySchemeMemory = s("ProxyScheme");
                idx(cutMode, "CutMode");
            }
            catch { status.Text = "设置文件读取失败，已使用默认设置"; }
            finally { loadingSettings = false; }
        }
    }

    // ---------------- 自检（YT下载器.exe --selftest）----------------
    static class SelfTest
    {
        static void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
        public static int Run()
        {
            try
            {
                Check(Util.ParseSpeed("1.50MiB/s") == 1.5 * 1048576 && Util.ParseSpeed(" 512.00KiB/s") == 512 * 1024 && Util.ParseSpeed("Unknown B/s") == 0, "speed");
                var parts = Util.ParseSections("5:00-8:00， 1:02:03.5～1:02:10");
                Check(parts.Count == 2 && parts[0].Spec == "*300-480" && parts[0].FileTag == "05.00-08.00" && parts[1].Spec == "*3723.5-3730" && parts[1].Display == "1:02:03.5-1:02:10", "sections");
                bool bad = false; try { Util.ParseSections("8:00-5:00"); } catch { bad = true; }
                Check(bad, "section validation");
                var found = Util.GetLinks("看这个 https://www.youtube.com/shorts/aaa，还有 https://youtu.be/bbb?t=3和重复的 https://www.youtube.com/shorts/aaa。");
                Check(found.Count == 2 && found[0] == "https://www.youtube.com/shorts/aaa" && found[1] == "https://youtu.be/bbb?t=3", "links");
                var mag = Util.GetLinks("磁力：magnet:?xt=urn:btih:0123456789ABCDEF0123456789ABCDEF01234567&dn=Big+Buck+Bunny&tr=udp%3A%2F%2Ft.example%3A80 再来一次 magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567");
                Check(mag.Count == 1 && Util.IsBt(mag[0]) && Util.BtName(mag[0]) == "Big Buck Bunny" && Util.MagnetHash(mag[0]) == "0123456789abcdef0123456789abcdef01234567", "magnet");
                Check(Util.IsBt("https://example.com/a/file.torrent") && !Util.IsBt("https://youtu.be/x"), "torrent url");
                double ap, ad, at, asp, ae; int an;
                Check(Util.ParseAria("[#ed3d3d 288KiB/2.3MiB(11%) CN:1 SD:3 DL:151KiB ETA:1m14s]", out ap, out ad, out at, out asp, out ae, out an) && ap == 11 && ad == 288 * 1024 && Math.Abs(at - 2.3 * 1048576) < 1 && asp == 151 * 1024 && ae == 74 && an == 1, "aria progress");
                Check(Util.ParseAria("[#ab12cd 0B CN:12 SD:0 DL:0B]", out ap, out ad, out at, out asp, out ae, out an) && at == 0 && an == 12, "aria metadata");
                Check(Util.Quote("a b") == "\"a b\"" && Util.Quote(@"C:\x y\") == "\"C:\\x y\\\\\"" && Util.Quote("x\"y") == "\"x\\\"y\"" && Util.Quote("plain") == "plain" && Util.Quote("") == "\"\"", "quote");
                var s = new DlSettings { Quality = "1080p", SizeMB = 400 };
                Check(Util.FormatString(s) == "bv[height<=1080][vcodec^=avc1]+ba[acodec^=mp4a]/bv[height<=1080]+ba/b[height<=1080]", "format");
                Check(Util.Key("abc") == "a9993e364706816aba3e", "key");
                bool warn;
                var line = Util.InfoLine(new InfoData { Dur = 793, Size = 180.5 * 1048576, W = 1920, H = 1080, Fps = 30, Channel = "Survival Gear" }, s, false, out warn);
                Check(line == "13:13 · 约 180.5 MB · MP4 · 1080p · 30fps · Survival Gear" && !warn, "info line: " + line);
                line = Util.InfoLine(new InfoData { Dur = 793, W = 1080, H = 1920, Fps = 29.97, FileBytes = 10.8 * 1048576 }, s, true, out warn);
                Check(line == "13:13 · 10.8 MB · MP4 · 1080p · 30fps", "completed info: " + line);
                Check(MainForm.NormalizeVideoUrl("https://www.youtube.com/watch?v=abcDEF12345&list=PL1&t=30s") == "https://www.youtube.com/watch?v=abcDEF12345"
                    && MainForm.NormalizeVideoUrl("https://www.bilibili.com/video/BV1xx411c7mD/?spm_id_from=333") == "https://www.bilibili.com/video/BV1xx411c7mD"
                    && MainForm.NormalizeVideoUrl("https://www.youtube.com/results?search_query=x") == null
                    && MainForm.HostMatches("https://youtu.be/abc", "youtube.com") && !MainForm.HostMatches("https://www.bilibili.com/video/x", "youtube.com"), "net search urls");
                var tmpDir = Path.Combine(Path.GetTempPath(), "svemsun-selftest");
                var csv = MainForm.SaveNetTable("horror \"trailer\"", new List<MainForm.NetHit> { new MainForm.NetHit { Site = "YouTube", Title = "A, \"B\"", Url = "https://youtu.be/x", Dur = 125, Size = 1048576, W = 1920, H = 1080, Fps = 30, Channel = "C", Views = 1234, Uploaded = "20261201", State = "已加入下载" } }, tmpDir);
                var csvText = File.ReadAllText(csv, Encoding.UTF8);
                Check(csvText.Contains("\"A, \"\"B\"\"\"") && csvText.Contains("2026-12-01") && csvText.Contains("02:05") && File.ReadAllBytes(csv)[0] == 0xEF, "csv table");
                var pl = Util.ProgressLine(0, 0, 180.1 * 1048576, 0, 0, -1);
                Check(pl == "0%下载 · 0.0 MB，共 180.1 MB", "progress line: " + pl);
                pl = Util.ProgressLine(17.9, 32.2 * 1048576, 180.1 * 1048576, 0, 14.5e6, 10);
                Check(pl == "17%下载 · 32.2 MB，共 180.1 MB · 还剩10 秒 · 116 Mbps", "progress line 2: " + pl);
                var picked = Util.ParseSections(Util.FormatTime(302) + "-" + Util.FormatTime(390) + ", " + Util.FormatTime(Math.Round(421.25, 1)) + "-" + Util.FormatTime(480));
                Check(picked.Count == 2 && picked[0].Spec == "*302-390" && picked[0].Display == "05:02-06:30" && picked[1].Spec == "*421.2-480", "clip picker ranges: " + string.Join(" ; ", picked.Select(x => x.Spec + " " + x.Display)) + " | " + Util.FormatTime(Math.Round(421.25, 1)));
                Check(Util.FormatTime(3723.5) == "1:02:03.5" && Util.Num("NA") == 0, "helpers");
                Console.WriteLine("SELFTEST OK");
                return 0;
            }
            catch (Exception ex) { Console.WriteLine("SELFTEST FAILED: " + ex.Message); return 1; }
        }
    }
}
