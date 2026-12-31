using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 新版 4.5.2 内核把模组加载放到后台并在启动早期结束旧的 SpriteBatch 黑底日志屏，
/// 它通过反射调用 Activity.ReportStartupProgress(message, severity, ready) 汇报进度。
/// 这里提供一层轻量原生加载面板：只由 Handler 节流刷新文字，不碰游戏渲染循环，
/// ready=true 后自动淡出移除。
/// </summary>
internal sealed class StartupOverlay
{
    readonly SMAPIActivity activity;
    FrameLayout rootView;
    TextView stageView;
    TextView warnView;
    TextView timeView;
    readonly List<string> recentIssues = new();

    Handler handler;
    Java.Lang.Runnable ticker;
    long startMs;
    long lastStageUiMs;
    bool showing;
    bool readyReceived;
    string pendingStage = "正在初始化游戏…";

    public StartupOverlay(SMAPIActivity activity)
    {
        this.activity = activity;
        handler = new Handler(Looper.MainLooper);
    }

    public bool IsShowing => showing;

    public void Start()
    {
        if (showing)
            return;
        showing = true;
        readyReceived = false;
        startMs = Android.OS.SystemClock.ElapsedRealtime();
        recentIssues.Clear();

        var decor = activity.Window?.DecorView as FrameLayout;
        if (decor == null)
            return;

        rootView = new FrameLayout(activity)
        {
            Clickable = true,
            Focusable = true
        };
        rootView.SetBackgroundColor(Color.Rgb(247, 250, 253));

        var card = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        card.SetPadding(Dp(22), Dp(20), Dp(22), Dp(20));
        card.Background = UiKit.RoundRect(activity, Color.White, 22f,
            Color.Rgb(229, 238, 248), 1f);
        card.Elevation = Dp(10);

        var topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);
        var brand = new TextView(activity)
        {
            Text = "HamioGate · 启动准备",
            TextSize = 11f
        };
        brand.SetTextColor(Color.Rgb(58, 129, 193));
        brand.SetTypeface(null, TypefaceStyle.Bold);
        topRow.AddView(brand, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        timeView = new TextView(activity) { TextSize = 11f, Text = "00:00" };
        timeView.SetTextColor(Color.Rgb(130, 144, 160));
        topRow.AddView(timeView);
        card.AddView(topRow);

        var title = new TextView(activity)
        {
            Text = "正在启动星露谷物语",
            TextSize = 19f
        };
        title.SetTextColor(Color.Rgb(31, 42, 57));
        title.SetTypeface(null, TypefaceStyle.Bold);
        var titleLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        titleLp.TopMargin = Dp(8);
        card.AddView(title, titleLp);

        stageView = new TextView(activity)
        {
            Text = pendingStage,
            TextSize = 12f
        };
        stageView.SetTextColor(Color.Rgb(92, 108, 128));
        stageView.SetSingleLine(true);
        stageView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var stageLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        stageLp.TopMargin = Dp(8);
        card.AddView(stageView, stageLp);

        var bar = new ProgressBar(activity, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Indeterminate = true
        };
        bar.IndeterminateTintList = Android.Content.Res.ColorStateList.ValueOf(
            Color.Rgb(85, 165, 240));
        var barLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(6));
        barLp.TopMargin = Dp(14);
        card.AddView(bar, barLp);

        warnView = new TextView(activity) { TextSize = 10f };
        warnView.SetTextColor(Color.Rgb(190, 84, 56));
        warnView.SetMaxLines(3);
        warnView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        warnView.SetLineSpacing(0f, 1.2f);
        warnView.Visibility = ViewStates.Gone;
        var warnLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        warnLp.TopMargin = Dp(10);
        card.AddView(warnView, warnLp);

        var cardLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        cardLp.Gravity = GravityFlags.Center;
        cardLp.Width = Math.Min(decor.Resources.DisplayMetrics.WidthPixels - Dp(48), Dp(440));
        cardLp.LeftMargin = Dp(20);
        cardLp.RightMargin = Dp(20);
        rootView.AddView(card, cardLp);

        decor.AddView(rootView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        rootView.BringToFront();

        ticker = new Java.Lang.Runnable(UpdateTime);
        handler.PostDelayed(ticker, 500);
        handler.PostDelayed(new Java.Lang.Runnable(() =>
        {
            // 兜底超时：防止极端模组卡住导致加载层永远不消失、用户连游戏界面都看不到。
            if (showing)
                Hide();
        }), 10 * 60 * 1000);
    }

    void UpdateTime()
    {
        if (!showing || timeView == null)
            return;
        var sec = (Android.OS.SystemClock.ElapsedRealtime() - startMs) / 1000;
        timeView.Text = $"{sec / 60:00}:{sec % 60:00}";
        handler.PostDelayed(ticker, 500);
    }

    public void Report(string message, int severity, bool ready)
    {
        if (readyReceived && !ready)
            return;

        var cleaned = CleanMessage(message);
        if (severity >= 1 && !string.IsNullOrWhiteSpace(cleaned))
        {
            lock (recentIssues)
            {
                recentIssues.Add(cleaned);
                while (recentIssues.Count > 3)
                    recentIssues.RemoveAt(0);
            }
        }

        if (ready)
            readyReceived = true;

        // 只在 UI 线程节流更新；找不到 ReportStartupProgress 时才每行反射，方法存在后 SMAPI 会缓存委托。
        activity.RunOnUiThread(() =>
        {
            if (!showing || stageView == null)
                return;

            if (ready)
            {
                stageView.Text = "加载完成，正在进入游戏…";
                HideAfter(420);
                return;
            }

            var now = Android.OS.SystemClock.ElapsedRealtime();
            if (now - lastStageUiMs >= 160 || severity >= 1)
            {
                lastStageUiMs = now;
                stageView.Text = cleaned.Length > 110 ? cleaned.Substring(0, 110) : cleaned;
            }

            if (severity >= 1 && warnView != null)
            {
                lock (recentIssues)
                {
                    warnView.Text = string.Join("\n", recentIssues);
                }
                warnView.Visibility = ViewStates.Visible;
            }
        });
    }

    public void HideAfter(int delayMs)
    {
        handler?.PostDelayed(new Java.Lang.Runnable(Hide), delayMs);
    }

    public void Hide()
    {
        activity?.RunOnUiThread(() =>
        {
            if (!showing)
                return;
            showing = false;
            try { if (ticker != null) handler?.RemoveCallbacks(ticker); } catch { }

            var view = rootView;
            rootView = null;
            if (view == null)
                return;

            view.Animate().Alpha(0f).SetDuration(320).WithEndAction(new Java.Lang.Runnable(() =>
            {
                try
                {
                    if (view.Parent is ViewGroup parent)
                        parent.RemoveView(view);
                }
                catch { }
            })).Start();
        });
    }

    static string CleanMessage(string message)
    {
        if (string.IsNullOrEmpty(message)) return "正在加载…";
        var text = message.Replace("\r", " ").Replace("\n", " ").Trim();
        // SMAPI 传入的是带 [来源] 前缀的整行日志，保留可读正文。
        var close = text.IndexOf(']');
        if (close > 0 && close < 48 && close + 2 < text.Length)
            text = text.Substring(close + 1).Trim();
        return text.Length == 0 ? "正在加载…" : text;
    }

    int Dp(float value) => (int)Math.Round(
        value * activity.Resources.DisplayMetrics.Density);
}
