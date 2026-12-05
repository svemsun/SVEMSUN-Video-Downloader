// SVEMSUN Video Downloader launcher (视频下载仙器 启动器) · by SVEMSUN
// Prepares the Data folder, then starts the main program listed in App\AppInfo\Launcher\<launcher name>.ini
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

static class Launcher
{
    [STAThread]
    static int Main(string[] args)
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        bool zh = System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        string title = zh ? "视频下载仙器" : "SVEMSUN Video Downloader";
        // ini 和启动器同名（发布包改名也能用）；找不到就用文件夹里的第一个 .ini
        string iniDir = Path.Combine(baseDir, @"App\AppInfo\Launcher");
        string ini = Path.Combine(iniDir, Path.GetFileNameWithoutExtension(Application.ExecutablePath) + ".ini");
        try { if (!File.Exists(ini) && Directory.Exists(iniDir)) foreach (var f in Directory.GetFiles(iniDir, "*.ini")) { ini = f; break; } } catch { }
        string program = @"SVEMSUNVideoDownloader64\SVEMSUNVideoDownloader.exe";
        try
        {
            if (File.Exists(ini))
                foreach (var line in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    var t = line.Trim();
                    if (t.StartsWith("ProgramExecutable=", StringComparison.OrdinalIgnoreCase)) program = t.Substring(18).Trim();
                }
        }
        catch { }
        string exe = Path.Combine(baseDir, "App", program);
        string data = Path.Combine(baseDir, "Data");
        if (!File.Exists(exe))
        {
            MessageBox.Show(zh ? "找不到主程序：\n" + exe + "\n\n请重新解压完整的压缩包。" : "The main program is missing:\n" + exe + "\n\nPlease extract the whole zip again.", title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        try
        {
            foreach (var d in new[] { "settings", "Temp", "cache", "任务" }) Directory.CreateDirectory(Path.Combine(data, d));
            string defaults = Path.Combine(baseDir, @"App\DefaultData\settings");
            if (Directory.Exists(defaults))
                foreach (var f in Directory.GetFiles(defaults))
                {
                    string to = Path.Combine(data, "settings", Path.GetFileName(f));
                    if (!File.Exists(to)) File.Copy(f, to);
                }
        }
        catch (Exception ex)
        {
            MessageBox.Show((zh ? "无法创建 Data 文件夹（是不是放在了只读的位置？）\n" : "Cannot create the Data folder (is it in a read-only location?)\n") + ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        var psi = new ProcessStartInfo(exe, "--data \"" + data + "\"") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        psi.EnvironmentVariables["TMP"] = Path.Combine(data, "Temp");
        psi.EnvironmentVariables["TEMP"] = Path.Combine(data, "Temp");
        Process.Start(psi);
        return 0;
    }
}
