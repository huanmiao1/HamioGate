using Android.App;
using Android.Animation;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;
using System.Collections.Generic;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 「丝滑切片」动效引擎：
/// 1. CardToPage     卡片变整页（原格放大→内容替换→逐行错峰）
/// 2. SheetToPage    弹层长成整页（高度增长→内容交叉→逐行错峰）
/// 3. BackParallax   返回视差（上层右滑→下层差速→边缘投影）
/// 4. FlyClones      网格塌缩/展开通用的逐个飞行副本
/// 5. FlyIconArc     图标飞行（同元素沿上凸抛物线飞行）
/// </summary>
internal static class SlicerMotion
{
    public static View BaseContentView;

    static FrameLayout stackHost;
    static FrameLayout sheetHost;
    static FrameLayout flyHost;

    sealed class PageLayer
    {
        public FrameLayout Shell;
        public View Surface;      // 二级整页主视图（放大或滑入的最上层表面）
        public View CompactView;  // 卡片变整页时的原卡片封面副本（打开后隐藏）
        public View Shadow;       // 左边缘投影
        public ViewGroup Rows;    // 需要逐行错峰的内容容器
        public bool StaggerDone;
        public Action OnPopped;   // 页面被返回/清空弹出时的清理回调（用于停止流式请求等）
    }

    static readonly List<PageLayer> pageStack = new();
    static bool popping;
    static bool cardMorphing;

    static FrameLayout activeSheet;
    static View activeScrim;
    static bool closingSheet;
    static Action activeSheetClosed;

    public static bool IsBusy =>
        popping || cardMorphing || closingSheet || activeSheet != null || pageStack.Count > 0;

    static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

    static ValueAnimator RunAnim(long durationMs, long delayMs, IInterpolator interpolator,
        Action<float> onUpdate, Action onDone = null)
    {
        var va = ValueAnimator.OfFloat(0f, 1f);
        va.SetDuration(durationMs);
        va.StartDelay = delayMs;
        if (interpolator != null) va.SetInterpolator(interpolator);
        bool finished = false;
        va.Update += (s, e) =>
        {
            float t = e.Animation != null ? e.Animation.AnimatedFraction : 1f;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            try { onUpdate?.Invoke(t); } catch (Exception ex) { Console.WriteLine("anim update err: " + ex.Message); }
            if (t >= 0.999f && !finished)
            {
                finished = true;
                try { onDone?.Invoke(); } catch (Exception ex) { Console.WriteLine("anim done err: " + ex.Message); }
            }
        };
        va.Start();
        return va;
    }

    static Activity hostActivity;

    static void RemoveHostFromParent(View v)
    {
        try { if (v != null && v.Parent is ViewGroup vg) vg.RemoveView(v); } catch { }
    }

    static void EnsureHosts(Activity act)
    {
        if (act == null || act.Window == null) return;
        var decor = (ViewGroup)act.Window.DecorView;

        bool needRebuild = hostActivity != act || stackHost == null || sheetHost == null || flyHost == null
            || stackHost.Parent == null || sheetHost.Parent == null || flyHost.Parent == null;
        if (needRebuild)
        {
            // Activity 重建（换主题/转屏）时旧 DecorView 已脱离窗口，必须换到新窗口上，避免二级页开进死视图树
            if (hostActivity != act && pageStack.Count > 0)
            {
                if (BaseContentView != null)
                {
                    BaseContentView.Animate().Cancel();
                    BaseContentView.TranslationX = 0f;
                    BaseContentView.ScaleX = 1f;
                    BaseContentView.ScaleY = 1f;
                    BaseContentView.Alpha = 1f;
                }
            }
            foreach (var l in pageStack) { try { l.OnPopped?.Invoke(); } catch { } }
            RemoveHostFromParent(stackHost);
            RemoveHostFromParent(sheetHost);
            RemoveHostFromParent(flyHost);
            pageStack.Clear();
            activeSheet = null;
            activeScrim = null;
            activeSheetClosed = null;
            cardMorphing = false;
            popping = false;
            closingSheet = false;

            stackHost = new FrameLayout(act) { Clickable = true, Focusable = true, Visibility = ViewStates.Gone };
            sheetHost = new FrameLayout(act) { Visibility = ViewStates.Gone };
            flyHost = new FrameLayout(act) { Clickable = false, Focusable = false, Visibility = ViewStates.Gone };
            // 页面走 edge-to-edge（decorFitsSystemWindows=false），AdjustResize 不会自动缩窗口；
            // 给二级页/弹层宿主挂 IME insets 监听，软键盘弹出时把宿主底边顶到键盘上方，输入框不被挡。
            AttachImeInsets(stackHost);
            AttachImeInsets(sheetHost);
            var lp = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            decor.AddView(stackHost, lp);
            decor.AddView(sheetHost, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            decor.AddView(flyHost, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            hostActivity = act;
        }

        if (flyHost.Parent != null)
            flyHost.BringToFront();
    }

    /// <summary>监听 IME（软键盘）insets，把宿主底部 padding 设为键盘高度，保证输入框不被键盘遮挡。</summary>
    sealed class ImeInsetsListener : Java.Lang.Object, AndroidX.Core.View.IOnApplyWindowInsetsListener
    {
        public AndroidX.Core.View.WindowInsetsCompat OnApplyWindowInsets(View v, AndroidX.Core.View.WindowInsetsCompat insets)
        {
            try
            {
                if (v != null && insets != null)
                {
                    int ime = insets.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()).Bottom;
                    if (ime < 0) ime = 0;
                    if (v.PaddingBottom != ime)
                        v.SetPadding(v.PaddingLeft, v.PaddingTop, v.PaddingRight, ime);
                }
            }
            catch (Exception ex) { Console.WriteLine("ime insets err: " + ex); }
            return insets;
        }
    }

    static void AttachImeInsets(View host)
    {
        if (host == null) return;
        try
        {
            AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(host, new ImeInsetsListener());
            host.RequestApplyInsets();
        }
        catch (Exception ex) { Console.WriteLine("ime attach err: " + ex); }
    }

    static View BuildPageSurface(Activity act, string title, string subtitle, int statusInsetTop,
        Action<LinearLayout> buildRows, out LinearLayout rowsHost, bool isSheet,
        Func<View> customBody = null, Action<LinearLayout> buildTopActions = null)
    {
        bool landscape = UiKit.IsLandscape(act);
        int screenW = act.Resources.DisplayMetrics.WidthPixels;
        // 横屏：标题栏与内容统一收进居中限宽栏（约 800dp），不再被拉成整屏宽的一条条
        int sidePad = landscape
            ? Math.Max(SlicerKit.Dp(act, 16), (screenW - SlicerKit.Dp(act, 800)) / 2)
            : SlicerKit.Dp(act, 16);

        var root = new LinearLayout(act) { Orientation = Orientation.Vertical };
        root.Background = new FrostWallpaperDrawable(act, true);
        root.SetPadding(0, statusInsetTop + (landscape ? SlicerKit.Dp(act, 4) : 0), 0, 0);

        var bar = new LinearLayout(act) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(
            landscape ? sidePad : SlicerKit.Dp(act, 14), SlicerKit.Dp(act, 6),
            landscape ? sidePad : SlicerKit.Dp(act, 16), SlicerKit.Dp(act, 6));

        var backBtn = new FrameLayout(act);
        backBtn.Background = FrostKit.RippleGlass(act, 19f, 244);
        var backIcon = new ImageView(act);
        backIcon.SetImageResource(isSheet ? Resource.Drawable.ic_slicer_chevron_up : Resource.Drawable.ic_action_back);
        backIcon.SetColorFilter(FrostKit.Ink, PorterDuff.Mode.SrcIn);
        if (isSheet) backIcon.Rotation = 180f; // 弹层用向下箭头收起
        int pad = SlicerKit.Dp(act, 9);
        backIcon.SetPadding(pad, pad, pad, pad);
        backBtn.AddView(backIcon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        backBtn.Clickable = true;
        SlicerKit.PressSpring(backBtn, 0.92f);
        backBtn.Click += (s, e) =>
        {
            if (isSheet) CloseSheet();
            else HandleActiveBack();
        };
        bar.AddView(backBtn, new LinearLayout.LayoutParams(SlicerKit.Dp(act, 38), SlicerKit.Dp(act, 38)));

        var titles = new LinearLayout(act) { Orientation = Orientation.Vertical };
        titles.SetPadding(SlicerKit.Dp(act, 12), 0, 0, 0);
        titles.AddView(SlicerKit.Label(act, title, 18f, FrostKit.Ink, true),
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        if (!string.IsNullOrEmpty(subtitle))
            titles.AddView(SlicerKit.Label(act, subtitle, 11f, FrostKit.InkSub, false),
                new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        bar.AddView(titles, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        if (buildTopActions != null)
        {
            var actionHost = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            actionHost.SetGravity(GravityFlags.CenterVertical);
            try { buildTopActions(actionHost); } catch (Exception ex) { Console.WriteLine("topActions err: " + ex); }
            bar.AddView(actionHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }

        root.AddView(bar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, landscape ? 54 : 60)));

        var div = new View(act);
        div.SetBackgroundColor(Color.Rgb(226, 236, 246));
        var divLp = landscape
            ? new LinearLayout.LayoutParams(Math.Max(0, screenW - sidePad * 2), SlicerKit.Dp(act, 1))
            {
                Gravity = GravityFlags.CenterHorizontal
            }
            : new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, SlicerKit.Dp(act, 1));
        root.AddView(div, divLp);

        if (customBody != null)
        {
            // Custom page body (e.g. chat page with its own message list and fixed composer).
            rowsHost = new LinearLayout(act) { Orientation = Orientation.Vertical };
            var bodyWrap = new FrameLayout(act);
            try
            {
                View custom = customBody();
                if (custom != null)
                    bodyWrap.AddView(custom, new FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            }
            catch (Exception ex) { Console.WriteLine("customBody err: " + ex); }

            bodyWrap.SetPadding(
                sidePad,
                SlicerKit.Dp(act, landscape ? 6 : 8),
                sidePad,
                // 横屏全屏时系统导航条已隐藏，不再按 navigation_bar_height 资源值抬底，避免底部多出一条空白遮挡带
                landscape ? SlicerKit.Dp(act, 8)
                    : Math.Max(UiKit.NavigationBarHeight(act) + SlicerKit.Dp(act, 4), SlicerKit.Dp(act, 10)));
            root.AddView(bodyWrap, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
            return root;
        }

        var scroll = new ScrollView(act)
        {
            VerticalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.Never,
            FillViewport = true
        };
        rowsHost = new LinearLayout(act) { Orientation = Orientation.Vertical };
        rowsHost.SetPadding(
            sidePad,
            SlicerKit.Dp(act, landscape ? 10 : 14),
            sidePad,
            SlicerKit.Dp(act, landscape ? 12 : 36));
        try { buildRows?.Invoke(rowsHost); } catch (Exception ex) { Console.WriteLine("buildRows err: " + ex); }
        scroll.AddView(rowsHost, new ScrollView.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        return root;
    }

    // ==================== 1. 卡片变整页 ====================

    public static void CardToPage(Activity act, View sourceCard, string title, string subtitle,
        int iconRes, string compactSub, Action<LinearLayout> buildRows)
    {
        if (act == null || sourceCard == null || cardMorphing || popping) return;
        EnsureHosts(act);

        int pageW = stackHost.Width > 0 ? stackHost.Width : act.Resources.DisplayMetrics.WidthPixels;
        int pageH = stackHost.Height > 0 ? stackHost.Height : act.Resources.DisplayMetrics.HeightPixels;
        int[] cardLoc = new int[2];
        int[] hostLoc = new int[2];
        sourceCard.GetLocationInWindow(cardLoc);
        stackHost.GetLocationInWindow(hostLoc);
        int cardW = sourceCard.Width > 0 ? sourceCard.Width : pageW / 3;
        int cardH = sourceCard.Height > 0 ? sourceCard.Height : SlicerKit.Dp(act, 96);
        float startL = cardLoc[0] - hostLoc[0];
        float startT = cardLoc[1] - hostLoc[1];

        int statusInset = UiKit.IsLandscape(act) ? 0 : UiKit.StatusBarHeight(act);

        var shell = new FrameLayout(act);
        var morphBox = new FrameLayout(act);
        morphBox.ClipToOutline = true;
        var morphBg = FrostKit.Glass(act, 20f, 226);
        morphBox.Background = morphBg;
        morphBox.Elevation = SlicerKit.Dp(act, 10);

        // 原卡封面（固定原卡像素尺寸，绝不被拉伸重排）
        var compact = new LinearLayout(act) { Orientation = Orientation.Horizontal };
        compact.SetGravity(GravityFlags.CenterVertical);
        compact.SetPadding(SlicerKit.Dp(act, 14), 0, SlicerKit.Dp(act, 12), 0);
        compact.Background = FrostKit.Glass(act, 20f, 118);
        var cib = FrostKit.IconBox(act, iconRes, 36f);
        compact.AddView(cib, new LinearLayout.LayoutParams(SlicerKit.Dp(act, 36), SlicerKit.Dp(act, 36)));
        var ct = new LinearLayout(act) { Orientation = Orientation.Vertical };
        ct.SetPadding(SlicerKit.Dp(act, 9), 0, 0, 0);
        ct.AddView(SlicerKit.Label(act, title, 13.5f, FrostKit.Ink, true));
        ct.AddView(SlicerKit.Label(act, compactSub ?? subtitle, 10f, FrostKit.InkSub));
        compact.AddView(ct, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        morphBox.AddView(compact, new FrameLayout.LayoutParams(cardW, cardH));

        // 整页内容（固定为全屏宽高，由外层卡片窗口裁剪，零文字换行抖动）
        var fullPage = BuildPageSurface(act, title, subtitle, statusInset, buildRows, out var rowsHost, false);
        fullPage.Alpha = 0f;
        morphBox.AddView(fullPage, new FrameLayout.LayoutParams(pageW, pageH));

        var lp = new FrameLayout.LayoutParams(cardW, cardH);
        lp.LeftMargin = (int)startL;
        lp.TopMargin = (int)startT;
        shell.AddView(morphBox, lp);

        var shadow = new View(act);
        shadow.Background = SlicerKit.EdgeShadowDrawable();
        shadow.Alpha = 0f;
        var shLp = new FrameLayout.LayoutParams(SlicerKit.Dp(act, 26), ViewGroup.LayoutParams.MatchParent);
        shell.AddView(shadow, shLp);

        stackHost.Visibility = ViewStates.Visible;
        stackHost.AddView(shell, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var layer = new PageLayer
        {
            Shell = shell, Surface = morphBox, CompactView = compact, Shadow = shadow, Rows = rowsHost
        };
        pageStack.Add(layer);

        cardMorphing = true;
        bool staggered = false;
        sourceCard.Clickable = false;

        RunAnim(440, 0, SlicerKit.EaseMorph, t =>
        {
            var mlp = new FrameLayout.LayoutParams(
                (int)(cardW + (pageW - cardW) * t),
                (int)(cardH + (pageH - cardH) * t));
            mlp.LeftMargin = (int)(startL * (1f - t));
            mlp.TopMargin = (int)(startT * (1f - t));
            morphBox.LayoutParameters = mlp;
            morphBg.SetCornerRadius(SlicerKit.Dp(act, 20f + 4f * t));

            // 内容交叉替换
            compact.Alpha = 1f - Clamp01((t - 0.16f) / 0.25f);
            fullPage.Alpha = Clamp01((t - 0.32f) / 0.36f);

            // 下层页面轻微后退景深（连续平移 + 缩放，结束不跳帧）
            if (pageStack.Count == 1 && BaseContentView != null)
            {
                float s = 1f - 0.035f * t;
                BaseContentView.ScaleX = s;
                BaseContentView.ScaleY = s;
                BaseContentView.TranslationX = -pageW * 0.18f * t;
            }

            // 逐行错峰在展开中段触发，丝滑接上
            if (!staggered && t >= 0.40f)
            {
                staggered = true;
                layer.StaggerDone = true;
                SlicerKit.StaggerRows(rowsHost, 0);
            }
        }, () =>
        {
            var endLp = new FrameLayout.LayoutParams(pageW, pageH);
            morphBox.LayoutParameters = endLp;
            fullPage.Alpha = 1f;
            compact.Alpha = 0f;
            compact.Visibility = ViewStates.Gone;
            compact.Clickable = false;
            if (pageStack.Count == 1 && BaseContentView != null)
            {
                // 归位下层但先保留轻微后退态，等返回视差时从这里拉回 0
                BaseContentView.ScaleX = 0.965f;
                BaseContentView.ScaleY = 0.965f;
                BaseContentView.TranslationX = -pageW * 0.18f;
            }
            sourceCard.Clickable = true;
            cardMorphing = false;
        });
    }

    // ==================== 平推入栈（非卡片入口使用，与返回视差成对） ====================

    public static void PushPage(Activity act, string title, string subtitle,
        Action<LinearLayout> buildRows)
    {
        PushPageCore(act, title, subtitle, buildRows, null, null, null);
    }

    /// <summary>
    /// 推入自定义主体整页（复用切片整页顶栏、返回栈与视差动画，但不外包 ScrollView）。
    /// 适合聊天、实时流式日志查看等自带滚动列表与固定底部栏的页面。
    /// </summary>
    public static void PushCustomPage(Activity act, string title, string subtitle,
        Func<View> buildContent, Action<LinearLayout> buildTopActions = null, Action onPopped = null)
    {
        PushPageCore(act, title, subtitle, null, buildContent, buildTopActions, onPopped);
    }

    static void PushPageCore(Activity act, string title, string subtitle,
        Action<LinearLayout> buildRows, Func<View> customBody,
        Action<LinearLayout> buildTopActions, Action onPopped)
    {
        if (act == null || popping)
        {
            try { onPopped?.Invoke(); } catch { }
            return;
        }
        EnsureHosts(act);

        int pageW = stackHost.Width > 0 ? stackHost.Width : act.Resources.DisplayMetrics.WidthPixels;
        int statusInset = UiKit.IsLandscape(act) ? 0 : UiKit.StatusBarHeight(act);

        var surface = BuildPageSurface(act, title, subtitle, statusInset, buildRows, out var rowsHost, false,
            customBody, buildTopActions);
        var shell = new FrameLayout(act);
        shell.AddView(surface, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var shadow = new View(act);
        shadow.Background = SlicerKit.EdgeShadowDrawable();
        shell.AddView(shadow, new FrameLayout.LayoutParams(
            SlicerKit.Dp(act, 26), ViewGroup.LayoutParams.MatchParent));

        View lower = pageStack.Count > 0 ? pageStack[pageStack.Count - 1].Surface : BaseContentView;
        stackHost.Visibility = ViewStates.Visible;
        try { stackHost.RequestApplyInsets(); } catch { }
        stackHost.AddView(shell, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var layer = new PageLayer { Shell = shell, Surface = surface, Shadow = shadow, Rows = rowsHost, OnPopped = onPopped };
        pageStack.Add(layer);

        surface.TranslationX = pageW;
        surface.Alpha = 1f;
        RunAnim(380, 0, SlicerKit.EaseMorph, t =>
        {
            surface.TranslationX = pageW * (1f - t);
            shadow.TranslationX = surface.TranslationX - shadow.LayoutParameters.Width;
            shadow.Alpha = 0.9f * (1f - t * 0.4f);
            if (lower != null)
            {
                lower.TranslationX = -pageW * 0.26f * t;
                float s = 1f - 0.05f * t;
                lower.ScaleX = s;
                lower.ScaleY = s;
            }
            if (!layer.StaggerDone && t >= 0.35f)
            {
                layer.StaggerDone = true;
                SlicerKit.StaggerRows(rowsHost, 0);
            }
        }, () =>
        {
            surface.TranslationX = 0f;
            shadow.Alpha = 0f;
        });
    }

    // ==================== 3. 返回视差（上层右滑→下层差速→边缘投影） ====================

    public static bool HandleActiveBack()
    {
        if (activeSheet != null)
        {
            CloseSheet();
            return true;
        }
        if (pageStack.Count > 0)
        {
            BackParallax();
            return true;
        }
        return false;
    }

    static void BackParallax()
    {
        if (popping || cardMorphing || pageStack.Count == 0) return;
        popping = true;

        var top = pageStack[pageStack.Count - 1];
        pageStack.RemoveAt(pageStack.Count - 1);
        try { top.OnPopped?.Invoke(); } catch { }

        View lower = pageStack.Count > 0 ? pageStack[pageStack.Count - 1].Surface : BaseContentView;
        if (top.CompactView != null) top.CompactView.Visibility = ViewStates.Gone;

        int w = stackHost.Width > 0 ? stackHost.Width : top.Shell.Width;
        if (w <= 0) w = 1080;
        int shadowW = SlicerKit.Dp(top.Shell.Context, 26);

        float startLX = lower != null ? lower.TranslationX : -w * 0.24f;
        float startLS = lower != null ? lower.ScaleX : 0.95f;
        if (lower != null && Math.Abs(startLX) < 1f && startLS > 0.99f)
        {
            startLX = -w * 0.24f;
            startLS = 0.95f;
        }

        top.Shadow.Visibility = ViewStates.Visible;
        top.Shadow.Alpha = 0.9f;

        RunAnim(360, 0, SlicerKit.EaseMorph, t =>
        {
            // ① 上层右滑
            float upperX = w * t;
            top.Surface.TranslationX = upperX;
            top.Surface.Alpha = 1f - 0.08f * t;

            // ③ 边缘投影跟随上层左边缘移动并渐隐
            float upperLeft = w * t;
            top.Shadow.TranslationX = upperLeft - shadowW - top.Shadow.Left;
            top.Shadow.Alpha = 0.85f * (1f - t);

            // ② 下层差速：从当前姿态平滑起步、错开 10% 延迟缓出回位
            if (lower != null)
            {
                float tl = Clamp01((t - 0.10f) / 0.90f);
                float easeTl = 1f - (1f - tl) * (1f - tl);
                lower.TranslationX = startLX * (1f - easeTl);
                float ls = startLS + (1f - startLS) * easeTl;
                lower.ScaleX = ls;
                lower.ScaleY = ls;
            }
        }, () =>
        {
            try { stackHost.RemoveView(top.Shell); } catch { }

            if (lower != null)
            {
                lower.TranslationX = 0f;
                lower.ScaleX = 1f;
                lower.ScaleY = 1f;
                lower.Alpha = 1f;
            }
            if (pageStack.Count == 0)
            {
                stackHost.Visibility = ViewStates.Gone;
                if (BaseContentView != null)
                {
                    BaseContentView.TranslationX = 0f;
                    BaseContentView.ScaleX = 1f;
                    BaseContentView.ScaleY = 1f;
                }
            }
            popping = false;
        });
    }

    // ==================== 2. 弹层长成整页 ====================

    public static void SheetToPage(Activity act, string title, string subtitle,
        Func<View> buildCompactContent, Action<LinearLayout> buildRows, Action onClosed = null)
    {
        if (act == null || activeSheet != null || closingSheet) return;
        EnsureHosts(act);

        sheetHost.Visibility = ViewStates.Visible;
        sheetHost.RemoveAllViews();
        activeSheetClosed = onClosed;

        var scrim = new View(act);
        scrim.SetBackgroundColor(Color.Rgb(214, 224, 236));
        scrim.Alpha = 0f;
        scrim.Clickable = true;
        scrim.Click += (s, e) => CloseSheet();
        sheetHost.AddView(scrim, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        activeScrim = scrim;

        int fullW = sheetHost.Width > 0 ? sheetHost.Width : act.Resources.DisplayMetrics.WidthPixels;
        int screenH = sheetHost.Height > 0 ? sheetHost.Height : act.Resources.DisplayMetrics.HeightPixels;
        int statusBar = UiKit.IsLandscape(act) ? 0 : UiKit.StatusBarHeight(act);
        int fullH = Math.Max(SlicerKit.Dp(act, 260), screenH - statusBar - SlicerKit.Dp(act, 8));
        int startH = SlicerKit.Dp(act, 124);

        var sheet = new FrameLayout(act);
        sheet.ClipToOutline = true;
        var sheetBg = FrostKit.Glass(act, 26f, 216);
        sheet.Background = sheetBg;
        sheet.Elevation = SlicerKit.Dp(act, 16);

        // 紧凑态封面（顶部对齐，与整页头部同一锚点交叉淡化）
        var compact = new FrameLayout(act);
        var compactInner = new LinearLayout(act) { Orientation = Orientation.Vertical };
        compactInner.SetPadding(SlicerKit.Dp(act, 18), SlicerKit.Dp(act, 10), SlicerKit.Dp(act, 18), 0);
        var handle = new View(act);
        handle.Background = SlicerKit.Rounded(act, Color.Argb(150, 215, 232, 255), 3f);
        var hLp = new LinearLayout.LayoutParams(SlicerKit.Dp(act, 40), SlicerKit.Dp(act, 5));
        hLp.Gravity = GravityFlags.CenterHorizontal;
        hLp.BottomMargin = SlicerKit.Dp(act, 10);
        compactInner.AddView(handle, hLp);
        try
        {
            var cv = buildCompactContent?.Invoke();
            if (cv != null) compactInner.AddView(cv);
        }
        catch (Exception ex) { Console.WriteLine("compact content err: " + ex.Message); }
        compact.AddView(compactInner, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        sheet.AddView(compact, new FrameLayout.LayoutParams(fullW, SlicerKit.Dp(act, 240)));

        // 整页内容（固定全屏尺寸，裁剪显示）
        var full = BuildPageSurface(act, title, subtitle, 0, buildRows, out var rowsHost, true);
        full.Alpha = 0f;
        sheet.AddView(full, new FrameLayout.LayoutParams(fullW, fullH));

        var slp = new FrameLayout.LayoutParams(fullW, startH, GravityFlags.Bottom);
        sheetHost.AddView(sheet, slp);
        activeSheet = sheet;
        closingSheet = false;

        bool staggered = false;
        RunAnim(580, 0, SlicerKit.EaseLinear, p =>
        {
            // ① 高度增长：两段连续加速曲线，先快速长出底面板再顺滑拉满整页
            float hf;
            if (p < 0.32f)
            {
                float u = p / 0.32f;
                float eu = 1f - (1f - u) * (1f - u) * (1f - u);
                hf = eu * 0.30f;
            }
            else
            {
                float u = (p - 0.32f) / 0.68f;
                float eu = 1f - (float)Math.Pow(1f - u, 2.1);
                hf = 0.30f + eu * 0.70f;
            }
            int h = (int)(startH + (fullH - startH) * hf);
            sheet.LayoutParameters.Height = h;
            sheet.LayoutParameters.Width = fullW;
            sheet.RequestLayout();
            sheetBg.SetCornerRadius(SlicerKit.Dp(act, 26f - 10f * hf));

            // 遮罩
            scrim.Alpha = 0.46f * Clamp01(p * 2.8f);

            // ② 内容交叉
            compact.Alpha = 1f - Clamp01((p - 0.20f) / 0.22f);
            full.Alpha = Clamp01((p - 0.34f) / 0.28f);

            // ③ 逐行错峰
            if (!staggered && p >= 0.42f)
            {
                staggered = true;
                SlicerKit.StaggerRows(rowsHost, 0);
            }
        }, () =>
        {
            sheet.LayoutParameters.Height = fullH;
            sheet.LayoutParameters.Width = fullW;
            sheet.LayoutParameters = sheet.LayoutParameters;
            sheetBg.SetCornerRadius(SlicerKit.Dp(act, 16f));
            full.Alpha = 1f;
            compact.Alpha = 0f;
            compact.Visibility = ViewStates.Gone;
        });
    }

    public static void CloseSheet()
    {
        if (activeSheet == null || closingSheet) return;
        closingSheet = true;
        var sheet = activeSheet;
        var scrim = activeScrim;
        int startH = sheet.Height > 0 ? sheet.Height : SlicerKit.Dp(sheet.Context, 300);

        RunAnim(310, 0, SlicerKit.EaseMorph, t =>
        {
            sheet.TranslationY = startH * t;
            if (scrim != null) scrim.Alpha = 0.24f * (1f - t);
        }, () =>
        {
            try { sheetHost.RemoveAllViews(); sheetHost.Visibility = ViewStates.Gone; } catch { }
            activeSheet = null;
            activeScrim = null;
            closingSheet = false;
            var cb = activeSheetClosed;
            activeSheetClosed = null;
            try { cb?.Invoke(); } catch { }
        });
    }

    // ==================== 5. 图标飞行（同元素飞行→路径上凸） ====================

    public static void FlyIconArc(Activity act, Drawable icon, Color tint,
        float startScreenX, float startScreenY, float endScreenX, float endScreenY,
        int iconPx, float arcHeightDp, Action onArrive)
    {
        if (act == null || icon == null) { onArrive?.Invoke(); return; }
        EnsureHosts(act);
        flyHost.Visibility = ViewStates.Visible;
        flyHost.Clickable = false;
        flyHost.BringToFront();

        int[] hloc = new int[2];
        flyHost.GetLocationInWindow(hloc);
        float sx = startScreenX - hloc[0];
        float sy = startScreenY - hloc[1];
        float ex = endScreenX - hloc[0];
        float ey = endScreenY - hloc[1];

        var img = new ImageView(act);
        Drawable d = icon.Mutate();
        d.SetColorFilter(tint, PorterDuff.Mode.SrcIn);
        img.SetImageDrawable(d);
        img.SetScaleType(ImageView.ScaleType.CenterInside);

        var lp = new FrameLayout.LayoutParams(iconPx, iconPx);
        lp.LeftMargin = (int)(sx - iconPx / 2f);
        lp.TopMargin = (int)(sy - iconPx / 2f);
        flyHost.AddView(img, lp);

        float arcPx = SlicerKit.Dp(act, arcHeightDp);
        RunAnim(390, 0, SlicerKit.EaseOut, t =>
        {
            // 路径上凸：y 减去 4t(1-t) 抛物线项
            float x = sx + (ex - sx) * t;
            float y = sy + (ey - sy) * t - arcPx * 4f * t * (1f - t);
            img.TranslationX = x - sx;
            img.TranslationY = y - sy;
            float s = 1f + 0.22f * 4f * t * (1f - t);
            img.ScaleX = s;
            img.ScaleY = s;
        }, () =>
        {
            try { flyHost.RemoveView(img); } catch { }
            if (flyHost.ChildCount == 0) flyHost.Visibility = ViewStates.Gone;
            onArrive?.Invoke();
        });
    }

    // ==================== 4. 网格塌缩 / 展开：逐个飞行副本 ====================

    public static void FlyClonesBetween(Activity act, List<View> starts, List<View> ends,
        Func<int, View> cloneFactory, Action<int> onOneArrived, Action onAllDone,
        Action<int> onOneTakeoff = null, bool visibleFromStart = false)
    {
        EnsureHosts(act);
        if (starts == null || ends == null || starts.Count == 0 || starts.Count != ends.Count)
        {
            onAllDone?.Invoke();
            return;
        }

        flyHost.Visibility = ViewStates.Visible;
        flyHost.Clickable = false;
        flyHost.BringToFront();

        int[] hloc = new int[2];
        flyHost.GetLocationInWindow(hloc);
        int n = starts.Count;
        int completed = 0;

        for (int i = 0; i < n; i++)
        {
            int idx = i;
            var sv = starts[i];
            var ev = ends[i];
            if (sv == null || ev == null)
            {
                completed++;
                continue;
            }

            int[] sl = new int[2];
            int[] el = new int[2];
            sv.GetLocationInWindow(sl);
            ev.GetLocationInWindow(el);

            int sw = sv.Width > 0 ? sv.Width : SlicerKit.Dp(act, 100);
            int sh = sv.Height > 0 ? sv.Height : SlicerKit.Dp(act, 96);
            int ew = ev.Width > 0 ? ev.Width : SlicerKit.Dp(act, 64);
            int eh = ev.Height > 0 ? ev.Height : SlicerKit.Dp(act, 40);

            float sLeft = sl[0] - hloc[0];
            float sTop = sl[1] - hloc[1];
            float eLeft = el[0] - hloc[0];
            float eTop = el[1] - hloc[1];

            var clone = cloneFactory(idx);
            if (clone == null)
            {
                completed++;
                continue;
            }
            clone.Alpha = visibleFromStart ? 1f : 0f;
            clone.PivotX = sw / 2f;
            clone.PivotY = sh / 2f;
            var clp = new FrameLayout.LayoutParams(sw, sh);
            clp.LeftMargin = (int)sLeft;
            clp.TopMargin = (int)sTop;
            flyHost.AddView(clone, clp);

            // 从中心到中心的位移（pivot 在中心时 scale 不改变中心位置）
            float centerDeltaX = (eLeft + ew / 2f) - (sLeft + sw / 2f);
            float centerDeltaY = (eTop + eh / 2f) - (sTop + sh / 2f);
            float endScaleX = (float)ew / sw;
            float endScaleY = (float)eh / sh;

            bool arrived = false;
            bool tookOff = false;
            RunAnim(400, idx * 38L, SlicerKit.EaseMorph, t =>
            {
                if (!tookOff)
                {
                    tookOff = true;
                    try { onOneTakeoff?.Invoke(idx); } catch { }
                }
                clone.TranslationX = centerDeltaX * t;
                clone.TranslationY = centerDeltaY * t - SlicerKit.Dp(act, 14) * 4f * t * (1f - t);
                clone.ScaleX = 1f + (endScaleX - 1f) * t;
                clone.ScaleY = 1f + (endScaleY - 1f) * t;
                clone.Alpha = visibleFromStart
                    ? (1f - Clamp01((t - 0.78f) / 0.22f))
                    : Clamp01(t / 0.06f) * (1f - Clamp01((t - 0.72f) / 0.28f));
            }, () =>
            {
                try { flyHost.RemoveView(clone); } catch { }
                if (arrived) return;
                arrived = true;
                try { onOneArrived?.Invoke(idx); } catch { }
                completed++;
                if (completed >= n)
                {
                    if (flyHost.ChildCount == 0) flyHost.Visibility = ViewStates.Gone;
                    onAllDone?.Invoke();
                }
            });
        }

        if (completed >= n)
        {
            if (flyHost.ChildCount == 0) flyHost.Visibility = ViewStates.Gone;
            onAllDone?.Invoke();
        }
    }

    /// <summary>立即收起所有内嵌二级整页（用于跳转整合包导入/导出等独立流程前清场）。</summary>
    public static void CloseStackImmediate()
    {
        try
        {
            if (stackHost != null)
            {
                stackHost.RemoveAllViews();
                stackHost.Visibility = ViewStates.Gone;
            }
        }
        catch { }
        foreach (var l in pageStack) { try { l.OnPopped?.Invoke(); } catch { } }
        pageStack.Clear();
        popping = false;
        cardMorphing = false;
        if (BaseContentView != null)
        {
            BaseContentView.Animate().Cancel();
            BaseContentView.TranslationX = 0f;
            BaseContentView.ScaleX = 1f;
            BaseContentView.ScaleY = 1f;
            BaseContentView.Alpha = 1f;
        }
    }

    public static void ResetHomeTransforms()
    {
        if (BaseContentView == null) return;
        BaseContentView.Animate().Cancel();
        BaseContentView.TranslationX = 0f;
        BaseContentView.TranslationY = 0f;
        BaseContentView.ScaleX = 1f;
        BaseContentView.ScaleY = 1f;
        BaseContentView.Alpha = 1f;
    }
}
