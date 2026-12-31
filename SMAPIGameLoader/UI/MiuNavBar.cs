using Android.Animation;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

/// <summary>
/// MiuShell 胶囊导航：竖屏底部 / 横屏左侧，3 个固定槽位（启动/模组/存档），
/// 播放三角、四宫格、软盘自绘图标固定不跳动；选中胶囊精确铺满整格，260ms 平滑滑动，图标文字同步变白。
/// 手动 Measure/Layout，不依赖动态修改 LayoutParams，任何屏幕上尺寸都精确。
/// </summary>
internal sealed class MiuNavBar : ViewGroup
{
    public event Action<int> TabRequested;
    public int SelectedIndex => selectedIndex;

    readonly bool landscape;
    readonly View indicator;
    readonly LinearLayout row;
    readonly List<CellItem> cells = new();
    int selectedIndex;
    float pos;
    ValueAnimator animator;
    bool laidOut;

    sealed class CellItem
    {
        public LinearLayout Root;
        public BarIconDrawable Icon;
        public TextView Label;
        public float Active;
    }

    public MiuNavBar(Activity activity, int initialIndex) : base(activity)
    {
        landscape = UiKit.IsLandscape(activity);
        selectedIndex = initialIndex >= 0 && initialIndex <= 2 ? initialIndex : 0;
        pos = selectedIndex;

        Elevation = 0f;
        ClipToOutline = true;
        int pad = Dp(5);
        SetPadding(pad, pad, pad, pad);

        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(248, 250, 253, 255));
        bg.SetCornerRadius(Dp(32));
        bg.SetStroke(Math.Max(1, Dp(1)), Color.Rgb(221, 232, 244));
        Background = bg;

        indicator = new View(activity)
        {
            Clickable = false,
            Focusable = false
        };
        var indBg = new GradientDrawable(GradientDrawable.Orientation.TopBottom,
            new[] { UiKit.AccentPillStart.ToArgb(), UiKit.AccentPillEnd.ToArgb() });
        indBg.SetCornerRadius(Dp(27));
        indicator.Background = indBg;

        row = new LinearLayout(activity)
        {
            Orientation = landscape ? Orientation.Vertical : Orientation.Horizontal
        };
        row.SetBackgroundColor(Color.Transparent);

        string[] names = { "启动", "模组", "存档" };
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var rootCell = new LinearLayout(activity)
            {
                Orientation = Orientation.Vertical,
                Clickable = true,
                Focusable = true
            };
            rootCell.SetGravity(GravityFlags.Center);
            rootCell.SetBackgroundColor(Color.Transparent);
            UiKit.Pressable(rootCell, 0.94f);

            var iv = new ImageView(activity);
            iv.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
            var iconDrawable = new BarIconDrawable(i);
            iv.SetImageDrawable(iconDrawable);

            int iconW = Dp(landscape ? 28 : 30);
            int iconH = Dp(landscape ? 26 : 30);
            rootCell.AddView(iv, new LinearLayout.LayoutParams(iconW, iconH));

            var label = new TextView(activity)
            {
                Text = LanguageManager.T(names[i])
            };
            label.Gravity = GravityFlags.Center;
            label.SetTextSize(Android.Util.ComplexUnitType.Sp, landscape ? 8.5f : 9.5f);
            label.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
            label.SetIncludeFontPadding(false);
            label.SetSingleLine(true);

            var labelLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            labelLp.TopMargin = Dp(landscape ? 3 : 4);
            rootCell.AddView(label, labelLp);

            float active = i == selectedIndex ? 1f : 0f;
            var item = new CellItem { Root = rootCell, Icon = iconDrawable, Label = label, Active = active };
            ApplyCellColor(item, active);

            rootCell.Click += (s, e) =>
            {
                if (SelectedIndex != index)
                    TabRequested?.Invoke(index);
            };

            var lp = landscape
                ? new LinearLayout.LayoutParams(LayoutParams.MatchParent, 0, 1f)
                : new LinearLayout.LayoutParams(0, LayoutParams.MatchParent, 1f);
            row.AddView(rootCell, lp);
            cells.Add(item);
        }

        // 指示器先加（底层），row 后加（上层透明，只画图标和文字）
        AddView(indicator);
        AddView(row);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int width = MeasureSpec.GetSize(widthMeasureSpec);
        int height = MeasureSpec.GetSize(heightMeasureSpec);
        SetMeasuredDimension(width, height);

        int innerW = Math.Max(0, width - PaddingLeft - PaddingRight);
        int innerH = Math.Max(0, height - PaddingTop - PaddingBottom);
        row.Measure(
            MeasureSpec.MakeMeasureSpec(innerW, MeasureSpecMode.Exactly),
            MeasureSpec.MakeMeasureSpec(innerH, MeasureSpecMode.Exactly));

        int cw = landscape ? innerW : innerW / 3;
        int ch = landscape ? innerH / 3 : innerH;
        indicator.Measure(
            MeasureSpec.MakeMeasureSpec(Math.Max(0, cw), MeasureSpecMode.Exactly),
            MeasureSpec.MakeMeasureSpec(Math.Max(0, ch), MeasureSpecMode.Exactly));
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int innerW = Math.Max(0, Width - PaddingLeft - PaddingRight);
        int innerH = Math.Max(0, Height - PaddingTop - PaddingBottom);
        row.Layout(PaddingLeft, PaddingTop, PaddingLeft + innerW, PaddingTop + innerH);

        int cw = landscape ? innerW : innerW / 3;
        int ch = landscape ? innerH / 3 : innerH;
        indicator.Layout(PaddingLeft, PaddingTop, PaddingLeft + cw, PaddingTop + ch);

        laidOut = true;
        ApplyPos();
    }

    void ApplyPos()
    {
        int innerW = Math.Max(0, Width - PaddingLeft - PaddingRight);
        int innerH = Math.Max(0, Height - PaddingTop - PaddingBottom);
        if (landscape)
        {
            indicator.TranslationX = 0f;
            indicator.TranslationY = pos * (innerH / 3f);
        }
        else
        {
            indicator.TranslationX = pos * (innerW / 3f);
            indicator.TranslationY = 0f;
        }
    }

    public void SetSelected(int index, bool animate)
    {
        bool inRange = index >= 0 && index <= 2;
        if (inRange)
            selectedIndex = index;

        if (!inRange)
        {
            animator?.Cancel();
            animator = null;
            if (animate && indicator.Alpha > 0.01f)
                indicator.Animate().Alpha(0f).SetDuration(180).Start();
            else
                indicator.Alpha = 0f;
            for (int i = 0; i < cells.Count; i++)
                AnimateCellColorOnly(cells[i], 0f, animate);
            return;
        }

        animator?.Cancel();
        animator = null;
        indicator.Alpha = 1f;

        if (!animate || !laidOut || Width <= 0)
        {
            pos = index;
            ApplyPos();
            for (int i = 0; i < cells.Count; i++)
            {
                float target = i == index ? 1f : 0f;
                cells[i].Active = target;
                ApplyCellColor(cells[i], target);
            }
            return;
        }

        float startPos = pos;
        var startActive = new float[cells.Count];
        for (int i = 0; i < cells.Count; i++)
            startActive[i] = cells[i].Active;

        var va = ValueAnimator.OfFloat(0f, 1f);
        va.SetDuration(260);
        va.SetInterpolator(new PathInterpolator(0.22f, 1f, 0.36f, 1f));
        va.Update += (s, e) =>
        {
            float t = (float)e.Animation.AnimatedValue;
            pos = startPos + (index - startPos) * t;
            ApplyPos();
            for (int i = 0; i < cells.Count; i++)
            {
                float target = i == index ? 1f : 0f;
                float cur = startActive[i] + (target - startActive[i]) * t;
                cells[i].Active = cur;
                ApplyCellColor(cells[i], cur);
            }
        };
        animator = va;
        va.Start();
    }

    void AnimateCellColorOnly(CellItem item, float target, bool animate)
    {
        if (!animate)
        {
            item.Active = target;
            ApplyCellColor(item, target);
            return;
        }
        float start = item.Active;
        var va = ValueAnimator.OfFloat(0f, 1f);
        va.SetDuration(200);
        va.SetInterpolator(new PathInterpolator(0.22f, 1f, 0.36f, 1f));
        va.Update += (s, e) =>
        {
            float t = (float)e.Animation.AnimatedValue;
            item.Active = start + (target - start) * t;
            ApplyCellColor(item, item.Active);
        };
        va.Start();
    }

    static void ApplyCellColor(CellItem item, float t)
    {
        t = Math.Max(0f, Math.Min(1f, t));
        int r = (int)(100 + (255 - 100) * t);
        int g = (int)(116 + (255 - 116) * t);
        int b = (int)(139 + (255 - 139) * t);
        var c = Color.Rgb(r, g, b);
        item.Label.SetTextColor(c);
        item.Icon.SetColor(c);
    }

    int Dp(float v) => UiKit.Dp(Context, v);

    /// <summary>MiuShell 原版三枚自绘矢量图标：播放三角、四宫格、软盘。</summary>
    sealed class BarIconDrawable : Drawable
    {
        readonly int kind;
        Color color = Color.Rgb(100, 116, 139);

        public BarIconDrawable(int kind) { this.kind = kind; }

        public void SetColor(Color c)
        {
            color = c;
            InvalidateSelf();
        }

        public override int Opacity => (int)Format.Transparent;

        public override void Draw(Canvas canvas)
        {
            var b = Bounds;
            if (b.Width() <= 0 || b.Height() <= 0) return;
            float s = Math.Min(b.Width(), b.Height()) * 0.76f;
            float cx = b.Left + b.Width() * 0.5f;
            float cy = b.Top + b.Height() * 0.5f;

            using var paint = new Paint(PaintFlags.AntiAlias) { Color = color };
            if (kind == 0)
            {
                paint.SetStyle(Paint.Style.Fill);
                var path = new Path();
                path.MoveTo(cx - 0.22f * s, cy - 0.30f * s);
                path.LineTo(cx + 0.34f * s, cy);
                path.LineTo(cx - 0.22f * s, cy + 0.30f * s);
                path.Close();
                canvas.DrawPath(path, paint);
            }
            else if (kind == 1)
            {
                paint.SetStyle(Paint.Style.Fill);
                float side = 0.30f * s;
                float x0 = cx - 0.35f * s;
                float x1 = cx + 0.05f * s;
                float y0 = cy - 0.35f * s;
                float y1 = cy + 0.05f * s;
                float r = 0.08f * s;
                canvas.DrawRoundRect(new RectF(x0, y0, x0 + side, y0 + side), r, r, paint);
                canvas.DrawRoundRect(new RectF(x1, y0, x1 + side, y0 + side), r, r, paint);
                canvas.DrawRoundRect(new RectF(x0, y1, x0 + side, y1 + side), r, r, paint);
                canvas.DrawRoundRect(new RectF(x1, y1, x1 + side, y1 + side), r, r, paint);
            }
            else
            {
                paint.SetStyle(Paint.Style.Stroke);
                paint.StrokeWidth = Math.Max(1f, 0.085f * s);
                paint.StrokeCap = Paint.Cap.Round;
                paint.StrokeJoin = Paint.Join.Round;
                canvas.DrawRoundRect(new RectF(cx - 0.33f * s, cy - 0.35f * s, cx + 0.33f * s, cy + 0.35f * s),
                    0.08f * s, 0.08f * s, paint);

                paint.SetStyle(Paint.Style.Fill);
                canvas.DrawRoundRect(new RectF(cx - 0.12f * s, cy - 0.27f * s, cx + 0.12f * s, cy - 0.10f * s),
                    0.03f * s, 0.03f * s, paint);

                paint.SetStyle(Paint.Style.Stroke);
                canvas.DrawLine(cx - 0.18f * s, cy + 0.16f * s, cx + 0.18f * s, cy + 0.16f * s, paint);
            }
        }

        public override void SetAlpha(int alpha) { }
        public override void SetColorFilter(ColorFilter colorFilter) { }
    }
}
