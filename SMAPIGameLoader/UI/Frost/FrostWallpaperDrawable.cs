using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// MiuShell 清爽画布：无自定义壁纸时铺主题背景色并叠两团极淡的强调色柔光；
/// 导入自定义壁纸后 CenterCrop 绘制原图，再叠一层主题背景色白纱保证奶油白卡片与文字清爽可读。
/// </summary>
internal sealed class FrostWallpaperDrawable : Drawable
{
    readonly Context context;
    readonly bool overlayVeil; // 二级整页栈遮罩：需要把下层文字完全盖住防止重影

    static readonly Paint BmpPaint = new Paint(PaintFlags.FilterBitmap | PaintFlags.Dither | PaintFlags.AntiAlias);

    public FrostWallpaperDrawable(Context context, bool overlayVeil = false)
    {
        this.context = context;
        this.overlayVeil = overlayVeil;
    }

    public override int Opacity => (int)Format.Opaque;

    public override void Draw(Canvas canvas)
    {
        var b = Bounds;
        int w = b.Width(), h = b.Height();
        if (w <= 0 || h <= 0) return;

        var bg = UiKit.Bg;
        using var basePaint = CreateFillPaint(bg);
        canvas.DrawRect(b, basePaint);

        bool drewPhoto = false;
        var photo = ThemeManager.CustomBackgroundBitmap;
        if (ThemeManager.HasCustomBackground && photo != null && !photo.IsRecycled)
        {
            DrawCenterCrop(canvas, photo, new RectF(b));
            drewPhoto = true;
        }

        if (!drewPhoto)
        {
            // MiuShell MiuBackdrop 两团极淡的主题色径向柔光
            var accent = UiKit.Accent;
            float maxSide = Math.Max(w, h);
            using (var glowPaint = new Paint(PaintFlags.AntiAlias))
            {
                glowPaint.SetShader(new RadialGradient(
                    b.Left + w * 0.22f, b.Top + h * 0.02f, maxSide * 0.82f,
                    new[] { Color.Argb(28, accent.R, accent.G, accent.B).ToArgb(), Color.Argb(0, accent.R, accent.G, accent.B).ToArgb() },
                    new[] { 0f, 1f }, Shader.TileMode.Clamp));
                canvas.DrawRect(b, glowPaint);

                glowPaint.SetShader(new RadialGradient(
                    b.Left + w * 0.86f, b.Top + h * 1.02f, maxSide * 0.62f,
                    new[] { Color.Argb(20, accent.R, accent.G, accent.B).ToArgb(), Color.Argb(0, accent.R, accent.G, accent.B).ToArgb() },
                    new[] { 0f, 1f }, Shader.TileMode.Clamp));
                canvas.DrawRect(b, glowPaint);
                glowPaint.SetShader(null);
            }
        }
        else
        {
            // 壁纸白纱浓度：开启「壁纸柔光保护」时柔和一些，关闭时壁纸更清晰；二级栈再加白纱遮住下层。
            int veilAlpha = ThemeManager.LiquidGlassEnabled ? 168 : 92;
            using var veilPaint = new Paint(PaintFlags.AntiAlias)
            {
                Color = Color.Argb(veilAlpha, bg.R, bg.G, bg.B)
            };
        veilPaint.SetStyle(Paint.Style.Fill);
            canvas.DrawRect(b, veilPaint);
        }

        if (overlayVeil)
        {
            using var stackVeil = new Paint(PaintFlags.AntiAlias)
            {
                Color = Color.Argb(218, bg.R, bg.G, bg.B)
            };
        stackVeil.SetStyle(Paint.Style.Fill);
            canvas.DrawRect(b, stackVeil);
        }
    }

    static Paint CreateFillPaint(Color c)
    {
        var p = new Paint(PaintFlags.AntiAlias);
        p.Color = c;
        p.SetStyle(Paint.Style.Fill);
        return p;
    }

    static void DrawCenterCrop(Canvas canvas, Bitmap bmp, RectF bounds)
    {
        if (bmp == null || bmp.IsRecycled || bmp.Width <= 0 || bmp.Height <= 0)
            return;
        float scale = Math.Max(bounds.Width() / bmp.Width, bounds.Height() / bmp.Height);
        float scaledW = bmp.Width * scale;
        float scaledH = bmp.Height * scale;
        float left = bounds.Left + (bounds.Width() - scaledW) * 0.5f;
        float top = bounds.Top + (bounds.Height() - scaledH) * 0.5f;
        var dst = new RectF(left, top, left + scaledW, top + scaledH);
        canvas.DrawBitmap(bmp, null, dst, BmpPaint);
    }

    public override void SetAlpha(int alpha)
    {
        BmpPaint.Alpha = alpha;
    }

    public override void SetColorFilter(ColorFilter colorFilter)
    {
        BmpPaint.SetColorFilter(colorFilter);
    }
}
