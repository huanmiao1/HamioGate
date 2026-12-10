using Android.Content;
using Android.Graphics;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 液态玻璃采样用的整屏底图缓存。内容来自 ThemeBackdrop：
/// 主题渐变、原有背景选项或用户导入的背景图。
/// 预模糊输出保持屏幕分辨率，玻璃 shader 不再放大缩略图，避免横向色带和马赛克。
/// </summary>
internal static class LiquidBackdrop
{
    static Bitmap bitmap;
    static Bitmap blurBitmap;
    static string cacheKey;

    public static Bitmap Bitmap => bitmap;

    /// <summary>整屏分辨率的高质量模糊底图；尺寸与 Bitmap 一致，shader 直接 1:1 采样。</summary>
    public static Bitmap BlurBitmap => blurBitmap;

    public static event Action Changed;

    public static void Invalidate()
    {
        cacheKey = null;
    }

    public static void Ensure(Context context)
    {
        if (context == null)
            return;

        UiKit.RealScreenSize(context, out var width, out var height);
        var key = width + "x" + height + "|" +
                  ThemeManager.BackgroundId + "|" + ThemeManager.AccentId + "|" +
                  (ThemeManager.HasCustomBackground
                      ? "custom:" + ThemeManager.CustomBackgroundPath
                      : "none");

        if (bitmap != null && !bitmap.IsRecycled &&
            bitmap.Width == width && bitmap.Height == height &&
            string.Equals(cacheKey, key, StringComparison.Ordinal))
            return;

        var next = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888);
        using (var canvas = new Canvas(next))
        {
            ThemeBackdrop.Draw(context, canvas, width, height);
        }

        // 半分辨率做三次盒式模糊，再双线性放大回全屏：
        // 比 1/10 缩略图清晰得多，也不会出现按源图行跳变的横向色带。
        var halfW = Math.Max(1, width / 2);
        var halfH = Math.Max(1, height / 2);
        var half = Bitmap.CreateScaledBitmap(next, halfW, halfH, true);
        var radius = Math.Max(2, Math.Min(14, width / 120));
        var blurredHalf = BoxBlur(half, radius);
        var blurredFull = Bitmap.CreateScaledBitmap(blurredHalf, width, height, true);

        if (!ReferenceEquals(half, next) && !half.IsRecycled)
            half.Recycle();
        if (!ReferenceEquals(blurredHalf, half) && !blurredHalf.IsRecycled)
            blurredHalf.Recycle();

        // 不回收旧图：旧 shader 可能还持有这些 Bitmap，Recycle 后继续采样会出现花屏/条带。
        bitmap = next;
        blurBitmap = blurredFull;
        cacheKey = key;
        Changed?.Invoke();
    }

    /// <summary>三次可分离盒式模糊，半分辨率下运行；输出与输入同尺寸。</summary>
    static Bitmap BoxBlur(Bitmap source, int radius)
    {
        var w = source.Width;
        var h = source.Height;
        if (w <= 1 || h <= 1 || radius <= 0)
            return source.Copy(source.GetConfig() ?? Bitmap.Config.Argb8888, true);

        var src = new int[w * h];
        source.GetPixels(src, 0, w, 0, 0, w, h);
        var tmp = new int[w * h];
        var dst = new int[w * h];

        for (var pass = 0; pass < 3; pass++)
        {
            BlurHorizontal(src, tmp, w, h, radius);
            BlurVertical(tmp, dst, w, h, radius);
            var swap = src;
            src = dst;
            dst = swap;
        }

        var result = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888);
        result.SetPixels(src, 0, w, 0, 0, w, h);
        return result;
    }

    static void BlurHorizontal(int[] src, int[] dst, int w, int h, int radius)
    {
        var div = radius * 2 + 1;
        for (var y = 0; y < h; y++)
        {
            var row = y * w;
            int sumA = 0, sumR = 0, sumG = 0, sumB = 0;
            for (var i = -radius; i <= radius; i++)
            {
                var x = Math.Clamp(i, 0, w - 1);
                Add(src[row + x], ref sumA, ref sumR, ref sumG, ref sumB);
            }

            for (var x = 0; x < w; x++)
            {
                dst[row + x] = Pack(sumA / div, sumR / div, sumG / div, sumB / div);
                var addX = Math.Clamp(x + radius + 1, 0, w - 1);
                var subX = Math.Clamp(x - radius, 0, w - 1);
                Add(src[row + addX], ref sumA, ref sumR, ref sumG, ref sumB);
                Sub(src[row + subX], ref sumA, ref sumR, ref sumG, ref sumB);
            }
        }
    }

    static void BlurVertical(int[] src, int[] dst, int w, int h, int radius)
    {
        var div = radius * 2 + 1;
        for (var x = 0; x < w; x++)
        {
            int sumA = 0, sumR = 0, sumG = 0, sumB = 0;
            for (var i = -radius; i <= radius; i++)
            {
                var y = Math.Clamp(i, 0, h - 1);
                Add(src[y * w + x], ref sumA, ref sumR, ref sumG, ref sumB);
            }

            for (var y = 0; y < h; y++)
            {
                dst[y * w + x] = Pack(sumA / div, sumR / div, sumG / div, sumB / div);
                var addY = Math.Clamp(y + radius + 1, 0, h - 1);
                var subY = Math.Clamp(y - radius, 0, h - 1);
                Add(src[addY * w + x], ref sumA, ref sumR, ref sumG, ref sumB);
                Sub(src[subY * w + x], ref sumA, ref sumR, ref sumG, ref sumB);
            }
        }
    }

    static void Add(int color, ref int a, ref int r, ref int g, ref int b)
    {
        a += (color >> 24) & 0xff;
        r += (color >> 16) & 0xff;
        g += (color >> 8) & 0xff;
        b += color & 0xff;
    }

    static void Sub(int color, ref int a, ref int r, ref int g, ref int b)
    {
        a -= (color >> 24) & 0xff;
        r -= (color >> 16) & 0xff;
        g -= (color >> 8) & 0xff;
        b -= color & 0xff;
    }

    static int Pack(int a, int r, int g, int b)
        => ((a & 0xff) << 24) | ((r & 0xff) << 16) | ((g & 0xff) << 8) | (b & 0xff);
}
