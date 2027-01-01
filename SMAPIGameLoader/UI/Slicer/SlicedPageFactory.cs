using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Text.Method;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using SMAPIGameLoader.Game;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.Tool;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace SMAPIGameLoader.UI;

/// <summary>
/// Frost 透窗内嵌整页 / 弹层内容工厂（版本、整合包、日志、性能与锁帧）。
/// 全部沿用半透玻璃药丸 + 白字浮层，日志复制与导出保证全量不截断。
/// </summary>
internal static class SlicedPageFactory
{
    static LinearLayout.LayoutParams RowLp(Activity act, int topDp = 0, int bottomDp = 0)
    {
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = SlicerKit.Dp(act, topDp);
        lp.BottomMargin = SlicerKit.Dp(act, bottomDp);
        return lp;
    }

    static TextView SectionTitle(Activity act, string s, int topDp = 14)
    {
        var tv = FrostKit.Text(act, LanguageManager.T(s), 14f, FrostKit.Ink, true);
        tv.SetPadding(SlicerKit.Dp(act, 2), 0, 0, 0);
        return tv;
    }

    static string FormatBytes(long b)
    {
        if (b <= 0) return "0 KB";
        if (b < 1024 * 1024) return (b / 1024.0).ToString("0.0") + " KB";
        return (b / 1024.0 / 1024.0).ToString("0.00") + " MB";
    }

    static string ReadFullTextShared(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs, Encoding.UTF8, true);
        return sr.ReadToEnd();
    }

    // ==================== 版本管理 ====================

    public static void BuildVersionRows(Activity act, LinearLayout container)
    {
        bool land = UiKit.IsLandscape(act);
        const string intro = "每个版本独立保存模组与存档；SMAPI 统一锁定 NRT 4.5.2.6 内核，切换版本不会改变内核。";
        const string bundleNote = "整合包导入后会成为独立的版本目录，不会改动 NRT 4.5.2.6 内核；导出的整合包也始终使用锁定的内核版本。";

        if (!land)
            container.AddView(FrostKit.SoftNote(act, intro), RowLp(act, 0, 8));

        LinearLayout versionCol;
        LinearLayout sideCol = null;
        if (land)
        {
            // 横屏双栏：左「全部版本 + 新建」，右「整合包」，避免卡片被拉成整屏宽
            var cols = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            container.AddView(cols, RowLp(act, 0, 0));

            versionCol = new LinearLayout(act) { Orientation = Orientation.Vertical };
            cols.AddView(versionCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1.02f));

            sideCol = new LinearLayout(act) { Orientation = Orientation.Vertical };
            var slp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            slp.LeftMargin = SlicerKit.Dp(act, 16);
            cols.AddView(sideCol, slp);

            versionCol.AddView(SectionTitle(act, "全部版本", 0), RowLp(act, 0, 6));
        }
        else
        {
            versionCol = container;
            versionCol.AddView(SectionTitle(act, "全部版本", 8), RowLp(act, 8, 6));
        }

        var listHost = new LinearLayout(act) { Orientation = Orientation.Vertical };
        versionCol.AddView(listHost, RowLp(act, 0, land ? 6 : 8));
        RebuildVersionList(act, listHost);

        var createBtn = FrostKit.PillButton(act, "＋ 新建版本", true, 48f, 13.5f);
        createBtn.Gravity = GravityFlags.Center;
        createBtn.Click += (s, e) => ShowCreateVersionDialog(act, listHost);
        var createLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, 48));
        createLp.TopMargin = SlicerKit.Dp(act, land ? 2 : 4);
        createLp.BottomMargin = SlicerKit.Dp(act, land ? 0 : 10);
        versionCol.AddView(createBtn, createLp);

        var bundleRow = new LinearLayout(act) { Orientation = Orientation.Horizontal };
        var importBtn = FrostKit.PillButton(act, "导入整合包", false, 46f, 12.5f, Resource.Drawable.ic_action_download);
        importBtn.Gravity = GravityFlags.Center;
        importBtn.Click += (s, e) =>
        {
            SlicerMotion.CloseStackImmediate();
            try { VersionBundleDialog.ShowImport(act); }
            catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("打开整合包导入失败")); }
        };
        var exportBtn = FrostKit.PillButton(act, "导出整合包", false, 46f, 12.5f, Resource.Drawable.ic_action_file);
        exportBtn.Gravity = GravityFlags.Center;
        exportBtn.Click += (s, e) =>
        {
            try { VersionBundleDialog.ShowExport(act); }
            catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("打开整合包导出失败")); }
        };
        bundleRow.AddView(importBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 46), 1f));
        bundleRow.AddView(exportBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 46), 1f)
        { LeftMargin = SlicerKit.Dp(act, 10) });

        if (land)
        {
            sideCol.AddView(FrostKit.SoftNote(act, intro), RowLp(act, 0, 8));
            sideCol.AddView(SectionTitle(act, "整合包", 2), RowLp(act, 2, 6));
            sideCol.AddView(bundleRow, RowLp(act, 0, 6));
            sideCol.AddView(FrostKit.SoftNote(act, bundleNote), RowLp(act, 4, 0));
        }
        else
        {
            container.AddView(SectionTitle(act, "整合包", 10), RowLp(act, 10, 6));
            container.AddView(bundleRow, RowLp(act, 0, 6));
            container.AddView(FrostKit.SoftNote(act, bundleNote), RowLp(act, 4, 0));
        }
    }

    static void ShowCreateVersionDialog(Activity act, LinearLayout listHost)
    {
        FrostKit.ShowInputDialog(act, "新建独立版本", "输入版本名称（如：美化包 / 联机档）", "", false, name =>
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name)) name = LanguageManager.T("新建版本");
                var created = VersionManager.Create(name);
                RebuildVersionList(act, listHost);
                string disp = LanguageManager.VersionDisplayName(created?.Name);
                Toast.MakeText(act, LanguageManager.T("已创建版本「{0}」", disp), ToastLength.Short)?.Show();
            }
            catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("创建版本失败")); }
        });
    }

    static void RebuildVersionList(Activity act, LinearLayout listHost)
    {
        if (listHost == null || act.IsFinishing) return;
        bool land = UiKit.IsLandscape(act);
        listHost.RemoveAllViews();
        var profiles = VersionManager.Profiles?.ToList() ?? new System.Collections.Generic.List<VersionProfile>();
        foreach (var p in profiles)
        {
            var captured = p;
            bool active = VersionManager.IsActive(p);

            var card = new LinearLayout(act) { Orientation = Orientation.Vertical };
            card.SetPadding(SlicerKit.Dp(act, 12), SlicerKit.Dp(act, land ? 9 : 11),
                SlicerKit.Dp(act, 12), SlicerKit.Dp(act, land ? 9 : 11));
            card.Background = FrostKit.Glass(act, 18f, active ? 122 : 94,
                active ? Color.Rgb(44, 104, 182) : (Color?)null);

            var top = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            top.SetGravity(GravityFlags.CenterVertical);
            top.AddView(FrostKit.IconBox(act, Resource.Drawable.ic_action_layers, land ? 34f : 34f),
                new LinearLayout.LayoutParams(SlicerKit.Dp(act, 34), SlicerKit.Dp(act, 34)));

            var col = new LinearLayout(act) { Orientation = Orientation.Vertical };
            col.SetPadding(SlicerKit.Dp(act, 10), 0, SlicerKit.Dp(act, 6), 0);
            var nameTv = FrostKit.Text(act, LanguageManager.VersionDisplayName(p.Name), land ? 13.5f : 14f, FrostKit.Ink, true);
            nameTv.SetSingleLine(true);
            nameTv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            col.AddView(nameTv);
            var statsTv = FrostKit.Text(act, LanguageManager.T("正在统计…"), 10.5f, FrostKit.InkSub);
            statsTv.SetSingleLine(true);
            statsTv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            statsTv.SetPadding(0, SlicerKit.Dp(act, 2), 0, 0);
            col.AddView(statsTv);
            top.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            TextView actionBtn;
            if (active)
            {
                actionBtn = FrostKit.PillButton(act, "当前使用", false, 32f, 10.5f);
                actionBtn.SetTextColor(UiKit.AccentDeep);
            }
            else
            {
                actionBtn = FrostKit.PillButton(act, "切换", true, 32f, 11f);
                actionBtn.Click += (s, e) =>
                {
                    actionBtn.Text = LanguageManager.T("切换中…");
                    actionBtn.Enabled = false;
                    Task.Run(() =>
                    {
                        try { VersionManager.SwitchTo(captured); }
                        catch (Exception ex)
                        {
                            act.RunOnUiThread(() => ErrorDialogTool.Show(ex, LanguageManager.T("切换版本失败")));
                        }
                        act.RunOnUiThread(() =>
                        {
                            if (!act.IsFinishing) RebuildVersionList(act, listHost);
                        });
                    });
                };
            }

            TextView MakeOpsButton(string text, bool danger)
            {
                var b = FrostKit.Text(act, LanguageManager.T(text), 11f,
                    danger ? Color.Rgb(210, 58, 58) : FrostKit.InkSub, true);
                b.Gravity = GravityFlags.Center;
                b.SetSingleLine(true);
                b.SetPadding(SlicerKit.Dp(act, 11), 0, SlicerKit.Dp(act, 11), 0);
                b.Background = FrostKit.RippleGlass(act, 15f, 120,
                    danger ? Color.Rgb(120, 36, 48) : (Color?)null);
                b.Clickable = true;
                b.Focusable = true;
                return b;
            }

            void DoRename()
            {
                FrostKit.ShowInputDialog(act, "重命名版本", "版本名称", captured.Name, false, name =>
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(name)) VersionManager.Rename(captured, name);
                        RebuildVersionList(act, listHost);
                    }
                    catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("重命名失败")); }
                });
            }

            void DoDelete()
            {
                string msg = LanguageManager.T("确定删除版本「{0}」及其独立模组与存档吗？此操作不可恢复。",
                    LanguageManager.VersionDisplayName(captured.Name));
                FrostKit.ShowConfirmDialog(act, "删除版本", msg, LanguageManager.T("删除"), true, () =>
                {
                    try
                    {
                        VersionManager.Delete(captured);
                        RebuildVersionList(act, listHost);
                    }
                    catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("删除失败")); }
                });
            }

            if (land)
            {
                // 横屏单行紧凑卡：右侧依次「重命名 / 删除 / 切换或当前使用」，卡片更矮、一屏能放更多版本
                var ops = new LinearLayout(act) { Orientation = Orientation.Horizontal };
                ops.SetGravity(GravityFlags.CenterVertical);
                var rename = MakeOpsButton("重命名", false);
                rename.Click += (s, e) => DoRename();
                ops.AddView(rename, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, SlicerKit.Dp(act, 30)));
                if (!active)
                {
                    var del = MakeOpsButton("删除版本", true);
                    del.Click += (s, e) => DoDelete();
                    var dlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WrapContent, SlicerKit.Dp(act, 30));
                    dlp.LeftMargin = SlicerKit.Dp(act, 6);
                    ops.AddView(del, dlp);
                }
                var alp = new LinearLayout.LayoutParams(SlicerKit.Dp(act, active ? 78 : 62), SlicerKit.Dp(act, 30));
                alp.LeftMargin = SlicerKit.Dp(act, 8);
                ops.AddView(actionBtn, alp);
                top.AddView(ops, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                card.AddView(top, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
            else
            {
                top.AddView(actionBtn, new LinearLayout.LayoutParams(
                    SlicerKit.Dp(act, active ? 76 : 62), SlicerKit.Dp(act, 32)));
                card.AddView(top);

                var ops = new LinearLayout(act) { Orientation = Orientation.Horizontal };
                var rename = MakeOpsButton("重命名", false);
                rename.Background = FrostKit.RippleGlass(act, 13f, 74);
                rename.Click += (s, e) => DoRename();
                ops.AddView(rename, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, SlicerKit.Dp(act, 28)));

                if (!active)
                {
                    var del = MakeOpsButton("删除版本", true);
                    del.Background = FrostKit.RippleGlass(act, 13f, 74, Color.Rgb(120, 36, 48));
                    del.Click += (s, e) => DoDelete();
                    var dlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WrapContent, SlicerKit.Dp(act, 28));
                    dlp.LeftMargin = SlicerKit.Dp(act, 8);
                    ops.AddView(del, dlp);
                }
                var olp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, 28));
                olp.LeftMargin = SlicerKit.Dp(act, 44);
                olp.TopMargin = SlicerKit.Dp(act, 8);
                card.AddView(ops, olp);
            }

            listHost.AddView(card, RowLp(act, 0, land ? 8 : 8));

            Task.Run(() =>
            {
                string text;
                try
                {
                    int mc = VersionManager.CountMods(captured);
                    int sc = VersionManager.CountSaves(captured);
                    text = LanguageManager.T("模组 {0} 个 · 存档 {1} 个 · SMAPI 4.5.2.6", mc, sc);
                }
                catch { text = "SMAPI 4.5.2.6"; }
                act.RunOnUiThread(() => { try { statsTv.Text = text; } catch { } });
            });
        }
    }

    public static void BuildBundleRows(Activity act, LinearLayout container)
    {
        container.AddView(FrostKit.SoftNote(act, "整合包在独立版本中安装与导出，SMAPI 内核统一锁定 NRT 4.5.2.6。"), RowLp(act, 0, 10));
        container.AddView(FrostKit.GlassRow(act, "导入整合包",
            "从 ZIP 整合包创建/更新独立版本（自动跳过包内 SMAPI 内核）", Resource.Drawable.ic_action_download,
            () =>
            {
                SlicerMotion.CloseStackImmediate();
                VersionBundleDialog.ShowImport(act);
            }), RowLp(act, 0, 10));
        container.AddView(FrostKit.GlassRow(act, "导出整合包",
            "把当前版本或选定版本的模组与配置打包分享", Resource.Drawable.ic_action_file,
            () => VersionBundleDialog.ShowExport(act)), RowLp(act, 0, 10));
        container.AddView(FrostKit.GlassRow(act, "管理全部版本",
            "切换、新建、重命名或清理版本目录", Resource.Drawable.ic_action_layers,
            () => SlicerMotion.PushPage(act, "版本管理", "独立模组与存档",
                rows => BuildVersionRows(act, rows))), RowLp(act, 0, 0));
    }

    // ==================== 日志诊断（全量不截断） ====================

    public static void BuildLogRows(Activity act, LinearLayout container)
    {
        bool land = UiKit.IsLandscape(act);
        const string intro = "SMAPI 已锁定 4.5.2.6。复制、导出与诊断包始终使用完整日志原文，不截断。";

        if (!land)
            container.AddView(FrostKit.SoftNote(act, intro), RowLp(act, 0, 10));

        LinearLayout logCol;
        LinearLayout sideCol = null;
        if (land)
        {
            // 横屏双栏：左「日志列表」，右「诊断与分享」操作区
            var cols = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            container.AddView(cols, RowLp(act, 0, 0));

            logCol = new LinearLayout(act) { Orientation = Orientation.Vertical };
            cols.AddView(logCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1.02f));

            sideCol = new LinearLayout(act) { Orientation = Orientation.Vertical };
            var slp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            slp.LeftMargin = SlicerKit.Dp(act, 16);
            cols.AddView(sideCol, slp);

            logCol.AddView(SectionTitle(act, "选择日志查看", 0), RowLp(act, 0, 6));
        }
        else
        {
            logCol = container;
            logCol.AddView(SectionTitle(act, "选择日志查看", 4), RowLp(act, 4, 6));
        }

        AddLogSourceRow(act, logCol, "SMAPI 当前日志", "本次游戏运行的完整日志", Resource.Drawable.ic_action_file,
            LogParser.SmapiLogPath, "SMAPI-当前日志");
        AddLogSourceRow(act, logCol, "SMAPI 上一次日志", "上一次运行的完整 SMAPI 日志", Resource.Drawable.ic_action_doc,
            LogParser.PreviousSmapiLogPath, "SMAPI-上一次日志");
        AddLogSourceRow(act, logCol, "启动器运行日志", "HamioGate 启动、下载与安装日志", Resource.Drawable.ic_action_layers,
            LogParser.AppLauncherLogPath, "启动器日志");

        var actionHost = land ? sideCol : container;
        actionHost.AddView(SectionTitle(act, "诊断与分享", land ? 2 : 10), RowLp(act, land ? 2 : 10, 6));

        try
        {
            var aiLogRow = FrostKit.GlassRow(act, "AI 分析 SMAPI 日志",
                "本地规则秒查跳过与报错，一键让 AI 流式分析",
                Resource.Drawable.ic_ai_sparkle,
                () => SMAPIGameLoader.Ai.AiLogAnalyzerLauncher.Show(act),
                null, 58f);
            actionHost.AddView(aiLogRow, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            { BottomMargin = SlicerKit.Dp(act, 9) });
        }
        catch (Exception ex) { Console.WriteLine("AI log row err: " + ex); }

        var diagBtn = MakeDiagnosticButton(act);
        var diagLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, 48));
        diagLp.BottomMargin = SlicerKit.Dp(act, 9);
        actionHost.AddView(diagBtn, diagLp);

        var row2 = new LinearLayout(act) { Orientation = Orientation.Horizontal };
        var copyBtn = MakeCopyLogButton(act);
        var upBtn = MakeUploadLogButton(act);
        row2.AddView(copyBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 44), 1f));
        row2.AddView(upBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 44), 1f)
        { LeftMargin = SlicerKit.Dp(act, 10) });
        actionHost.AddView(row2, RowLp(act, 0, 0));

        if (land)
            actionHost.AddView(FrostKit.SoftNote(act, intro), RowLp(act, 12, 0));
    }

    static TextView MakeDiagnosticButton(Activity act)
    {
        var diagBtn = FrostKit.PillButton(act, "导出完整诊断包 ZIP", true, 48f, 13.5f);
        diagBtn.Gravity = GravityFlags.Center;
        diagBtn.Click += async (s, e) =>
        {
            if (!diagBtn.Enabled) return;
            diagBtn.Enabled = false;
            diagBtn.Text = LanguageManager.T("正在打包…");
            string result;
            try { result = await LogParser.ExportDiagnosticZipAsync(); }
            catch (Exception ex) { result = "导出失败：" + ex.Message; }
            diagBtn.Enabled = true;
            diagBtn.Text = LanguageManager.T("导出完整诊断包 ZIP");
            Toast.MakeText(act, result, ToastLength.Long)?.Show();
        };
        return diagBtn;
    }

    static TextView MakeCopyLogButton(Activity act)
    {
        var copyBtn = FrostKit.PillButton(act, "复制 SMAPI 日志", false, 44f, 12.5f);
        copyBtn.Gravity = GravityFlags.Center;
        copyBtn.Click += async (s, e) =>
        {
            try { await LogParser.CopySMAPILogToClipboardAsync(); }
            catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("复制失败")); }
        };
        return copyBtn;
    }

    static TextView MakeUploadLogButton(Activity act)
    {
        var upBtn = FrostKit.PillButton(act, "上传 smapi.io", false, 44f, 12.5f);
        upBtn.Gravity = GravityFlags.Center;
        upBtn.Click += (s, e) => LogParser.OnClickUploadLog(null, EventArgs.Empty);
        return upBtn;
    }

    static void AddLogSourceRow(Activity act, LinearLayout container, string title, string subtitle,
        int iconRes, string path, string exportName)
    {
        TextView statBadge = null;
        var row = FrostKit.GlassRow(act, title, subtitle, iconRes, () =>
        {
            OpenLogViewerSheet(act, title, path, exportName);
        }, right =>
        {
            statBadge = FrostKit.Text(act, "…", 10f, FrostKit.InkMuted);
            right.AddView(statBadge);
            right.SetPadding(SlicerKit.Dp(act, 6), 0, 0, 0);
        });
        container.AddView(row, RowLp(act, 0, 9));

        Task.Run(() =>
        {
            string sizeText;
            string subText = LanguageManager.T(subtitle);
            try
            {
                if (File.Exists(path))
                {
                    var st = LogParser.GetFileStats(path);
                    sizeText = FormatShortSize(path);
                    subText = $"{FormatBytes(st.Bytes)} · {st.LastWrite:MM-dd HH:mm} · W{st.Warns}/E{st.Errors}";
                }
                else { sizeText = LanguageManager.T("未生成"); subText = LanguageManager.T("暂无文件（进游戏后生成）"); }
            }
            catch { sizeText = ""; }
            var finalSub = subText;
            act.RunOnUiThread(() =>
            {
                try
                {
                    if (statBadge != null) statBadge.Text = sizeText;
                    // 同时把副标更新为统计详情（GlassRow 第 2 个 child 为 col 列，col 第 2 个为副标）
                    if (row.ChildCount > 1 && row.GetChildAt(1) is ViewGroup col && col.ChildCount >= 2 &&
                        col.GetChildAt(1) is TextView subTv)
                        subTv.Text = finalSub;
                }
                catch { }
            });
        });
    }

    static string FormatShortSize(string path)
    {
        try
        {
            if (!File.Exists(path)) return LanguageManager.T("未生成");
            long b = new FileInfo(path).Length;
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0") + "KB";
            return (b / 1024.0 / 1024.0).ToString("0.0") + "MB";
        }
        catch { return ""; }
    }

    static void OpenLogViewerSheet(Activity act, string title, string path, string exportName)
    {
        string localTitle = LanguageManager.T(title);
        SlicerMotion.SheetToPage(act, localTitle, LanguageManager.T("全量日志不截断 · 预览与导出分离"), () =>
        {
            var c = new LinearLayout(act) { Orientation = Orientation.Vertical };
            c.AddView(FrostKit.Text(act, LanguageManager.T("正在展开日志查看器…"), 12.5f, FrostKit.Ink, true));
            c.AddView(FrostKit.Text(act, Path.GetFileName(path), 10.5f, FrostKit.InkSub));
            return c;
        }, rows =>
        {
            var statusTv = FrostKit.Text(act, LanguageManager.T("正在读取预览…"), 11f, FrostKit.InkSub);
            rows.AddView(statusTv, RowLp(act, 0, 8));

            var logView = new TextView(act);
            logView.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
            logView.SetTextColor(Color.Rgb(36, 52, 74));
            logView.Typeface = Typeface.Monospace;
            logView.SetPadding(SlicerKit.Dp(act, 11), SlicerKit.Dp(act, 10), SlicerKit.Dp(act, 11), SlicerKit.Dp(act, 10));
            logView.Background = FrostKit.Glass(act, 14f, 152);
            logView.VerticalScrollBarEnabled = true;
            logView.MovementMethod = ScrollingMovementMethod.Instance;
            logView.SetTextIsSelectable(true);
            logView.Text = LanguageManager.T("正在加载…");
            rows.AddView(logView, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, 280)));

            Task.Run(() =>
            {
                string preview;
                try { preview = File.Exists(path) ? LogParser.ReadTailPreview(path, 180000) : LanguageManager.T("（日志文件尚未生成，启动游戏后会产生日志）"); }
                catch (Exception ex) { preview = LanguageManager.T("读取失败：{0}", ex.Message); }
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        logView.Text = preview;
                        statusTv.Text = File.Exists(path)
                            ? LanguageManager.T("默认显示末尾 180KB 预览（大小 {0}）· 点「全量预览」载入全文", FormatShortSize(path))
                            : LanguageManager.T("日志尚未生成");
                    }
                    catch { }
                });
            });

            var r1 = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            var fullBtn = FrostKit.PillButton(act, "全量预览（完整载入）", true, 38f, 11.5f);
            fullBtn.Gravity = GravityFlags.Center;
            fullBtn.Click += (s, e) =>
            {
                statusTv.Text = LanguageManager.T("正在后台读取完整日志…");
                Task.Run(() =>
                {
                    string text;
                    string msg;
                    try
                    {
                        if (!File.Exists(path)) { text = LanguageManager.T("（日志文件尚未生成）"); msg = LanguageManager.T("文件不存在"); }
                        else
                        {
                            var info = new FileInfo(path);
                            if (info.Length > 12L * 1024 * 1024)
                            {
                                string notice = LanguageManager.T("超大日志预览保护：中间部分仅在预览中省略，「复制全量」「导出完整 txt」始终提供一字不差的完整日志");
                                text = ReadPartialHead(path, 3L * 1024 * 1024) +
                                    "\n\n========== [" + notice + "] ==========\n\n"
                                    + ReadTailText(path, 3L * 1024 * 1024);
                                msg = LanguageManager.T("完整日志 {0} 超过 12MB 预览安全线，当前显示首尾各 3MB；复制/导出仍为 100% 完整文件", FormatBytes(info.Length));
                            }
                            else
                            {
                                text = ReadFullTextShared(path);
                                msg = LanguageManager.T("已完整载入全文：{0} · {1} 字符", FormatBytes(info.Length), text.Length.ToString("N0"));
                            }
                        }
                    }
                    catch (Exception ex) { text = LanguageManager.T("读取失败：{0}", ex.Message); msg = LanguageManager.T("读取失败"); }
                    act.RunOnUiThread(() =>
                    {
                        try { logView.Text = text; statusTv.Text = msg; } catch { }
                    });
                });
            };
            var tailBtn = FrostKit.PillButton(act, "末尾 180KB", false, 38f, 11.5f);
            tailBtn.Gravity = GravityFlags.Center;
            tailBtn.Click += (s, e) =>
            {
                Task.Run(() =>
                {
                    string preview = "";
                    try { preview = File.Exists(path) ? LogParser.ReadTailPreview(path, 180000) : LanguageManager.T("（日志尚未生成）"); } catch { }
                    act.RunOnUiThread(() => { try { logView.Text = preview; statusTv.Text = LanguageManager.T("已切回末尾 180KB 快速预览"); } catch { } });
                });
            };
            r1.AddView(fullBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 38), 1.35f));
            r1.AddView(tailBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 38), 1f)
            { LeftMargin = SlicerKit.Dp(act, 8) });
            rows.AddView(r1, RowLp(act, 10, 8));

            var r2 = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            var copyAll = FrostKit.PillButton(act, "复制全量日志", false, 40f, 11.5f, Resource.Drawable.ic_action_copy);
            copyAll.Gravity = GravityFlags.Center;
            copyAll.Click += async (s, e) =>
            {
                copyAll.Enabled = false;
                statusTv.Text = LanguageManager.T("正在准备全量日志…");
                try
                {
                    if (!File.Exists(path)) { statusTv.Text = LanguageManager.T("日志文件尚未生成"); copyAll.Enabled = true; return; }
                    long len = new FileInfo(path).Length;
                    if (len <= 30L * 1024 * 1024)
                    {
                        string full = await Task.Run(() => ReadFullTextShared(path));
                        bool ok = await LogParser.CopyFullTextSmartAsync(full,
                            $"{exportName}_{DateTime.Now:yyyyMMdd_HHmmss}.txt", LanguageManager.T("日志已复制到剪贴板（未截断）"));
                        statusTv.Text = ok ? LanguageManager.T("已复制完整日志到剪贴板（若超大已自动导出完整 txt）") : LanguageManager.T("已导出完整日志文件");
                    }
                    else
                    {
                        string dest = await Task.Run(() => ExportFileHelper.SaveStreamToDownloads(
                            $"{exportName}_{DateTime.Now:yyyyMMdd_HHmmss}.txt", path));
                        statusTv.Text = LanguageManager.T("日志超过 30MB，已无损导出完整 txt：{0}", dest);
                        Toast.MakeText(act, LanguageManager.T("超大日志已完整导出到：{0}", dest), ToastLength.Long)?.Show();
                    }
                }
                catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("复制日志失败")); }
                copyAll.Enabled = true;
            };
            var exportBtn = FrostKit.PillButton(act, "导出完整 txt", false, 40f, 11.5f, Resource.Drawable.ic_action_folder);
            exportBtn.Gravity = GravityFlags.Center;
            exportBtn.Click += async (s, e) =>
            {
                exportBtn.Enabled = false;
                try
                {
                    string dest = await Task.Run(() => ExportFileHelper.SaveStreamToDownloads(
                        $"{exportName}_{DateTime.Now:yyyyMMdd_HHmmss}.txt", path));
                    FrostKit.ShowConfirmDialog(act, "完整日志已导出",
                        LanguageManager.T("已无损保存全部日志（未截断）到：") + "\n" + dest,
                        LanguageManager.T("确定"), false, null);
                }
                catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("导出日志失败")); }
                exportBtn.Enabled = true;
            };
            r2.AddView(copyAll, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 40), 1f));
            r2.AddView(exportBtn, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 40), 1f)
            { LeftMargin = SlicerKit.Dp(act, 8) });
            rows.AddView(r2, RowLp(act, 0, 6));
        });
    }

    static string ReadTailText(string path, long maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long start = Math.Max(0, fs.Length - maxBytes);
        fs.Seek(start, SeekOrigin.Begin);
        using var sr = new StreamReader(fs, Encoding.UTF8, true);
        return sr.ReadToEnd();
    }

    static string ReadPartialHead(string path, long bytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buf = new byte[bytes];
        int read = 0;
        while (read < bytes)
        {
            int n = fs.Read(buf, read, (int)Math.Min(bytes - read, 65536));
            if (n <= 0) break;
            read += n;
        }
        return Encoding.UTF8.GetString(buf, 0, read);
    }

    // ==================== 性能与锁帧（提示词 2 弹层长成整页） ====================

    public static void OpenPerformanceSheet(Activity act, Action onClosed = null)
    {
        if (act == null) return;
        SlicerMotion.SheetToPage(act, "性能与锁帧", "SMAPI 4.5.2.6 · 参数即时保存", () =>
        {
            var box = new LinearLayout(act) { Orientation = Orientation.Vertical };
            box.SetPadding(SlicerKit.Dp(act, 14), SlicerKit.Dp(act, 10), SlicerKit.Dp(act, 14), SlicerKit.Dp(act, 10));
            box.Background = FrostKit.Glass(act, 14f, 96);
            int cur = FpsSettings.FrameLimit;
            box.AddView(FrostKit.Text(act, cur <= 0 ? "当前：跟随内核默认帧率" : $"当前：锁定 {cur} FPS", 12.5f, FrostKit.Ink, true));
            box.AddView(FrostKit.Text(act, "正在展开完整性能面板…", 10.5f, FrostKit.InkSub));
            return box;
        }, rows =>
        {
            var fpsCard = new LinearLayout(act) { Orientation = Orientation.Vertical };
            fpsCard.SetPadding(SlicerKit.Dp(act, 14), SlicerKit.Dp(act, 12), SlicerKit.Dp(act, 14), SlicerKit.Dp(act, 12));
            fpsCard.Background = FrostKit.Glass(act, 18f, 96);

            var limitLabel = FrostKit.Text(act, "", 13.5f, FrostKit.Ink, true);
            fpsCard.AddView(limitLabel);
            var limitSub = FrostKit.Text(act, "填入 0–60 的整数：0 表示跟随默认，30/45/60 直接锁定帧率", 10.5f, FrostKit.InkSub);
            limitSub.SetPadding(0, SlicerKit.Dp(act, 3), 0, SlicerKit.Dp(act, 8));
            fpsCard.AddView(limitSub);

            void RefreshLabel()
            {
                int f = FpsSettings.FrameLimit;
                limitLabel.Text = f <= 0 ? "当前锁帧：默认（未限制）" : $"当前锁帧：{f} FPS";
            }
            RefreshLabel();

            var quickRow = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            int[] presets = { 0, 30, 45, 60 };
            string[] labels = { "默认 0", "30 帧", "45 帧", "60 帧" };
            for (int i = 0; i < presets.Length; i++)
            {
                int val = presets[i];
                var b = FrostKit.PillButton(act, labels[i], false, 34f, 11f);
                b.Gravity = GravityFlags.Center;
                b.Click += (s, e) =>
                {
                    ApplyFps(act, val);
                    RefreshLabel();
                };
                var lp = new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 34), 1f);
                if (i > 0) lp.LeftMargin = SlicerKit.Dp(act, 6);
                quickRow.AddView(b, lp);
            }
            fpsCard.AddView(quickRow);

            var inputRow = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            inputRow.SetGravity(GravityFlags.CenterVertical);
            var input = FrostKit.FrostInput(act, "输入 0-60 帧数", true, FpsSettings.FrameLimit.ToString());
            var applyBtn = FrostKit.PillButton(act, "应用锁帧", true, 44f, 12f);
            applyBtn.Click += (s, e) =>
            {
                if (!int.TryParse(input.Text, out int v))
                {
                    Toast.MakeText(act, "请输入 0–60 的数字", ToastLength.Short)?.Show();
                    return;
                }
                ApplyFps(act, v);
                input.Text = FpsSettings.FrameLimit.ToString();
                RefreshLabel();
            };
            inputRow.AddView(input, new LinearLayout.LayoutParams(0, SlicerKit.Dp(act, 44), 1f));
            inputRow.AddView(applyBtn, new LinearLayout.LayoutParams(SlicerKit.Dp(act, 104), SlicerKit.Dp(act, 44))
            { LeftMargin = SlicerKit.Dp(act, 10) });
            var irLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, 44));
            irLp.TopMargin = SlicerKit.Dp(act, 10);
            fpsCard.AddView(inputRow, irLp);
            rows.AddView(fpsCard, RowLp(act, 0, 10));

            rows.AddView(SectionTitle(act, "运行优化开关", 4), RowLp(act, 4, 6));
            AddPerfSwitch(act, rows, "抑制 TRACE 刷屏日志", "减少 Log 写入造成的抽帧，设置后立即生效", () => PerfSettings.SuppressTrace, v => PerfSettings.SuppressTrace = v, false);
            AddPerfSwitch(act, rows, "防卡顿追帧保护", "卡顿后限制一次性追帧步数，减少连锁卡顿", () => PerfSettings.CatchUpGuard, v => PerfSettings.CatchUpGuard = v, false);
            AddPerfSwitch(act, rows, "方向平滑同步", "平滑镜头转向时的帧间隔", () => PerfSettings.OrientationSync, v => PerfSettings.OrientationSync = v, false);
            AddPerfSwitch(act, rows, "独立游戏线程渲染", "下次进入游戏时生效；部分整合包若异常可关闭", () => PerfSettings.DedicatedGameThread, v => PerfSettings.DedicatedGameThread = v, false);
            AddPerfSwitch(act, rows, "显示实时帧率", "在屏幕角落显示 FPS 悬浮小字", () => FpsSettings.Enabled, v => FpsSettings.Enabled = v, true);

            var coreRow = FrostKit.GlassRow(act, "SMAPI 4.5.2.6 已锁定",
                "NRT 官方内核 · 不可切换、回退或从手机导入", Resource.Drawable.ic_slicer_lock,
                () => SMAPIInstaller.ShowLockedInfoDialog());
            rows.AddView(coreRow, RowLp(act, 12, 0));
        }, onClosed);
    }

    static void ApplyFps(Activity act, int value)
    {
        int v = Math.Max(0, Math.Min(60, value));
        FpsSettings.FrameLimit = v;
        FpsSettings.Save(act);
        try { FrameLimiter.Apply(); } catch { }
        FpsSettings.OverlayRefreshRequested?.Invoke();
        Toast.MakeText(act, v == 0 ? "已恢复跟随默认帧率" : $"已锁定 {v} FPS", ToastLength.Short)?.Show();
    }

    static void AddPerfSwitch(Activity act, LinearLayout rows, string title, string subtitle,
        Func<bool> getter, Action<bool> setter, bool isFps)
    {
        var sw = new SwitchCompat(act);
        UiKit.StyleSwitch(sw);
        sw.Checked = getter();
        bool ignore = false;
        sw.CheckedChange += (s, e) =>
        {
            if (ignore) return;
            try
            {
                setter(e.IsChecked);
                if (!isFps) PerfSettings.Save(act);
                else
                {
                    FpsSettings.Save(act);
                    FpsSettings.OverlayRefreshRequested?.Invoke();
                }
            }
            catch
            {
                ignore = true;
                sw.Checked = getter();
                ignore = false;
            }
        };

        var row = FrostKit.GlassRow(act, title, subtitle, 0, () => { sw.Checked = !sw.Checked; }, right =>
        {
            right.AddView(sw, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }, 62f);
        rows.AddView(row, RowLp(act, 0, 8));
    }
}
