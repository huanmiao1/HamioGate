using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

/// <summary>
///     横屏左侧竖向胶囊导航。与底部 SegmentedBar 共用同一套主题 token。
/// </summary>
internal sealed class VerticalNavBar : LinearLayout
{
    readonly List<LinearLayout> pills = new();
    readonly List<TextView> labels = new();
    readonly List<ImageView> icons = new();
    int selectedIndex;

    public event Action<int> SelectionChanged;
    public int SelectedIndex => selectedIndex;

    public VerticalNavBar(Context context, string[] items, int[] iconResIds, float widthDp = 76f)
        : base(context)
    {
        Orientation = Orientation.Vertical;
        SetPadding(UiKit.Dp(context, 6), UiKit.Dp(context, 8),
            UiKit.Dp(context, 6), UiKit.Dp(context, 8));
        // iPad 式侧栏：外层导航壳负责玻璃/透明度，这里只保留内容。
        Background = null;
        Elevation = 0f;

        for (var i = 0; i < items.Length; i++)
        {
            var index = i;
            var slot = new LinearLayout(context);
            slot.Orientation = Orientation.Vertical;
            slot.SetGravity(GravityFlags.Center);
            slot.Clickable = true;
            slot.Focusable = true;
            slot.ContentDescription = items[i];

            var pill = new LinearLayout(context);
            pill.Orientation = Orientation.Vertical;
            pill.SetGravity(GravityFlags.Center);
            var pillLp = new LinearLayout.LayoutParams(
                UiKit.Dp(context, 64), UiKit.Dp(context, 64));
            slot.AddView(pill, pillLp);

            var icon = new ImageView(context);
            icon.SetImageResource(iconResIds[i]);
            icon.SetScaleType(ImageView.ScaleType.CenterInside);
            icon.SetColorFilter(UiKit.TextMuted, PorterDuff.Mode.SrcIn);
            pill.AddView(icon, new LinearLayout.LayoutParams(
                UiKit.Dp(context, 20), UiKit.Dp(context, 20)));

            var label = UiKit.Text(context, items[i], 10.5f, UiKit.TextMuted, true);
            label.Gravity = GravityFlags.Center;
            label.SetSingleLine(true);
            var labelLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            labelLp.TopMargin = UiKit.Dp(context, 3);
            pill.AddView(label, labelLp);

            slot.Click += (s, e) =>
            {
                if (selectedIndex == index)
                    return;
                SetSelected(index);
                SelectionChanged?.Invoke(index);
            };

            pills.Add(pill);
            labels.Add(label);
            icons.Add(icon);
            AddView(slot, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
        }

        SetSelected(0);
    }

    public void SetSelected(int index)
    {
        if (index < 0 || index >= pills.Count)
            return;
        selectedIndex = index;
        for (var i = 0; i < pills.Count; i++)
        {
            var active = i == selectedIndex;
            pills[i].Background = active
                ? (ThemeManager.LiquidGlassEnabled
                    ? UiKit.RoundRect(Context, Color.Argb(212, 255, 255, 255), 14f,
                        Color.Argb(176, 255, 255, 255), 1f)
                    : UiKit.RoundRect(Context, UiKit.AccentSoft, 14f))
                : null;
            labels[i].SetTextColor(active ? UiKit.AccentDeep : UiKit.TextMuted);
            icons[i].SetColorFilter(active ? UiKit.Accent : UiKit.TextMuted,
                PorterDuff.Mode.SrcIn);
        }
    }
}
