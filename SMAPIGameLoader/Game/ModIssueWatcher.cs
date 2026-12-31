using Android.App;
using Android.Content;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Game;

/// <summary>
///     游戏启动后读取 SMAPI-latest.txt：
///     SMAPI 完成模组加载时，如果日志里有被跳过的模组，就弹窗列出；
///     进入游戏后日志里出现模组数据保存失败，也会再提示一次。
/// </summary>
internal static class ModIssueWatcher
{
    const string LogFileName = "SMAPI-latest.txt";

    static CancellationTokenSource cancellation;
    static bool loadDialogShown;
    static bool saveDialogShown;
    static bool dialogVisible;

    sealed class ModIssue
    {
        public string Name;
        public string Reason;

        public ModIssue(string name, string reason)
        {
            Name = name?.Trim() ?? "";
            Reason = reason?.Trim() ?? "";
        }
    }

    public static void Start(Activity activity)
    {
        Stop();
        loadDialogShown = false;
        saveDialogShown = false;
        dialogVisible = false;

        var logPath = Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs", LogFileName);
        try
        {
            // 不要直接删掉上一份日志：改名成 SMAPI-previous.txt 保留上一次崩溃现场，
            // 否则重启后上次闪退日志直接消失，SMAPI 自己也来不及轮转。
            FileTool.MakeSureDirectory(Path.GetDirectoryName(logPath));
            if (File.Exists(logPath))
            {
                var prevPath = Path.Combine(FileTool.ExternalFilesDir, "ErrorLogs",
                    "SMAPI-previous.txt");
                if (File.Exists(prevPath))
                    File.Delete(prevPath);
                File.Move(logPath, prevPath);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("ModIssueWatcher rotate log failed: " + ex);
        }

        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        Task.Run(() => Watch(activity, logPath, token));
    }

    public static void Stop()
    {
        try
        {
            cancellation?.Cancel();
        }
        catch
        {
        }
        cancellation = null;
    }

    static async Task Watch(Activity activity, string logPath, CancellationToken token)
    {
        try
        {
            var deadline = DateTime.UtcNow.AddMinutes(5);
            var loadReady = false;
            var lastLength = -1L;
            var lastWrite = DateTime.MinValue;
            var lastSaveScan = DateTime.MinValue;
            var lastSaveLength = 0L;
            var saveWatchStart = DateTime.UtcNow;

            while (!token.IsCancellationRequested &&
                   activity != null && !activity.IsDestroyed && !activity.IsFinishing)
            {
                try
                {
                    if (File.Exists(logPath))
                    {
                        var info = new FileInfo(logPath);
                        var length = info.Length;
                        var write = info.LastWriteTimeUtc;

                        // 加载完成后不再整份重读日志：后面只按增量扫保存错误，
                        // 否则地图加载期间每隔 0.7 秒读一次 700KB+ 的日志，主线程跟着掉帧。
                        if (!loadReady && (length != lastLength || write != lastWrite))
                        {
                            lastLength = length;
                            lastWrite = write;
                            var log = ReadShared(logPath);

                            if (!loadReady)
                            {
                                if (IsLoadReady(log))
                                {
                                    // 等 SMAPI 批量日志缓冲（最长 1s 落盘一次）把加载结果完整 flush 到文件后再解析。
                                    await Task.Delay(1300, token);
                                    log = ReadShared(logPath);
                                    loadReady = true;
                                    saveWatchStart = DateTime.UtcNow;
                                    lastSaveLength = new FileInfo(logPath).Length;

                                    var issues = ParseSkippedMods(log);
                                    if (issues.Count > 0 && !loadDialogShown &&
                                        ShowIssues(activity, "模组加载异常",
                                            "SMAPI 已启动，但以下模组没有正常加载：", issues))
                                    {
                                        loadDialogShown = true;
                                    }
                                }
                            }
                        }
                    }

                    // 加载完成后只在进入存档初期低频增量检查保存错误，减少后台唤醒与文件 I/O。
                    if (loadReady && DateTime.UtcNow - saveWatchStart <= TimeSpan.FromMinutes(4) &&
                        DateTime.UtcNow - lastSaveScan >= TimeSpan.FromSeconds(8))
                    {
                        lastSaveScan = DateTime.UtcNow;
                        var nowLength = File.Exists(logPath) ? new FileInfo(logPath).Length : 0L;
                        if (nowLength < lastSaveLength)
                            lastSaveLength = 0;

                        if (nowLength > lastSaveLength)
                        {
                            // 只读新增部分，往前进 2KB 防止读断半行。
                            var logForSave = ReadSharedFrom(logPath,
                                Math.Max(0L, lastSaveLength - 2048));
                            lastSaveLength = nowLength;
                            var issues = ParseSaveIssues(logForSave);
                            if (issues.Count > 0 && !saveDialogShown &&
                                ShowIssues(activity, "模组保存异常",
                                    "游戏保存时，以下模组没有正常保存：", issues))
                            {
                                saveDialogShown = true;
                            }
                        }
                    }

                    if (!loadReady && DateTime.UtcNow >= deadline)
                    {
                        // 兼容启动失败/日志没有打印 ready 标记的情况：
                        // 只要日志里已经有明确的 Skipped mods，也把问题列出来。
                        try
                        {
                            var timeoutLog = ReadShared(logPath);
                            var timeoutIssues = ParseSkippedMods(timeoutLog);
                            if (timeoutIssues.Count > 0)
                                ShowIssues(activity, "模组加载异常",
                                    "SMAPI 已启动，但以下模组没有正常加载：", timeoutIssues);
                        }
                        catch
                        {
                        }
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("ModIssueWatcher read log failed: " + ex.Message);
                }

                await Task.Delay(700, token);
            }
        }
        catch (TaskCanceledException)
        {
        }
        catch (Exception ex)
        {
            Console.WriteLine("ModIssueWatcher stopped: " + ex);
        }
    }

    static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    /// <summary>从指定偏移读起，只拿日志新增的部分。</summary>
    static string ReadSharedFrom(string path, long offset)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        if (offset > 0 && offset < stream.Length)
            stream.Seek(offset, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    static bool IsLoadReady(string log)
    {
        if (string.IsNullOrEmpty(log))
            return false;

        if (log.IndexOf("Mods loaded and ready", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (log.IndexOf("Type 'help' for help", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        // 兼容没有打印 “Mods loaded and ready!” 的旧日志。
        foreach (var line in log.Split('\n'))
        {
            var body = StripLogPrefix(line);
            if (body.StartsWith("Loaded ", StringComparison.OrdinalIgnoreCase) &&
                body.IndexOf(" mods:", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    static List<ModIssue> ParseSkippedMods(string log)
    {
        var issues = new List<ModIssue>();
        if (string.IsNullOrEmpty(log))
            return issues;

        var seen = new HashSet<string>();
        var inSkipped = false;

        foreach (var raw in log.Split('\n'))
        {
            var body = StripLogPrefix(raw).Trim();
            if (body.Length == 0)
                continue;

            if (!inSkipped)
            {
                if (body.IndexOf("Skipped mods", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    body.IndexOf("跳过的 Mod", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    body.IndexOf("已跳过的 Mod", StringComparison.OrdinalIgnoreCase) >= 0)
                    inSkipped = true;
                continue;
            }

            // 跳过区结束后紧跟的是“Patched game code”等普通警告区，
            // 不能把那些区域的模组也当成加载失败。
            if (body.IndexOf("Patched game code", StringComparison.OrdinalIgnoreCase) >= 0 ||
                body.IndexOf("Mods loaded and ready", StringComparison.OrdinalIgnoreCase) >= 0 ||
                body.IndexOf("Type 'help' for help", StringComparison.OrdinalIgnoreCase) >= 0)
                break;

            var match = Regex.Match(body, @"^\s*[-*•]\s+(.+)$");
            if (!match.Success)
                continue;

            var detail = match.Groups[1].Value.Trim();
            if (detail.Length == 0)
                continue;

            var issue = SplitIssue(detail);
            var key = issue.Name + "\n" + issue.Reason;
            if (issue.Name.Length > 0 && seen.Add(key))
                issues.Add(issue);
        }

        return issues;
    }

    static List<ModIssue> ParseSaveIssues(string log)
    {
        var issues = new List<ModIssue>();
        if (string.IsNullOrEmpty(log))
            return issues;

        var seen = new HashSet<string>();
        foreach (var raw in log.Split('\n'))
        {
            var body = StripLogPrefix(raw).Trim();
            if (body.Length == 0)
                continue;

            var lower = body.ToLowerInvariant();
            var saveError =
                lower.Contains("failed to save mod data") ||
                lower.Contains("failed to save data for") ||
                lower.Contains("couldn't save mod data") ||
                lower.Contains("could not save mod data") ||
                lower.Contains("error occurred while saving mod data");

            // SMAPI 4.x 不同版本/不同 mod 的保存错误文案不统一，
            // 用“mod + save + 失败类词”兜底，避免漏报。
            if (!saveError && lower.Contains("mod") && lower.Contains("save"))
            {
                saveError =
                    lower.Contains("failed to save") ||
                    lower.Contains("couldn't save") ||
                    lower.Contains("could not save") ||
                    lower.Contains("unable to save") ||
                    lower.Contains("save failed") ||
                    lower.Contains("error saving") ||
                    lower.Contains("exception while saving");
            }

            if (!saveError)
                continue;

            var name = ExtractSaveModName(body);
            var issue = new ModIssue(name, body);
            var key = issue.Name + "\n" + issue.Reason;
            if (issue.Name.Length > 0 && seen.Add(key))
                issues.Add(issue);
        }

        return issues;
    }

    static string ExtractSaveModName(string body)
    {
        var match = Regex.Match(body,
            @"(?:failed to save (?:mod )?data(?: for)?|couldn't save (?:mod )?data(?: for)?|could not save (?:mod )?data(?: for)?|error occurred while saving (?:mod )?data(?: for)?)\s*[,:\-]?\s*(?:the\s+)?['""]?([^'"".,:;]+)",
            RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var name = match.Groups[1].Value.Trim();
            if (name.Length > 0 && !name.Equals("mod", StringComparison.OrdinalIgnoreCase))
                return name;
        }

        // 兜底：整行作为提示内容，至少让用户看到是哪个模组/哪条日志。
        return body.Trim();
    }

    static ModIssue SplitIssue(string detail)
    {
        var because = detail.IndexOf(" because ", StringComparison.OrdinalIgnoreCase);
        if (because > 0)
            return new ModIssue(detail.Substring(0, because), detail.Substring(because + 9));

        var becauseColon = detail.IndexOf(": because ", StringComparison.OrdinalIgnoreCase);
        if (becauseColon > 0)
            return new ModIssue(detail.Substring(0, becauseColon), detail.Substring(becauseColon + 2));

        return new ModIssue(detail, "");
    }

    static string StripLogPrefix(string line)
    {
        var text = line.Trim();
        if (!text.StartsWith("["))
            return text;

        var close = text.IndexOf(']');
        if (close < 0)
            return text;
        return text.Substring(close + 1).Trim();
    }

    static bool ShowIssues(Activity activity, string title, string intro,
        List<ModIssue> issues)
    {
        if (dialogVisible)
            return false;

        // 在调用线程先占位，避免后台每 2 秒检查时把同一个保存错误重复弹出来。
        dialogVisible = true;
        var message = BuildMessage(intro, issues);
        activity.RunOnUiThread(() =>
        {
            if (activity.IsFinishing || activity.IsDestroyed)
            {
                dialogVisible = false;
                return;
            }

            try
            {
                var dialog = new HamioDialog.Builder(activity)
                    .SetTitle(title)
                    .SetMessage(message)
                    .SetCancelable(true)
                    .SetNegativeButton(LanguageManager.T("确定"), (s, e) => { })
                    .SetPositiveButton(LanguageManager.T("豆包AI分析"), (s, e) => AnalyzeWithDoubao(activity))
                    .Create();
                dialog.DismissEvent += (s, e) => dialogVisible = false;
                dialog.Show();
            }
            catch (Exception ex)
            {
                dialogVisible = false;
                Console.WriteLine("ModIssueWatcher show dialog failed: " + ex);
            }
        });
        return true;
    }

    static async void AnalyzeWithDoubao(Activity activity)
    {
        try
        {
            bool copied = await LogParser.PrepareForDoubaoAsync(activity);
            if (copied)
            {
                ToastNotifyTool.Notify(LanguageManager.T("SMAPI 完整日志已复制，正在打开豆包..."));
                activity.RunOnUiThread(() => OpenDoubao(activity));
            }
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "豆包 AI 分析");
        }
    }

    static void OpenDoubao(Activity activity)
    {
        try
        {
            var intent = new Intent(Intent.ActionView,
                Android.Net.Uri.Parse("https://www.doubao.com/chat/"));
            intent.AddCategory(Intent.CategoryBrowsable);
            intent.AddFlags(ActivityFlags.NewTask);
            activity.StartActivity(intent);
        }
        catch (ActivityNotFoundException)
        {
            ToastNotifyTool.Notify(LanguageManager.T("没有找到浏览器，请手动打开豆包"));
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "豆包 AI 分析");
        }
    }

    static string BuildMessage(string intro, List<ModIssue> issues)
    {
        var sb = new StringBuilder();
        sb.AppendLine(LanguageManager.T(intro));
        sb.AppendLine();
        foreach (var issue in issues)
        {
            sb.Append("• ").AppendLine(issue.Name);
            if (!string.IsNullOrWhiteSpace(issue.Reason) &&
                !string.Equals(issue.Reason, issue.Name, StringComparison.OrdinalIgnoreCase))
                sb.Append("   ").AppendLine(issue.Reason);
        }
        return sb.ToString().TrimEnd();
    }
}
