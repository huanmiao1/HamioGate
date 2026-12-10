using Android.Content;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using SMAPIGameLoader.UI;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 接管 SMAPI 加载模组时那张全黑日志屏：
/// 背景改成主题设置里的背景色，右下角放旋转加载条 + “加载中”文字，
/// 左上角只保留 WARN/ERROR/ALERT，按时间顺序往下堆。
/// </summary>
internal static class BootLogScreen
{
    /// <summary>游戏运行时才存在的成员，全部走反射，避免编译期桩程序集缺少字段。</summary>
    static class Game1Reflect
    {
        static bool _ready;
        static object _game;
        static SpriteBatch _sb;
        static SpriteFont _font;
        static FieldInfo _windowField;

        static void Init()
        {
            if (_ready)
                return;
            _ready = true;
            try
            {
                var t = typeof(Game1);
                var flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                _game = t.GetField("game1", flags)?.GetValue(null);
                _sb = t.GetField("spriteBatch", flags)?.GetValue(null) as SpriteBatch;
                _font = t.GetField("smallFont", flags)?.GetValue(null) as SpriteFont;
                _windowField = t.GetField("localMultiplayerWindow",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[HamioGate] boot reflect failed: " + ex.Message);
            }
        }

        public static object Game
        {
            get
            {
                Init();
                if (_game == null)
                {
                    try { _game = typeof(Game1).GetField("game1", BindingFlags.Static | BindingFlags.Public)?.GetValue(null); }
                    catch { }
                }
                return _game;
            }
        }

        public static SpriteBatch SpriteBatch
        {
            get
            {
                Init();
                return _sb;
            }
        }

        public static SpriteFont SmallFont
        {
            get
            {
                Init();
                return _font;
            }
        }

        public static GraphicsDevice GraphicsDevice
        {
            get
            {
                try
                {
                    var g = Game;
                    if (g == null)
                        return null;
                    return g.GetType().GetProperty("GraphicsDevice")?.GetValue(g) as GraphicsDevice;
                }
                catch { return null; }
            }
        }

        public static Rectangle WindowBounds
        {
            get
            {
                try
                {
                    Init();
                    var g = Game;
                    if (g == null || _windowField == null)
                        return Rectangle.Empty;
                    return (Rectangle)_windowField.GetValue(g);
                }
                catch { return Rectangle.Empty; }
            }
        }
    }

    const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    static bool _installed;
    static FieldInfo _logLinesField;
    static FieldInfo _queueField;
    static FieldInfo _linesLockField;
    static FieldInfo _fontField;
    static Type _managerType;

    static Texture2D _pixel;
    static Texture2D _softCircle;

    static int _bgArgb;
    static int _accentArgb;
    static bool _colorsLoaded;
    static SpriteBatch _sb;
    static SpriteFont _font;
    static SpriteBatch Sb => _sb ??= Game1Reflect.SpriteBatch;

    /// <summary>每次进游戏前重读主题色，避免同一进程里第二次启动仍用上一次的颜色。</summary>
    public static void ResetTheme()
    {
        _colorsLoaded = false;
    }

    public static void Install(Assembly smapiAssembly)
    {
        if (_installed || smapiAssembly == null)
            return;

        try
        {
            _managerType = smapiAssembly.GetType("StardewModdingAPI.Mobile.AndroidModLoaderManager");
            if (_managerType == null)
                return;

            _logLinesField = _managerType.GetField("logLines", Hidden);
            _queueField = _managerType.GetField("queueNumberShowLogger", Hidden);
            _linesLockField = _managerType.GetField("_lock_logLines", Hidden);
            _fontField = _managerType.GetField("smallFont", Hidden);

            var draw = AccessTools.Method(_managerType, "Draw", new[] { typeof(GameTime) });
            if (draw == null)
                return;

            var prefix = typeof(BootLogScreen).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic);
            new Harmony("HamioGate.BootLogScreen").Patch(draw, prefix: new HarmonyMethod(prefix));
            _installed = true;
            Console.WriteLine("[HamioGate] boot screen installed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] boot screen install failed: " + ex);
        }
    }

    static bool Prefix(GameTime gameTime)
    {
        try
        {
            if (!IsShowing())
                return true;

            if (Draw(gameTime))
                return false;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] boot screen draw failed: " + ex);
        }
        return true;
    }

    static bool IsShowing()
    {
        try
        {
            if (_queueField?.GetValue(null) is int n && n > 0)
                return true;
        }
        catch { }
        return false;
    }

    static bool Draw(GameTime gameTime)
    {
        var game = Game1Reflect.Game;
        if (game == null)
            return false;

        var sb = Game1Reflect.SpriteBatch;
        if (sb == null)
            return false;
        _sb = sb;

        var device = Game1Reflect.GraphicsDevice;
        if (device == null)
            return false;

        EnsureTextures(device);
        LoadColors();

        var font = (_fontField?.GetValue(null) as SpriteFont) ?? Game1Reflect.SmallFont;
        if (font == null)
            return false;
        _font = font;

        var bounds = Game1Reflect.WindowBounds;
        if (bounds.Width < 200 || bounds.Height < 120)
            bounds = new Rectangle(0, 0, device.Viewport.Width, device.Viewport.Height);

        var bg = FromArgb(_bgArgb);
        var accent = FromArgb(_accentArgb);
        bool dark = Luma(bg) < 0.55f;

        device.Clear(bg);
        sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
            SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone, null, null);

        try
        {
            DrawGradient(bounds, dark);
            DrawIssues(bounds, font, dark);
            DrawSpinner(bounds, gameTime, font, accent, dark);
        }
        finally
        {
            sb.End();
        }
        return true;
    }

    // ------------------------------------------------------------------ 背景

    static void DrawGradient(Rectangle bounds, bool dark)
    {
        // 顶部原色，往下极轻微压暗，给加载指示和小字一点层次。
        int bands = 22;
        for (int i = 0; i < bands; i++)
        {
            // 越往下越暗一点点，做出轻微纵深；上限很低，不改变主题色本身。
            byte a = (byte)(1 + (dark ? 12 : 9) * i / (float)bands);
            float top = bounds.Top + bounds.Height * i / (float)bands;
            float h = bounds.Height / (float)bands + 1f;
            Rect(bounds.Left, top, bounds.Width, h, new Color(0, 0, 0, (int)a));
        }
    }

    // ------------------------------------------------------------------ 报错

    static void DrawIssues(Rectangle bounds, SpriteFont font, bool dark)
    {
        var entries = CollectIssues(6);
        if (entries.Count == 0)
            return;

        float x = bounds.Left + 58f;
        float y = bounds.Top + 46f;
        float lineH = Math.Max(24f, font.MeasureString("Ag").Y * 1.75f);
        float maxW = bounds.Width * 0.66f;

        var bodyColor = dark ? new Color(236, 242, 244) : new Color(48, 58, 63);

        foreach (var e in entries)
        {
            var levelColor = e.Level switch
            {
                "Error" => dark ? new Color(255, 118, 118) : new Color(196, 44, 48),
                "Alert" => dark ? new Color(196, 150, 255) : new Color(118, 66, 184),
                _ => dark ? new Color(255, 180, 96) : new Color(190, 108, 16),
            };

            // 左侧小色条，一眼能看出严重程度。
            Rect(x, y + 3f, 4f, lineH - 10f, levelColor);

            float tx = x + 14f;
            string label = e.Level == "Error" ? "ERROR" : e.Level == "Alert" ? "ALERT" : "WARN";
            Sb.DrawString(font, label, new Vector2(tx, y), levelColor,
                0f, Vector2.Zero, 0.98f, SpriteEffects.None, 0f);

            float labelW = font.MeasureString(label).X * 0.98f + 14f;
            string message = Trim(font, e.Text, 1.0f, maxW - (tx - x) - labelW);
            Sb.DrawString(font, message, new Vector2(tx + labelW, y), bodyColor,
                0f, Vector2.Zero, 1.0f, SpriteEffects.None, 0f);

            y += lineH;
        }
    }

    sealed class Issue
    {
        public string Level;
        public string Text;
    }

    static List<Issue> CollectIssues(int max)
    {
        var list = new List<Issue>();
        if (_logLinesField?.GetValue(null) is not IList lines || lines.Count == 0)
            return list;

        string[] snapshot;
        // SMAPI 自己用 _lock_logLines 保护这个列表；跟着它锁，才不会在后台加载时读到半截。
        var gate = _linesLockField?.GetValue(null) ?? lines;
        lock (gate)
        {
            snapshot = new string[lines.Count];
            for (int i = 0; i < lines.Count; i++)
                snapshot[i] = lines[i] as string ?? "";
        }

        // 从后往前取，再倒回来，保证“新的在旧的下面”。
        for (int i = snapshot.Length - 1; i >= 0 && list.Count < max; i--)
        {
            var raw = snapshot[i];
            if (string.IsNullOrEmpty(raw))
                continue;

            var level = Between(raw, "<ConsoleLogLevel>", "</ConsoleLogLevel>");
            var text = Between(raw, "<line>", "</line>");
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (level == "Warn" || level == "Error" || level == "Alert")
                list.Add(new Issue { Level = level, Text = text.Trim() });
        }

        list.Reverse();
        return list;
    }

    static string Between(string src, string a, string b)
    {
        int i = src.IndexOf(a, StringComparison.Ordinal);
        if (i < 0) return "";
        i += a.Length;
        int j = src.IndexOf(b, i, StringComparison.Ordinal);
        if (j < 0) return "";
        return src.Substring(i, j - i);
    }

    static string Trim(SpriteFont font, string text, float scale, float maxWidth)
    {
        if (maxWidth <= 40f || string.IsNullOrEmpty(text))
            return text;

        if (font.MeasureString(text).X * scale <= maxWidth)
            return text;

        var sb = new StringBuilder(text);
        while (sb.Length > 0)
        {
            sb.Length--;
            if (font.MeasureString(sb.ToString()).X * scale <= maxWidth - 24f)
            {
                sb.Append("...");
                return sb.ToString();
            }
        }
        return "";
    }

    // ------------------------------------------------------------------ 加载指示

    static void DrawSpinner(Rectangle bounds, GameTime time, SpriteFont font,
        Color accent, bool dark)
    {
        float t = (float)time.TotalGameTime.TotalSeconds;
        // 游戏画布可能是 1260p 或更高；按高度缩放，别让加载指示缩成右下角的小点。
        float k = MathHelper.Clamp(bounds.Height / 480f, 1.0f, 2.2f);

        const int segments = 10;
        float radius = 22f * k;
        float gap = 6f * k;
        float labelScale = Math.Min(1.45f, 1.05f * k);
        var label = "加载中";
        try
        {
            // 部分语言/字体包不含 CJK 字形；没有“加”就退回英文，避免显示豆腐块。
            if (font.Characters == null || !font.Characters.Contains('加'))
                label = "LOADING";
        }
        catch { label = "LOADING"; }
        var labelSize = font.MeasureString(label) * labelScale;

        float groupRight = bounds.Right - 38f * k;
        float groupLeft = groupRight - (radius * 2f + gap * 2f + labelSize.X);
        float cx = groupLeft + radius;
        float cy = bounds.Bottom - 64f * k;

        // 很淡的一圈底，提示这是一个旋转加载指示，而不是文字旁边的小装饰。
        Circle(cx, cy, radius + 7f * k,
            new Color((int)accent.R, (int)accent.G, (int)accent.B, (byte)(dark ? 18 : 13)));

        float rotation = t * 2.15f;
        for (int i = 0; i < segments; i++)
        {
            float phase = (i + 1f) / segments;
            float angle = rotation + i * MathHelper.TwoPi / segments;
            float alpha = 0.12f + 0.88f * (float)Math.Pow(phase, 1.7f);
            var color = new Color((int)accent.R, (int)accent.G, (int)accent.B,
                (byte)(235f * alpha));
            float x = cx + (float)Math.Cos(angle) * radius;
            float y = cy + (float)Math.Sin(angle) * radius;
            Sb.Draw(_pixel, new Vector2(x, y), null, color, angle,
                new Vector2(0.5f, 0.5f), new Vector2(3.1f * k, 9.5f * k),
                SpriteEffects.None, 0f);
        }

        var labelColor = dark ? new Color(226, 236, 240) : new Color(66, 78, 84);
        Sb.DrawString(font, label,
            new Vector2(groupLeft + radius * 2f + gap * 2f, cy - labelSize.Y / 2f),
            labelColor, 0f, Vector2.Zero, labelScale, SpriteEffects.None, 0f);
    }

    // ------------------------------------------------------------------ 工具

    static void Rect(float x, float y, float w, float h, Color color)
    {
        if (w <= 0f || h <= 0f)
            return;
        Sb.Draw(_pixel, new Rectangle((int)Math.Round(x), (int)Math.Round(y),
            Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h))), color);
    }

    static void Circle(float cx, float cy, float radius, Color color)
    {
        var origin = new Vector2(_softCircle.Width / 2f, _softCircle.Height / 2f);
        float scale = radius * 2f / _softCircle.Width;
        Sb.Draw(_softCircle, new Vector2(cx, cy), null, color, 0f,
            origin, scale, SpriteEffects.None, 0f);
    }

    static void EnsureTextures(GraphicsDevice device)
    {
        if (_pixel == null || _pixel.IsDisposed)
        {
            _pixel = new Texture2D(device, 1, 1, false, SurfaceFormat.Color);
            _pixel.SetData(new[] { Color.White });
        }

        if (_softCircle == null || _softCircle.IsDisposed)
        {
            const int size = 128;
            var data = new Color[size * size];
            float r = size / 2f - 1f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - (size - 1) / 2f;
                    float dy = y - (size - 1) / 2f;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy) / r;
                    // 预乘 alpha 的软圆，边缘有一点柔化。
                    float a = MathHelper.Clamp(1.15f - d, 0f, 1f);
                    a = a * a * (3f - 2f * a);
                    byte b = (byte)(a * 255f);
                    data[y * size + x] = new Color(b, b, b, b);
                }
            }
            _softCircle = new Texture2D(device, size, size, false, SurfaceFormat.Color);
            _softCircle.SetData(data);
        }
    }

    static void LoadColors()
    {
        if (_colorsLoaded)
            return;

        try
        {
            Context ctx = SMAPIActivity.Instance;
            _bgArgb = ThemeManager.BootBackground(ctx).ToArgb();
            _accentArgb = ThemeManager.BootAccent(ctx).ToArgb();
        }
        catch
        {
            _bgArgb = unchecked((int)0xFFFFFFFF);
            _accentArgb = unchecked((int)0xFF55B98C);
        }
        _colorsLoaded = true;
    }

    static Color FromArgb(int argb)
        => new Color((byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF),
            (byte)(argb & 0xFF), (byte)((argb >> 24) & 0xFF));

    static float Luma(Color c)
        => (0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B) / 255f;
}
