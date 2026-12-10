using Android.Content;
using Android.Graphics;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 旧版主题背景的真实绘制逻辑。液态玻璃只替换卡片材质，不替换主题：
/// 雾蓝/暖白/自定义图片等原有背景仍按 ThemeManager 的配色绘制。
/// </summary>
internal static class ThemeBackdrop
{
    public static void Draw(Context context, Canvas canvas, int width, int height)
    {
        if (context == null || canvas == null || width <= 0 || height <= 0)
            return;

        if (ThemeManager.HasCustomBackground)
        {
            DrawCustom(context, canvas, width, height);
            return;
        }

        if (ThemeManager.BackgroundId == "clearwhite")
        {
            DrawClearWhite(context, canvas, width, height);
            return;
        }

        DrawTheme(context, canvas, width, height);
    }

    static void DrawTheme(Context context, Canvas canvas, int width, int height)
    {
        var density = context.Resources.DisplayMetrics.Density;
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetShader(new LinearGradient(0, 0, 0, height,
            UiKit.Bg, UiKit.SurfaceBlue, Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);

        var radius = Math.Max(width, height) * 1.28f;
        var cx = width - width * 0.10f;
        var cy = height * 0.08f;

        paint.SetShader(new RadialGradient(cx, cy, radius,
            UiKit.Glow, Color.Transparent, Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);

        paint.SetShader(new RadialGradient(
            -width * 0.18f,
            height - height * 0.02f,
            radius * 0.82f, UiKit.AccentHalo, Color.Transparent,
            Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);

        using var ring = new Paint(PaintFlags.AntiAlias);
        ring.SetStyle(Paint.Style.Stroke);
        ring.StrokeWidth = Math.Max(1f, 1.2f * density);
        ring.Color = UiKit.AccentGhost;
        canvas.DrawCircle(cx, cy, radius * 0.72f, ring);
    }

    /// <summary>
    /// 透明白：不用蓝、不用米黄，只留极浅的冷白灰底和细等高线，
    /// 给液态玻璃边缘提供可折射的低频细节。
    /// </summary>
    static void DrawClearWhite(Context context, Canvas canvas, int width, int height)
    {
        var density = context.Resources.DisplayMetrics.Density;

        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetShader(new LinearGradient(0, 0, 0, height,
            UiKit.Argb(Color.ParseColor("#FCFDFD"),
                Color.ParseColor("#F3F7F7"),
                Color.ParseColor("#EAF1F1")),
            new[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);

        // 左上柔光
        paint.SetShader(new RadialGradient(width * 0.18f, height * 0.06f,
            Math.Max(width, height) * 0.72f,
            Color.Argb(180, 255, 255, 255), Color.Transparent,
            Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);

        // 右下极淡的冷灰绿光斑，避免玻璃看起来像贴在纯白纸上
        paint.SetShader(new RadialGradient(width * 0.92f, height * 0.82f,
            Math.Max(width, height) * 0.56f,
            Color.Argb(42, 126, 153, 148), Color.Transparent,
            Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);

        // 同心等高线：只做背景纹理，不参与布局
        using var line = new Paint(PaintFlags.AntiAlias);
        line.SetStyle(Paint.Style.Stroke);
        line.StrokeWidth = Math.Max(1f, 1.1f * density);
        line.Color = Color.Argb(30, 126, 148, 146);
        var cx = width * 0.86f;
        var cy = height * 0.22f;
        for (var i = 0; i < 9; i++)
        {
            var radius = width * 0.16f + i * width * 0.115f;
            canvas.DrawCircle(cx, cy, radius, line);
        }

        // 一条非常淡的斜向弧线，增加折射层次
        using var path = new Path();
        path.MoveTo(-width * 0.10f, height * 0.72f);
        path.CubicTo(width * 0.24f, height * 0.58f,
            width * 0.60f, height * 0.92f, width * 1.10f, height * 0.70f);
        using var curve = new Paint(PaintFlags.AntiAlias);
        curve.SetStyle(Paint.Style.Stroke);
        curve.StrokeWidth = Math.Max(1f, 1.2f * density);
        curve.Color = Color.Argb(24, 105, 135, 132);
        canvas.DrawPath(path, curve);
    }

    /// <summary>
    /// 自定义壁纸的统一柔白蒙层。窗体和页面内的玻璃采样必须用同一套，
    /// 否则设置页看着是奶白、桌面卡片却直接压在照片上。
    /// </summary>
    public static void DrawReadabilityScrim(Canvas canvas, int width, int height)
    {
        if (canvas == null || width <= 0 || height <= 0)
            return;

        using var paint = new Paint(PaintFlags.AntiAlias);
        canvas.DrawColor(Color.Argb(92, 250, 253, 255));

        paint.SetShader(new LinearGradient(0, 0, 0, height,
            Color.Argb(56, UiKit.Bg.R, UiKit.Bg.G, UiKit.Bg.B),
            Color.Argb(28, UiKit.SurfaceBlue.R, UiKit.SurfaceBlue.G, UiKit.SurfaceBlue.B),
            Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);
        paint.SetShader(null);

        if (width > height)
        {
            paint.SetShader(new LinearGradient(0, 0, width * 0.58f, 0,
                Color.Argb(54, 255, 255, 255), Color.Transparent,
                Shader.TileMode.Clamp));
            canvas.DrawRect(0, 0, width, height, paint);
            paint.SetShader(null);
        }
    }

    static void DrawCustom(Context context, Canvas canvas, int width, int height)
    {
        var density = context.Resources.DisplayMetrics.Density;
        var bitmap = ThemeManager.CustomBackgroundBitmap;

        using var paint = new Paint(PaintFlags.FilterBitmap | PaintFlags.Dither |
                                    PaintFlags.AntiAlias);
        paint.SetShader(new LinearGradient(0, 0, 0, height,
            UiKit.Bg, UiKit.SurfaceBlue, Shader.TileMode.Clamp));
        canvas.DrawRect(0, 0, width, height, paint);
        paint.SetShader(null);

        if (bitmap != null && !bitmap.IsRecycled &&
            bitmap.Width > 0 && bitmap.Height > 0)
        {
            var shader = new BitmapShader(bitmap, Shader.TileMode.Clamp, Shader.TileMode.Clamp);
            var matrix = new Matrix();
            var scale = Math.Max(width / (float)bitmap.Width,
                height / (float)bitmap.Height);
            matrix.SetScale(scale, scale);
            matrix.PostTranslate((width - bitmap.Width * scale) * 0.5f,
                (height - bitmap.Height * scale) * 0.5f);
            shader.SetLocalMatrix(matrix);
            paint.SetShader(shader);
            canvas.DrawRect(0, 0, width, height, paint);
            paint.SetShader(null);
        }

        DrawReadabilityScrim(canvas, width, height);

        // 极细白边，避免自定义图在刘海/状态栏处出现硬切
        using var edge = new Paint(PaintFlags.AntiAlias);
        edge.SetStyle(Paint.Style.Stroke);
        edge.StrokeWidth = Math.Max(1f, density);
        edge.Color = Color.Argb(24, 255, 255, 255);
        canvas.DrawRect(0, 0, width, height, edge);
    }
}
