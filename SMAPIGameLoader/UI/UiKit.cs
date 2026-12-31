using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using Android.Views.Animations;
using AndroidX.AppCompat.Widget;
using AndroidX.Core.View;
using System;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.UI;

/// <summary>
///     HamioGate 的 Material 3 轻量设计系统。
///     只定义颜色、字体、圆角和基础控件，不依赖 Material Components 库。
/// </summary>
internal static class UiKit
{
    // M3 light color roles
    // HarvestGate 1.1.0 的浅色画布：近白底、纯白卡片、发丝级分隔线、iOS 蓝强调色。
    // 田园晨光：暖象牙画布、森林绿强调色，和白卡形成温度差。
    public static Color Bg = Color.Rgb(250, 253, 255);
    public static Color Surface = Color.White;
    public static Color SurfaceSoft = Color.Rgb(242, 249, 255);
    public static Color SurfaceBlue = Color.Rgb(242, 249, 255);
    public static Color CardBg = Color.White;
    public static Color TextMain = Color.Rgb(31, 42, 57);
    // 自定义壁纸下也要能读清：次级文字整体压深一档，避免玻璃上“灰到消失”。
    public static Color TextGray = Color.Rgb(92, 108, 128);
    public static Color TextMuted = Color.Rgb(120, 135, 153);
    public static Color Accent = Color.Rgb(100, 181, 246);
    public static Color AccentDeep = Color.Rgb(58, 129, 193);
    public static Color AccentSoft = Color.Rgb(236, 246, 255);
    public static Color AccentPillStart = Color.Rgb(127, 196, 250);
    public static Color AccentPillEnd = Color.Rgb(79, 159, 232);
    public static Color Stroke = Color.Rgb(229, 240, 250);

    /// <summary>卡片/输入框描边总开关，默认关；主题设置里可开。</summary>
    public static bool ShowStrokes = false;

    /// <summary>全局 Frost 透窗模式：深雾蓝玻璃 + 白字 + 亮蓝点缀，让壁纸大面积透出来。</summary>
    public static bool FrostMode = false;

    /// <summary>MiuShell 浅色调色板（保留方法名供原有调用点使用）：奶油白卡片、深墨字、主题强调色、关闭玻璃采样。</summary>
    public static void ApplyFrostPalette()
    {
        FrostMode = false;
        var accent = ThemeManager.FindAccent(ThemeManager.AccentId);
        Surface = Color.Argb(242, 250, 253, 255);      // #F2FAFDFF 奶油白
        CardBg = Color.Argb(242, 250, 253, 255);
        SurfaceSoft = Color.Rgb(241, 245, 250);        // #F1F5FA 分段轨道
        SurfaceBlue = Color.Rgb(234, 244, 254);        // #EAF4FE 浅蓝
        TextMain = Color.Rgb(20, 22, 26);              // #14161A
        TextGray = Color.Rgb(100, 116, 139);           // #64748B
        TextMuted = Color.Rgb(138, 148, 163);          // #8A94A3
        Stroke = Color.Rgb(216, 229, 242);             // #D8E5F2
        Accent = accent.Accent;
        AccentDeep = accent.AccentDeep;
        AccentSoft = accent.AccentSoft;
        AccentPillStart = accent.PillStart;
        AccentPillEnd = accent.PillEnd;
        int r = accent.Accent.R, g = accent.Accent.G, b = accent.Accent.B;
        AccentBorder = Color.Argb(52, r, g, b);
        Glow = Color.Argb(48, r, g, b);
        AccentRing = Color.Argb(40, r, g, b);
        AccentHalo = Color.Argb(26, r, g, b);
        AccentGhost = Color.Argb(22, r, g, b);
        Danger = Color.Rgb(217, 74, 74);               // #D94A4A
        ShowStrokes = ThemeManager.ShowStrokes;
    }

    static Color? Border(Color? stroke)
        => !ShowStrokes && stroke.HasValue && stroke.Value == Stroke ? null : stroke;
    public static Color Danger = Color.Rgb(224, 90, 79);
    public static Color Glow = Color.Argb(100, 214, 234, 254);
    public static Color AccentBorder = Color.Argb(55, 100, 181, 246);
    public static Color AccentRing = Color.Argb(44, 100, 181, 246);
    public static Color AccentHalo = Color.Argb(34, 100, 181, 246);
    public static Color AccentGhost = Color.Argb(18, 100, 181, 246);

    public static Drawable PageBackground(Context c, bool fullScreen = false)
        => new FrostWallpaperDrawable(c, false);

    /// <summary>
    ///     平板内容限宽：把整页内容放进一个居中、有最大宽度的容器里。
    ///     手机上原样返回，不改变任何布局。
    /// </summary>
    public static View Constrain(Context c, View content)
    {
        var maxWidth = ContentMaxWidth(c);
        if (maxWidth <= 0 || content == null)
            return content;

        var available = Math.Max(280, ScreenWidthDp(c) - 24);
        var wrap = new FrameLayout(c);
        var lp = new FrameLayout.LayoutParams(
            Dp(c, Math.Min(maxWidth, available)), ViewGroup.LayoutParams.MatchParent);
        lp.Gravity = GravityFlags.CenterHorizontal;
        wrap.AddView(content, lp);
        return wrap;
    }

    /// <summary>
    ///     横屏/竖屏统一的弹窗视觉居中：窗口本身按卡片实际高度定位，
    ///     不依赖不同 ROM 对 Dialog gravity 的处理。
    /// </summary>
    public static void CenterDialogWindow(Dialog dialog, View card, int width)
    {
        var activity = dialog.Context as Activity;
        if (activity == null || card == null)
            return;

        card.Post(() =>
        {
            RealScreenSize(activity, out var screenW, out var screenH);
            var cardH = card.Height > 0 ? card.Height : card.MeasuredHeight;
            if (cardH <= 0)
                return;

            var statusBar = 0;
            var id = activity.Resources.GetIdentifier("status_bar_height", "dimen", "android");
            if (id > 0)
                statusBar = activity.Resources.GetDimensionPixelSize(id);

            var maxH = Math.Max(Dp(activity, 240), screenH - statusBar - Dp(activity, 24));
            cardH = Math.Min(cardH, maxH);
            var x = Math.Max(0, (screenW - width) / 2);
            var y = Math.Max(statusBar + Dp(activity, 2), (screenH - cardH) / 2);

            dialog.Window.SetGravity(GravityFlags.Top | GravityFlags.Left);
            dialog.Window.SetLayout(width, cardH);
            var lp = dialog.Window.Attributes;
            lp.X = x;
            lp.Y = y;
            lp.Flags |= WindowManagerFlags.LayoutInScreen;
            dialog.Window.Attributes = lp;
            dialog.Window.SetGravity(GravityFlags.Top | GravityFlags.Left);
        });
    }

    /// <summary>
    ///     打开新的全屏页面。Activity 自带的切换动画在部分 ROM 上会被系统淡入覆盖，
    ///     这里统一使用同一套横向滑入/滑出，和页面内部的切换节奏一致。
    /// </summary>
    public static void PushActivity(Activity activity, Type target)
    {
        var intent = new Intent(activity, target);
        PushActivity(activity, intent);
    }

    public static void PushActivity(Activity activity, Intent intent)
    {
        activity.StartActivity(intent);
        activity.OverridePendingTransition(
            Resource.Animation.hamio_page_in, Resource.Animation.hamio_page_out);
    }

    public static void FinishWithTransition(Activity activity)
    {
        activity.Finish();
        activity.OverridePendingTransition(
            Resource.Animation.hamio_page_pop_in, Resource.Animation.hamio_page_pop_out);
    }

    /// <summary>
    ///     全屏页面内容从下方轻轻升起，配合 Activity 的淡入，避免整页硬滑。
    /// </summary>
    public static void AnimatePageIn(View page)
    {
        if (page == null)
            return;

        page.Animate().Cancel();
        page.Alpha = 0f;
        page.TranslationY = Dp(page.Context, 14);
        page.ScaleX = 0.994f;
        page.ScaleY = 0.994f;
        page.Animate()
            .Alpha(1f)
            .TranslationY(0f)
            .ScaleX(1f)
            .ScaleY(1f)
            .SetDuration(340)
            .SetInterpolator(new PathInterpolator(0.22f, 1f, 0.36f, 1f))
            .Start();
    }

    /// <summary>
    ///     弹窗卡片从轻微缩小、下移的状态淡入；所有自绘弹窗共用。
    /// </summary>
    public static void AnimateDialogIn(View card)
    {
        if (card == null)
            return;

        card.Animate().Cancel();
        card.Alpha = 0f;
        card.ScaleX = 0.96f;
        card.ScaleY = 0.96f;
        card.TranslationY = Dp(card.Context, 8);
        card.Animate()
            .Alpha(1f)
            .ScaleX(1f)
            .ScaleY(1f)
            .TranslationY(0f)
            .SetDuration(260)
            .SetInterpolator(new PathInterpolator(0.22f, 1f, 0.36f, 1f))
            .Start();
    }

    /// <summary>
    ///     弹窗退场：先轻微缩小淡出，再真正 Dismiss，避免窗口瞬间消失。
    /// </summary>
    public static void AnimateDialogOut(View card, Action after)
    {
        if (card == null)
        {
            after?.Invoke();
            return;
        }

        card.Animate().Cancel();
        card.Animate()
            .Alpha(0f)
            .ScaleX(0.96f)
            .ScaleY(0.96f)
            .TranslationY(Dp(card.Context, 4))
            .SetDuration(150)
            .SetInterpolator(new PathInterpolator(0.4f, 0f, 1f, 1f))
            .Start();
        card.PostDelayed(() => after?.Invoke(), 155);
    }

    /// <summary>
    ///     For custom dialogs that do not inherit HamioDialog.
    /// </summary>
    public static void HideDialogWithAnimation(Dialog dialog, View card)
    {
        if (dialog == null)
            return;
        AnimateDialogOut(card, () =>
        {
            try
            {
                if (dialog.IsShowing)
                    dialog.Dismiss();
            }
            catch
            {
                // dialog 已经关闭
            }
        });
    }

    /// <summary>圆角尺度：卡片 / 控件 / 胶囊三档，全应用统一。</summary>
    public static class Radius
    {
        public const float Card = 18f;
        public const float Control = 14f;
        public const float Pill = 14f;
    }

    /// <summary>
    /// 统一的按压缩放：按下 0.97、抬起回弹，接近 iOS 的手感。
    /// 只做视觉反馈，不拦截点击（Handled 保持 false）。
    /// </summary>
    public static void Pressable(View view, float scale = 0.96f, bool haptic = false)
    {
        if (view == null)
            return;

        view.Clickable = true;
        view.Focusable = true;
        view.Touch += (s, e) =>
        {
            var action = e.Event?.Action ?? MotionEventActions.Cancel;
            view.Animate().Cancel();
            var ease = new PathInterpolator(0.22f, 1f, 0.36f, 1f);
            if (action == MotionEventActions.Down)
            {
                view.Animate()
                    .ScaleX(scale).ScaleY(scale)
                    .SetDuration(140)
                    .SetInterpolator(ease)
                    .Start();
                if (haptic)
                    view.PerformHapticFeedback(FeedbackConstants.KeyboardTap);
            }
            else if (action == MotionEventActions.Up ||
                     action == MotionEventActions.Cancel)
            {
                view.Animate()
                    .ScaleX(1f).ScaleY(1f)
                    .SetDuration(180)
                    .SetInterpolator(ease)
                    .Start();
            }

            e.Handled = false;
        };
    }

    public static Drawable Ripple(Context c, Color fill, float radiusDp, Color ripple,
        Color? stroke = null, float strokeDp = 1f)
    {
        var content = RoundRect(c, fill, radiusDp, stroke, strokeDp);
        var mask = RoundRect(c, Color.White, radiusDp);
        return new RippleDrawable(
            Android.Content.Res.ColorStateList.ValueOf(ripple), content, mask);
    }

    /// <summary>带渐变的胶囊主按钮，白色高光涟漪。</summary>
    /// <summary>主按钮渐变：从主题强调色轻微提亮到压深，保证白字在暖金/珊瑚主题下也能读清。</summary>
    public static Color ButtonGradientStart => AccentPillStart;
    public static Color ButtonGradientEnd => AccentPillEnd;

    public static Drawable GradientRipple(Context c, Color start, Color end,
        float radiusDp, Color ripple)
    {
        var content = Gradient(c, start, end, radiusDp);
        var mask = RoundRect(c, Color.White, radiusDp);
        return new RippleDrawable(
            Android.Content.Res.ColorStateList.ValueOf(ripple), content, mask);
    }

    /// <summary>卡片化容器：白底、细边、统一圆角，不投影（避免边缘被裁切）。</summary>
    public static LinearLayout SoftCard(Context c, float radiusDp = Radius.Card)
    {
        return Card(c, radiusDp);
    }

    public static bool IsLandscape(Context c)
    {
        return c.Resources.Configuration.Orientation ==
               Android.Content.Res.Orientation.Landscape;
    }

    /// <summary>平板判定：最小宽度 ≥ 600dp，覆盖 7 寸以上平板和折叠屏展开态。</summary>
    public static bool IsTablet(Context c)
        => c.Resources.Configuration.SmallestScreenWidthDp >= 600;

    /// <summary>是否使用左侧竖向导航：横屏或平板。竖屏手机才用底部胶囊栏。</summary>
    public static bool UseNavRail(Context c) => IsLandscape(c) || IsTablet(c);

    /// <summary>
    /// 包含状态栏/导航栏的真实窗口像素尺寸。Theme 导入背景和玻璃采样底图都必须用这个尺寸，
    /// 否则 DisplayMetrics 会少掉系统栏高度，底部玻璃采样被 clamp 成一条横带。
    /// </summary>
    public static void RealScreenSize(Context c, out int width, out int height)
    {
        var metrics = c.Resources.DisplayMetrics;
        width = Math.Max(1, metrics.WidthPixels);
        height = Math.Max(1, metrics.HeightPixels);
        if (c is Activity activity)
        {
            var decor = activity.Window?.DecorView;
            if (decor != null && decor.Width > 0 && decor.Height > 0)
            {
                width = decor.Width;
                height = decor.Height;
            }
        }
    }

    public static int ScreenWidthDp(Context c)
        => (int)(c.Resources.DisplayMetrics.WidthPixels / c.Resources.DisplayMetrics.Density);

    public static int ScreenHeightDp(Context c)
        => (int)(c.Resources.DisplayMetrics.HeightPixels / c.Resources.DisplayMetrics.Density);

    /// <summary>
    /// 内容区最大宽度（dp）。手机铺满，平板居中留白，避免一行文字横跨整块屏幕。
    /// 返回 0 表示跟随父容器。
    /// </summary>
    public static int ContentMaxWidth(Context c)
    {
        if (!IsTablet(c))
            return 0;
        return IsLandscape(c) ? 1040 : 700;
    }

    /// <summary>
    /// 横屏隐藏系统状态栏，保留“从顶部下滑临时呼出”的手势；
    /// 竖屏恢复常驻状态栏。所有带 edge-to-edge 的页面共用这一套规则。
    /// </summary>
    public static void ApplyStatusBarVisibility(Activity activity)
    {
        if (activity?.Window?.DecorView == null) return;
        try
        {
            var controller = WindowCompat.GetInsetsController(activity.Window, activity.Window.DecorView);
            if (controller == null) return;

            if (IsLandscape(activity))
            {
                // 横屏全屏：状态栏和底部导航条一起收起；页面不再额外留
                // 56dp 空白，内容直接铺到屏幕底边，避免出现一条“空白色带”。
                controller.SystemBarsBehavior =
                    WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
                controller.Hide(WindowInsetsCompat.Type.StatusBars()
                    | WindowInsetsCompat.Type.NavigationBars());
            }
            else
            {
                controller.Show(WindowInsetsCompat.Type.StatusBars()
                    | WindowInsetsCompat.Type.NavigationBars());
                controller.AppearanceLightStatusBars = true;
                controller.AppearanceLightNavigationBars = true;
            }
        }
        catch
        {
            // 个别 ROM 的 InsetsController 在 Activity 刚创建时会短暂不可用，
            // 页面仍可正常显示，下一次 OnResume 会再试一次。
        }
    }

    public static int StatusBarHeight(Context c)
    {
        var id = c.Resources.GetIdentifier("status_bar_height", "dimen", "android");
        if (id > 0)
            return c.Resources.GetDimensionPixelSize(id);
        return Dp(c, 24);
    }

    public static int NavigationBarHeight(Context c)
    {
        var id = c.Resources.GetIdentifier("navigation_bar_height", "dimen", "android");
        if (id > 0)
            return c.Resources.GetDimensionPixelSize(id);
        return 0;
    }

    public static int Dp(Context c, float dp)
        => (int)(dp * c.Resources.DisplayMetrics.Density + 0.5f);

    /// <summary>把一组 Color 转成 Drawable/Shader 需要的 int[]。</summary>
    public static int[] Argb(params Color[] colors)
    {
        var values = new int[colors.Length];
        for (var i = 0; i < colors.Length; i++)
            values[i] = colors[i].ToArgb();
        return values;
    }

    /// <summary>输入框背景：描边关闭时用浅底色，避免白底卡片上“看不见输入框”。</summary>
    public static Drawable FieldBackground(Context c, float radiusDp = 12f)
        => RoundRect(c, ShowStrokes ? Surface : SurfaceSoft, radiusDp,
            ShowStrokes ? Stroke : (Color?)null, 1f);

    public static GradientDrawable RoundRect(Context c, Color fill, float radiusDp,
        Color? stroke = null, float strokeDp = 1f)
    {
        var d = new GradientDrawable();
        d.SetColor(fill);
        d.SetCornerRadius(Dp(c, radiusDp));
        if (!FrostMode) stroke = Border(stroke);
        if (stroke != null)
            d.SetStroke(Dp(c, strokeDp), stroke.Value);
        return d;
    }

    /// <summary>只有上方两角是圆角的容器，用于 iOS 底部面板。</summary>
    public static GradientDrawable RoundRectTop(Context c, Color fill, float radiusDp,
        Color? stroke = null, float strokeDp = 1f)
    {
        var d = new GradientDrawable();
        d.SetColor(fill);
        var r = Dp(c, radiusDp);
        d.SetCornerRadii(new[] { r, r, r, r, 0f, 0f, 0f, 0f });
        if (!FrostMode) stroke = Border(stroke);
        if (stroke != null)
            d.SetStroke(Dp(c, strokeDp), stroke.Value);
        return d;
    }

    public static GradientDrawable Gradient(Context c, Color start, Color end,
        float radiusDp, Color? stroke = null, bool horizontal = false)
    {
        var d = new GradientDrawable(
            horizontal ? GradientDrawable.Orientation.LeftRight : GradientDrawable.Orientation.TopBottom,
            new[] { start.ToArgb(), end.ToArgb() });
        d.SetCornerRadius(Dp(c, radiusDp));
        if (!FrostMode) stroke = Border(stroke);
        if (stroke != null)
            d.SetStroke(Dp(c, 1), stroke.Value);
        return d;
    }

    /// <summary>
    /// 自定义壁纸顶部的柔白渐隐：标题直接压在照片上时，保证状态栏和页头可读。
    /// 只铺在页面内容后面，不拦截触摸。
    /// </summary>
    public static Drawable HeaderScrim(Context c, float heightDp = 132f)
    {
        if (FrostMode) return new ColorDrawable(Color.Transparent);
        var d = new GradientDrawable(GradientDrawable.Orientation.TopBottom,
            new[]
            {
                Color.Argb(196, 250, 253, 255).ToArgb(),
                Color.Argb(120, 250, 253, 255).ToArgb(),
                Color.Transparent.ToArgb()
            });
        d.SetSize(1, Math.Max(1, Dp(c, heightDp)));
        return d;
    }

    public static TextView Text(Context c, string text, float sp, Color color, bool medium = false)
    {
        var tv = new TextView(c);
        tv.Text = LanguageManager.Translate(text);
        tv.SetTextSize(ComplexUnitType.Sp, sp);
        tv.SetTextColor(color);
        tv.SetIncludeFontPadding(false);
        tv.SetLineSpacing(0f, 1.18f);
        if (medium)
            tv.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        if (FrostMode)
            tv.SetShadowLayer(3.6f, 0f, 1f, Color.Argb(88, 4, 16, 38));
        return tv;
    }

    public static TextView SectionLabel(Context c, string text)
    {
        var tv = Text(c, text, 9.5f, TextMuted, true);
        tv.SetAllCaps(true);
        return tv;
    }

    public static TextView Overline(Context c, string text)
    {
        var tv = Text(c, text, 9.5f, AccentDeep, true);
        tv.SetAllCaps(true);
        return tv;
    }

    public static TextView Chip(Context c, string text, bool accent = true)
    {
        var tv = Text(c, text, 10.5f, accent ? AccentDeep : TextGray, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 12), Dp(c, 0), Dp(c, 12), Dp(c, 0));
        tv.Background = Ripple(c, accent ? AccentSoft : SurfaceSoft, Radius.Pill,
            AccentHalo, accent ? null : Stroke, 1f);
        return tv;
    }

    public static TextView IconBadge(Context c, string glyph, float sizeDp = 40f,
        bool filled = true)
    {
        var tv = Text(c, glyph, 17f, filled ? AccentDeep : TextGray, true);
        tv.Gravity = GravityFlags.Center;
        tv.Background = RoundRect(c, filled ? AccentSoft : SurfaceSoft, sizeDp / 2f,
            filled ? AccentBorder : Stroke);
        return tv;
    }

    public static ImageView LineIconBadge(Context c, int iconResId, float sizeDp = 32f,
        bool filled = true)
    {
        var icon = new ImageView(c);
        icon.SetImageResource(iconResId);
        icon.SetScaleType(ImageView.ScaleType.CenterInside);
        icon.SetColorFilter(FrostMode ? (filled ? Color.Rgb(228, 240, 255) : Color.Rgb(198, 222, 250)) : (filled ? AccentDeep : TextGray), PorterDuff.Mode.SrcIn);
        icon.SetPadding(Dp(c, 8), Dp(c, 8), Dp(c, 8), Dp(c, 8));
        icon.Background = RoundRect(c, FrostMode ? (filled ? Color.Argb(102, 54, 110, 184) : Color.Argb(80, 32, 62, 110)) : (filled ? AccentSoft : SurfaceSoft), sizeDp / 2f,
            FrostMode ? Color.Argb(64, 190, 224, 255) : (filled ? AccentBorder : Stroke));
        return icon;
    }

    public static TextView PrimaryButton(Context c, string text, float heightDp = 56f)
    {
        var tv = Text(c, text, 14f, Color.White, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 18), 0, Dp(c, 18), 0);
        // MiuShell 天蓝胶囊主按钮
        tv.Background = GradientRipple(c, AccentPillStart, AccentPillEnd, Math.Min(28f, heightDp / 2f),
            Color.Argb(51, 255, 255, 255));
        tv.Clickable = true;
        tv.Focusable = true;
        tv.SetMinHeight(Dp(c, heightDp));
        tv.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(c, heightDp));
        return tv;
    }

    public static TextView TonalButton(Context c, string text, float heightDp = 44f)
    {
        var tv = Text(c, text, 12.5f, AccentDeep, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 16), 0, Dp(c, 16), 0);
        tv.Background = Ripple(c, AccentSoft, Radius.Pill, AccentHalo, AccentBorder, 1f);
        tv.SetMinHeight(Dp(c, heightDp));
        return tv;
    }

    public static TextView OutlinedButton(Context c, string text, float heightDp = 44f)
    {
        var tv = Text(c, text, 12.5f, TextMain, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 16), 0, Dp(c, 16), 0);
        tv.Background = Ripple(c, ShowStrokes ? Surface : SurfaceSoft, Radius.Pill, AccentGhost, Stroke, 1f);
        tv.SetMinHeight(Dp(c, heightDp));
        return tv;
    }

    public static TextView ActionPill(Context c, string text, bool accent = false)
    {
        if (FrostMode)
        {
            var ftv = Text(c, text, 10.5f,
                accent ? Color.Rgb(19, 42, 79) : Color.Rgb(224, 238, 255), true);
            ftv.Gravity = GravityFlags.Center;
            ftv.SetPadding(Dp(c, 11), 0, Dp(c, 11), 0);
            ftv.Background = accent ? FrostKit.RippleBright(c, Radius.Pill)
                : FrostKit.RippleGlass(c, Radius.Pill, 108);
            return ftv;
        }
        var tv = Text(c, text, 10.5f, accent ? AccentDeep : TextGray, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 10), 0, Dp(c, 10), 0);
        // MiuShell 胶囊按钮：强调=浅主题色底+主题色边；普通=极浅蓝白底+浅蓝细边
        tv.Background = Ripple(c,
            accent ? AccentSoft : Color.Rgb(245, 249, 253), 20f, AccentGhost,
            accent ? Accent : Stroke, 1f);
        return tv;
    }

    public static TextView TextButton(Context c, string text, Color? color = null)
    {
        var tv = Text(c, text, 11f, color ?? AccentDeep, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 10), Dp(c, 6), Dp(c, 10), Dp(c, 6));
        tv.SetMinHeight(Dp(c, 34));
        tv.Clickable = true;
        tv.Focusable = true;
        return tv;
    }

    public static TextView PillButton(Context c, string text, bool accent = false, float heightDp = 52f)
    {
        var tv = Text(c, text, 13f, accent ? AccentDeep : TextMain, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 16), 0, Dp(c, 16), 0);
        tv.Background = Ripple(c, accent ? AccentSoft : CardBg, Radius.Pill,
            accent ? AccentHalo : AccentGhost, accent ? AccentBorder : Stroke, 1f);
        tv.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(c, heightDp));
        return tv;
    }

    public static TextView SmallAction(Context c, string text, Color? color = null)
    {
        var tv = Text(c, text, 11.5f, color ?? AccentDeep, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 10), Dp(c, 7), Dp(c, 10), Dp(c, 7));
        tv.Background = Ripple(c, color == null ? AccentSoft : SurfaceSoft, 13f,
            AccentHalo, color == null ? AccentBorder : Stroke, 1f);
        return tv;
    }

    public static void StyleSwitch(SwitchCompat sw)
    {
        if (FrostMode) { FrostKit.StyleFrostSwitch(sw); return; }
        var states = new int[][]
        {
            new int[] { Android.Resource.Attribute.StateChecked },
            new int[0]
        };
        // iOS 开关：白色滑块，开启为系统绿，关闭为浅灰轨道。
        sw.ThumbTintList = new ColorStateList(states,
            new[] { Color.White.ToArgb(), Color.White.ToArgb() });
        sw.TrackTintList = new ColorStateList(states,
            new[] { Color.Rgb(52, 199, 89).ToArgb(), Color.Rgb(233, 233, 234).ToArgb() });
    }

    public static LinearLayout Card(Context c, float radiusDp = 16f)
    {
        radiusDp = Math.Min(radiusDp, 20f);
        var card = new LinearLayout(c);
        card.Orientation = Orientation.Vertical;
        card.SetPadding(Dp(c, 14), Dp(c, 14), Dp(c, 14), Dp(c, 14));
        card.Background = RoundRect(c, CardBg, radiusDp, Stroke);
        card.Elevation = 0f;
        return card;
    }

    public static TextView HeaderBadge(Context c, string text)
    {
        var tv = Text(c, text, 10f, AccentDeep, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 10), 0, Dp(c, 10), 0);
        tv.Background = RoundRect(c, Surface, 12f, Stroke, 1f);
        return tv;
    }

    public static ImageView LineIcon(Context c, int iconResId, float sizeDp = 20f,
        Color? tint = null)
    {
        var icon = new ImageView(c);
        icon.SetImageResource(iconResId);
        icon.SetScaleType(ImageView.ScaleType.CenterInside);
        icon.SetColorFilter((tint ?? (FrostMode ? Color.Rgb(220, 236, 255) : AccentDeep)), PorterDuff.Mode.SrcIn);
        icon.SetPadding(Dp(c, 2), Dp(c, 2), Dp(c, 2), Dp(c, 2));
        return icon;
    }

    public static LinearLayout Row(Context c, int topDp = 0)
    {
        var row = new LinearLayout(c);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);
        if (topDp > 0)
            row.SetPadding(0, Dp(c, topDp), 0, 0);
        return row;
    }

    public static View Divider(Context c, int topDp = 8, int bottomDp = 8)
    {
        var v = new View(c);
        v.SetBackgroundColor(Stroke);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(c, 1));
        lp.TopMargin = Dp(c, topDp);
        lp.BottomMargin = Dp(c, bottomDp);
        v.LayoutParameters = lp;
        return v;
    }

    public static Space Spacer(Context c, float dp)
    {
        var space = new Space(c);
        space.LayoutParameters = new LinearLayout.LayoutParams(1, Dp(c, dp));
        return space;
    }
}
