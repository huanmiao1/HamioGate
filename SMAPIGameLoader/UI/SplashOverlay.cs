using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
///     HamioGate 冷启动开屏。液态玻璃开启时，背景是当前主题/自定义壁纸的高清模糊层，
///     品牌内容直接浮在整屏玻璃上，不再画带边界的玻璃卡；关闭时保持白色简洁卡。
///     动画分背景、卡片、图标、文字、光带五层错开入场，停留后整体轻抬淡出。
/// </summary>
internal static class SplashOverlay
{
    const string Wordmark = "HamioGate";

    static bool shownThisProcess;

    public static void ShowOnce(Activity activity, ViewGroup root)
    {
        if (shownThisProcess || activity == null || root == null)
            return;
        if (activity.IsFinishing || activity.IsDestroyed)
            return;

        shownThisProcess = true;
        Show(activity, root);
    }

    static void Show(Activity activity, ViewGroup root)
    {
        var glass = ThemeManager.LiquidGlassEnabled;
        var overlay = new FrameLayout(activity)
        {
            Clickable = true,
            Focusable = true,
            ContentDescription = "HamioGate",
            // 必须高过底部导航的 elevation；否则开屏遮罩会被导航条顶出来。
            Elevation = UiKit.Dp(activity, 100)
        };

        View backdrop = null;
        if (glass)
        {
            LiquidBackdrop.Ensure(activity);
            backdrop = new SplashBackdropView(activity);
            backdrop.Alpha = 0f;
            overlay.AddView(backdrop, Full());

            // 很轻的一层白雾，让品牌卡外的壁纸不抢文字，同时保留背景层次。
            var scrim = new View(activity);
            scrim.Background = new GradientDrawable(
                GradientDrawable.Orientation.TopBottom,
                new[]
                {
                    Color.Argb(20, 255, 255, 255).ToArgb(),
                    Color.Argb(46, 255, 255, 255).ToArgb(),
                    Color.Argb(16, 20, 32, 26).ToArgb()
                });
            overlay.AddView(scrim, Full());
        }
        else
        {
            overlay.Background = new GradientDrawable(
                GradientDrawable.Orientation.TopBottom,
                new[]
                {
                    Color.White.ToArgb(),
                    UiKit.Bg.ToArgb(),
                    UiKit.SurfaceSoft.ToArgb()
                });
            // 不开液态玻璃时也给它一点空气感：两团很淡的蓝色光晕，
            // 比整屏纯色更耐看，又不会抢走中间的白色品牌卡。
            AddGlow(activity, overlay, Color.Argb(12, 116, 188, 255),
                300f, GravityFlags.Top | GravityFlags.Right, 74f, -96f);
            AddGlow(activity, overlay, Color.Argb(9, 116, 188, 255),
                240f, GravityFlags.Bottom | GravityFlags.Left, -72f, 110f);
        }

        // 品牌卡：玻璃开关打开时用真正的采样玻璃，关闭时用白色圆角卡。
        FrameLayout card;
        LinearLayout content;
        if (glass)
        {
            // 液态玻璃只铺满背景，不再用一张带边界的玻璃卡把内容圈起来：
            // 透明内容层直接浮在整屏模糊壁纸上，用户看到的是一整块背景玻璃。
            card = new FrameLayout(activity);
            card.Background = null;
            card.Elevation = 0;
            content = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            content.SetPadding(UiKit.Dp(activity, 26), UiKit.Dp(activity, 22),
                UiKit.Dp(activity, 26), UiKit.Dp(activity, 22));
            card.AddView(content, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            card = new FrameLayout(activity);
            card.Background = UiKit.RoundRect(activity, Color.White, 28f, UiKit.Stroke, 1f);
            card.Elevation = UiKit.Dp(activity, 12);
            content = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            content.SetPadding(UiKit.Dp(activity, 24), UiKit.Dp(activity, 20),
                UiKit.Dp(activity, 24), UiKit.Dp(activity, 20));
            card.AddView(content, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        content.SetGravity(GravityFlags.CenterHorizontal);
        if (!glass)
        {
            card.ClipToOutline = true;
            card.OutlineProvider = new RoundedOutline(28f);
        }
        card.Alpha = 0f;
        card.TranslationY = UiKit.Dp(activity, 20);
        card.ScaleX = 0.96f;
        card.ScaleY = card.ScaleX;

        var tile = new FrameLayout(activity);
        var tileSize = glass ? 78f : 68f;
        var iconSize = glass ? 54f : 46f;
        tile.Background = UiKit.RoundRect(activity,
            glass ? Color.Argb(34, 255, 255, 255) : UiKit.SurfaceSoft,
            glass ? 20f : 18f,
            glass ? Color.Argb(88, 255, 255, 255) : UiKit.Stroke, 1f);
        tile.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 10), UiKit.Dp(activity, 10));

        var icon = new ImageView(activity);
        var iconId = activity.Resources.GetIdentifier("icon", "drawable", activity.PackageName);
        if (iconId == 0)
            iconId = activity.Resources.GetIdentifier("Icon", "drawable", activity.PackageName);
        if (iconId != 0)
            icon.SetImageResource(iconId);
        icon.SetScaleType(ImageView.ScaleType.CenterInside);
        tile.AddView(icon, new FrameLayout.LayoutParams(
            UiKit.Dp(activity, iconSize), UiKit.Dp(activity, iconSize), GravityFlags.Center));

        var tileLp = new LinearLayout.LayoutParams(
            UiKit.Dp(activity, tileSize), UiKit.Dp(activity, tileSize));
        tileLp.Gravity = GravityFlags.CenterHorizontal;
        content.AddView(tile, tileLp);

        var brand = UiKit.Text(activity, Wordmark, glass ? 31f : 29f,
            UiKit.TextMain, true);
        brand.Gravity = GravityFlags.CenterHorizontal;
        brand.SetSingleLine(true);
        brand.LetterSpacing = 0.01f;
        brand.SetPadding(0, UiKit.Dp(activity, 12), 0, 0);
        var brandLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        brandLp.Gravity = GravityFlags.CenterHorizontal;
        content.AddView(brand, brandLp);

        var subtitle = UiKit.Text(activity, LanguageManager.T("SMAPI 启动器"), 10.5f,
            UiKit.TextGray, true);
        subtitle.Gravity = GravityFlags.CenterHorizontal;
        subtitle.LetterSpacing = 0.12f;
        subtitle.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        content.AddView(subtitle);

        var dots = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal
        };
        dots.SetGravity(GravityFlags.Center);
        var dotLp = new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 5), UiKit.Dp(activity, 5));
        dotLp.LeftMargin = UiKit.Dp(activity, 3);
        dotLp.RightMargin = UiKit.Dp(activity, 3);
        for (var i = 0; i < 3; i++)
        {
            var dot = new View(activity);
            dot.Background = UiKit.RoundRect(activity, UiKit.Accent, 3f);
            dot.Alpha = 0.24f;
            dots.AddView(dot, new LinearLayout.LayoutParams(dotLp));
            var pulse = new AlphaAnimation(0.24f, 1f)
            {
                Duration = 520,
                StartOffset = i * 150,
                RepeatCount = -1,
                RepeatMode = RepeatMode.Reverse
            };
            dot.StartAnimation(pulse);
        }
        var dotsLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 18));
        dotsLp.Gravity = GravityFlags.CenterHorizontal;
        dotsLp.TopMargin = UiKit.Dp(activity, 12);
        content.AddView(dots, dotsLp);

        var line = new View(activity);
        line.Background = UiKit.RoundRect(activity, UiKit.Accent, 2f);
        var lineLp = new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 34), UiKit.Dp(activity, 2));
        lineLp.Gravity = GravityFlags.CenterHorizontal;
        lineLp.TopMargin = UiKit.Dp(activity, 14);
        content.AddView(line, lineLp);
        line.ScaleX = 0f;

        // 液态玻璃保持整屏铺开；关闭玻璃时收成一张真正有边界的卡片，
        // 不再贴着屏幕左右边缘，也不在底部留一大块空白色。
        FrameLayout.LayoutParams cardLp;
        if (glass)
        {
            cardLp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            cardLp.Gravity = GravityFlags.Center;
        }
        else
        {
            var width = Math.Min(
                activity.Resources.DisplayMetrics.WidthPixels - UiKit.Dp(activity, 56),
                UiKit.Dp(activity, 360));
            cardLp = new FrameLayout.LayoutParams(
                Math.Max(UiKit.Dp(activity, 260), width),
                ViewGroup.LayoutParams.WrapContent);
            cardLp.Gravity = GravityFlags.Center;
        }
        overlay.AddView(card, cardLp);

        root.AddView(overlay, Full());
        overlay.Post(() => Animate(activity, root, overlay, card, backdrop,
            tile, brand, subtitle, dots, line, glass));
    }

    static void Animate(Activity activity, ViewGroup root, FrameLayout overlay,
        FrameLayout card, View backdrop, View tile, View brand, View subtitle,
        View dots, View line, bool glass)
    {
        if (!overlay.IsAttachedToWindow || activity.IsFinishing || activity.IsDestroyed)
        {
            Remove(root, overlay);
            return;
        }

        var easeOut = new PathInterpolator(0.2f, 0f, 0f, 1f);

        if (backdrop != null)
        {
            // 玻璃开屏的背景从第一帧就铺满，避免遮罩透明时底部导航从缝隙里露出来；
            // 只让卡片和图标做和非玻璃版一致的入场动画。
            backdrop.Alpha = 1f;
            backdrop.ScaleX = 1.06f;
            backdrop.ScaleY = 1.06f;
            backdrop.Animate()
                .ScaleX(1f)
                .ScaleY(1f)
                .SetDuration(680)
                .SetInterpolator(easeOut)
                .Start();
        }

        // 液态玻璃和非液态玻璃共用同一套入场节奏；玻璃只换材质，不换动画性格。
        card.Animate()
            .Alpha(1f)
            .TranslationY(0f)
            .ScaleX(1f)
            .ScaleY(1f)
            .SetDuration(680)
            .SetInterpolator(new OvershootInterpolator(0.58f))
            .SetStartDelay(40)
            .Start();

        tile.Alpha = 0f;
        tile.ScaleX = 0.80f;
        tile.ScaleY = tile.ScaleX;
        tile.Rotation = -7f;
        tile.Animate()
            .Alpha(1f)
            .ScaleX(1f)
            .ScaleY(1f)
            .Rotation(0f)
            .SetDuration(620)
            .SetInterpolator(new OvershootInterpolator(0.86f))
            .SetStartDelay(150)
            .Start();

        brand.Alpha = 0f;
        brand.TranslationY = UiKit.Dp(activity, 8);
        brand.Animate()
            .Alpha(1f)
            .TranslationY(0f)
            .SetDuration(500)
            .SetInterpolator(easeOut)
            .SetStartDelay(280)
            .Start();

        subtitle.Alpha = 0f;
        subtitle.TranslationY = UiKit.Dp(activity, 6);
        subtitle.Animate()
            .Alpha(1f)
            .TranslationY(0f)
            .SetDuration(420)
            .SetInterpolator(easeOut)
            .SetStartDelay(420)
            .Start();

        dots.Alpha = 0f;
        dots.TranslationY = UiKit.Dp(activity, 4);
        dots.Animate()
            .Alpha(1f)
            .TranslationY(0f)
            .SetDuration(420)
            .SetInterpolator(easeOut)
            .SetStartDelay(500)
            .Start();

        line.Animate()
            .ScaleX(1f)
            .SetDuration(460)
            .SetInterpolator(easeOut)
            .SetStartDelay(430)
            .Start();

        // 让品牌停一下；随后卡片轻抬、背景一起淡出。
        overlay.PostDelayed(new Java.Lang.Runnable(() =>
        {
            if (!overlay.IsAttachedToWindow)
                return;

            card.Animate()
                .Alpha(0f)
                .TranslationY(-UiKit.Dp(activity, 14))
                .ScaleX(1.01f)
                .ScaleY(1.01f)
                .SetDuration(360)
                .SetInterpolator(new PathInterpolator(0.4f, 0f, 1f, 1f))
                .Start();

            overlay.Animate()
                .Alpha(0f)
                .SetDuration(380)
                .SetStartDelay(60)
                .SetInterpolator(new PathInterpolator(0.4f, 0f, 1f, 1f))
                .WithEndAction(new Java.Lang.Runnable(() =>
                {
                    dots.ClearAnimation();
                    Remove(root, overlay);
                }))
                .Start();
        }), 1820);
    }

    static void AddGlow(Activity activity, FrameLayout overlay, Color color,
        float sizeDp, GravityFlags gravity, float dxDp, float dyDp)
    {
        var glow = new View(activity);
        var shape = new GradientDrawable();
        shape.SetCornerRadius(UiKit.Dp(activity, sizeDp / 2f));
        shape.SetColor(color);
        glow.Background = shape;
        var lp = new FrameLayout.LayoutParams(
            UiKit.Dp(activity, sizeDp), UiKit.Dp(activity, sizeDp), gravity);
        glow.TranslationX = UiKit.Dp(activity, dxDp);
        glow.TranslationY = UiKit.Dp(activity, dyDp);
        overlay.AddView(glow, lp);
    }

    static FrameLayout.LayoutParams Full()
        => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

    static void Remove(ViewGroup root, View overlay)
    {
        if (root == null || overlay == null)
            return;
        if (overlay.Parent is ViewGroup parent)
            parent.RemoveView(overlay);
    }

    sealed class RoundedOutline : ViewOutlineProvider
    {
        readonly float radiusDp;

        public RoundedOutline(float radiusDp) => this.radiusDp = radiusDp;

        public override void GetOutline(View view, Outline outline)
        {
            if (view.Width <= 0 || view.Height <= 0)
                return;
            outline.SetRoundRect(0, 0, view.Width, view.Height,
                UiKit.Dp(view.Context, radiusDp));
        }
    }

    sealed class SplashBackdropView : View
    {
        readonly Bitmap bitmap;

        public SplashBackdropView(Context context) : base(context)
        {
            bitmap = LiquidBackdrop.BlurBitmap;
            SetWillNotDraw(false);
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (bitmap == null || bitmap.IsRecycled || Width <= 0 || Height <= 0)
            {
                canvas.DrawColor(UiKit.Bg);
                return;
            }

            // 中心裁切铺满，避免拉伸壁纸；和玻璃采样保持同一张底图。
            var scale = Math.Max(Width / (float)bitmap.Width, Height / (float)bitmap.Height);
            var drawW = bitmap.Width * scale;
            var drawH = bitmap.Height * scale;
            var left = (Width - drawW) * 0.5f;
            var top = (Height - drawH) * 0.5f;
            using var paint = new Paint(PaintFlags.FilterBitmap) { FilterBitmap = true };
            canvas.DrawBitmap(bitmap, null,
                new RectF(left, top, left + drawW, top + drawH), paint);
        }
    }
}
