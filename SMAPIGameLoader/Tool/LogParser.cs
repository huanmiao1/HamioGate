using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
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

    // 剪贴板内容上限，避免超长日志触发系统 Binder 限制
    const int MaxClipboardChars = 200_000;

    static string SMAPILogFilePath => Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs", SMAPILogFileName);

    /// <summary>
    ///     复制整个软件的日志到剪贴板
    /// </summary>
    public static void OnClickCopyLog(object sender, EventArgs eventArgs)
    {
        TaskTool.Run(ActivityTool.CurrentActivity, async () =>
        {
            try
            {
                TaskTool.SetTitle(LanguageManager.T("复制日志..."));
                string content = await Task.Run(CollectAppLog);
                if (string.IsNullOrWhiteSpace(content))
                {
                    ErrorDialogTool.Show(new Exception("未获取到软件日志"), "复制日志");
                    return;
                }

                await Clipboard.SetTextAsync(LimitLog(content));
                ToastNotifyTool.Notify(LanguageManager.T("整个软件日志已复制到剪贴板"));
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "复制日志");
            }
        });
    }

    /// <summary>
    ///     仅复制 SMAPI 日志（ErrorLogs/SMAPI-latest.txt）
    /// </summary>
    public static void OnClickCopySMAPILog(object sender, EventArgs eventArgs)
    {
        TaskTool.Run(ActivityTool.CurrentActivity, async () =>
        {
            try
            {
                TaskTool.SetTitle(LanguageManager.T("复制 SMAPI 日志..."));
                string logFilePath = SMAPILogFilePath;
                if (File.Exists(logFilePath) is false)
                {
                    ErrorDialogTool.Show(new Exception($"未找到日志文件:\n{logFilePath}\n请先启动一次游戏生成日志"), "复制 SMAPI 日志");
                    return;
                }

                string content = File.ReadAllText(logFilePath);
                if (string.IsNullOrWhiteSpace(content))
                {
                    ErrorDialogTool.Show(new Exception($"日志文件为空:\n{logFilePath}"), "复制 SMAPI 日志");
                    return;
                }

                await Clipboard.SetTextAsync(LimitLog(content));
                ToastNotifyTool.Notify(LanguageManager.T("SMAPI 日志已复制到剪贴板"));
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "复制 SMAPI 日志");
            }
        });
    }

    /// <summary>
    ///     给“豆包 AI 分析”按钮使用：读取 SMAPI 日志并写入剪贴板。
    ///     与普通复制共用同一套路径和长度限制。
    /// </summary>
    public static async Task CopySMAPILogToClipboardAsync()
    {
        string logFilePath = SMAPILogFilePath;
        if (File.Exists(logFilePath) is false)
            throw new Exception($"未找到日志文件:\n{logFilePath}");

        string content;
        using (var stream = new FileStream(logFilePath, FileMode.Open,
                   FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8, true))
        {
            content = reader.ReadToEnd();
        }

        if (string.IsNullOrWhiteSpace(content))
            throw new Exception($"日志文件为空:\n{logFilePath}");

        await Clipboard.SetTextAsync(LimitLog(content));
    }

    static string LimitLog(string content)
    {
        if (content.Length <= MaxClipboardChars)
            return content;

        // 日志过长时保留最新（末尾）部分
        int cut = content.Length - MaxClipboardChars;
        return "...(日志过长，已省略前 " + cut + " 字符)\n" + content.Substring(cut);
    }

    /// <summary>
    ///     汇总整个软件运行日志：优先自己进程的 logcat，补充 ErrorLogs 目录文件
    /// </summary>
    static string CollectAppLog()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== SMAPI Launcher 软件日志 ===");
        sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("Package: " + Application.Context.PackageName);
        sb.AppendLine("Launcher: " + ApkTool.AppVersion + " (" + ApkTool.LauncherBuildCode + ")");
        sb.AppendLine("Device: " + Build.Manufacturer + " " + Build.Model + " / Android " + Build.VERSION.Release + " (API " + (int)Build.VERSION.SdkInt + ")");
        sb.AppendLine();

        string logcat = null;
        try
        {
            logcat = ReadProcessLogcat();
        }
        catch (Exception ex)
        {
            sb.AppendLine("--- logcat 读取失败: " + ex.Message + " ---");
        }

        if (string.IsNullOrWhiteSpace(logcat) is false)
        {
            sb.AppendLine("--- logcat (本进程) ---");
            sb.AppendLine(logcat);
        }

        // 补充 ErrorLogs 目录下的日志文件
        try
        {
            string errorLogsDir = Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs");
            if (Directory.Exists(errorLogsDir))
            {
                foreach (var file in Directory.GetFiles(errorLogsDir))
                {
                    sb.AppendLine();
                    sb.AppendLine("--- file: " + Path.GetFileName(file) + " ---");
                    sb.AppendLine(File.ReadAllText(file));
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("--- 读取 ErrorLogs 失败: " + ex.Message + " ---");
        }

        return sb.ToString();
    }

    /// <summary>
    ///     读取当前应用进程的 logcat（Android 4.1+ 应用只能读取自己进程的日志）
    /// </summary>
    static string ReadProcessLogcat()
    {
        int pid = Android.OS.Process.MyPid();
        string output = ExecLogcat($"logcat -d -v time --pid={pid}");
        if (string.IsNullOrWhiteSpace(output))
            output = ExecLogcat($"logcat -d -v time -t 3000 --pid={pid}");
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

        string logFilePath = Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs", SMAPILogFileName);
        if (File.Exists(logFilePath) is false)
        {
            ErrorDialogTool.Show(new Exception($"未找到日志文件：\n{logFilePath}"), "SMAPI 日志错误");
            return;
        }

        TaskTool.NewLine("日志路径：" + logFilePath);
        using HttpClient client = new();
        client.BaseAddress = new Uri(SMAPILogUrl);
        var logStringContent = File.ReadAllText(logFilePath);
        var fileSize = new FileInfo(logFilePath).Length / 1024f;
        TaskTool.NewLine($"日志大小：{fileSize:F2} KB");

        TaskTool.NewLine("正在上传，请稍候…");
        var response = await client.PostHTTPRequestAsync(SMAPILogUrl, new()
        {
            { "input", logStringContent }
        });
        TaskTool.NewLine($"服务器响应：{response.StatusCode}");
        await Clipboard.SetTextAsync("");
        if (response.IsSuccessStatusCode)
        {
            var clipboardString = new StringBuilder();

            var logUrl = response.RequestMessage.RequestUri.ToString();

            clipboardString.AppendLine($"### SMAPI Log Latest");
            clipboardString.AppendLine($"> ## [Click Link Log Here]({logUrl})");
            clipboardString.AppendLine($"### Current App Info");
            clipboardString.AppendLine($"> Game {StardewApkTool.CurrentGameVersion}");
            var appBuildCode = ApkTool.LauncherBuildCode;
            clipboardString.AppendLine($"> Launcher {ApkTool.AppVersion} - {appBuildCode}");
            clipboardString.AppendLine($"> SMAPI {SMAPIInstaller.GetCurrentVersion()} - {SMAPIInstaller.GetBuildCode()}");

            await Clipboard.SetTextAsync(clipboardString.ToString());
            DialogTool.Show("SMAPI Log Parser",
                $"uploaded link {logUrl}" +
                $"\nyou can share link click 'paste' on discord");
        }
        else
        {
            DialogTool.Show("SMAPI Log Parser", $"respond error code: {response.StatusCode}");
        }
    }
}
