using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;
using AndroidX.Core.Content;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// Nexus 详情页的本地视觉层：沿用 UiKit 的卡片/圆角/排版，颜色跟随软件主题。
/// </summary>
internal static class NexusStyle
{
    // 跟随软件当前主题：强调色、背景、文字色都复用 UiKit，
    // 不再把详情页固定成 Nexus 的绿色。
    public static Color Green => UiKit.AccentDeep;          // 顶栏
    public static Color GreenBright => UiKit.AccentDeep;    // 按钮 / 选中
    public static Color GreenSoft => UiKit.AccentSoft;
    public static Color GreenStroke => UiKit.AccentBorder;
    public static Color Page => UiKit.Bg;
    public static Color Surface => UiKit.CardBg;
    public static Color TextMain => UiKit.TextMain;
    public static Color TextSub => UiKit.TextGray;
    public static Color TextMuted => UiKit.TextMuted;
    public static Color TagBg => UiKit.SurfaceSoft;
    public static Color Stroke => UiKit.Stroke;
    public static Color Red => UiKit.Danger;
    public static Color RedSoft => Color.Argb(18, 224, 90, 79);
    public static Color Amber => Color.Rgb(166, 120, 26);
    public static Color AmberSoft => Color.Rgb(255, 247, 226);

    public static int Dp(Context c, float dp)
        => (int)(dp * c.Resources.DisplayMetrics.Density + 0.5f);

    public static GradientDrawable RoundRect(
        Context c, Color fill, float radiusDp, Color? stroke = null, float strokeWidthDp = 1f)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(fill.ToArgb());
        drawable.SetCornerRadius(Dp(c, radiusDp));
        if (stroke.HasValue)
            drawable.SetStroke(Math.Max(1, Dp(c, strokeWidthDp)), stroke.Value);
        return drawable;
    }

    public static Drawable Ripple(
        Context c, Color fill, float radiusDp, Color ripple,
        Color? stroke = null, float strokeWidthDp = 1f)
    {
        var content = RoundRect(c, fill, radiusDp, stroke, strokeWidthDp);
        var mask = RoundRect(c, Color.White, radiusDp);
        return new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(ripple), content, mask);
    }

    public static Drawable RippleCircle(Context c, Color fill, Color ripple)
        => Ripple(c, fill, 100f, ripple, null);

    public static TextView Text(Context c, string text, float sp, Color color, bool medium = false)
    {
        var tv = new TextView(c);
        tv.Text = LanguageManager.T(text);
        tv.SetTextSize(ComplexUnitType.Sp, sp);
        tv.SetTextColor(color);
        tv.SetIncludeFontPadding(false);
        tv.SetLineSpacing(0f, 1.15f);
        tv.Typeface = Typeface.Create(
            medium ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal);
        return tv;
    }

    public static LinearLayout Card(Context c, float radiusDp = 18f)
    {
        var card = new LinearLayout(c);
        card.Orientation = Orientation.Vertical;

        if (!ThemeManager.LiquidGlassEnabled)
        {
            card.Background = RoundRect(c, Surface, radiusDp, Stroke, 1f);
            return card;
        }

        // 详情页没有单独的玻璃采样容器，这里用半透明白 + 顶部高光渐变模拟同一套玻璃层；
        // 自定义壁纸下透明一点，让底图能透出来，但文字仍压在足够白的一层上。
        var custom = ThemeManager.HasCustomBackground;
        var top = custom ? 178 : 236;
        var bottom = custom ? 156 : 228;
        var bg = new GradientDrawable(GradientDrawable.Orientation.TopBottom,
            new[]
            {
                Color.Argb(top, 255, 255, 255).ToArgb(),
                Color.Argb(bottom, 255, 255, 255).ToArgb()
            });
        bg.SetCornerRadius(Dp(c, radiusDp));
        bg.SetStroke(Math.Max(1, Dp(c, 1f)),
            custom ? Color.Argb(210, 255, 255, 255) : Stroke);
        card.Background = bg;
        return card;
    }

    public static TextView Pill(Context c, string text, bool green = true)
    {
        var tv = Text(c, text, 11.5f, green ? GreenBright : TextSub, true);
        tv.SetPadding(Dp(c, 10), Dp(c, 5), Dp(c, 10), Dp(c, 5));
        tv.Background = RoundRect(c, green ? GreenSoft : TagBg, 14f,
            green ? GreenStroke : Stroke);
        return tv;
    }

    public static TextView GreenButton(Context c, string text, float heightDp = 48f)
    {
        var tv = Text(c, text, 13.5f, Color.White, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 16), 0, Dp(c, 16), 0);
        tv.Clickable = true;
        tv.Focusable = true;
        tv.Background = UiKit.GradientRipple(c, UiKit.ButtonGradientStart,
            UiKit.ButtonGradientEnd, 14f, Color.Argb(52, 255, 255, 255));
        tv.SetMinHeight(Dp(c, (int)heightDp));
        return tv;
    }

    public static TextView OutlinedButton(Context c, string text, float heightDp = 42f)
    {
        var tv = Text(c, text, 12f, GreenBright, true);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 14), 0, Dp(c, 14), 0);
        tv.Clickable = true;
        tv.Focusable = true;
        tv.Background = Ripple(c, Surface, 12f, UiKit.AccentHalo, GreenStroke);
        tv.SetMinHeight(Dp(c, (int)heightDp));
        return tv;
    }

    public static TextView TextButton(Context c, string text, Color? color = null)
    {
        var tv = Text(c, text, 11.5f, color ?? GreenBright, true);
        tv.SetPadding(Dp(c, 6), Dp(c, 5), Dp(c, 6), Dp(c, 5));
        tv.SetMinHeight(Dp(c, 34));
        tv.Clickable = true;
        tv.Focusable = true;
        tv.Background = Ripple(c, Color.Transparent, 8f, UiKit.AccentGhost);
        return tv;
    }

    public static ImageView IconButton(
        Context c, int drawableId, Color tint, float sizeDp = 40f, string description = "")
    {
        var icon = new ImageView(c);
        icon.SetImageResource(drawableId);
        icon.SetColorFilter(tint, PorterDuff.Mode.SrcIn);
        icon.SetScaleType(ImageView.ScaleType.CenterInside);
        icon.SetPadding(Dp(c, 9), Dp(c, 9), Dp(c, 9), Dp(c, 9));
        icon.Background = Ripple(c, Color.Transparent, 100f,
            Color.Argb(45, 255, 255, 255));
        icon.Clickable = true;
        icon.Focusable = true;
        icon.ContentDescription = description;
        icon.SetMinimumWidth(Dp(c, (int)sizeDp));
        icon.SetMinimumHeight(Dp(c, (int)sizeDp));
        return icon;
    }

    public static FrameLayout IconBadge(Context c, int drawableId, Color tint, Color background, float sizeDp = 34f)
    {
        var box = new FrameLayout(c);
        box.Background = RoundRect(c, background, 100f);
        box.SetMinimumWidth(Dp(c, (int)sizeDp));
        box.SetMinimumHeight(Dp(c, (int)sizeDp));
        var icon = new ImageView(c);
        icon.SetImageResource(drawableId);
        icon.SetColorFilter(tint, PorterDuff.Mode.SrcIn);
        icon.SetScaleType(ImageView.ScaleType.CenterInside);
        box.AddView(icon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return box;
    }

    public static View Divider(Context c, Color? color = null, float topDp = 0, float bottomDp = 0)
    {
        var divider = new View(c);
        var fill = color ?? Stroke;
        divider.SetBackgroundColor(fill);
        return divider;
    }

    public static View Spacer(Context c, float heightDp)
    {
        var view = new View(c);
        view.SetMinimumHeight(Dp(c, (int)heightDp));
        return view;
    }

    public static TextView SectionTitle(Context c, string text)
        => Text(c, text, 17f, TextMain, true);

    public static TextView Body(Context c, string text, float sp = 13.5f, Color? color = null)
    {
        var tv = Text(c, text, sp, color ?? TextSub);
        tv.SetLineSpacing(0f, 1.35f);
        tv.SetTextIsSelectable(true);
        return tv;
    }

    public static string FormatCount(long value)
    {
        if (value >= 100000000) return $"{value / 100000000d:0.#}亿";
        if (value >= 10000) return $"{value / 10000d:0.#}万";
        if (value >= 1000) return $"{value / 1000d:0.#}k";
        return value.ToString();
    }
}

/// <summary>会自动换行的标签容器，避免长标签横着把页面撑破。</summary>
internal sealed class NexusFlowLayout : ViewGroup
{
    public int HorizontalSpacing { get; set; }
    public int VerticalSpacing { get; set; }

    public NexusFlowLayout(Context c) : base(c)
    {
        HorizontalSpacing = NexusStyle.Dp(c, 7);
        VerticalSpacing = NexusStyle.Dp(c, 7);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var widthMode = MeasureSpec.GetMode(widthMeasureSpec);
        var widthSize = MeasureSpec.GetSize(widthMeasureSpec);
        var available = widthSize - PaddingLeft - PaddingRight;
        if (widthMode == MeasureSpecMode.Unspecified)
            available = int.MaxValue / 2;

        var x = 0;
        var y = 0;
        var rowHeight = 0;
        var contentWidth = 0;

        for (var i = 0; i < ChildCount; i++)
        {
            var child = GetChildAt(i);
            if (child.Visibility == ViewStates.Gone) continue;

            child.Measure(
                MeasureSpec.MakeMeasureSpec(available, MeasureSpecMode.AtMost),
                MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));

            var childWidth = Math.Min(child.MeasuredWidth, available);
            if (x > 0 && x + childWidth > available)
            {
                contentWidth = Math.Max(contentWidth, x - HorizontalSpacing);
                x = 0;
                y += rowHeight + VerticalSpacing;
                rowHeight = 0;
            }

            x += childWidth + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, child.MeasuredHeight);
            contentWidth = Math.Max(contentWidth, x - HorizontalSpacing);
        }

        var measuredWidth = widthMode == MeasureSpecMode.Exactly
            ? widthSize
            : Math.Min(widthSize, contentWidth + PaddingLeft + PaddingRight);
        var measuredHeight = y + rowHeight + PaddingTop + PaddingBottom;
        SetMeasuredDimension(
            ResolveSize(measuredWidth, widthMeasureSpec),
            ResolveSize(measuredHeight, heightMeasureSpec));
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        var available = Width - PaddingLeft - PaddingRight;
        var x = PaddingLeft;
        var y = PaddingTop;
        var rowHeight = 0;

        for (var i = 0; i < ChildCount; i++)
        {
            var child = GetChildAt(i);
            if (child.Visibility == ViewStates.Gone) continue;

            var childWidth = Math.Min(child.MeasuredWidth, available);
            if (x > PaddingLeft && x + childWidth > PaddingLeft + available)
            {
                x = PaddingLeft;
                y += rowHeight + VerticalSpacing;
                rowHeight = 0;
            }

            child.Layout(x, y, x + childWidth, y + child.MeasuredHeight);
            x += childWidth + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, child.MeasuredHeight);
        }
    }

    protected override LayoutParams GenerateDefaultLayoutParams()
        => new LayoutParams(LayoutParams.WrapContent, LayoutParams.WrapContent);
}

/// <summary>给大图做 20dp 圆角裁切。</summary>
internal sealed class NexusRoundOutlineProvider : ViewOutlineProvider
{
    readonly float _radius;

    public NexusRoundOutlineProvider(float radiusPx) => _radius = radiusPx;

    public override void GetOutline(View view, Outline outline)
    {
        outline.SetRoundRect(0, 0, view.Width, view.Height, _radius);
    }
}
