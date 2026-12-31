using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

/// <summary>
///     M3 悬浮分段导航：白色胶囊、整块滑动指示器、统一 emphasized easing。
///     传入图标时使用 M3 NavigationBar 的上下结构，不传时保持纯文字分段控件。
/// </summary>
internal class SegmentedBar : ViewGroup
{
    readonly List<LinearLayout> segments = new();
    readonly List<TextView> labels = new();
    readonly List<ImageView> icons = new();
    readonly View indicator;
    readonly int padH;
    readonly int padV;
    readonly int barHeight;
    readonly float labelTextSize;
    readonly bool filledActive;

    int selectedIndex;
    float animatedIndex;
    int segWidth;
    ValueAnimator animator;

    public event Action<int> SelectionChanged;

    public int SelectedIndex => selectedIndex;

    public SegmentedBar(Context context, string[] items, float heightDp = 56f,
        float labelSp = 14f, int[] iconResIds = null, bool filledActive = false)
        : base(context)
    {
        this.filledActive = filledActive;
        padH = UiKit.Dp(context, 5);
        padV = UiKit.Dp(context, 5);
        barHeight = UiKit.Dp(context, heightDp);
        labelTextSize = labelSp;

        // 旧版 1.1.0：整条是 pill 轨道，选中项是浅蓝滑块，不是 iOS 白滑块。
        Background = UiKit.RoundRect(context, UiKit.SurfaceSoft,
            Math.Min(15f, heightDp / 2f), UiKit.Stroke);

        indicator = new View(context);
        indicator.Background = UiKit.RoundRect(context, UiKit.AccentSoft,
            Math.Min(12f, (heightDp - 10f) / 2f), UiKit.AccentBorder);
        indicator.Clickable = false;
        AddView(indicator);

        for (int i = 0; i < items.Length; i++)
        {
            int index = i;
            bool withIcon = iconResIds != null && i < iconResIds.Length && iconResIds[i] != 0;

            var segment = new LinearLayout(context);
            segment.Orientation = withIcon ? Orientation.Vertical : Orientation.Horizontal;
            segment.SetGravity(GravityFlags.Center);
            segment.Clickable = true;
            segment.Focusable = true;

            var label = UiKit.Text(context, items[i],
                withIcon ? 11.5f : labelTextSize, UiKit.TextGray, true);
            label.Gravity = GravityFlags.Center;
            label.SetSingleLine(true);
            label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;

            ImageView icon = null;
            if (withIcon)
            {
                icon = new ImageView(context);
                icon.SetImageResource(iconResIds[i]);
                icon.SetColorFilter(UiKit.TextGray, PorterDuff.Mode.SrcIn);
                segment.AddView(icon, new LinearLayout.LayoutParams(
                    UiKit.Dp(context, 18), UiKit.Dp(context, 18)));

                var labelLp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent,
                    ViewGroup.LayoutParams.WrapContent);
                labelLp.TopMargin = UiKit.Dp(context, 3);
                segment.AddView(label, labelLp);
            }
            else
            {
                segment.AddView(label, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.MatchParent));
            }

            segment.Click += (s, e) =>
            {
                if (selectedIndex == index)
                    return;
                SetSelected(index, true);
                SelectionChanged?.Invoke(index);
            };

            segments.Add(segment);
            labels.Add(label);
            icons.Add(icon);
            AddView(segment);
        }

        UpdateLabelColors();
    }

    /// <summary>把底栏交给外层液态玻璃容器，自身只保留透明轨道和玻璃选中块。</summary>
    public void UseGlass(Color? indicatorFill = null, Color? indicatorBorder = null)
    {
        if (indicator == null)
            return;

        var density = Context.Resources.DisplayMetrics.Density;
        var radius = Math.Max(10f, (barHeight / density - 10f) / 2f);
        // MiuShell 分段：可见的浅蓝白轨道胶囊 + 浮起的纯白选中块
        Background = UiKit.RoundRect(Context, Color.Argb(240, 241, 246, 251), radius,
            Color.Rgb(216, 229, 242), 1f);
        if (!ThemeManager.LiquidGlassEnabled)
        {
            indicator.Background = UiKit.RoundRect(Context,
                Color.Argb(255, 255, 255, 255), radius, UiKit.Accent, 1f);
            return;
        }

        indicator.Background = UiKit.RoundRect(Context,
            indicatorFill ?? Color.Argb(255, 255, 255, 255), radius,
            indicatorBorder ?? Color.Argb(205, 255, 255, 255), 1f);
    }

    /// <summary>图标飞行用：读取第 index 个 Tab 图标在屏幕上的中心坐标（不影响原绘制）。</summary>
    public void GetIconCenterInWindow(int index, out float cx, out float cy)
    {
        cx = cy = 0f;
        if (index < 0 || index >= icons.Count || icons[index] == null) return;
        var loc = new int[2];
        icons[index].GetLocationInWindow(loc);
        cx = loc[0] + icons[index].Width / 2f;
        cy = loc[1] + icons[index].Height / 2f;
    }

    public void SetIconAlphaForFlight(int index, float alpha)
    {
        if (index < 0 || index >= icons.Count || icons[index] == null) return;
        icons[index].Alpha = alpha;
    }

    public void SpringIconArrive(int index)
    {
        if (index < 0 || index >= icons.Count || icons[index] == null) return;
        var iv = icons[index];
        iv.Alpha = 1f;
        iv.ScaleX = 0.55f;
        iv.ScaleY = 0.55f;
        iv.Animate().ScaleX(1f).ScaleY(1f).SetDuration(240)
            .SetInterpolator(new PathInterpolator(0.34f, 1.38f, 0.64f, 1f)).Start();
    }

    public void SetSelected(int index, bool animate)
    {
        if (index < 0 || index >= segments.Count)
            return;

        selectedIndex = index;
        UpdateLabelColors();

        animator?.Cancel();
        float target = index;
        if (!animate)
        {
            animatedIndex = target;
            UpdateIndicator();
            return;
        }

        animator = ValueAnimator.OfFloat(animatedIndex, target);
        animator.SetDuration(260);
        animator.SetInterpolator(new PathInterpolator(0.2f, 0f, 0f, 1f));
        animator.Update += (s, e) =>
        {
            animatedIndex = (float)e.Animation.AnimatedValue;
            UpdateIndicator();
        };
        animator.Start();
    }

    void UpdateIndicator()
    {
        if (indicator == null || segWidth <= 0)
            return;
        indicator.TranslationX = animatedIndex * segWidth;
    }

    void UpdateLabelColors()
    {
        for (int i = 0; i < labels.Count; i++)
        {
            var color = i == selectedIndex
                ? (UiKit.FrostMode ? Color.Rgb(255, 255, 255) : UiKit.AccentDeep)
                : UiKit.TextGray;
            labels[i].SetTextColor(color);
            // 选中项用 medium，未选中回到 regular：颜色之外再多一层层级差。
            labels[i].Typeface = Typeface.Create(
                i == selectedIndex ? "sans-serif-medium" : "sans-serif",
                TypefaceStyle.Normal);
            icons[i]?.SetColorFilter(color, PorterDuff.Mode.SrcIn);
        }
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int width = MeasureSpec.GetSize(widthMeasureSpec);
        SetMeasuredDimension(width, barHeight);

        int innerWidth = width - padH * 2;
        segWidth = segments.Count == 0 ? 0 : innerWidth / segments.Count;
        int innerHeight = barHeight - padV * 2;

        for (int i = 0; i < segments.Count; i++)
        {
            segments[i].Measure(
                MeasureSpec.MakeMeasureSpec(segWidth, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(innerHeight, MeasureSpecMode.Exactly));
        }

        indicator.Measure(
            MeasureSpec.MakeMeasureSpec(segWidth, MeasureSpecMode.Exactly),
            MeasureSpec.MakeMeasureSpec(innerHeight, MeasureSpecMode.Exactly));
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int innerHeight = barHeight - padV * 2;
        indicator.Layout(padH, padV, padH + segWidth, padV + innerHeight);
        indicator.TranslationX = animatedIndex * segWidth;

        for (int i = 0; i < segments.Count; i++)
        {
            int left = padH + i * segWidth;
            segments[i].Layout(left, padV, left + segWidth, padV + innerHeight);
        }
    }
}
