using Android.Content;
using Android.App;
using Android.Graphics;
using Android.Media;
using Android.Net;
using System;
using Uri = Android.Net.Uri;
using System.IO;
using Path = System.IO.Path;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

internal sealed class ThemeBackgroundOption
{
    public string Id;
    public string Name;
    public Color Bg;
    public Color Surface;
    public Color SurfaceSoft;
    public Color SurfaceBlue;
    public Color CardBg;
    public Color Stroke;
}

internal sealed class ThemeAccentOption
{
    public string Id;
    public string Name;
    public Color Accent;
    public Color AccentDeep;
    public Color AccentSoft;
    public Color PillStart;
    public Color PillEnd;
}

internal static class ThemeManager
{
    const string PrefFile = "hamiogate.theme.v1";
    const string PrefBackground = "theme.background";
    const string PrefAccent = "theme.accent";
    const string PrefImage = "theme.background.image";
    const string PrefStrokes = "theme.strokes";
    const string PrefGlass = "theme.liquid_glass";
    const string PrefGameDrawer = "theme.game_drawer";

    public static string BackgroundId { get; private set; } = "clearwhite";
    public static string AccentId { get; private set; } = "spruce";
    public static string CustomBackgroundPath { get; private set; }
    public static Bitmap CustomBackgroundBitmap { get; private set; }
    public static bool HasCustomBackground => CustomBackgroundBitmap != null;

    /// <summary>卡片/输入框描边总开关，默认关（1.3.1 起默认关闭）。</summary>
    public static bool ShowStrokes { get; private set; }

    /// <summary>液态玻璃总开关；关闭时统一回到旧版白卡片材质。</summary>
    public static bool LiquidGlassEnabled { get; private set; } = false;

    /// <summary>游戏内侧滑菜单开关，默认开启。</summary>
    public static bool GameDrawerEnabled { get; private set; } = true;

    public static readonly List<ThemeBackgroundOption> Backgrounds = new()
    {
        new ThemeBackgroundOption
        {
            Id = "clearwhite", Name = "透明白",
            Bg = Color.White, Surface = Color.White,
            SurfaceSoft = Color.Rgb(247, 250, 250),
            SurfaceBlue = Color.White,
            CardBg = Color.White, Stroke = Color.Rgb(236, 241, 242)
        },
        new ThemeBackgroundOption
        {
            Id = "white", Name = "纯白",
            Bg = Color.White, Surface = Color.White,
            SurfaceSoft = Color.Rgb(247, 249, 252),
            SurfaceBlue = Color.White,
            CardBg = Color.White, Stroke = Color.Rgb(235, 241, 247)
        },
        new ThemeBackgroundOption
        {
            Id = "warm", Name = "暖白",
            Bg = Color.Rgb(250, 247, 241), Surface = Color.White,
            SurfaceSoft = Color.Rgb(247, 242, 234),
            SurfaceBlue = Color.Rgb(251, 247, 240),
            CardBg = Color.White, Stroke = Color.Rgb(240, 232, 222)
        },
        new ThemeBackgroundOption
        {
            Id = "mist", Name = "雾蓝",
            Bg = Color.Rgb(244, 250, 255), Surface = Color.White,
            SurfaceSoft = Color.Rgb(238, 246, 253),
            SurfaceBlue = Color.Rgb(237, 245, 252),
            CardBg = Color.White, Stroke = Color.Rgb(228, 240, 250)
        },
        new ThemeBackgroundOption
        {
            Id = "mint", Name = "薄荷",
            Bg = Color.Rgb(242, 251, 247), Surface = Color.White,
            SurfaceSoft = Color.Rgb(237, 248, 242),
            SurfaceBlue = Color.Rgb(234, 247, 241),
            CardBg = Color.White, Stroke = Color.Rgb(226, 242, 234)
        },
        new ThemeBackgroundOption
        {
            Id = "sakura", Name = "樱粉",
            Bg = Color.Rgb(255, 246, 248), Surface = Color.White,
            SurfaceSoft = Color.Rgb(255, 240, 244),
            SurfaceBlue = Color.Rgb(255, 243, 247),
            CardBg = Color.White, Stroke = Color.Rgb(249, 232, 238)
        },
        new ThemeBackgroundOption
        {
            Id = "gray", Name = "浅灰",
            Bg = Color.Rgb(246, 247, 249), Surface = Color.White,
            SurfaceSoft = Color.Rgb(240, 242, 245),
            SurfaceBlue = Color.Rgb(241, 244, 247),
            CardBg = Color.White, Stroke = Color.Rgb(235, 239, 243)
        },
        new ThemeBackgroundOption
        {
            Id = "oat", Name = "燕麦",
            Bg = Color.Rgb(246, 241, 232), Surface = Color.White,
            SurfaceSoft = Color.Rgb(242, 236, 226),
            SurfaceBlue = Color.Rgb(245, 240, 232),
            CardBg = Color.White, Stroke = Color.Rgb(235, 227, 215)
        },
        new ThemeBackgroundOption
        {
            Id = "silver", Name = "冷银",
            Bg = Color.Rgb(242, 245, 248), Surface = Color.White,
            SurfaceSoft = Color.Rgb(236, 240, 244),
            SurfaceBlue = Color.Rgb(237, 242, 246),
            CardBg = Color.White, Stroke = Color.Rgb(224, 230, 237)
        },
        new ThemeBackgroundOption
        {
            Id = "lightindigo", Name = "浅靛",
            Bg = Color.Rgb(240, 241, 250), Surface = Color.White,
            SurfaceSoft = Color.Rgb(234, 236, 247),
            SurfaceBlue = Color.Rgb(235, 237, 249),
            CardBg = Color.White, Stroke = Color.Rgb(226, 229, 240)
        },
        new ThemeBackgroundOption
        {
            Id = "tea", Name = "柔茶",
            Bg = Color.Rgb(246, 241, 235), Surface = Color.White,
            SurfaceSoft = Color.Rgb(241, 234, 226),
            SurfaceBlue = Color.Rgb(244, 239, 232),
            CardBg = Color.White, Stroke = Color.Rgb(232, 223, 213)
        },
        new ThemeBackgroundOption
        {
            Id = "frost", Name = "霜紫",
            Bg = Color.Rgb(247, 242, 251), Surface = Color.White,
            SurfaceSoft = Color.Rgb(242, 235, 249),
            SurfaceBlue = Color.Rgb(244, 239, 250),
            CardBg = Color.White, Stroke = Color.Rgb(235, 226, 244)
        },
        new ThemeBackgroundOption
        {
            Id = "cloud", Name = "云灰",
            Bg = Color.Rgb(244, 246, 248), Surface = Color.White,
            SurfaceSoft = Color.Rgb(238, 241, 244),
            SurfaceBlue = Color.Rgb(239, 243, 246),
            CardBg = Color.White, Stroke = Color.Rgb(227, 232, 237)
        },
        new ThemeBackgroundOption
        {
            Id = "milkcoffee", Name = "奶咖",
            Bg = Color.Rgb(247, 242, 237), Surface = Color.White,
            SurfaceSoft = Color.Rgb(242, 235, 228),
            SurfaceBlue = Color.Rgb(245, 239, 234),
            CardBg = Color.White, Stroke = Color.Rgb(236, 227, 219)
        },
        new ThemeBackgroundOption
        {
            Id = "tealmist", Name = "青雾",
            Bg = Color.Rgb(239, 248, 245), Surface = Color.White,
            SurfaceSoft = Color.Rgb(233, 244, 240),
            SurfaceBlue = Color.Rgb(235, 244, 241),
            CardBg = Color.White, Stroke = Color.Rgb(223, 238, 233)
        },
        new ThemeBackgroundOption
        {
            Id = "moonwhite", Name = "月白",
            Bg = Color.Rgb(247, 250, 252), Surface = Color.White,
            SurfaceSoft = Color.Rgb(241, 246, 249),
            SurfaceBlue = Color.Rgb(242, 247, 250),
            CardBg = Color.White, Stroke = Color.Rgb(230, 237, 242)
        },
        new ThemeBackgroundOption
        {
            Id = "moss", Name = "浅苔",
            Bg = Color.Rgb(242, 247, 238), Surface = Color.White,
            SurfaceSoft = Color.Rgb(236, 243, 231),
            SurfaceBlue = Color.Rgb(238, 244, 234),
            CardBg = Color.White, Stroke = Color.Rgb(226, 235, 220)
        },
        new ThemeBackgroundOption
        {
            Id = "peach", Name = "淡桃",
            Bg = Color.Rgb(253, 246, 242), Surface = Color.White,
            SurfaceSoft = Color.Rgb(251, 238, 232),
            SurfaceBlue = Color.Rgb(252, 242, 237),
            CardBg = Color.White, Stroke = Color.Rgb(245, 229, 221)
        },
        new ThemeBackgroundOption
        {
            Id = "grayblue", Name = "灰蓝",
            Bg = Color.Rgb(239, 244, 248), Surface = Color.White,
            SurfaceSoft = Color.Rgb(233, 239, 244),
            SurfaceBlue = Color.Rgb(234, 241, 246),
            CardBg = Color.White, Stroke = Color.Rgb(222, 230, 237)
        }
    };

    public static readonly List<ThemeAccentOption> Accents = new()
    {
        new ThemeAccentOption
        {
            Id = "clearblue", Name = "晴空蓝",
            Accent = Color.Rgb(46, 155, 224), AccentDeep = Color.Rgb(28, 122, 186),
            AccentSoft = Color.Rgb(234, 244, 254),
            PillStart = Color.Rgb(92, 185, 232), PillEnd = Color.Rgb(46, 155, 224)
        },
        new ThemeAccentOption
        {
            Id = "gold", Name = "暖金",
            Accent = Color.Rgb(210, 166, 78), AccentDeep = Color.Rgb(169, 124, 43),
            AccentSoft = Color.Rgb(250, 243, 225),
            PillStart = Color.Rgb(228, 188, 114), PillEnd = Color.Rgb(198, 148, 62)
        },
        new ThemeAccentOption
        {
            Id = "lake", Name = "湖蓝",
            Accent = Color.Rgb(74, 159, 197), AccentDeep = Color.Rgb(46, 114, 145),
            AccentSoft = Color.Rgb(231, 244, 249),
            PillStart = Color.Rgb(114, 185, 217), PillEnd = Color.Rgb(59, 139, 170)
        },
        new ThemeAccentOption
        {
            Id = "violet", Name = "紫罗兰",
            Accent = Color.Rgb(139, 123, 216), AccentDeep = Color.Rgb(99, 80, 182),
            AccentSoft = Color.Rgb(241, 238, 252),
            PillStart = Color.Rgb(169, 149, 232), PillEnd = Color.Rgb(118, 99, 200)
        },
        new ThemeAccentOption
        {
            Id = "mintgreen", Name = "薄荷绿",
            Accent = Color.Rgb(85, 185, 140), AccentDeep = Color.Rgb(47, 130, 102),
            AccentSoft = Color.Rgb(232, 247, 241),
            PillStart = Color.Rgb(122, 212, 173), PillEnd = Color.Rgb(67, 166, 125)
        },
        new ThemeAccentOption
        {
            Id = "coral", Name = "珊瑚",
            Accent = Color.Rgb(229, 124, 104), AccentDeep = Color.Rgb(182, 83, 66),
            AccentSoft = Color.Rgb(253, 237, 232),
            PillStart = Color.Rgb(244, 159, 139), PillEnd = Color.Rgb(217, 106, 86)
        },
        new ThemeAccentOption
        {
            Id = "rose", Name = "玫粉",
            Accent = Color.Rgb(217, 107, 153), AccentDeep = Color.Rgb(168, 63, 106),
            AccentSoft = Color.Rgb(253, 235, 242),
            PillStart = Color.Rgb(236, 147, 178), PillEnd = Color.Rgb(206, 90, 136)
        },
        new ThemeAccentOption
        {
            Id = "ink", Name = "墨黑",
            Accent = Color.Rgb(48, 53, 58), AccentDeep = Color.Rgb(21, 24, 27),
            AccentSoft = Color.Rgb(238, 240, 241),
            PillStart = Color.Rgb(75, 83, 89), PillEnd = Color.Rgb(36, 40, 44)
        },
        new ThemeAccentOption
        {
            Id = "sky", Name = "天青",
            Accent = Color.Rgb(100, 181, 246), AccentDeep = Color.Rgb(58, 129, 193),
            AccentSoft = Color.Rgb(236, 246, 255),
            PillStart = Color.Rgb(127, 196, 250), PillEnd = Color.Rgb(79, 159, 232)
        },
        new ThemeAccentOption
        {
            Id = "ice", Name = "冰蓝",
            Accent = Color.Rgb(126, 196, 236), AccentDeep = Color.Rgb(52, 120, 160),
            AccentSoft = Color.Rgb(233, 246, 252),
            PillStart = Color.Rgb(157, 214, 242), PillEnd = Color.Rgb(101, 175, 220)
        },
        new ThemeAccentOption
        {
            Id = "pine", Name = "松绿",
            Accent = Color.Rgb(82, 166, 134), AccentDeep = Color.Rgb(43, 112, 85),
            AccentSoft = Color.Rgb(232, 246, 239),
            PillStart = Color.Rgb(117, 191, 160), PillEnd = Color.Rgb(66, 146, 114)
        },
        new ThemeAccentOption
        {
            Id = "amber", Name = "琥珀",
            Accent = Color.Rgb(217, 163, 65), AccentDeep = Color.Rgb(158, 106, 24),
            AccentSoft = Color.Rgb(251, 243, 224),
            PillStart = Color.Rgb(232, 188, 105), PillEnd = Color.Rgb(194, 143, 40)
        },
        new ThemeAccentOption
        {
            Id = "dusky", Name = "幽紫",
            Accent = Color.Rgb(135, 116, 195), AccentDeep = Color.Rgb(91, 70, 151),
            AccentSoft = Color.Rgb(241, 237, 250),
            PillStart = Color.Rgb(163, 145, 213), PillEnd = Color.Rgb(113, 93, 177)
        },
        new ThemeAccentOption
        {
            Id = "charcoal", Name = "炭灰",
            Accent = Color.Rgb(76, 82, 91), AccentDeep = Color.Rgb(35, 40, 46),
            AccentSoft = Color.Rgb(241, 243, 245),
            PillStart = Color.Rgb(103, 111, 121), PillEnd = Color.Rgb(58, 64, 71)
        },
        new ThemeAccentOption
        {
            Id = "cobalt", Name = "钴蓝",
            Accent = Color.Rgb(58, 116, 205), AccentDeep = Color.Rgb(31, 76, 151),
            AccentSoft = Color.Rgb(234, 241, 252),
            PillStart = Color.Rgb(93, 148, 224), PillEnd = Color.Rgb(43, 100, 184)
        },
        new ThemeAccentOption
        {
            Id = "teal", Name = "青碧",
            Accent = Color.Rgb(56, 166, 165), AccentDeep = Color.Rgb(25, 112, 111),
            AccentSoft = Color.Rgb(232, 247, 246),
            PillStart = Color.Rgb(91, 192, 190), PillEnd = Color.Rgb(37, 143, 142)
        },
        new ThemeAccentOption
        {
            Id = "terracotta", Name = "赤陶",
            Accent = Color.Rgb(190, 113, 84), AccentDeep = Color.Rgb(139, 71, 47),
            AccentSoft = Color.Rgb(251, 237, 231),
            PillStart = Color.Rgb(211, 143, 113), PillEnd = Color.Rgb(170, 92, 64)
        },
        new ThemeAccentOption
        {
            Id = "dustyrose", Name = "灰玫",
            Accent = Color.Rgb(190, 132, 146), AccentDeep = Color.Rgb(139, 80, 97),
            AccentSoft = Color.Rgb(249, 237, 241),
            PillStart = Color.Rgb(209, 159, 170), PillEnd = Color.Rgb(171, 109, 126)
        },
        new ThemeAccentOption
        {
            Id = "spruce", Name = "云杉",
            Accent = Color.Rgb(73, 119, 106), AccentDeep = Color.Rgb(39, 75, 65),
            AccentSoft = Color.Rgb(235, 243, 240),
            PillStart = Color.Rgb(103, 150, 136), PillEnd = Color.Rgb(52, 97, 85)
        },
        new ThemeAccentOption
        {
            Id = "deepindigo", Name = "靛蓝",
            Accent = Color.Rgb(85, 101, 185), AccentDeep = Color.Rgb(52, 63, 139),
            AccentSoft = Color.Rgb(237, 239, 250),
            PillStart = Color.Rgb(118, 133, 205), PillEnd = Color.Rgb(69, 83, 166)
        },
        new ThemeAccentOption
        {
            Id = "apricot", Name = "杏橙",
            Accent = Color.Rgb(232, 150, 99), AccentDeep = Color.Rgb(177, 93, 45),
            AccentSoft = Color.Rgb(253, 241, 232),
            PillStart = Color.Rgb(242, 176, 130), PillEnd = Color.Rgb(216, 127, 72)
        }
    };

    /// <summary>游戏加载屏用的主题背景色/强调色；只读一次 SharedPreferences，不重载壁纸。</summary>
    public static Color BootBackground(Context context)
        => FindBackground(ReadPref(context, PrefBackground, "clearwhite")).Bg;

    public static Color BootAccent(Context context)
        => FindAccent(ReadPref(context, PrefAccent, "spruce")).Accent;

    public static Color BootAccentDeep(Context context)
        => FindAccent(ReadPref(context, PrefAccent, "spruce")).AccentDeep;

    static string ReadPref(Context context, string key, string fallback)
    {
        try
        {
            if (context == null)
                return fallback;
            var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            return prefs?.GetString(key, fallback) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>游戏 Activity 里直接读开关，不依赖 Launcher 先跑过 ApplySaved。</summary>
    public static bool IsGameDrawerEnabled(Context context)
    {
        try
        {
            if (context == null)
                return true;
            var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            return prefs?.GetBoolean(PrefGameDrawer, true) ?? true;
        }
        catch
        {
            return true;
        }
    }

    public static ThemeBackgroundOption FindBackground(string id)
        => Backgrounds.Find(x => x.Id == id) ?? Backgrounds[0];

    public static ThemeAccentOption FindAccent(string id)
        => Accents.Find(x => x.Id == id)
           ?? Accents.Find(x => x.Id == "clearblue")
           ?? Accents[0];

    public static bool ImportCustomBackground(Context context, Uri uri)
    {
        if (context == null || uri == null)
            return false;

        Bitmap bitmap = null;
        try
        {
            UiKit.RealScreenSize(context, out var screenWidth, out var screenHeight);

            // 背景导入先按屏幕比例中心裁切，再按屏幕能显示的最大像素输出。
            // 旧实现固定压到 1600px，2K/4K 图导入后会明显糊；这里不再固定 1600。
            bitmap = DecodeBounded(context, uri, Math.Max(screenWidth, screenHeight));
            if (bitmap == null)
                return false;

            bitmap = ApplyExifRotation(context, uri, bitmap);
            bitmap = CropToAspect(bitmap, screenWidth, screenHeight);
            bitmap = LimitToScreen(bitmap, screenWidth, screenHeight);

            var dir = Path.Combine(context.FilesDir.AbsolutePath, "theme");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, "custom_background.png");
            var temp = target + ".tmp";

            using (var stream = File.Create(temp))
            {
                // 无损 PNG，避免二次 JPEG 压缩把背景纹理抹平。
                if (!bitmap.Compress(Bitmap.CompressFormat.Png, 100, stream))
                    return false;
            }

            foreach (var oldPath in new[]
                     {
                         target,
                         Path.Combine(dir, "custom_background.jpg")
                     })
            {
                if (File.Exists(oldPath))
                    File.Delete(oldPath);
            }
            File.Move(temp, target);
            bitmap.Recycle();
            bitmap = null;

            CustomBackgroundPath = target;
            var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            prefs.Edit().PutString(PrefImage, target).Apply();
            LoadCustomBackground(target, true);
            LiquidBackdrop.Invalidate();
            if (context is Activity activity)
                activity.Window?.DecorView?.Invalidate();
            return CustomBackgroundBitmap != null;
        }
        catch
        {
            try { if (bitmap != null && !bitmap.IsRecycled) bitmap.Recycle(); } catch { }
            return false;
        }
    }

    /// <summary>保存用户在裁剪页选好的区域作为自定义壁纸（不再二次中心裁切）。</summary>
    public static bool SaveCroppedCustomBackground(Context context, Bitmap croppedBitmap)
    {
        if (context == null || croppedBitmap == null || croppedBitmap.IsRecycled)
            return false;

        Bitmap scaledBitmap = null;
        try
        {
            UiKit.RealScreenSize(context, out var screenWidth, out var screenHeight);
            scaledBitmap = LimitToScreen(croppedBitmap, screenWidth, screenHeight);
            if (scaledBitmap == null || scaledBitmap.IsRecycled)
                return false;

            var dir = Path.Combine(context.FilesDir.AbsolutePath, "theme");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, "custom_background.png");
            var temp = target + ".tmp";

            using (var stream = File.Create(temp))
            {
                if (!scaledBitmap.Compress(Bitmap.CompressFormat.Png, 100, stream))
                {
                    if (!ReferenceEquals(scaledBitmap, croppedBitmap) && !scaledBitmap.IsRecycled)
                        scaledBitmap.Recycle();
                    return false;
                }
            }

            foreach (var oldPath in new[]
                     {
                         target,
                         Path.Combine(dir, "custom_background.jpg")
                     })
            {
                if (File.Exists(oldPath))
                    File.Delete(oldPath);
            }
            File.Move(temp, target);

            if (!ReferenceEquals(scaledBitmap, croppedBitmap) && !scaledBitmap.IsRecycled)
                scaledBitmap.Recycle();

            CustomBackgroundPath = target;
            var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            prefs.Edit().PutString(PrefImage, target).Apply();
            LoadCustomBackground(target, true);
            LiquidBackdrop.Invalidate();
            if (context is Activity activity)
                activity.RunOnUiThread(() => { try { activity.Window?.DecorView?.Invalidate(); } catch { } });
            return CustomBackgroundBitmap != null;
        }
        catch
        {
            try
            {
                if (scaledBitmap != null && !ReferenceEquals(scaledBitmap, croppedBitmap) && !scaledBitmap.IsRecycled)
                    scaledBitmap.Recycle();
            }
            catch { }
            return false;
        }
    }

    public static bool SaveCroppedPngBytes(Context context, byte[] pngBytes)
    {
        try
        {
            if (context == null || pngBytes == null || pngBytes.Length == 0) return false;
            string dir = Path.Combine(context.FilesDir.AbsolutePath, "theme");
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, "custom_background.png");
            File.WriteAllBytes(target, pngBytes);
            var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            prefs.Edit().PutString(PrefImage, target).Apply();
            LoadCustomBackground(target, true);
            return CustomBackgroundBitmap != null;
        }
        catch (Exception ex)
        {
            Console.WriteLine("save cropped png bytes failed: " + ex);
            return false;
        }
    }

    public static void RemoveCustomBackground(Context context)
    {
        // 不主动 Recycle 共享静态位图（缩略图/背景绘制仍可能持有引用），交由 GC 安全回收
        CustomBackgroundBitmap = null;
        var path = CustomBackgroundPath;
        CustomBackgroundPath = null;
        if (!string.IsNullOrEmpty(path))
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
        var prefs = context?.GetSharedPreferences(PrefFile, FileCreationMode.Private);
        prefs?.Edit().Remove(PrefImage).Apply();
        LiquidBackdrop.Invalidate();
        if (context is Activity activity)
            activity.Window?.DecorView?.Invalidate();
    }

    static void LoadCustomBackground(string path, bool force = false)
    {
        if (!force && string.Equals(path, CustomBackgroundPath) && CustomBackgroundBitmap != null)
            return;

        // 不主动 Recycle 共享静态位图（缩略图/背景绘制仍可能持有引用），交由 GC 安全回收
        CustomBackgroundBitmap = null;
        CustomBackgroundPath = null;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        try
        {
            CustomBackgroundPath = path;
            CustomBackgroundBitmap = BitmapFactory.DecodeFile(path);
        }
        catch
        {
            CustomBackgroundBitmap = null;
            CustomBackgroundPath = null;
        }
    }

    internal static Bitmap DecodeBounded(Context context, Uri uri, int maxSize)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        using (var stream = context.ContentResolver.OpenInputStream(uri))
        {
            if (stream == null)
                return null;
            BitmapFactory.DecodeStream(stream, null, bounds);
        }

        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
            return null;

        // 解码上限只防 OOM，不再把正常 2K/4K 图压成 1600。
        // 最终还会按屏幕比例裁切并限制到屏幕可显示的最大像素。
        var sample = 1;
        var decodeLimit = Math.Max(4096, maxSize);
        while (bounds.OutWidth / sample > decodeLimit ||
               bounds.OutHeight / sample > decodeLimit ||
               (long)(bounds.OutWidth / sample) * (bounds.OutHeight / sample) > 16000000)
            sample *= 2;

        var options = new BitmapFactory.Options
        {
            InSampleSize = sample,
            InPreferredConfig = Bitmap.Config.Argb8888
        };
        using (var stream = context.ContentResolver.OpenInputStream(uri))
        {
            if (stream == null)
                return null;
            return BitmapFactory.DecodeStream(stream, null, options);
        }
    }

    /// <summary>按屏幕宽高比中心裁切，裁切框取源图当前方向下能取到的最大区域。</summary>
    static Bitmap CropToAspect(Bitmap source, int screenWidth, int screenHeight)
    {
        if (source == null || source.IsRecycled || screenWidth <= 0 || screenHeight <= 0)
            return source;

        var targetAspect = screenWidth / (float)screenHeight;
        var sourceAspect = source.Width / (float)source.Height;
        var cropWidth = source.Width;
        var cropHeight = source.Height;

        if (sourceAspect > targetAspect)
            cropWidth = Math.Max(1, (int)Math.Round(source.Height * targetAspect));
        else if (sourceAspect < targetAspect)
            cropHeight = Math.Max(1, (int)Math.Round(source.Width / targetAspect));

        cropWidth = Math.Min(cropWidth, source.Width);
        cropHeight = Math.Min(cropHeight, source.Height);
        if (cropWidth == source.Width && cropHeight == source.Height)
            return source;

        var left = (source.Width - cropWidth) / 2;
        var top = (source.Height - cropHeight) / 2;
        var cropped = Bitmap.CreateBitmap(source, left, top, cropWidth, cropHeight);
        if (cropped != source)
            source.Recycle();
        return cropped;
    }

    /// <summary>只缩小不放大，输出不超过屏幕宽高，保留裁切后的最大有效像素。</summary>
    internal static Bitmap LimitToScreen(Bitmap source, int screenWidth, int screenHeight)
    {
        if (source == null || source.IsRecycled || source.Width <= 0 || source.Height <= 0)
            return source;

        if (source.Width <= screenWidth && source.Height <= screenHeight)
            return source;

        var scale = Math.Min(screenWidth / (float)source.Width,
            screenHeight / (float)source.Height);
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var scaled = Bitmap.CreateScaledBitmap(source, width, height, true);
        if (scaled != source)
            source.Recycle();
        return scaled;
    }

    internal static Bitmap ApplyExifRotation(Context context, Uri uri, Bitmap bitmap)
    {
        try
        {
            int orientation;
            using (var stream = context.ContentResolver.OpenInputStream(uri))
            {
                if (stream == null)
                    return bitmap;
                var exif = new ExifInterface(stream);
                orientation = exif.GetAttributeInt("Orientation", 1);
            }

            if (orientation == 1)
                return bitmap;

            var matrix = new Matrix();
            switch (orientation)
            {
                case 2: matrix.SetScale(-1, 1); break;
                case 3: matrix.SetRotate(180); break;
                case 4: matrix.SetScale(1, -1); break;
                case 5: matrix.SetRotate(90); matrix.PostScale(-1, 1); break;
                case 6: matrix.SetRotate(90); break;
                case 7: matrix.SetRotate(270); matrix.PostScale(-1, 1); break;
                case 8: matrix.SetRotate(270); break;
                default: return bitmap;
            }

            var rotated = Bitmap.CreateBitmap(bitmap, 0, 0,
                bitmap.Width, bitmap.Height, matrix, true);
            if (rotated != bitmap)
                bitmap.Recycle();
            return rotated;
        }
        catch
        {
            return bitmap;
        }
    }

    public static void ApplySaved(Context context)
    {
        var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
        LoadCustomBackground(prefs.GetString(PrefImage, null));

        // 1.1.0 回退版：保留旧版全部主题选项，只把默认材质切到“透明白”。
        // 自定义背景不在这里删除，避免用户升级后丢失导入的图。
        var styleRev = prefs.GetInt("theme.style_rev", 0);
        if (styleRev < 7)
        {
            // MiuShell 清爽浅色迁移：首次升级默认切到晴空蓝，保留用户背景色与自定义壁纸。
            prefs.Edit().PutString(PrefAccent, "clearblue").Commit();
        }
        if (styleRev < 8)
        {
            // 1.3.1：卡片描边与壁纸柔光保护改为默认关闭，仅迁移一次，之后保留用户手动选择。
            prefs.Edit().PutInt("theme.style_rev", 8)
                .PutBoolean(PrefStrokes, false)
                .PutBoolean(PrefGlass, false)
                .Commit();
        }

        ShowStrokes = prefs.GetBoolean(PrefStrokes, false);
        LiquidGlassEnabled = prefs.GetBoolean(PrefGlass, false);
        GameDrawerEnabled = prefs.GetBoolean(PrefGameDrawer, true);

        Apply(prefs.GetString(PrefBackground, "clearwhite") ?? "clearwhite",
              prefs.GetString(PrefAccent, "clearblue") ?? "clearblue");
    }

    public static void SaveAndApply(Context context, string backgroundId, string accentId,
        bool showStrokes = false, bool liquidGlass = false, bool gameDrawer = true)
    {
        var prefs = context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
        prefs.Edit().PutString(PrefBackground, backgroundId)
            .PutString(PrefAccent, accentId)
            .PutBoolean(PrefStrokes, showStrokes)
            .PutBoolean(PrefGlass, liquidGlass)
            .PutBoolean(PrefGameDrawer, gameDrawer).Apply();
        ShowStrokes = showStrokes;
        LiquidGlassEnabled = liquidGlass;
        GameDrawerEnabled = gameDrawer;
        Apply(backgroundId, accentId);
    }

    public static void Apply(string backgroundId, string accentId)
    {
        var background = FindBackground(backgroundId);
        var accent = FindAccent(accentId);
        BackgroundId = background.Id;
        AccentId = accent.Id;

        UiKit.Bg = background.Bg;
        UiKit.Surface = background.Surface;
        UiKit.SurfaceSoft = background.SurfaceSoft;
        UiKit.SurfaceBlue = background.SurfaceBlue;
        UiKit.CardBg = background.CardBg;
        UiKit.Stroke = background.Stroke;
        UiKit.ShowStrokes = ShowStrokes;

        UiKit.Accent = accent.Accent;
        UiKit.AccentDeep = accent.AccentDeep;
        UiKit.AccentSoft = accent.AccentSoft;
        UiKit.AccentPillStart = accent.PillStart;
        UiKit.AccentPillEnd = accent.PillEnd;

        var argb = accent.Accent.ToArgb();
        var r = (argb >> 16) & 0xFF;
        var g = (argb >> 8) & 0xFF;
        var b = argb & 0xFF;
        UiKit.AccentBorder = Color.Argb(42, r, g, b);
        UiKit.Glow = Color.Argb(72, r, g, b);
        UiKit.AccentRing = Color.Argb(36, r, g, b);
        UiKit.AccentHalo = Color.Argb(26, r, g, b);
        UiKit.AccentGhost = Color.Argb(18, r, g, b);

        // 玻璃面板的采样底图必须跟随主题/背景图一起刷新。
        LiquidBackdrop.Invalidate();
        UiKit.ApplyFrostPalette();
    }
}
