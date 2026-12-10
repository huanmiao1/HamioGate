using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

/// <summary>
///     iOS 风格底部标签栏：整条通栏、顶部发丝线、图标在上文字在下，
///     选中只换色不画胶囊，避免 Android 分段控件的“悬浮胶囊”感。
/// </summary>
internal sealed class IosTabBar : LinearLayout
{
    readonly List<ImageView> icons = new();
    readonly List<TextView> labels = new();
    int selectedIndex = -1;

    public event Action<int> SelectionChanged;
    public int SelectedIndex => selectedIndex;

    public IosTabBar(Context context, string[] items, int[] iconResIds, int bottomInset)
        : base(context)
    {
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.Top);
        SetPadding(0, UiKit.Dp(context, 7), 0, bottomInset + UiKit.Dp(context, 5));
        Background = new TabBarBackground(context);
        Elevation = 0f;

        for (var i = 0; i < items.Length; i++)
        {
            var index = i;
            var item = new LinearLayout(context);
            item.Orientation = Orientation.Vertical;
            item.SetGravity(GravityFlags.CenterHorizontal);
            item.Clickable = true;
            item.Focusable = true;
            item.ContentDescription = items[i];

            var icon = new ImageView(context);
            icon.SetImageResource(iconResIds[i]);
            icon.SetScaleType(ImageView.ScaleType.CenterInside);
            item.AddView(icon, new LinearLayout.LayoutParams(
                UiKit.Dp(context, 25), UiKit.Dp(context, 25)));

            var label = UiKit.Text(context, items[i], 10f,
                UiKit.TextMuted, true);
            label.Gravity = GravityFlags.Center;
            var lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp.TopMargin = UiKit.Dp(context, 3);
            item.AddView(label, lp);

            item.Click += (s, e) =>
            {
                if (selectedIndex == index)
                    return;
                SetSelected(index, true);
                SelectionChanged?.Invoke(index);
            };

            icons.Add(icon);
            labels.Add(label);
            AddView(item, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f));
        }

        SetSelected(0, false);
    }

    public void SetSelected(int index, bool animate)
    {
        if (index < 0 || index >= icons.Count)
            return;
        selectedIndex = index;
        for (var i = 0; i < icons.Count; i++)
        {
            var active = i == index;
            var color = active ? UiKit.Accent : UiKit.TextMuted;
            icons[i].SetColorFilter(color, PorterDuff.Mode.SrcIn);
            labels[i].SetTextColor(color);
            if (active && animate)
            {
                icons[i].Animate().Cancel();
                icons[i].ScaleX = 0.86f;
                icons[i].ScaleY = 0.86f;
                icons[i].Animate().ScaleX(1f).ScaleY(1f)
                    .SetDuration(260)
                    .SetInterpolator(new Android.Views.Animations.PathInterpolator(0.2f, 0.9f, 0.3f, 1.2f))
                    .Start();
            }
        }
    }

    sealed class TabBarBackground : Drawable
    {
        readonly Paint paint = new(PaintFlags.AntiAlias);
        readonly float hairline;

        public TabBarBackground(Context context)
        {
            hairline = Math.Max(1f, context.Resources.DisplayMetrics.Density * 0.5f);
        }

        public override void Draw(Canvas canvas)
        {
            paint.Color = Color.Argb(255, 255, 253, 249);
            paint.SetStyle(Paint.Style.Fill);
            canvas.DrawRect(Bounds, paint);

            paint.Color = Color.Argb(255, 216, 210, 198);
            canvas.DrawRect(Bounds.Left, Bounds.Top, Bounds.Right, Bounds.Top + hairline, paint);
        }

        public override void SetAlpha(int alpha) { }
        public override void SetColorFilter(ColorFilter colorFilter) { }
        public override int Opacity => 255;
    }
}
