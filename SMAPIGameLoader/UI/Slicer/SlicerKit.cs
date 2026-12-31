using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;
using System.Collections.Generic;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.UI;

/// <summary>新版天蓝瓷白 Bento 设计令牌与基础控件工厂。</summary>
internal static class SlicerKit
{
    public static Color Brand => UiKit.Accent;
    public static Color BrandDeep => UiKit.AccentDeep;
    public static Color BrandSoft => UiKit.AccentSoft;
    public static Color Ink => Color.Rgb(18, 33, 54);
    public static Color Ink2 => Color.Rgb(84, 102, 124);
    public static Color Ink3 => Color.Rgb(130, 145, 165);
    public static Color Border => Color.Rgb(226, 236, 247);
    public static Color GlassStroke => Color.Argb(168, 255, 255, 255);
    public static Color SoftFill => Color.Rgb(242, 247, 253);
    public static Color Green => Color.Rgb(32, 176, 116);

    public static int Dp(Context c, float dp) => UiKit.Dp(c, dp);

    public static IInterpolator EaseMorph => new PathInterpolator(0.32f, 0.72f, 0f, 1f);
    public static IInterpolator EaseOut => new PathInterpolator(0.22f, 1f, 0.36f, 1f);
    public static IInterpolator EaseSpring => new PathInterpolator(0.34f, 1.38f, 0.64f, 1f);
    public static IInterpolator EaseLinear => new LinearInterpolator();

    public static GradientDrawable Rounded(Context c, Color fill, float radiusDp, Color? strokeColor = null)
    {
        var gd = new GradientDrawable();
        gd.SetColor(fill);
        gd.SetCornerRadius(Dp(c, radiusDp));
        if (strokeColor.HasValue)
            gd.SetStroke(Dp(c, 1), strokeColor.Value);
        return gd;
    }

    public static Drawable CardDrawable(Context c, float radiusDp = 22f)
        => GlassDrawable(c, 224, 198, radiusDp);

    /// <summary>半透柔白玻璃卡：斜向微渐变白 + 1dp 白高光细边，壁纸能隐约透出来但深字依然清晰。</summary>
    public static GradientDrawable GlassDrawable(Context c, int topAlpha = 226, int bottomAlpha = 198, float radiusDp = 22f)
    {
        var gd = new GradientDrawable(GradientDrawable.Orientation.TopBottom,
            new[] { Color.Argb(topAlpha, 255, 255, 255).ToArgb(), Color.Argb(bottomAlpha, 255, 255, 255).ToArgb() });
        gd.SetCornerRadius(Dp(c, radiusDp));
        gd.SetStroke(Dp(c, 1), Color.Argb(160, 255, 255, 255));
        return gd;
    }

    /// <summary>6 组低饱和柔彩图标配色：(背景色, 图标色)</summary>
    public static (Color Bg, Color Fg) SoftAccent(int index)
    {
        var list = new (Color, Color)[]
        {
            (Color.Rgb(232, 242, 255), Color.Rgb(47, 140, 242)),  // 0 天空蓝
            (Color.Rgb(230, 247, 240), Color.Rgb(31, 166, 120)),  // 1 薄荷绿
            (Color.Rgb(240, 235, 255), Color.Rgb(122, 92, 236)),  // 2 薰衣草紫
            (Color.Rgb(255, 241, 226), Color.Rgb(228, 134, 40)),  // 3 暖杏橙
            (Color.Rgb(227, 245, 250), Color.Rgb(28, 154, 184)),  // 4 冰川青
            (Color.Rgb(255, 235, 242), Color.Rgb(220, 86, 126)),  // 5 樱花粉
        };
        return list[((index % list.Length) + list.Length) % list.Length];
    }

    public static FrameLayout SoftIconTile(Context c, int iconRes, float boxDp, int accentIndex)
    {
        var (bg, fg) = SoftAccent(accentIndex);
        var box = new FrameLayout(c);
        box.Background = Rounded(c, bg, boxDp * 0.34f);
        var img = new ImageView(c);
        img.SetImageResource(iconRes);
        img.SetScaleType(ImageView.ScaleType.CenterInside);
        img.SetColorFilter(fg, PorterDuff.Mode.SrcIn);
        int pad = Dp(c, boxDp * 0.23f);
        img.SetPadding(pad, pad, pad, pad);
        box.AddView(img, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return box;
    }

    /// <summary>圆形半透玻璃小图标按钮（放在透明顶栏上，轻盈无块感）。</summary>
    public static FrameLayout CircleGlassButton(Context c, int iconRes, float sizeDp = 40f)
    {
        var b = new FrameLayout(c) { Clickable = true };
        b.Background = Rounded(c, Color.Argb(198, 255, 255, 255), sizeDp / 2f, Color.Argb(170, 255, 255, 255));
        b.Elevation = Dp(c, 1.5f);
        var iv = new ImageView(c);
        iv.SetImageResource(iconRes);
        iv.SetColorFilter(Color.Rgb(40, 62, 90), PorterDuff.Mode.SrcIn);
        iv.SetScaleType(ImageView.ScaleType.CenterInside);
        int pad = Dp(c, sizeDp * 0.25f);
        iv.SetPadding(pad, pad, pad, pad);
        b.AddView(iv, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        PressSpring(b, 0.9f);
        return b;
    }

    /// <summary>给直接放在壁纸上的文字加柔和白色光晕，保证任何壁纸上都清晰、且不需要底色块。</summary>
    public static TextView HaloText(Context c, string text, float sp, Color color, bool bold = false)
    {
        var tv = Label(c, text, sp, color, bold);
        tv.SetShadowLayer(Dp(c, 3.5f), 0f, Dp(c, 0.6f), Color.Argb(215, 255, 255, 255));
        return tv;
    }

    public static LinearLayout NewCard(Context c, float radiusDp = 22f, int padH = 16, int padV = 16)
    {
        var card = new LinearLayout(c) { Orientation = Orientation.Vertical };
        card.Background = CardDrawable(c, radiusDp);
        card.SetPadding(Dp(c, padH), Dp(c, padV), Dp(c, padH), Dp(c, padV));
        return card;
    }

    public static FrameLayout IconBox(Context c, int iconRes, float boxDp = 38f, float iconScale = 0.52f)
    {
        var box = new FrameLayout(c);
        box.Background = Rounded(c, BrandSoft, boxDp * 0.3f);
        box.LayoutParameters = new FrameLayout.LayoutParams(Dp(c, boxDp), Dp(c, boxDp));
        var img = new ImageView(c);
        img.SetImageResource(iconRes);
        img.SetScaleType(ImageView.ScaleType.CenterInside);
        img.SetColorFilter(BrandDeep, PorterDuff.Mode.SrcIn);
        int pad = Dp(c, boxDp * (1f - iconScale) / 2f);
        img.SetPadding(pad, pad, pad, pad);
        box.AddView(img, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return box;
    }

    public static TextView Label(Context c, string text, float sp, Color color, bool bold = false)
    {
        var tv = UiKit.Text(c, text, sp, color, bold);
        tv.SetSingleLine(true);
        tv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        return tv;
    }

    public static TextView PillButton(Context c, string text, bool filled, float heightDp = 36f, float sp = 12f)
    {
        var tv = Label(c, text, sp, filled ? Color.White : BrandDeep, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 14), 0, Dp(c, 14), 0);
        float radius = Math.Min(13f, heightDp * 0.32f);
        tv.Background = filled
            ? BrandGradient(c, radius)
            : Rounded(c, Color.Argb(175, 232, 243, 255), radius);
        tv.Clickable = true;
        PressSpring(tv, 0.96f);
        return tv;
    }

    public static GradientDrawable BrandGradient(Context c, float radiusDp)
    {
        var gd = new GradientDrawable(GradientDrawable.Orientation.LeftRight,
            new[] { Color.Rgb(84, 184, 255).ToArgb(), Color.Rgb(33, 142, 244).ToArgb() });
        gd.SetCornerRadius(Dp(c, radiusDp));
        return gd;
    }

    public static Drawable CanvasDrawable(Context c)
    {
        return new GradientDrawable(GradientDrawable.Orientation.TopBottom,
            new[] { Color.Rgb(245, 249, 254).ToArgb(), Color.Rgb(236, 244, 253).ToArgb() });
    }

    public static Drawable EdgeShadowDrawable()
    {
        return new GradientDrawable(GradientDrawable.Orientation.LeftRight,
            new[] { Color.Argb(72, 15, 34, 66).ToArgb(), Color.Argb(0, 15, 34, 66).ToArgb() });
    }

    public static void PressSpring(View v, float downScale = 0.965f)
    {
        if (v == null) return;
        v.Clickable = true;
        v.SetOnTouchListener(new SpringTouch(downScale));
    }

    sealed class SpringTouch : Java.Lang.Object, View.IOnTouchListener
    {
        readonly float downScale;
        public SpringTouch(float scale) { downScale = scale; }
        public bool OnTouch(View v, MotionEvent e)
        {
            var action = e.ActionMasked;
            if (action == MotionEventActions.Down)
            {
                v.Animate().Cancel();
                v.Animate().ScaleX(downScale).ScaleY(downScale)
                    .SetDuration(110).SetInterpolator(EaseOut).Start();
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.Cancel)
            {
                v.Animate().Cancel();
                v.Animate().ScaleX(1f).ScaleY(1f)
                    .SetDuration(260).SetInterpolator(EaseSpring).Start();
            }
            return false;
        }
    }

    /// <summary>逐行错峰：root 的直接可见子 View 依次上移 26dp 并淡入，间隔 34ms。</summary>
    public static void StaggerRows(ViewGroup root, long baseDelayMs = 0, float offsetDp = 26f)
    {
        if (root == null) return;
        int order = 0;
        for (int i = 0; i < root.ChildCount; i++)
        {
            var child = root.GetChildAt(i);
            if (child == null || child.Visibility != ViewStates.Visible) continue;
            if (child.Tag != null && child.Tag.ToString() == "nostagger") continue;

            child.Animate().Cancel();
            child.Alpha = 0f;
            child.TranslationY = Dp(root.Context, offsetDp);
            long delay = baseDelayMs + order * 34L;
            order++;
            child.Animate()
                .Alpha(1f)
                .TranslationY(0f)
                .SetStartDelay(delay)
                .SetDuration(360)
                .SetInterpolator(EaseOut)
                .WithEndAction(new Java.Lang.Runnable(() => {
                    try { child.Alpha = 1f; child.TranslationY = 0f; } catch { }
                }))
                .Start();
        }
    }
}
