using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Path = System.IO.Path;
using SMAPIGameLoader.Game;
using System.Text;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.Tool;
using System;
using System.IO;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 日志与诊断中心：把原先点一下就盲目复制全文的卡片改成可视化入口。
/// 支持预览（末尾轻量预览 / 按需全量预览），复制、导出、诊断包 zip 全部为 100% 原文。
/// </summary>
internal static class LogCenterDialog
{
    public static void Show(Activity activity)
    {
        if (activity == null || activity.IsFinishing) return;

        var dialog = new HamioDialog(activity);
        dialog.SetWideMode(true);
        dialog.SetTitle("日志与诊断");

        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);

        var hint = UiKit.Text(activity,
            "点卡片可查看日志内容与报错统计；复制和导出均为全量原文，不做长度截断。",
            10.5f, UiKit.TextMuted);
        hint.SetLineSpacing(0f, 1.25f);
        root.AddView(hint);

        AddLogEntryCard(activity, root,
            Resource.Drawable.ic_action_doc, "SMAPI 当前日志",
            LogParser.SmapiLogPath,
            "SMAPI-latest-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
            () => LogParser.GetFullSmapiLogText());

        AddLogEntryCard(activity, root,
            Resource.Drawable.ic_action_cycle, "SMAPI 上一次日志",
            LogParser.PreviousSmapiLogPath,
            "SMAPI-previous-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
            () => ReadExisting(LogParser.PreviousSmapiLogPath));

        AddLogEntryCard(activity, root,
            Resource.Drawable.ic_action_file, "启动器完整运行日志",
            null,
            "HamioGate-启动日志-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
            () => LogParser.GetFullAppLogText(),
            () => File.Exists(LogParser.AppLauncherLogPath)
                ? LogParser.GetFullAppLogText()
                : "尚未生成 launcher.log（新版内核会自动写入启动追踪；也可看下方软件运行日志汇总）。\n\n提示：可点下方「导出诊断包」获取完整 logcat、配置与模组体检报告。",
            appSummaryStats: true);

        dialog.SetCustomView(root);

        dialog.AddButton("导出诊断包", UiKit.TextGray, false, (_, _) =>
        {
            ToastNotifyTool.Notify("正在打包完整日志与模组体检报告…");
            Task.Run(async () =>
            {
                try
                {
                    var path = await LogParser.ExportDiagnosticZipAsync();
                    activity.RunOnUiThread(() =>
                    {
                        if (activity.IsFinishing) return;
                        new HamioDialog.Builder(activity)
                            .SetTitle("诊断包已导出")
                            .SetMessage("已包含全量 SMAPI 日志、上次日志、配置与模组体检报告（未删减）。\n\n保存位置：\n" + path)
                            .SetPositiveButton("好", (s, e) => { })
                            .Create().Show();
                    });
                }
                catch (Exception ex)
                {
                    ToastNotifyTool.Notify("打包失败：" + ex.Message);
                }
            });
        }, dismissAfter: false);

        dialog.AddButton("上传日志链接", UiKit.TextGray, false, (_, _) =>
        {
            LogParser.OnClickUploadLog(null, EventArgs.Empty);
        }, dismissAfter: false);

        dialog.AddButton("关闭", UiKit.AccentDeep, true, (_, _) => { }, dismissAfter: true);
        dialog.Show();
    }

    static void AddLogEntryCard(Activity activity, LinearLayout parent,
        int iconRes, string title, string filePath, string exportName,
        Func<string> fullLoader, Func<string> previewLoader = null, bool appSummaryStats = false)
    {
        var card = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        card.SetGravity(GravityFlags.CenterVertical);
        card.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 11),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 11));
        card.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 14f, UiKit.Stroke, 1f);
        card.Clickable = true;
        card.Focusable = true;
        UiKit.Pressable(card, 0.985f);

        card.AddView(UiKit.LineIconBadge(activity, iconRes, 34f),
            new LinearLayout.LayoutParams(UiKit.Dp(activity, 34), UiKit.Dp(activity, 34)));

        var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var textLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        textLp.LeftMargin = UiKit.Dp(activity, 11);
        card.AddView(texts, textLp);

        texts.AddView(UiKit.Text(activity, title, 12.5f, UiKit.TextMain, true));
        var sub = UiKit.Text(activity, "正在读取…", 10f, UiKit.TextMuted);
        sub.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        texts.AddView(sub);

        card.AddView(UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
            18f, UiKit.AccentDeep), new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 18), UiKit.Dp(activity, 18)));

        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiKit.Dp(activity, 9)
        };
        parent.AddView(card, lp);

        // 后台读取统计，不在主线程扫大文件
        Task.Run(() =>
        {
            string text = appSummaryStats ? BuildAppSummaryLine() : BuildFileStatsLine(filePath);
            activity.RunOnUiThread(() =>
            {
                if (activity.IsFinishing) return;
                sub.Text = text;
            });
        });

        card.Click += (_, _) => ShowLogViewer(activity, title, exportName,
            fullLoader, previewLoader, appSummaryStats, filePath);
    }

    static string ReadExisting(string path)
        => File.Exists(path) ? File.ReadAllText(path) : "文件不存在：\n" + path;

    static string BuildAppSummaryLine()
    {
        try
        {
            var stats = LogParser.GetFileStats(LogParser.AppLauncherLogPath);
            if (stats.Bytes > 0)
                return $"launcher.log {FormatSize(stats.Bytes)} · 点入查看完整运行日志";
        }
        catch { }
        return "汇总本进程 logcat 与 ErrorLogs · 点入查看";
    }

    static string BuildFileStatsLine(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return "暂无日志文件（启动一次游戏后生成）";
        var stats = LogParser.GetFileStats(path);
        return $"{FormatSize(stats.Bytes)} · WARN {stats.Warns} · ERROR {stats.Errors} · {stats.LastWrite:HH:mm:ss}";
    }

    static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1048576) return (bytes / 1024.0).ToString("F1") + " KB";
        return (bytes / 1048576.0).ToString("F2") + " MB";
    }

    static void ShowLogViewer(Activity activity, string title, string exportName,
        Func<string> fullLoader, Func<string> tailLoader, bool appSummaryStats, string filePath)
    {
        var dialog = new HamioDialog(activity);
        dialog.SetWideMode(true);
        dialog.UseOwnScrolling();
        dialog.SetTitle(title);

        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);

        var info = UiKit.Text(activity, "正在后台读取日志…", 10f, UiKit.TextMuted);
        info.SetSingleLine(true);
        info.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        root.AddView(info);

        var bar = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        var tailBtn = UiKit.Text(activity, "末尾预览（快）", 10.5f, UiKit.AccentDeep, true);
        tailBtn.Gravity = GravityFlags.Center;
        var fullBtn = UiKit.Text(activity, "全量预览", 10.5f, UiKit.TextMuted, true);
        fullBtn.Gravity = GravityFlags.Center;
        var bottomBtn = UiKit.Text(activity, "跳到底部", 10f, UiKit.TextGray, false);
        bottomBtn.Gravity = GravityFlags.Center;

        foreach (var v in new[] { tailBtn, fullBtn, bottomBtn })
        {
            v.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 10f, UiKit.Stroke, 1f);
            var vlp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 32), 1f);
            vlp.TopMargin = UiKit.Dp(activity, 8);
            vlp.RightMargin = UiKit.Dp(activity, 6);
            bar.AddView(v, vlp);
        }
        root.AddView(bar);

        int viewerHeight = Math.Max(UiKit.Dp(activity, 64),
            Math.Min(UiKit.Dp(activity, 360),
                activity.Resources.DisplayMetrics.HeightPixels - UiKit.Dp(activity, 212)));

        var scroll = new ScrollView(activity) { VerticalScrollBarEnabled = true };
        scroll.SetBackgroundColor(Color.Rgb(248, 251, 254));
        var textView = new TextView(activity)
        {
            TextSize = 10f,
            Typeface = Typeface.Monospace,
            Text = "读取中…"
        };
        textView.SetTextColor(Color.Rgb(38, 50, 66));
        textView.SetTextIsSelectable(true);
        textView.SetLineSpacing(0f, 1.18f);
        textView.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 10), UiKit.Dp(activity, 10));
        scroll.AddView(textView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var scrollLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, viewerHeight)
        {
            TopMargin = UiKit.Dp(activity, 8)
        };
        root.AddView(scroll, scrollLp);

        string cachedFull = null;
        bool showingFull = false;
        var exportSizeRef = "";

        Action styleBar = () =>
        {
            tailBtn.SetTextColor(showingFull ? UiKit.TextMuted : UiKit.AccentDeep);
            fullBtn.SetTextColor(showingFull ? UiKit.AccentDeep : UiKit.TextMuted);
        };

        tailBtn.Click += (_, _) =>
        {
            if (!showingFull) return;
            showingFull = false;
            styleBar();
            textView.Text = "正在读取末尾预览…";
            Task.Run(() =>
            {
                string tail;
                try
                {
                    tail = tailLoader != null ? tailLoader() :
                        (File.Exists(filePath) ? LogParser.ReadTailPreview(filePath) : "暂无文件");
                }
                catch (Exception ex) { tail = "读取失败：" + ex.Message; }
                activity.RunOnUiThread(() =>
                {
                    if (!dialog.IsShowing) return;
                    textView.Text = tail;
                    ScrollToEnd(scroll);
                });
            });
        };

        fullBtn.Click += (_, _) =>
        {
            if (cachedFull != null && showingFull) return;
            showingFull = true;
            styleBar();
            textView.Text = "正在读取全量日志（文件较大时请稍候）…";
            Task.Run(() =>
            {
                string full;
                try { full = cachedFull ?? fullLoader(); cachedFull = full; }
                catch (Exception ex) { full = "读取失败：" + ex.Message; }
                activity.RunOnUiThread(() =>
                {
                    if (!dialog.IsShowing) return;
                    textView.Text = full;
                    ScrollToEnd(scroll);
                });
            });
        };

        bottomBtn.Click += (_, _) => ScrollToEnd(scroll);

        // 首次后台加载统计 + 轻量末尾预览
        Task.Run(() =>
        {
            string statsLine;
            string tail;
            try
            {
                if (!appSummaryStats && !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
                {
                    var st = LogParser.GetFileStats(filePath);
                    exportSizeRef = FormatSize(st.Bytes);
                    statsLine = $"文件大小 {exportSizeRef} · WARN {st.Warns} · ERROR {st.Errors} · 文件完整保留，复制/导出绝不截断";
                    tail = LogParser.ReadTailPreview(filePath);
                }
                else
                {
                    tail = tailLoader != null ? tailLoader() : fullLoader();
                    exportSizeRef = (Encoding.UTF8.GetByteCount(tail) / 1024.0).ToString("F1") + " KB";
                    statsLine = $"当前内容约 {exportSizeRef} · 复制/导出均取完整日志源";
                }
            }
            catch (Exception ex)
            {
                tail = "读取日志失败：" + ex.Message;
                statsLine = "读取失败";
            }

            activity.RunOnUiThread(() =>
            {
                if (!dialog.IsShowing || activity.IsFinishing) return;
                info.Text = statsLine;
                textView.Text = tail;
                ScrollToEnd(scroll);
            });
        });

        dialog.SetCustomView(root);

        dialog.AddButton("复制全量", UiKit.AccentDeep, false, (_, _) =>
        {
            Task.Run(async () =>
            {
                try
                {
                    string text = await Task.Run(fullLoader);
                    await LogParser.CopyFullTextSmartAsync(text,
                        Path.ChangeExtension(exportName, null) + "-full.txt",
                        "完整日志已复制到剪贴板（未删减）");
                }
                catch (Exception ex)
                {
                    ToastNotifyTool.Notify("复制失败：" + ex.Message);
                }
            });
        }, dismissAfter: false);

        dialog.AddButton("导出全量", UiKit.TextGray, false, (_, _) =>
        {
            Task.Run(async () =>
            {
                try
                {
                    string text = await Task.Run(fullLoader);
                    var name = Path.GetFileNameWithoutExtension(exportName) + ".txt";
                    var path = await Task.Run(() =>
                        ExportFileHelper.SaveTextToDownloads(name, text));
                    ToastNotifyTool.Notify("已导出完整日志（未删减）：\n" + path, ToastLength.Long);
                }
                catch (Exception ex)
                {
                    ToastNotifyTool.Notify("导出失败：" + ex.Message);
                }
            });
        }, dismissAfter: false);

        dialog.AddButton("返回", UiKit.AccentDeep, true, (_, _) => { }, dismissAfter: true);
        dialog.Show();
        styleBar();
    }

    static void ScrollToEnd(ScrollView scroll)
    {
        scroll?.Post(() =>
        {
            try { scroll.FullScroll(FocusSearchDirection.Down); } catch { }
        });
    }
}
