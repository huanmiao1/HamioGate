using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;
using System.IO.Compression;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Tool;

internal static class LogParser
{
    static async Task<HttpResponseMessage> PostHTTPRequestAsync(this HttpClient client,
       string url, Dictionary<string, string> data)
    {
        using HttpContent formContent = new FormUrlEncodedContent(data);
        return await client.PostAsync(url, formContent).ConfigureAwait(false);
    }

    const string SMAPILogUrl = "https://smapi.io/log";
    const string SMAPILogFileName = "SMAPI-latest.txt";

    // Android Binder 单次剪贴板传输上限约 1MB，超过 62 万字节自动改存完整文件，绝不截断日志。
    const int SafeClipboardBytes = 620_000;

    static string SMAPILogFilePath => Path.Combine(
        FileTool.ExternalFilesDir, "ErrorLogs", SMAPILogFileName);

    public static string SmapiLogPath => SMAPILogFilePath;

    public static string PreviousSmapiLogPath => Path.Combine(
        FileTool.ExternalFilesDir, "ErrorLogs", "SMAPI-previous.txt");

    public static string AppLauncherLogPath => Path.Combine(
        FileTool.ExternalFilesDir, "launcher.log");

    public static string GetFullSmapiLogText()
    {
        if (!File.Exists(SMAPILogFilePath))
            throw new Exception($"未找到日志文件:\n{SMAPILogFilePath}");
        return ReadSharedText(SMAPILogFilePath);
    }

    public static string GetFullAppLogText() => CollectAppLog();

    static string ReadSharedText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    public static void OnClickCopyLog(object sender, EventArgs eventArgs)
    {
        var activity = ActivityTool.CurrentActivity;
        Task.Run(async () =>
        {
            try
            {
                string content = await Task.Run(CollectAppLog);
                if (string.IsNullOrWhiteSpace(content))
                {
                    activity?.RunOnUiThread(() =>
                        ErrorDialogTool.Show(new Exception("未获取到软件日志"), "复制日志"));
                    return;
                }

                await CopyFullTextSmartAsync(content,
                    "HamioGate-启动日志-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
                    "整个软件完整日志已复制到剪贴板");
            }
            catch (Exception ex)
            {
                activity?.RunOnUiThread(() => ErrorDialogTool.Show(ex, "复制日志"));
            }
        });
    }

    public static void OnClickCopySMAPILog(object sender, EventArgs eventArgs)
    {
        var activity = ActivityTool.CurrentActivity;
        Task.Run(async () =>
        {
            try
            {
                if (!File.Exists(SMAPILogFilePath))
                {
                    activity?.RunOnUiThread(() => ErrorDialogTool.Show(
                        new Exception($"未找到日志文件:\n{SMAPILogFilePath}\n请先启动一次游戏生成日志"), "复制 SMAPI 日志"));
                    return;
                }

                string content = await Task.Run(() => ReadSharedText(SMAPILogFilePath));
                if (string.IsNullOrWhiteSpace(content))
                {
                    activity?.RunOnUiThread(() => ErrorDialogTool.Show(
                        new Exception("日志文件为空，请先启动一次游戏"), "复制 SMAPI 日志"));
                    return;
                }

                await CopyFullTextSmartAsync(content,
                    "SMAPI-latest-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
                    "完整 SMAPI 日志已复制到剪贴板");
            }
            catch (Exception ex)
            {
                activity?.RunOnUiThread(() => ErrorDialogTool.Show(ex, "复制 SMAPI 日志"));
            }
        });
    }

    /// <summary>
    /// 保留原始全量复制接口（供明确需要直接粘贴的调用方使用，不做任何截断）。
    /// </summary>
    public static async Task CopySMAPILogToClipboardAsync()
    {
        string content = GetFullSmapiLogText();
        if (string.IsNullOrWhiteSpace(content))
            throw new Exception("SMAPI 日志文件为空");
        await MainThread.InvokeOnMainThreadAsync(() => Clipboard.SetTextAsync(content));
    }

    static string LimitLog(string content) => content;

    /// <summary>
    /// 小日志走剪贴板，大日志自动导出为 100% 完整 .txt 文件并弹窗告知位置（避免 Binder 1MB 限制截断）。
    /// 返回 true 表示已进剪贴板。
    /// </summary>
    public static async Task<bool> CopyFullTextSmartAsync(string text, string fileName, string okToast)
    {
        text ??= string.Empty;
        var bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes <= SafeClipboardBytes)
        {
            try
            {
                await MainThread.InvokeOnMainThreadAsync(() => Clipboard.SetTextAsync(text));
                ToastNotifyTool.Notify(okToast);
                return true;
            }
            catch
            {
                // 剪贴板异常则继续走文件导出兜底
            }
        }

        var savedPath = await Task.Run(() =>
            ExportFileHelper.SaveTextToDownloads(fileName, text));
        var mb = bytes / 1048576.0;
        ToastNotifyTool.Notify($"已完整导出为文件（{mb:F2} MB，未删一行）：\n{savedPath}", ToastLength.Long);
        return false;
    }

    /// <summary>
    /// 豆包 AI 分析专用：小日志全量复制；超大日志把完整日志写成 txt 并调起系统分享（可直接发给豆包 App），
    /// 避免几万字塞不进网页输入框或剪贴板。
    /// 返回 true 表示调用方应直接打开豆包网页；返回 false 表示已发起文件分享或导出。
    /// </summary>
    public static async Task<bool> PrepareForDoubaoAsync(Activity activity)
    {
        var text = await Task.Run(GetFullSmapiLogText);
        var byteCount = Encoding.UTF8.GetByteCount(text);

        if (byteCount <= SafeClipboardBytes)
        {
            await MainThread.InvokeOnMainThreadAsync(() => Clipboard.SetTextAsync(text));
            return true;
        }

        var sharePath = await Task.Run(() =>
        {
            var dir = Path.Combine(FileTool.ExternalFilesDir, "Exports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "SMAPI-full-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            File.WriteAllText(path, text, Encoding.UTF8);
            return path;
        });

        try
        {
            var uri = Xamarin.Essentials.FileProvider.GetUriForFile(activity,
                activity.PackageName + ".fileProvider", new Java.IO.File(sharePath));
            var send = new Intent(Intent.ActionSend);
            send.SetType("text/plain");
            send.PutExtra(Intent.ExtraStream, uri);
            send.PutExtra(Intent.ExtraSubject, "SMAPI 完整日志");
            send.ClipData = Android.Content.ClipData.NewRawUri("SMAPI日志", uri);
            send.AddFlags(ActivityFlags.GrantReadUriPermission);
            activity.StartActivity(Intent.CreateChooser(send, "发送完整 SMAPI 日志给…"));
            ToastNotifyTool.Notify("日志较大，已生成完整 txt 文件，可发给豆包 App 分析");
        }
        catch
        {
            ToastNotifyTool.Notify("完整日志已导出到：" + sharePath, ToastLength.Long);
        }
        return false;
    }

    /// <summary>导出诊断包 zip：全量日志 + 环境信息 + 当前 SMAPI 配置 + 模组体检报告，打包发给别人一次说清。</summary>
    public static async Task<string> ExportDiagnosticZipAsync()
    {
        string tempZip = Path.Combine(Application.Context.CacheDir.AbsolutePath,
            "hamio-diag-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await Task.Run(() =>
            {
                using var zip = ZipFile.Open(tempZip, ZipArchiveMode.Create);
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                void AddFileOnce(string srcPath, string entryName)
                {
                    try
                    {
                        if (File.Exists(srcPath) && added.Add(entryName))
                            zip.CreateEntryFromFile(srcPath, entryName, CompressionLevel.Fastest);
                    }
                    catch { }
                }

                AddFileOnce(SMAPILogFilePath, "logs/SMAPI-latest.txt");
                AddFileOnce(PreviousSmapiLogPath, "logs/SMAPI-previous.txt");
                AddFileOnce(AppLauncherLogPath, "logs/launcher.log");

                var errorDir = Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs");
                if (Directory.Exists(errorDir))
                {
                    foreach (var f in Directory.GetFiles(errorDir).OrderBy(x => x))
                    {
                        var ext = Path.GetExtension(f);
                        if (!ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) &&
                            !ext.Equals(".log", StringComparison.OrdinalIgnoreCase)) continue;
                        AddFileOnce(f, "logs/ErrorLogs/" + Path.GetFileName(f));
                    }
                }

                AddFileOnce(Path.Combine(FileTool.ExternalFilesDir, "cloner_state.json"),
                    "config/cloner_state.json");
                AddFileOnce(Path.Combine(GameAssemblyManager.AssembliesDirPath,
                    "smapi-internal", "config.json"), "config/smapi-config.json");
                AddFileOnce(Path.Combine(GameAssemblyManager.AssembliesDirPath,
                    "smapi-internal", "config.user.json"), "config/config.user.json");

                void AddText(string name, string content)
                {
                    var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                    using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                    writer.Write(content ?? "");
                }

                AddText("environment.txt", BuildEnvironmentText());
                AddText("version-info.txt", "SMAPI 内核已锁定：" + SMAPIInstaller.BuiltInVersion);
            });

            var fileName = "HamioGate-诊断包-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip";
            return await Task.Run(() => ExportFileHelper.SaveTempFileToDownloads(
                fileName, "application/zip", tempZip));
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        }
    }

    public static string BuildEnvironmentText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("HamioGate 环境与内核信息");
        sb.AppendLine("导出时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine($"设备：{Build.Manufacturer} {Build.Model} / Android {Build.VERSION.Release} (API {(int)Build.VERSION.SdkInt})");
        sb.AppendLine($"ABI：{string.Join(",", Build.SupportedAbis ?? Array.Empty<string>())}");
        sb.AppendLine($"启动器版本：{ApkTool.AppVersion} ({ApkTool.LauncherBuildCode})");
        sb.AppendLine($"游戏版本：{StardewApkTool.CurrentGameVersion}");
        sb.AppendLine($"SMAPI 内核：{SMAPIInstaller.GetCurrentVersion()} (BuildCode {SMAPIInstaller.GetBuildCode()})");
        sb.AppendLine($"内核支持独立游戏线程：{SMAPIInstaller.SupportsOffUiThreadRender()}");

        try
        {
            var prefs = Application.Context.GetSharedPreferences("hamiogate_perf", FileCreationMode.Private);
            var fpsPrefs = Application.Context.GetSharedPreferences("hamiogate_fps_overlay", FileCreationMode.Private);
            sb.AppendLine($"锁帧目标：{fpsPrefs?.GetInt("frame_limit", 0) ?? 0}");
            sb.AppendLine($"抑制 TRACE：{prefs?.GetBoolean("suppress_trace", true) ?? true}");
            sb.AppendLine($"防追帧保护：{prefs?.GetBoolean("catchup_guard", true) ?? true}");
            sb.AppendLine($"独立线程开关：{prefs?.GetBoolean("dedicated_thread", true) ?? true}");
            sb.AppendLine($"方向同步：{prefs?.GetBoolean("orientation_sync", true) ?? true}");
        }
        catch { }

        try
        {
            var active = VersionManager.Active;
            sb.AppendLine($"当前版本档案：{active?.Name} ({active?.Id})");
            sb.AppendLine($"当前版本模组文件夹总数：{(active != null ? VersionManager.CountMods(active) : 0)}");
        }
        catch { }

        try
        {
            var am = (ActivityManager)Application.Context.GetSystemService(Context.ActivityService);
            var mi = new ActivityManager.MemoryInfo();
            am?.GetMemoryInfo(mi);
            if (mi != null)
                sb.AppendLine($"系统可用内存：{mi.AvailMem / 1048576} MB / 低内存阈值 {mi.Threshold / 1048576} MB");
        }
        catch { }

        return sb.ToString();
    }

    /// <summary>轻量流式统计日志（不一次性把几十 MB 读进内存）。</summary>
    public static (long Bytes, DateTime LastWrite, int Warns, int Errors) GetFileStats(string path)
    {
        if (!File.Exists(path)) return (0, DateTime.MinValue, 0, 0);
        long bytes = new FileInfo(path).Length;
        var write = File.GetLastWriteTime(path);
        int warns = 0, errors = 0;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8, true);
            string line;
            while ((line = sr.ReadLine()) != null)
            {
                if (line.Contains(" WARN ", StringComparison.Ordinal)) warns++;
                if (line.Contains(" ERROR ", StringComparison.Ordinal) ||
                    line.Contains(" CRITICAL ", StringComparison.Ordinal) ||
                    line.Contains(" FATAL ", StringComparison.Ordinal)) errors++;
            }
        }
        catch { }
        return (bytes, write, warns, errors);
    }

    /// <summary>读取文件末尾 N 字节用于轻量预览（不卡 UI；复制/导出/AI 始终用全量接口）。</summary>
    public static string ReadTailPreview(string path, int maxBytes = 180_000)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        long len = fs.Length;
        long start = Math.Max(0L, len - maxBytes);
        fs.Seek(start, SeekOrigin.Begin);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        var bytes = ms.ToArray();
        int skip = 0;
        if (start > 0)
        {
            for (int i = 0; i < Math.Min(bytes.Length, 8192); i++)
            {
                if (bytes[i] == (byte)'\n') { skip = i + 1; break; }
            }
        }
        return Encoding.UTF8.GetString(bytes, skip, bytes.Length - skip);
    }

    static string CollectAppLog()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== HamioGate 软件完整日志 ===");
        sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine(BuildEnvironmentText());
        sb.AppendLine();

        string logcat = null;
        try { logcat = ReadProcessLogcat(); }
        catch (Exception ex)
        {
            sb.AppendLine("--- logcat 读取失败: " + ex.Message + " ---");
        }

        if (!string.IsNullOrWhiteSpace(logcat))
        {
            sb.AppendLine("--- logcat (本进程完整可读部分) ---");
            sb.AppendLine(logcat);
        }

        try
        {
            string errorLogsDir = Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs");
            if (Directory.Exists(errorLogsDir))
            {
                foreach (var file in Directory.GetFiles(errorLogsDir).OrderBy(x => x))
                {
                    sb.AppendLine();
                    sb.AppendLine("--- file: " + Path.GetFileName(file) + " (完整内容) ---");
                    sb.AppendLine(ReadSharedText(file));
                }
            }

            if (File.Exists(AppLauncherLogPath))
            {
                sb.AppendLine();
                sb.AppendLine("--- file: launcher.log (完整内容) ---");
                sb.AppendLine(ReadSharedText(AppLauncherLogPath));
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("--- 读取日志文件失败: " + ex.Message + " ---");
        }

        return sb.ToString();
    }

    static string ReadProcessLogcat()
    {
        int pid = Process.MyPid();
        string output = ExecLogcat($"logcat -d -v time --pid={pid}");
        if (string.IsNullOrWhiteSpace(output))
            output = ExecLogcat($"logcat -d -v time -t 5000 --pid={pid}");
        return output;
    }

    static string ExecLogcat(string command)
    {
        var process = Java.Lang.Runtime.GetRuntime().Exec(command);
        var sb = new StringBuilder();
        using var reader = new Java.IO.BufferedReader(new Java.IO.InputStreamReader(process.InputStream));
        string line;
        while ((line = reader.ReadLine()) != null)
            sb.AppendLine(line);
        process.WaitFor();
        return sb.ToString();
    }

    public static async void OnClickUploadLog(object sender, EventArgs eventArgs)
    {
        TaskTool.Run(ActivityTool.CurrentActivity, async () =>
        {
            try
            {
                TaskTool.SetTitle(LanguageManager.T("正在上传 SMAPI 日志…"));
                await TaskUploadLog();
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex);
            }
        });
    }

    static async Task TaskUploadLog()
    {
        TaskTool.NewLine("正在准备上传日志…");
        string logFilePath = SMAPILogFilePath;
        if (File.Exists(logFilePath) == false)
        {
            ErrorDialogTool.Show(new Exception($"未找到日志文件：\n{logFilePath}"), "SMAPI 日志错误");
            return;
        }

        using HttpClient client = new();
        client.BaseAddress = new Uri(SMAPILogUrl);
        var logStringContent = File.ReadAllText(logFilePath);
        var fileSize = new FileInfo(logFilePath).Length / 1024f;
        TaskTool.NewLine($"日志大小：{fileSize:F2} KB");

        var response = await client.PostHTTPRequestAsync(SMAPILogUrl, new()
        {
            { "input", logStringContent }
        });
        await Clipboard.SetTextAsync("");
        if (response.IsSuccessStatusCode)
        {
            var logUrl = response.RequestMessage.RequestUri.ToString();
            var clipboardString = new StringBuilder();
            clipboardString.AppendLine($"### SMAPI Log Latest");
            clipboardString.AppendLine($"> ## [Click Link Log Here]({logUrl})");
            clipboardString.AppendLine($"### Current App Info");
            clipboardString.AppendLine($"> Game {StardewApkTool.CurrentGameVersion}");
            clipboardString.AppendLine($"> Launcher {ApkTool.AppVersion} - {ApkTool.LauncherBuildCode}");
            clipboardString.AppendLine($"> SMAPI {SMAPIInstaller.GetCurrentVersion()} - {SMAPIInstaller.GetBuildCode()}");
            await Clipboard.SetTextAsync(clipboardString.ToString());
            DialogTool.Show("SMAPI Log Parser", $"uploaded link {logUrl}");
        }
        else
        {
            DialogTool.Show("SMAPI Log Parser", $"respond error code: {response.StatusCode}");
        }
    }
}
