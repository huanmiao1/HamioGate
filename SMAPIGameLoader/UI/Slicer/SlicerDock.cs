using Android.Animation;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using System;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 玻璃感底部悬浮 Dock：
/// - 提示词 6「导航长成面板」：Dock 向上长高、chevron 旋转 180°、面板小项淡入，底部 Tab 与常驻 Play 按钮位置完全不动。
/// - 提示词 5「图标飞行」：目标图标沿上凸抛物线从旧图标中心飞到新 Tab 位置并弹性落位。
/// </summary>
internal sealed class SlicerDock : FrameLayout
{
    public event Action<int> TabClicked;
    public event Action PlayClicked;
    /// <summary>0=性能中心, 1=主题背景, 2=锁定内核信息, 3=关于</summary>
    public event Action<int> PanelItemClicked;

    readonly Activity activity;
    readonly int collapsedH;
    readonly FrameLayout panelBody;
    readonly LinearLayout panelColumn;
    readonly ImageView chevronIcon;
    readonly LinearLayout[] tabSlots = new LinearLayout[3];
    readonly ImageView[] tabIcons = new ImageView[3];
    readonly TextView[] tabLabels = new TextView[3];

    static readonly Color IdleTint = Color.Rgb(118, 133, 154);

    int selectedIndex = 0;
    bool panelExpanded;
    bool animatingPanel;
    int flightGeneration;

    public bool IsPanelExpanded => panelExpanded;
    public int CollapsedHeightPx => collapsedH;

    public SlicerDock(Activity activity) : base(activity)
    {
        this.activity = activity;
        collapsedH = SlicerKit.Dp(activity, UiKit.IsLandscape(activity) ? 58f : 64f);

        var card = new FrameLayout(activity);
        card.Background = SlicerKit.GlassDrawable(activity, 222, 198, 28f);
        card.Elevation = SlicerKit.Dp(activity, 10);
        card.ClipToOutline = true;
        AddView(card, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 展开面板（顶部放置，仅露出在底部常驻行上方）
        panelBody = new FrameLayout(activity);
        panelColumn = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        panelColumn.SetPadding(SlicerKit.Dp(activity, 12), SlicerKit.Dp(activity, 12),
            SlicerKit.Dp(activity, 12), SlicerKit.Dp(activity, 8));

        int[] icons = { Resource.Drawable.ic_slicer_tune, Resource.Drawable.ic_action_brush,
            Resource.Drawable.ic_slicer_lock, Resource.Drawable.ic_action_info };
        string[] titles = { "性能中心", "主题背景", "内核已锁定", "关于 HamioGate" };
        for (int r = 0; r < 2; r++)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            for (int c = 0; c < 2; c++)
            {
                int index = r * 2 + c;
                var item = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                item.SetGravity(GravityFlags.CenterVertical);
                item.SetPadding(SlicerKit.Dp(activity, 10), 0, SlicerKit.Dp(activity, 8), 0);
                item.Background = SlicerKit.Rounded(activity, Color.Argb(155, 244, 249, 255), 14f);
                item.AddView(SlicerKit.SoftIconTile(activity, icons[index], 30f, index * 2),
                    new LinearLayout.LayoutParams(SlicerKit.Dp(activity, 30), SlicerKit.Dp(activity, 30)));
                var titleTv = SlicerKit.Label(activity, titles[index], 12.5f, SlicerKit.Ink, true);
                titleTv.SetPadding(SlicerKit.Dp(activity, 10), 0, 0, 0);
                item.AddView(titleTv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

                SlicerKit.PressSpring(item, 0.96f);
                int captured = index;
                item.Click += (s, e) => PanelItemClicked?.Invoke(captured);

                var ilp = new LinearLayout.LayoutParams(0, SlicerKit.Dp(activity, 46), 1f);
                if (c > 0) ilp.LeftMargin = SlicerKit.Dp(activity, 8);
                row.AddView(item, ilp);
            }
            var rlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
                SlicerKit.Dp(activity, 46));
            rlp.BottomMargin = SlicerKit.Dp(activity, 8);
            panelColumn.AddView(row, rlp);
        }

        panelBody.AddView(panelColumn, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        panelBody.Visibility = ViewStates.Gone;
        card.AddView(panelBody, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));

        // 底部常驻行（无底色选中态 Tab + 天蓝圆 Play + 纯箭头 chevron）
        var bottomRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        bottomRow.SetGravity(GravityFlags.CenterVertical);
        bottomRow.SetPadding(SlicerKit.Dp(activity, 10), 0, SlicerKit.Dp(activity, 8), 0);

        int[] tabIconsRes = { Resource.Drawable.ic_nav_launch, Resource.Drawable.ic_nav_mods, Resource.Drawable.ic_nav_saves };
        string[] tabNames = { "启动", "模组", "存档" };
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var slot = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            slot.SetGravity(GravityFlags.Center);
            slot.Background = null;
            var img = new ImageView(activity);
            img.SetImageResource(tabIconsRes[i]);
            img.SetScaleType(ImageView.ScaleType.CenterInside);
            var ilp = new LinearLayout.LayoutParams(SlicerKit.Dp(activity, 22), SlicerKit.Dp(activity, 22))
            { Gravity = GravityFlags.CenterHorizontal };
            slot.AddView(img, ilp);
            var lbl = SlicerKit.Label(activity, tabNames[i], 10.5f, IdleTint, false);
            lbl.Gravity = GravityFlags.Center;
            slot.AddView(lbl, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            { TopMargin = SlicerKit.Dp(activity, 3), Gravity = GravityFlags.CenterHorizontal });

            SlicerKit.PressSpring(slot, 0.92f);
            slot.Click += (s, e) =>
            {
                if (panelExpanded) CollapsePanel();
                TabClicked?.Invoke(index);
            };

            tabSlots[i] = slot;
            tabIcons[i] = img;
            tabLabels[i] = lbl;
            bottomRow.AddView(slot, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        }

        // 常驻天蓝正圆 Play 按钮（纯白色播放图标，无任何字挤压）
        var playBtn = new FrameLayout(activity) { Clickable = true };
        playBtn.Background = SlicerKit.BrandGradient(activity, 21f);
        playBtn.Elevation = SlicerKit.Dp(activity, 3);
        var playIcon = new ImageView(activity);
        playIcon.SetImageResource(Resource.Drawable.ic_nav_launch);
        playIcon.SetColorFilter(Color.White, PorterDuff.Mode.SrcIn);
        playIcon.SetScaleType(ImageView.ScaleType.CenterInside);
        int pp = SlicerKit.Dp(activity, 12);
        playIcon.SetPadding(pp, pp, pp - SlicerKit.Dp(activity, 1), pp);
        playBtn.AddView(playIcon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SlicerKit.PressSpring(playBtn, 0.9f);
        playBtn.Click += (s, e) => PlayClicked?.Invoke();
        var pbLp = new LinearLayout.LayoutParams(SlicerKit.Dp(activity, 42), SlicerKit.Dp(activity, 42))
        { LeftMargin = SlicerKit.Dp(activity, 4), RightMargin = SlicerKit.Dp(activity, 6) };
        bottomRow.AddView(playBtn, pbLp);

        // 无底色 chevron 纯图标按钮
        var chevBtn = new FrameLayout(activity) { Clickable = true };
        chevronIcon = new ImageView(activity);
        chevronIcon.SetImageResource(Resource.Drawable.ic_slicer_chevron_up);
        chevronIcon.SetColorFilter(Color.Rgb(58, 80, 105), PorterDuff.Mode.SrcIn);
        chevronIcon.SetScaleType(ImageView.ScaleType.CenterInside);
        int cp = SlicerKit.Dp(activity, 7);
        chevronIcon.SetPadding(cp, cp, cp, cp);
        chevBtn.AddView(chevronIcon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SlicerKit.PressSpring(chevBtn, 0.88f);
        chevBtn.Click += (s, e) => TogglePanel();
        bottomRow.AddView(chevBtn, new LinearLayout.LayoutParams(SlicerKit.Dp(activity, 38), SlicerKit.Dp(activity, 38)));

        card.AddView(bottomRow, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, collapsedH, GravityFlags.Bottom));

        SetSelectedImmediate(0);
    }

    void ApplyTabVisual(int index, bool on)
    {
        tabIcons[index].SetColorFilter(on ? SlicerKit.BrandDeep : IdleTint, PorterDuff.Mode.SrcIn);
        tabLabels[index].SetTextColor(on ? SlicerKit.BrandDeep : IdleTint);
        tabLabels[index].SetTypeface(null, on ? TypefaceStyle.Bold : TypefaceStyle.Normal);
        tabSlots[index].Background = null;
    }

    public void SetSelectedImmediate(int index)
    {
        selectedIndex = index;
        for (int i = 0; i < 3; i++)
        {
            ApplyTabVisual(i, i == index);
            tabIcons[i].Alpha = 1f;
            tabIcons[i].ScaleX = 1f;
            tabIcons[i].ScaleY = 1f;
        }
    }

    public void AnimateSelectWithIconFly(int newIndex, bool playFly)
    {
        if (!playFly)
        {
            SetSelectedImmediate(newIndex);
            return;
        }

        int oldIndex = selectedIndex;
        selectedIndex = newIndex;

        for (int i = 0; i < 3; i++)
            ApplyTabVisual(i, i == newIndex);

        if (oldIndex >= 0 && oldIndex < 3 && oldIndex != newIndex)
        {
            tabIcons[oldIndex].Alpha = 1f;
            tabIcons[oldIndex].ScaleX = 1f;
            tabIcons[oldIndex].ScaleY = 1f;
        }

        tabIcons[newIndex].Alpha = 0f;

        int srcIndex = oldIndex < 0 || oldIndex >= 3 ? 0 : oldIndex;
        if (tabSlots[srcIndex].Width == 0 || tabSlots[newIndex].Width == 0)
        {
            tabIcons[newIndex].Alpha = 1f;
            return;
        }

        tabIcons[srcIndex].GetLocationInWindow(flyP1);
        tabIcons[newIndex].GetLocationInWindow(flyP2);
        float sx = flyP1[0] + tabIcons[srcIndex].Width / 2f;
        float sy = flyP1[1] + tabIcons[srcIndex].Height / 2f;
        float ex = flyP2[0] + tabIcons[newIndex].Width / 2f;
        float ey = flyP2[1] + tabIcons[newIndex].Height / 2f;

        int gen = ++flightGeneration;
        Drawable d = tabIcons[newIndex].Drawable;
        SlicerMotion.FlyIconArc(activity, d, SlicerKit.BrandDeep, sx, sy, ex, ey,
            SlicerKit.Dp(activity, 24), 36f, () =>
            {
                if (gen != flightGeneration) return;
                tabIcons[newIndex].Alpha = 1f;
                tabIcons[newIndex].ScaleX = 0.55f;
                tabIcons[newIndex].ScaleY = 0.55f;
                tabIcons[newIndex].Animate().ScaleX(1f).ScaleY(1f)
                    .SetDuration(240).SetInterpolator(SlicerKit.EaseSpring).Start();
            });
    }

    readonly int[] flyP1 = new int[2];
    readonly int[] flyP2 = new int[2];

    public void TogglePanel() => SetPanelExpanded(!panelExpanded, true);

    public bool CollapseIfExpanded()
    {
        if (!panelExpanded) return false;
        if (!animatingPanel) SetPanelExpanded(false, true);
        return true;
    }

    void CollapsePanel()
    {
        if (panelExpanded) SetPanelExpanded(false, true);
    }

    void SetPanelExpanded(bool expand, bool animate)
    {
        if (animatingPanel) return;
        if (panelExpanded == expand) return;

        int widthSpec = MeasureSpec.MakeMeasureSpec(
            Math.Max(SlicerKit.Dp(activity, 260), Width - SlicerKit.Dp(activity, 24)), MeasureSpecMode.Exactly);
        int heightSpec = MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);
        panelBody.Visibility = ViewStates.Visible;
        panelBody.Measure(widthSpec, heightSpec);
        int panelH = Math.Max(SlicerKit.Dp(activity, 110), panelBody.MeasuredHeight);

        panelExpanded = expand;
        animatingPanel = true;
        var selfLp = LayoutParameters;
        int startH = selfLp != null && selfLp.Height > 0 ? selfLp.Height : collapsedH;
        int endH = expand ? collapsedH + panelH : collapsedH;

        chevronIcon.Animate().Cancel();
        chevronIcon.Animate().Rotation(expand ? 180f : 0f)
            .SetDuration(360).SetInterpolator(SlicerKit.EaseMorph).Start();

        if (expand)
        {
            panelBody.Visibility = ViewStates.Visible;
            panelBody.Alpha = 0f;
        }

        bool staggered = false;
        var va = ValueAnimator.OfFloat(0f, 1f);
        va.SetDuration(animate ? 390 : 1);
        va.SetInterpolator(SlicerKit.EaseMorph);
        bool finished = false;
        va.Update += (s, e) =>
        {
            float t = e.Animation != null ? e.Animation.AnimatedFraction : 1f;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            int h = (int)(startH + (endH - startH) * t);
            var lp = LayoutParameters as FrameLayout.LayoutParams;
            if (lp != null)
            {
                lp.Height = h;
                LayoutParameters = lp;
            }
            panelBody.Alpha = expand ? Math.Min(1f, t * 1.6f) : Math.Max(0f, 1f - t * 1.8f);

            if (expand && !staggered && t >= 0.28f)
            {
                staggered = true;
                SlicerKit.StaggerRows(panelColumn, 0, 14f);
            }

            if (t >= 0.999f && !finished)
            {
                finished = true;
                animatingPanel = false;
                if (!panelExpanded)
                {
                    panelBody.Visibility = ViewStates.Gone;
                }
                panelBody.Alpha = 1f;
            }
        };
        va.Start();
    }
}
