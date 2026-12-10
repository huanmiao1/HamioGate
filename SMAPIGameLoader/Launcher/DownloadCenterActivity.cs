using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Path = System.IO.Path;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 下载列表：进行中显示 DownloadManager 的真实进度，完成/失败记录跨启动保留。
/// </summary>
[Activity(
    Label = "下载列表",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    Exported = false
)]
public class DownloadCenterActivity : AppCompatActivity
{
    LinearLayout listHost;
    TextView summaryView;
    Handler handler;
    string lastSignature = "";
    bool polling;

    public static void Start(Context context)
    {
        try
        {
            context.StartActivity(new Intent(context, typeof(DownloadCenterActivity)));
        }
        catch { }
    }

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);
        SetupWindow();
        BuildScreen();
        handler = new Handler(Looper.MainLooper);
        Refresh(true);
    }

    void SetupWindow()
    {
        Window.SetStatusBarColor(Color.Transparent);
        Window.SetNavigationBarColor(Color.Transparent);
        // 下载列表也走同一套 Window 壁纸层：自定义背景才能透到玻璃卡下面。
        Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));
        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller != null)
        {
            controller.AppearanceLightStatusBars = true;
            controller.AppearanceLightNavigationBars = true;
        }
        UiKit.ApplyStatusBarVisibility(this);
    }

    void BuildScreen()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.Background = UiKit.PageBackground(this);
        var topInset = UiKit.IsLandscape(this) ? 0 : UiKit.StatusBarHeight(this);
        root.SetPadding(0, topInset, 0, 0);

        var topBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.SetPadding(UiKit.Dp(this, 10), 0, UiKit.Dp(this, 10), 0);
        topBar.SetBackgroundColor(Color.Transparent);
        var back = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_back, 38f, false);
        back.Clickable = true;
        back.Focusable = true;
        back.Click += (s, e) => Finish();
        topBar.AddView(back, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 38), UiKit.Dp(this, 38)));

        var titleCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 10);
        topBar.AddView(titleCol, titleLp);
        titleCol.AddView(UiKit.Text(this, LanguageManager.T("下载列表"), 16f,
            UiKit.TextMain, true));
        summaryView = UiKit.Text(this, "", 10f, UiKit.TextMuted);
        titleCol.AddView(summaryView);

        var refresh = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_cycle, 32f, false);
        refresh.Clickable = true;
        refresh.Focusable = true;
        refresh.Click += (s, e) => Refresh(true);
        topBar.AddView(refresh, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 32), UiKit.Dp(this, 32)));

        var clear = UiKit.TextButton(this, LanguageManager.T("清理已完成"));
        clear.Click += (s, e) => ConfirmClear();
        var clearLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 34));
        clearLp.LeftMargin = UiKit.Dp(this, 4);
        topBar.AddView(clear, clearLp);
        var topBarGlass = GlassSurfaces.Wrap(this, topBar, 22f, 0.13f, 1.04f);
        var topBarLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 56));
        topBarLp.LeftMargin = UiKit.Dp(this, 12);
        topBarLp.RightMargin = UiKit.Dp(this, 12);
        topBarLp.TopMargin = UiKit.Dp(this, 6);
        topBarLp.BottomMargin = UiKit.Dp(this, 4);
        root.AddView(topBarGlass, topBarLp);

        // 下载线程设置：从「下载模组」页移到这里，跟下载记录放一起。
        var threadCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
        threadCard.SetPadding(UiKit.Dp(this, 14), UiKit.Dp(this, 10),
            UiKit.Dp(this, 14), UiKit.Dp(this, 6));
        var threadGlass = GlassSurfaces.Wrap(this, threadCard, 16f, 0.08f);

        var threadHeader = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        threadHeader.SetGravity(GravityFlags.CenterVertical);
        threadHeader.AddView(UiKit.Text(this, LanguageManager.T("下载线程"), 11.5f,
            UiKit.TextMain, true), new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var threadValue = UiKit.Text(this,
            LanguageManager.T("{0} 线程", NexusDownloadSettings.Threads),
            10.5f, UiKit.AccentDeep, true);
        threadHeader.AddView(threadValue);
        threadCard.AddView(threadHeader);

        var threadBar = new SeekBar(this);
        threadBar.Max = NexusDownloadSettings.MaxThreads - NexusDownloadSettings.MinThreads;
        threadBar.Progress = NexusDownloadSettings.Threads - NexusDownloadSettings.MinThreads;
        var barAccent = Android.Content.Res.ColorStateList.ValueOf(UiKit.AccentDeep);
        threadBar.ProgressTintList = barAccent;
        threadBar.ThumbTintList = barAccent;
        threadBar.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Stroke);
        threadCard.AddView(threadBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 34)));

        var threadHint = UiKit.Text(this,
            LanguageManager.T("默认 60，可调 1–128；服务器不支持分段时自动回退单线程。"),
            9f, UiKit.TextMuted);
        threadCard.AddView(threadHint);

        threadBar.ProgressChanged += (s2, e2) =>
        {
            if (!e2.FromUser) return;
            threadValue.Text = LanguageManager.T("{0} 线程",
                e2.Progress + NexusDownloadSettings.MinThreads);
        };
        threadBar.StopTrackingTouch += (s2, e2) =>
        {
            NexusDownloadSettings.Threads =
                threadBar.Progress + NexusDownloadSettings.MinThreads;
            threadValue.Text = LanguageManager.T("{0} 线程", NexusDownloadSettings.Threads);
        };
        var threadLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        threadLp.LeftMargin = UiKit.Dp(this, 18);
        threadLp.RightMargin = UiKit.Dp(this, 18);
        threadLp.TopMargin = UiKit.Dp(this, 8);
        threadLp.BottomMargin = UiKit.Dp(this, 4);
        root.AddView(threadGlass, threadLp);

        var scroll = new ScrollView(this);
        scroll.VerticalScrollBarEnabled = false;
        listHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        listHost.SetPadding(UiKit.Dp(this, 18), UiKit.Dp(this, 10),
            UiKit.Dp(this, 18), UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 20));
        scroll.AddView(listHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(UiKit.Constrain(this, root));
    }

    protected override void OnResume()
    {
        base.OnResume();
        UiKit.ApplyStatusBarVisibility(this);
        Refresh(true);
        StartPolling();
    }

    protected override void OnPause()
    {
        polling = false;
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        polling = false;
        handler?.RemoveCallbacksAndMessages(null);
        base.OnDestroy();
    }

    void StartPolling()
    {
        if (polling || handler == null) return;
        polling = true;
        _ = Task.Run(() => DownloadActions.RepairCorruptCompletedDownloads());
        handler.PostDelayed(PollTick, 350);
    }

    void PollTick()
    {
        if (!polling) return;
        try
        {
            var manager = (DownloadManager)GetSystemService(DownloadService);
            ReconcileCustomDownloads();
            RepairCrossDeviceFinalization();
            foreach (var item in NexusDownloadStore.List())
            {
                if (item.ManagerId < 0)
                {
                    if (item.Status == NexusDownloadStatus.Completed &&
                        (!string.IsNullOrWhiteSpace(item.InstallTargetPath) ||
                         !string.IsNullOrWhiteSpace(item.SaveUri)) &&
                        !item.FinalizeStarted)
                        _ = DownloadActions.FinalizeAfterDownloadAsync(this, item);
                    continue;
                }
                if (item.Status == NexusDownloadStatus.Completed ||
                    item.Status == NexusDownloadStatus.Failed ||
                    item.Status == NexusDownloadStatus.Installed ||
                    item.Status == NexusDownloadStatus.Saved)
                    continue;

                var query = new DownloadManager.Query();
                query.SetFilterById(item.ManagerId);
                using var cursor = manager.InvokeQuery(query);
                if (cursor == null || !cursor.MoveToFirst()) continue;

                var status = cursor.GetInt(cursor.GetColumnIndex(DownloadManager.ColumnStatus));
                var bytes = cursor.GetLong(cursor.GetColumnIndex(DownloadManager.ColumnBytesDownloadedSoFar));
                var total = cursor.GetLong(cursor.GetColumnIndex(DownloadManager.ColumnTotalSizeBytes));
                item.BytesDownloaded = bytes;
                item.TotalBytes = total;
                if (total > 0)
                    item.Progress = Math.Max(0, Math.Min(100, (int)(bytes * 100L / total)));

                if (status == (int)Android.App.DownloadStatus.Successful)
                {
                    item.Status = NexusDownloadStatus.Completed;
                    item.Progress = 100;
                    try
                    {
                        item.LocalUri = manager.GetUriForDownloadedFile(item.ManagerId)?.ToString() ?? "";
                    }
                    catch { }
                    NexusDownloadStore.Update(item);
                    if (!string.IsNullOrWhiteSpace(item.InstallTargetPath) ||
                        !string.IsNullOrWhiteSpace(item.SaveUri))
                        _ = DownloadActions.FinalizeAfterDownloadAsync(this, item);
                    RunOnUiThread(() => Toast.MakeText(this,
                        LanguageManager.T("下载完成：{0}", item.FileName),
                        ToastLength.Short).Show());
                }
                else if (status == (int)Android.App.DownloadStatus.Failed)
                {
                    item.Status = NexusDownloadStatus.Failed;
                    var reason = cursor.GetInt(cursor.GetColumnIndex(DownloadManager.ColumnReason));
                    item.Error = LanguageManager.T("下载失败（错误码 {0}）", reason);
                    NexusDownloadStore.Update(item);
                }
                else
                {
                    item.Status = NexusDownloadStatus.Downloading;
                    NexusDownloadStore.Update(item, false);
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("download poll failed: " + ex);
        }

        Refresh(false);
        if (polling) handler.PostDelayed(PollTick, 350);
    }

    void Refresh(bool force)
    {
        var records = NexusDownloadStore.List();
        var signature = string.Join("|", records.Select(x =>
            x.Id + ":" + x.Status + ":" + x.Progress + ":" + x.Error));
        if (!force && signature == lastSignature) return;
        lastSignature = signature;

        var active = records.Count(x => x.Status == NexusDownloadStatus.Downloading ||
                                        x.Status == NexusDownloadStatus.Queued ||
                                        x.Status == NexusDownloadStatus.Paused ||
                                        x.Status == NexusDownloadStatus.Installing ||
                                        x.Status == NexusDownloadStatus.Saving);
        var done = records.Count(x => x.Status == NexusDownloadStatus.Completed ||
                                      x.Status == NexusDownloadStatus.Installed ||
                                      x.Status == NexusDownloadStatus.Saved);
        var failed = records.Count(x => x.Status == NexusDownloadStatus.Failed);
        summaryView.Text = LanguageManager.T("{0} 个进行中 · {1} 个完成 · {2} 个失败",
            active, done, failed);

        listHost.RemoveAllViews();
        if (records.Count == 0)
        {
            var empty = GlassSurfaces.Card(this, 18f, 22, 22, out var emptyContent);
            emptyContent.SetGravity(GravityFlags.CenterHorizontal);
            emptyContent.SetMinimumHeight(UiKit.Dp(this, 178));
            emptyContent.AddView(UiKit.LineIconBadge(this, Resource.Drawable.ic_nexus_download,
                44f, false), new LinearLayout.LayoutParams(
                UiKit.Dp(this, 44), UiKit.Dp(this, 44)));
            var t = UiKit.Text(this, LanguageManager.T("还没有下载记录"), 15f,
                UiKit.TextMain, true);
            t.Gravity = GravityFlags.Center;
            t.SetPadding(0, UiKit.Dp(this, 10), 0, 0);
            emptyContent.AddView(t);
            var s = UiKit.Text(this, LanguageManager.T("从内置浏览器下载的文件会出现在这里。"),
                10.5f, UiKit.TextMuted);
            s.Gravity = GravityFlags.Center;
            s.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
            emptyContent.AddView(s);
            listHost.AddView(empty, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return;
        }

        foreach (var item in records)
            listHost.AddView(BuildCard(item), CardLp());
    }

    View BuildCard(NexusDownloadRecord item)
    {
        var card = GlassSurfaces.Card(this, 16f, 14, 12, out var body);

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        var icon = UiKit.LineIconBadge(this, Resource.Drawable.ic_nexus_file, 32f, false);
        top.AddView(icon, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 32), UiKit.Dp(this, 32)));

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var name = UiKit.Text(this,
            string.IsNullOrWhiteSpace(item.Title) ? item.FileName : item.Title,
            13f, UiKit.TextMain, true);
        name.SetMaxLines(2);
        name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        col.AddView(name);
        var meta = UiKit.Text(this, StatusText(item), 10.3f, StatusColor(item));
        meta.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        col.AddView(meta);
        var colLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 9);
        top.AddView(col, colLp);
        var delete = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_delete, 30f, false);
        delete.ContentDescription = LanguageManager.T("删除下载记录");
        delete.Clickable = true;
        delete.Focusable = true;
        delete.Click += (s, e) => ConfirmDelete(item);
        var deleteLp = new LinearLayout.LayoutParams(
            UiKit.Dp(this, 30), UiKit.Dp(this, 30));
        deleteLp.LeftMargin = UiKit.Dp(this, 4);
        top.AddView(delete, deleteLp);
        body.AddView(top);

        if (item.Status == NexusDownloadStatus.Downloading ||
            item.Status == NexusDownloadStatus.Queued ||
            item.Status == NexusDownloadStatus.Paused)
        {
            var bar = new ProgressBar(this, null,
                Android.Resource.Attribute.ProgressBarStyleHorizontal);
            bar.Indeterminate = item.Status == NexusDownloadStatus.Queued;
            bar.Max = 100;
            bar.Progress = item.Progress;
            bar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
            var barLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 3));
            barLp.TopMargin = UiKit.Dp(this, 9);
            body.AddView(bar, barLp);
        }

        if (!string.IsNullOrWhiteSpace(item.Error))
        {
            var err = UiKit.Text(this, item.Error, 9.5f, UiKit.Danger);
            err.SetPadding(0, UiKit.Dp(this, 7), 0, 0);
            body.AddView(err);
        }

        var actions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        actions.SetPadding(0, UiKit.Dp(this, 9), 0, 0);
        if (item.Status == NexusDownloadStatus.Downloading ||
            item.Status == NexusDownloadStatus.Queued)
        {
            if (item.ManagerId < 0)
                AddAction(actions, LanguageManager.T("暂停下载"), true,
                    () => { DownloadActions.PauseDownload(this, item); Refresh(true); });
        }
        else if (item.Status == NexusDownloadStatus.Paused)
        {
            AddAction(actions, LanguageManager.T("继续下载"), true,
                () => { DownloadActions.ResumeDownload(this, item); Refresh(true); });
        }
        else if (item.Status == NexusDownloadStatus.Completed ||
                 item.Status == NexusDownloadStatus.Saved)
        {
            if (!string.IsNullOrWhiteSpace(item.Error) &&
                (!string.IsNullOrWhiteSpace(item.InstallTargetPath) ||
                 !string.IsNullOrWhiteSpace(item.SaveUri)))
            {
                AddAction(actions,
                    LanguageManager.T(string.IsNullOrWhiteSpace(item.InstallTargetPath)
                        ? LanguageManager.T("重试保存") : LanguageManager.T("重试安装")),
                    true, () => DownloadActions.RetryFinalize(this, item));
            }
            else
            {
                if (DownloadActions.IsZip(item) &&
                    string.IsNullOrWhiteSpace(item.InstallTargetPath))
                    AddAction(actions, LanguageManager.T("安装到 Mods"), true,
                        () => DownloadActions.OpenInstallTarget(this, item));
                if (string.IsNullOrWhiteSpace(item.SaveUri))
                    AddAction(actions, LanguageManager.T("保存到手机"), false,
                        () => DownloadActions.SaveToPhone(this, item));
            }
        }
        else if (item.Status == NexusDownloadStatus.Installed)
        {
            AddAction(actions, LanguageManager.T("已安装"), false, null);
        }
        else if (item.Status == NexusDownloadStatus.Installing)
        {
            AddAction(actions, LanguageManager.T("正在安装…"), false, null);
        }
        else if (item.Status == NexusDownloadStatus.Saving)
        {
            AddAction(actions, LanguageManager.T("正在保存…"), false, null);
        }
        else if (item.Status == NexusDownloadStatus.Failed)
        {
            AddAction(actions, LanguageManager.T("重新下载"), false,
                () => Retry(item));
        }
        if (actions.ChildCount > 0)
            body.AddView(actions);
        return card;
    }

    void AddAction(LinearLayout row, string text, bool primary, Action action)
    {
        var button = primary ? UiKit.PrimaryButton(this, text, 38f)
                             : UiKit.OutlinedButton(this, text, 38f);
        button.SetSingleLine(true);
        button.SetTextSize(Android.Util.ComplexUnitType.Sp, 10.5f);
        if (action != null) button.Click += (s, e) => action();
        var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(this, 38), 1f);
        lp.RightMargin = UiKit.Dp(this, 5);
        row.AddView(button, lp);
    }

    string StatusText(NexusDownloadRecord item) => item.Status switch
    {
        NexusDownloadStatus.Queued => LanguageManager.T("等待下载"),
        NexusDownloadStatus.Paused => LanguageManager.T("已暂停"),
        NexusDownloadStatus.Downloading => SpeedText(item) is { Length: > 0 } speed
            ? LanguageManager.T("下载中 {0}% · {1} · {2}",
                item.Progress, FormatSize(item.BytesDownloaded), speed)
            : (item.TotalBytes > 0
                ? LanguageManager.T("下载中 {0}% · {1}",
                    item.Progress, FormatSize(item.BytesDownloaded))
                : LanguageManager.T("下载中")),
        NexusDownloadStatus.Completed => LanguageManager.T("已完成"),
        NexusDownloadStatus.Failed => LanguageManager.T("下载失败"),
        NexusDownloadStatus.Installed => LanguageManager.T("已安装到 Mods"),
        NexusDownloadStatus.Saved => LanguageManager.T("已保存"),
        NexusDownloadStatus.Installing => LanguageManager.T("正在安装…"),
        NexusDownloadStatus.Saving => LanguageManager.T("正在保存…"),
        _ => item.Status
    };

    static readonly Dictionary<string, (long Bytes, long Ms)> SpeedSamples = new();

    static string SpeedText(NexusDownloadRecord item)
    {
        var now = System.Environment.TickCount64;
        if (!SpeedSamples.TryGetValue(item.Id, out var last))
        {
            SpeedSamples[item.Id] = (item.BytesDownloaded, now);
            return "";
        }
        var seconds = (now - last.Ms) / 1000d;
        if (seconds < 0.25d) return "";
        var delta = item.BytesDownloaded - last.Bytes;
        SpeedSamples[item.Id] = (item.BytesDownloaded, now);
        if (delta <= 0) return "";
        var speed = delta / seconds;
        return speed >= 1024 * 1024
            ? $"{speed / 1024d / 1024d:0.0} MB/s"
            : $"{speed / 1024d:0} KB/s";
    }

    Color StatusColor(NexusDownloadRecord item) =>
        item.Status == NexusDownloadStatus.Failed ? UiKit.Danger :
        item.Status == NexusDownloadStatus.Completed ||
        item.Status == NexusDownloadStatus.Installed ||
        item.Status == NexusDownloadStatus.Saved ||
        item.Status == NexusDownloadStatus.Installing ||
        item.Status == NexusDownloadStatus.Saving ? UiKit.AccentDeep : UiKit.TextMuted;

    static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024d).ToString("0.0") + " KB";
        return (bytes / 1024d / 1024d).ToString("0.0") + " MB";
    }

    void RepairCrossDeviceFinalization()
    {
        foreach (var item in NexusDownloadStore.List())
        {
            if (item.Status != NexusDownloadStatus.Completed ||
                string.IsNullOrWhiteSpace(item.Error) ||
                string.IsNullOrWhiteSpace(item.InstallTargetPath) &&
                string.IsNullOrWhiteSpace(item.SaveUri))
                continue;
            // 旧版本 Directory.Move 跨文件系统失败留下的记录：文件还在，修正后重试即可。
            if (item.Error.IndexOf("Cross-device link",
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                item.FinalizeStarted = false;
                item.Error = "";
                NexusDownloadStore.Update(item);
            }
        }
    }

    void ReconcileCustomDownloads()
    {
        foreach (var item in NexusDownloadStore.List())
        {
            if (item.ManagerId >= 0) continue;
            if ((item.Status == NexusDownloadStatus.Downloading ||
                 item.Status == NexusDownloadStatus.Queued) &&
                !NexusDownloadEngine.IsActive(item.Id))
            {
                item.Status = NexusDownloadStatus.Paused;
                NexusDownloadStore.Update(item);
            }
        }
    }

    void ConfirmDelete(NexusDownloadRecord item)
    {
        var dialog = new HamioDialog(this);
        dialog.SetTitle(LanguageManager.T("删除下载记录"));
        dialog.SetMessage(LanguageManager.T("选择只删除记录，还是同时删除下载文件。"));
        dialog.AddButton(LanguageManager.T("仅删除记录"), UiKit.TextMuted, false,
            (sender, args) => { DownloadActions.DeleteDownload(this, item, false); Refresh(true); });
        dialog.AddButton(LanguageManager.T("删除记录和文件"), UiKit.Danger, true,
            (sender, args) => { DownloadActions.DeleteDownload(this, item, true); Refresh(true); });
        dialog.AddButton(LanguageManager.T("取消"), UiKit.TextMuted, false,
            (sender, args) => { });
        dialog.Show();
    }

    void Retry(NexusDownloadRecord item)
    {
        if (string.IsNullOrWhiteSpace(item.SourceUrl)) return;
        try
        {
            if (item.ManagerId < 0)
            {
                item.Status = NexusDownloadStatus.Queued;
                item.Error = "";
                NexusDownloadStore.Update(item);
                if (NexusDownloadEngine.Start(this, item))
                {
                    Toast.MakeText(this, LanguageManager.T("已重新开始下载：{0}", item.FileName),
                        ToastLength.Short).Show();
                    Refresh(true);
                    return;
                }
            }
            var intent = new Intent(this, typeof(ModBrowserActivity));
            intent.PutExtra(ModBrowserActivity.ExtraUrl, item.SourceUrl);
            intent.PutExtra(ModBrowserActivity.ExtraTitle, item.FileName);
            intent.PutExtra(ModBrowserActivity.ExtraAutoImport, false);
            StartActivity(intent);
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, ex.Message, ToastLength.Long).Show();
        }
    }

    void ConfirmClear()
    {
        DialogTool.Show(LanguageManager.T("清理下载记录"),
            LanguageManager.T("只删除已完成/失败的记录，不会删除 Mods 里的文件。"),
            LanguageManager.T("清理"), LanguageManager.T("取消"),
            () => { NexusDownloadStore.ClearFinished(); Refresh(true); }, () => { });
    }

    static LinearLayout.LayoutParams CardLp()
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = UiKit.Dp(Android.App.Application.Context, 8);
        return lp;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        ExportDestinationTool.HandleActivityResult(this, requestCode, resultCode, data);
        Refresh(true);
    }
}
