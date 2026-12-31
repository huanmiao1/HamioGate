using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// MiuShell 清爽开屏：柔光画布 + 向日葵图标 + HamioGate 字标淡入放大，停留约 0.9 秒淡出。
/// 每个进程只自动播放一次，主题/语言 Recreate 不会重复弹开屏。
/// 同时提供点击「进入游戏」后的「正在进入星露谷物语…」浮现遮罩。
/// </summary>
internal static class SplashOverlay
{
    static bool shownThisProcess;
    static FrameLayout activeOverlay;
    internal static bool IsShowing => activeOverlay != null;

    public static void ShowOnce(Activity activity, ViewGroup root, Action onClosed = null)
    {
        if (shownThisProcess || activity == null || root == null)
            return;
        if (activity.IsFinishing || activity.IsDestroyed)
            return;

        shownThisProcess = true;
        var overlay = BuildOverlay(activity, out var content, showLaunchingText: false);
        activeOverlay = overlay;
        root.AddView(overlay, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        overlay.Elevation = UiKit.Dp(activity, 100);

        AnimateBrandIn(content);
        var close = DebounceClose(overlay, 260, onClosed);
        var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper);
        handler.PostDelayed(() => close(), 980);
        overlay.Click += (s, e) => close();
    }

    /// <summary>点击「进入游戏」：显示 MiuShell 同款启动浮现遮罩，280ms 后触发真正启动流程。</summary>
    public static void ShowLaunching(Activity activity, Action onStartGame)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed)
        {
            onStartGame?.Invoke();
            return;
        }

        if (activeOverlay != null)
        {
            try { (activeOverlay.Parent as ViewGroup)?.RemoveView(activeOverlay); } catch { }
            activeOverlay = null;
        }

        var root = activity.Window?.DecorView as ViewGroup;
        if (root == null)
        {
            onStartGame?.Invoke();
            return;
        }

        var overlay = BuildOverlay(activity, out var content, showLaunchingText: true);
        activeOverlay = overlay;
        root.AddView(overlay, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        overlay.Elevation = UiKit.Dp(activity, 120);

        AnimateBrandIn(content);
        bool closed = false;
        bool started = false;
        var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper);

        Action close = () =>
        {
            if (closed) return;
            closed = true;
            try
            {
                if (activeOverlay == overlay) activeOverlay = null;
                overlay.Animate().Alpha(0f).SetDuration(220).WithEndAction(new JavaActionRunnable(() =>
                {
                    try { (overlay.Parent as ViewGroup)?.RemoveView(overlay); } catch { }
                })).Start();
            }
            catch { }
        };

        overlay.Click += (s, e) => close();

        handler.PostDelayed(() =>
        {
            if (started) return;
            started = true;
            try { onStartGame?.Invoke(); }
            catch (Exception ex) { Console.WriteLine("launch callback err: " + ex); }
        }, 280);

        handler.PostDelayed(() => close(), 1150);
    }

    static Action DebounceClose(FrameLayout overlay, int durationMs, Action onClosed = null)
    {
        bool done = false;
        void NotifyClosed()
        {
            try { onClosed?.Invoke(); }
            catch (Exception ex) { Console.WriteLine("splash onClosed err: " + ex); }
        }
        return () =>
        {
            if (done) return;
            done = true;
            try
            {
                overlay.Animate().Alpha(0f).SetDuration(durationMs).WithEndAction(new JavaActionRunnable(() =>
                {
                    if (ReferenceEquals(activeOverlay, overlay)) activeOverlay = null;
                    try { (overlay.Parent as ViewGroup)?.RemoveView(overlay); } catch { }
                    NotifyClosed();
                })).Start();
            }
            catch
            {
                if (ReferenceEquals(activeOverlay, overlay)) activeOverlay = null;
                try { (overlay.Parent as ViewGroup)?.RemoveView(overlay); } catch { }
                NotifyClosed();
            }
        };
    }

    static void AnimateBrandIn(View content)
    {
        var ease = new PathInterpolator(0.22f, 1f, 0.36f, 1f);
        content.Alpha = 0f;
        content.ScaleX = 0.95f;
        content.ScaleY = 0.95f;
        content.TranslationY = UiKit.Dp(content.Context, 10f);
        content.Animate().Alpha(1f).ScaleX(1f).ScaleY(1f).TranslationY(0f)
            .SetDuration(400).SetInterpolator(ease).Start();
    }

    static FrameLayout BuildOverlay(Activity activity, out LinearLayout content, bool showLaunchingText)
    {
        var overlay = new FrameLayout(activity)
        {
            Clickable = true,
            Focusable = true,
            ContentDescription = "HamioGate",
            Background = new FrostWallpaperDrawable(activity, false)
        };

        content = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical
        };
        content.SetGravity(GravityFlags.CenterHorizontal);

        // 向日葵图标盒 80x80 圆角 18 白底细边
        int boxSize = UiKit.Dp(activity, showLaunchingText ? 72f : 80f);
        var box = new FrameLayout(activity);
        box.Background = UiKit.RoundRect(activity, Color.White,
            showLaunchingText ? 16f : 18f, Color.Rgb(216, 229, 242), 1f);
        var icon = new ImageView(activity)
        {
        };
        icon.SetScaleType(Android.Widget.ImageView.ScaleType.CenterInside);
        icon.SetImageResource(Resource.Drawable.Icon);
        int pad = UiKit.Dp(activity, 7f);
        icon.SetPadding(pad, pad, pad, pad);
        box.AddView(icon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        content.AddView(box, new LinearLayout.LayoutParams(boxSize, boxSize));

        var name = UiKit.Text(activity, "HamioGate", showLaunchingText ? 30f : 34f, UiKit.TextMain, true);
        name.Typeface = Typeface.DefaultBold;
        name.Gravity = GravityFlags.Center;
        name.LetterSpacing = 0.01f;
        var nameLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        nameLp.TopMargin = UiKit.Dp(activity, showLaunchingText ? 18f : 22f);
        content.AddView(name, nameLp);

        var sub = UiKit.Text(activity, "STARDEW VALLEY · SMAPI NRT 4.5.2.6", 9.5f, UiKit.TextMuted, true);
        sub.Gravity = GravityFlags.Center;
        sub.LetterSpacing = 0.16f;
        var subLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        subLp.TopMargin = UiKit.Dp(activity, 9f);
        content.AddView(sub, subLp);

        if (showLaunchingText)
        {
            var status = UiKit.Text(activity, LanguageManager.T("正在进入星露谷物语…"), 12.5f, UiKit.Accent, true);
            status.Gravity = GravityFlags.Center;
            var stLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            stLp.TopMargin = UiKit.Dp(activity, 18f);
            content.AddView(status, stLp);
        }

        overlay.AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        return overlay;
    }

    sealed class JavaActionRunnable : Java.Lang.Object, Java.Lang.IRunnable
    {
        readonly Action action;
        public JavaActionRunnable(Action action) { this.action = action; }
        public void Run() => action?.Invoke();
    }
}
