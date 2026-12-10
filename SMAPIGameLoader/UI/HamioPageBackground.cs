using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 主题画布：保留旧版主题渐变与自定义背景，玻璃面板采样同一套底图。
/// </summary>
internal sealed class HamioPageBackground : Drawable
{
    readonly Context context;
    readonly Paint paint = new Paint(PaintFlags.FilterBitmap | PaintFlags.Dither |
                                    PaintFlags.AntiAlias);
    readonly bool fullScreen;

    public HamioPageBackground(Context context, bool fullScreen = false)
    {
        this.context = context;
        this.fullScreen = fullScreen;
    }

    public override int Opacity => 255;

    public override void Draw(Canvas canvas)
    {
        var bounds = Bounds;
        if (bounds.Width() <= 0 || bounds.Height() <= 0)
            return;

        // 自定义图只在全屏 Window 层绘制，页面层保持透明，避免状态栏和内容区各裁一次。
        if (ThemeManager.HasCustomBackground)
        {
            if (!fullScreen)
                return;

            LiquidBackdrop.Ensure(context);
            if (LiquidBackdrop.Bitmap != null && !LiquidBackdrop.Bitmap.IsRecycled)
                canvas.DrawBitmap(LiquidBackdrop.Bitmap, null, bounds, paint);
            // LiquidBackdrop 由 ThemeBackdrop.Draw 生成，自定义壁纸的柔白蒙层已经包含在位图里；
            // 这里不能再叠一次，否则自定义背景会被洗成两层白雾。
            return;
        }

        var save = canvas.Save();
        canvas.Translate(bounds.Left, bounds.Top);
        ThemeBackdrop.Draw(context, canvas, bounds.Width(), bounds.Height());
        canvas.RestoreToCount(save);
    }

    public override void SetAlpha(int alpha) { }
    public override void SetColorFilter(ColorFilter colorFilter) { }
}
