using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;
using SMAPIGameLoader.Game;
using SMAPIGameLoader.Launcher;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 统一的「性能与内核」面板：启动器与游戏内侧边抽屉共用。
/// 游戏内不开放替换内核文件（运行中换 DLL 目录风险高），其余开关全部即时保存/即时生效。
/// </summary>
internal static class PerformanceCenterDialog
{
    public static void Show(Activity activity, Action onChanged = null)
    {
        if (activity == null || activity.IsFinishing)
            return;

        PerfSettings.Load(activity);
        FpsSettings.Load(activity);

        bool inGame = activity is SMAPIActivity;
        var dialog = new HamioDialog(activity);
        dialog.SetWideMode(true);
        dialog.SetTitle("性能与运行设置");

        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);

        // 顶部运行状态卡
        var statusCard = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        statusCard.SetPadding(UiKit.Dp(activity, 14), UiKit.Dp(activity, 11),
            UiKit.Dp(activity, 14), UiKit.Dp(activity, 11));
        statusCard.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 14f, UiKit.Stroke, 1f);

        var ver = SMAPIInstaller.GetCurrentVersion();
        bool offUiSupported = SMAPIInstaller.SupportsOffUiThreadRender();
        bool offUiActive = inGame
            ? offUiSupported && PerfSettings.DedicatedGameThread
            : offUiSupported && PerfSettings.DedicatedGameThread;

        var coreTitle = UiKit.Text(activity,
            "SMAPI " + (ver == null ? "未安装" : ver.ToString()),
            13.5f, UiKit.TextMain, true);
        statusCard.AddView(coreTitle);

        var coreSub = UiKit.Text(activity,
            "当前内核渲染模式：" + (offUiActive ? "独立游戏线程" : "安卓 UI 线程") +
            "\n锁帧：" + (FpsSettings.FrameLimit <= 0 ? "跟随默认" : FpsSettings.FrameLimit + " FPS") +
            (inGame ? " · 内核更换请回启动器" : ""),
            10.5f, UiKit.TextGray);
        coreSub.SetLineSpacing(0f, 1.25f);
        coreSub.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        statusCard.AddView(coreSub);

        root.AddView(statusCard, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // SMAPI 内核已锁死为 NRT 4.5.2.6：不提供切换或回退按钮。

        Action refreshStatus = () =>
        {
            bool active = offUiSupported && PerfSettings.DedicatedGameThread;
            coreSub.Text = "当前内核渲染模式：" +
                (active ? "独立游戏线程" : "安卓 UI 线程") +
                "\n锁帧：" + (FpsSettings.FrameLimit <= 0 ? "跟随默认" : FpsSettings.FrameLimit + " FPS") +
                (inGame ? " · 内核更换请回启动器" : "");
            onChanged?.Invoke();
        };

        // 锁帧行：一键直达锁帧设置
        var lockRow = BuildActionRow(activity, "帧率锁定",
            FpsSettings.FrameLimit <= 0 ? "跟随默认" : "锁定 " + FpsSettings.FrameLimit + " 帧",
            out var lockValue);
        lockRow.Click += (_, _) =>
        {
            FrameLimitDialog.Show(activity, refreshStatus);
        };
        root.AddView(lockRow, TopMargin(activity, 10));

        AddSwitchRow(activity, root, "抑制 TRACE 刷屏日志",
            "开启后只记录完整 Info/Warn/Error，不再把每条资源加载写盘；关闭则记录完整 TRACE（不截断）",
            PerfSettings.SuppressTrace, v =>
            {
                PerfSettings.SuppressTrace = v;
                PerfSettings.Save(activity);
                refreshStatus();
            });

        AddSwitchRow(activity, root, "防卡顿追帧保护",
            "单帧卡住后不再连跑多帧补帧，减少一次卡顿带出一串抽帧",
            PerfSettings.CatchUpGuard, v =>
            {
                PerfSettings.CatchUpGuard = v;
                PerfSettings.Save(activity);
                refreshStatus();
            });

        AddSwitchRow(activity, root, "平滑方向同步",
            "在游戏线程低频同步屏幕方向，减少传感器回调导致的画面抖动",
            PerfSettings.OrientationSync, v =>
            {
                PerfSettings.OrientationSync = v;
                PerfSettings.Save(activity);
                if (inGame)
                    GameRuntimeOptimizer.RefreshOrientationSetting(
                        activity as Microsoft.Xna.Framework.AndroidGameActivity);
                refreshStatus();
            });

        AddSwitchRow(activity, root, "独立游戏线程渲染",
            offUiSupported
                ? "游戏循环与触控系统分线程跑，减少界面层抢占（下次启动游戏生效）"
                : "当前内核不支持独立游戏线程，切到 4.5.2 稳帧内核后可用（下次启动生效）",
            PerfSettings.DedicatedGameThread, v =>
            {
                PerfSettings.DedicatedGameThread = v;
                PerfSettings.Save(activity);
                refreshStatus();
            });

        AddSwitchRow(activity, root, "显示实时帧率",
            "按游戏实际绘制帧统计，独立线程模式下数值同样准确",
            FpsSettings.Enabled, v =>
            {
                FpsSettings.Enabled = v;
                FpsSettings.Save(activity);
                FpsSettings.OverlayRefreshRequested?.Invoke();
                refreshStatus();
            });

        dialog.SetCustomView(root);
        dialog.AddButton("完成", UiKit.AccentDeep, true, (_, _) => { });
        dialog.Show();
    }

    static LinearLayout BuildActionRow(Activity activity, string title, string value,
        out TextView valueView)
    {
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 9),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 9));
        row.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 13f, UiKit.Stroke, 1f);
        row.Clickable = true;
        row.Focusable = true;
        UiKit.Pressable(row, 0.98f);

        var t = UiKit.Text(activity, title, 12f, UiKit.TextMain, true);
        row.AddView(t, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        valueView = UiKit.Text(activity, value, 11.5f, UiKit.AccentDeep, true);
        valueView.SetPadding(0, 0, UiKit.Dp(activity, 8), 0);
        row.AddView(valueView);

        row.AddView(UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
            16f, UiKit.AccentDeep), new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 16), UiKit.Dp(activity, 16)));
        return row;
    }

    static void AddSwitchRow(Activity activity, LinearLayout parent, string title,
        string subtitle, bool initial, Action<bool> changed)
    {
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 8),
            UiKit.Dp(activity, 8), UiKit.Dp(activity, 8));
        row.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 13f, UiKit.Stroke, 1f);

        var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        texts.AddView(UiKit.Text(activity, title, 12f, UiKit.TextMain, true));
        var sub = UiKit.Text(activity, subtitle, 9.5f, UiKit.TextMuted);
        sub.SetLineSpacing(0f, 1.2f);
        sub.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        texts.AddView(sub);
        row.AddView(texts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var sw = new Android.Widget.Switch(activity)
        {
            Checked = initial,
            ShowText = false
        };
        StyleNativeSwitch(sw);
        sw.CheckedChange += (_, e) => changed?.Invoke(e.IsChecked);
        row.AddView(sw);

        parent.AddView(row, TopMargin(activity, 8));
    }

    static void StyleNativeSwitch(Android.Widget.Switch sw)
    {
        var states = new int[][]
        {
            new[] { Android.Resource.Attribute.StateChecked },
            Array.Empty<int>()
        };
        var thumb = new ColorStateList(states,
            new[] { Color.White.ToArgb(), Color.White.ToArgb() });
        var track = new ColorStateList(states,
            new[] { UiKit.AccentDeep.ToArgb(), Color.Rgb(220, 228, 236).ToArgb() });
        sw.ThumbTintList = thumb;
        sw.TrackTintList = track;
    }

    static LinearLayout.LayoutParams TopMargin(Activity activity, int topDp)
        => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiKit.Dp(activity, topDp)
        };
}
