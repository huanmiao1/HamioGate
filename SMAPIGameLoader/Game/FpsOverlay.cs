using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using SMAPIGameLoader.UI;
using System;

namespace SMAPIGameLoader.Game;

internal enum FpsCorner
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3
}

/// <summary>
/// 游戏内帧率浮层的持久化设置。默认开启、左上角、12sp、100% 不透明、白色。
/// </summary>
internal static class FpsSettings
{
    const string PrefsName = "hamiogate_fps_overlay";
    const string KeyEnabled = "enabled";
    const string KeyCorner = "corner";
    const string KeySize = "size";
    const string KeyOpacity = "opacity";
    const string KeyColor = "color";
    const string KeyFrameLimit = "frame_limit";

    public static bool Enabled { get; set; } = true;
    public static FpsCorner Corner { get; set; } = FpsCorner.TopLeft;
    public static float Size { get; set; } = 12f;
    public static float Opacity { get; set; } = 1f;
    public static int ColorArgb { get; set; } = unchecked((int)0xFFFFFFFF);
    /// <summary>锁帧目标。0 表示不锁，1-60 表示把游戏循环固定到该帧率。</summary>
    public static int FrameLimit { get; set; } = 0;

    /// <summary>游戏内浮层状态变更回调（由 GameEdgeDrawer 订阅）。</summary>
    public static Action OverlayRefreshRequested;

    public static void Load(Context context)
    {
        if (context == null) return;
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            Enabled = prefs?.GetBoolean(KeyEnabled, true) ?? true;
            var corner = prefs?.GetInt(KeyCorner, 0) ?? 0;
            Corner = corner >= 0 && corner <= 3 ? (FpsCorner)corner : FpsCorner.TopLeft;
            Size = Math.Clamp(prefs?.GetFloat(KeySize, 12f) ?? 12f, 10f, 28f);
            Opacity = Math.Clamp(prefs?.GetFloat(KeyOpacity, 1f) ?? 1f, 0.2f, 1f);
            ColorArgb = prefs?.GetInt(KeyColor, unchecked((int)0xFFFFFFFF))
                        ?? unchecked((int)0xFFFFFFFF);
            FrameLimit = Math.Clamp(prefs?.GetInt(KeyFrameLimit, 0) ?? 0, 0, 60);
        }
        catch
        {
            // 读取失败就使用默认值，不能让游戏因为帧率设置起不来。
        }
    }

    public static void Save(Context context)
    {
        if (context == null) return;
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            prefs?.Edit()
                .PutBoolean(KeyEnabled, Enabled)
                .PutInt(KeyCorner, (int)Corner)
                .PutFloat(KeySize, Size)
                .PutFloat(KeyOpacity, Opacity)
                .PutInt(KeyColor, ColorArgb)
                .PutInt(KeyFrameLimit, FrameLimit)
                .Apply();
        }
        catch
        {
        }
    }

    public static string CornerText => Corner switch
    {
        FpsCorner.TopRight => LanguageManager.T("右上"),
        FpsCorner.BottomLeft => LanguageManager.T("左下"),
        FpsCorner.BottomRight => LanguageManager.T("右下"),
        _ => LanguageManager.T("左上")
    };
}

/// <summary>
/// 轻量自绘帧率浮层：不再用 TextView，避免每秒两次文本变更触发 measure/layout，
/// 游戏里只重绘这一小块区域，尺寸固定不抖动。
/// </summary>
internal sealed class FpsMeterView : View
{
    bool _running;
    string _label = "-- FPS";
    readonly Handler _handler;
    Java.Lang.Runnable _tick;

    readonly Paint _textPaint;
    readonly int _padH;
    readonly int _padV;
    float _sampleWidth;

    public FpsMeterView(Context context) : base(context)
    {
        Clickable = false;
        Focusable = false;
        ImportantForAccessibility = ImportantForAccessibility.No;
        _textPaint = new Paint(PaintFlags.AntiAlias);
        _textPaint.SetTypeface(Typeface.Create(Typeface.Monospace, TypefaceStyle.Bold));
        _textPaint.TextAlign = Paint.Align.Left;
        _padH = Dp(6);
        _padV = Dp(2);
        _handler = new Handler(Looper.MainLooper);
        _tick = new Java.Lang.Runnable(TickOnce);
        ApplySettings();
    }

    public void ApplySettings()
    {
        _textPaint.TextSize = FpsSettings.Size * Resources.DisplayMetrics.ScaledDensity;
        var argb = FpsSettings.ColorArgb;
        var alpha = (int)Math.Round(255 * FpsSettings.Opacity);
        _textPaint.Color = Color.Argb(alpha, (argb >> 16) & 0xff,
            (argb >> 8) & 0xff, argb & 0xff);
        // 阴影跟着透明度一起变淡，低不透明度时不会留下一圈黑边。
        _textPaint.SetShadowLayer(Dp(3), 0, Dp(1),
            Color.Argb((int)Math.Round(185 * FpsSettings.Opacity), 0, 0, 0));
        // 固定按最宽的 "888 FPS" 预留，帧数变化时不会触发重新布局。
        _sampleWidth = _textPaint.MeasureText("888 FPS");

        var lp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        var margin = Dp(12);
        lp.SetMargins(margin, margin, margin, margin);
        lp.Gravity = FpsSettings.Corner switch
        {
            FpsCorner.TopRight => GravityFlags.Top | GravityFlags.Right,
            FpsCorner.BottomLeft => GravityFlags.Bottom | GravityFlags.Left,
            FpsCorner.BottomRight => GravityFlags.Bottom | GravityFlags.Right,
            _ => GravityFlags.Top | GravityFlags.Left
        };
        LayoutParameters = lp;
        RequestLayout();
        Invalidate();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var fm = _textPaint.GetFontMetrics();
        var width = (int)Math.Ceiling(_sampleWidth) + _padH * 2;
        var height = (int)Math.Ceiling(fm.Descent - fm.Ascent) + _padV * 2;
        SetMeasuredDimension(ResolveSize(width, widthMeasureSpec),
            ResolveSize(height, heightMeasureSpec));
    }

    protected override void OnDraw(Android.Graphics.Canvas canvas)
    {
        base.OnDraw(canvas);
        var fm = _textPaint.GetFontMetrics();
        canvas.DrawText(_label, _padH, _padV - fm.Ascent, _textPaint);
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        FrameStats.ResetBaseline();
        _label = "-- FPS";
        Invalidate();
        _handler?.PostDelayed(_tick, 1000);
    }

    public void Stop()
    {
        _running = false;
        try { if (_tick != null) _handler?.RemoveCallbacks(_tick); } catch { }
    }

    void TickOnce()
    {
        if (!_running) return;
        var fps = FrameStats.SampleFps();
        if (fps.HasValue)
        {
            var next = fps.Value + " FPS";
            if (next != _label)
            {
                _label = next;
                Invalidate();
            }
        }
        _handler?.PostDelayed(_tick, 1000);
    }

    protected override void OnDetachedFromWindow()
    {
        Stop();
        base.OnDetachedFromWindow();
    }

    int Dp(float value) => (int)Math.Round(value * Resources.DisplayMetrics.Density);
}

/// <summary>
/// 帧率锁：直接改 MonoGame 游戏循环的固定步长。
/// 0 = 不锁（恢复自由步进），1-60 = 把 Update/Draw 固定到该帧率。
/// </summary>
internal static class FrameLimiter
{
    static object capturedGame;
    static bool? originalFixed;
    static TimeSpan? originalTarget;

    public static void Apply()
    {
        try
        {
            var game = StardewValley.Game1.game1;
            if (game == null)
                return;
            Apply(game, FpsSettings.FrameLimit);
        }
        catch
        {
            // 游戏还没起来的时候忽略，等下一次回调再试。
        }
    }

    // 编译期引用的 Game1 是桩程序集，不能直接当 XNA Game 用；运行时走反射最稳。
    public static void Apply(object game, int fps)
    {
        if (game == null)
            return;

        try
        {
            var type = game.GetType();
            var fixedProp = type.GetProperty("IsFixedTimeStep");
            var elapsedProp = type.GetProperty("TargetElapsedTime");
            if (fixedProp == null || elapsedProp == null)
                return;

            if (!ReferenceEquals(capturedGame, game))
            {
                capturedGame = game;
                try
                {
                    originalFixed = (bool)fixedProp.GetValue(game);
                    originalTarget = (TimeSpan)elapsedProp.GetValue(game);
                }
                catch
                {
                    originalFixed = true;
                    originalTarget = TimeSpan.FromSeconds(1.0 / 60.0);
                }
            }

            if (fps <= 0)
            {
                // 0 = 恢复游戏原始时间步长（不要设 IsFixedTimeStep=false，
                // 否则高刷手机上 Update 会不按垂直同步狂跑）。
                fixedProp.SetValue(game, originalFixed ?? true);
                elapsedProp.SetValue(game,
                    originalTarget ?? TimeSpan.FromSeconds(1.0 / 60.0));
                return;
            }

            fixedProp.SetValue(game, true);
            elapsedProp.SetValue(game,
                TimeSpan.FromTicks(TimeSpan.TicksPerSecond / fps));
        }
        catch
        {
            // 反射失败就不锁，不能让设置把游戏弄崩。
        }
    }

    /// <summary>游戏刚起时 game1 可能还没赋值，分几次补应用。</summary>
    public static void ApplyWhenReady()
    {
        Apply();
        var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper);
        var runnable = new Java.Lang.Runnable(Apply);
        handler.PostDelayed(runnable, 700);
        handler.PostDelayed(runnable, 2200);
    }
}

internal static class FrameLimitDialog
{
    public static void Show(Activity activity, Action changed)
    {
        if (activity == null || activity.IsFinishing)
            return;

        FpsSettings.Load(activity);
        var dialog = new HamioDialog(activity);
        dialog.SetTitle("锁帧");

        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);

        var hint = UiKit.Text(activity, "快捷档位一键生效；也可输入 0-60 后点「应用」。0 = 恢复默认。",
            10f, UiKit.TextMuted);
        hint.SetLineSpacing(0f, 1.2f);
        root.AddView(hint);

        var presetRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var presetLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 38));
        presetLp.TopMargin = UiKit.Dp(activity, 10);
        (int Value, string Label)[] presets =
        {
            (0, "默认 60"), (30, "锁 30"), (45, "锁 45"), (60, "锁 60")
        };
        for (var i = 0; i < presets.Length; i++)
        {
            var (value, label) = presets[i];
            var chip = UiKit.Text(activity, label, 11.5f,
                FpsSettings.FrameLimit == value ? UiKit.AccentDeep : UiKit.TextMain, true);
            chip.Gravity = GravityFlags.Center;
            chip.Clickable = true;
            chip.Focusable = true;
            chip.Background = UiKit.RoundRect(activity,
                FpsSettings.FrameLimit == value ? UiKit.AccentSoft : UiKit.SurfaceSoft,
                11f, UiKit.Stroke, 1f);
            UiKit.Pressable(chip, 0.96f);
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
            if (i > 0) lp.LeftMargin = UiKit.Dp(activity, 7);
            presetRow.AddView(chip, lp);
            chip.Click += (_, _) =>
            {
                FpsSettings.FrameLimit = value;
                FpsSettings.Save(activity);
                FrameLimiter.Apply();
                changed?.Invoke();
                dialog.Dismiss();
            };
        }
        root.AddView(presetRow, presetLp);

        var input = new EditText(activity)
        {
            InputType = Android.Text.InputTypes.ClassNumber,
            Text = FpsSettings.FrameLimit.ToString(),
            TextSize = 15f
        };
        input.SetSingleLine(true);
        input.Gravity = GravityFlags.CenterVertical;
        input.SetTextColor(UiKit.TextMain);
        input.SetHintTextColor(UiKit.TextMuted);
        input.Hint = "0-60";
        input.SetPadding(UiKit.Dp(activity, 14), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 14), UiKit.Dp(activity, 10));
        input.Background = UiKit.RoundRect(activity, Color.White, 12f, UiKit.Stroke, 1f);
        var inputLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 46));
        inputLp.TopMargin = UiKit.Dp(activity, 12);
        root.AddView(input, inputLp);

        dialog.SetCustomView(root);
        dialog.AddButton("应用自定义", UiKit.AccentDeep, true, (_, _) =>
        {
            var text = (input.Text ?? string.Empty).Trim();
            int.TryParse(text, out var value);
            FpsSettings.FrameLimit = Math.Clamp(value, 0, 60);
            FpsSettings.Save(activity);
            FrameLimiter.Apply();
            changed?.Invoke();
        });
        dialog.AddButton("取消", UiKit.TextGray, false, (_, _) => { });
        dialog.PrepareButtons();
        dialog.Show();
    }
}

internal static class FpsSettingsDialog
{
    static readonly int[] Swatches =
    {
        unchecked((int)0xFFFFFFFF), // 白
        unchecked((int)0xFF111111), // 近黑
        unchecked((int)0xFF55C7FF), // 天蓝
        unchecked((int)0xFF54D18C), // 绿
        unchecked((int)0xFFFFD166), // 黄
        unchecked((int)0xFFFF9F43), // 橙
        unchecked((int)0xFFFF6B8B), // 粉
        unchecked((int)0xFFB58CFF)  // 紫
    };

    public static void Show(Activity activity, Action changed)
    {
        if (activity == null || activity.IsFinishing) return;
        FpsSettings.Load(activity);

        var dialog = new HamioDialog(activity);
        dialog.SetTitle(LanguageManager.T("帧率显示设置"));

        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);

        var enableRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        enableRow.SetGravity(GravityFlags.CenterVertical);
        enableRow.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 8),
            UiKit.Dp(activity, 8), UiKit.Dp(activity, 8));
        enableRow.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 13f, UiKit.Stroke, 1f);
        var enableTexts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        enableRow.AddView(enableTexts, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        enableTexts.AddView(UiKit.Text(activity, LanguageManager.T("显示帧率"),
            12f, UiKit.TextMain, true));
        var enableHint = UiKit.Text(activity, LanguageManager.T("游戏内实时显示当前帧率"),
            9f, UiKit.TextMuted);
        enableHint.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        enableTexts.AddView(enableHint);
        // 游戏 Activity 用的是 android:Theme.Material，不是 AppCompat 主题。
        // 这里必须用原生 Switch；SwitchCompat 在非 AppCompat 主题里取样式属性会直接崩。
        var enableSwitch = new Android.Widget.Switch(activity)
        {
            Checked = FpsSettings.Enabled,
            ShowText = false
        };
        enableSwitch.SetPadding(0, 0, 0, 0);
        StyleNativeSwitch(enableSwitch);
        enableRow.AddView(enableSwitch);
        root.AddView(enableRow, TopMargin(activity, 8));

        var cornerTitle = UiKit.Text(activity, LanguageManager.T("位置"), 10.5f,
            UiKit.TextMuted, true);
        cornerTitle.SetPadding(0, UiKit.Dp(activity, 14), 0, UiKit.Dp(activity, 5));
        root.AddView(cornerTitle);

        var cornerRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var cornerButtons = new TextView[4];
        Action refreshCorners = null;
        for (var i = 0; i < 4; i++)
        {
            var corner = (FpsCorner)i;
            var button = UiKit.Text(activity, CornerLabel(corner), 10.5f,
                UiKit.TextMain, true);
            button.Gravity = GravityFlags.Center;
            button.Clickable = true;
            button.Focusable = true;
            UiKit.Pressable(button, 0.96f);
            var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 38), 1f);
            if (i > 0) lp.LeftMargin = UiKit.Dp(activity, 6);
            cornerRow.AddView(button, lp);
            cornerButtons[i] = button;
            button.Click += (_, _) =>
            {
                FpsSettings.Corner = corner;
                FpsSettings.Save(activity);
                refreshCorners?.Invoke();
                changed?.Invoke();
            };
        }
        refreshCorners = () =>
        {
            for (var i = 0; i < cornerButtons.Length; i++)
            {
                var selected = (int)FpsSettings.Corner == i;
                cornerButtons[i].SetTextColor(selected ? UiKit.AccentDeep : UiKit.TextMuted);
                cornerButtons[i].Background = UiKit.RoundRect(activity,
                    selected ? UiKit.AccentSoft : UiKit.SurfaceSoft, 11f,
                    selected ? UiKit.AccentBorder : UiKit.Stroke, 1f);
            }
        };
        refreshCorners();
        root.AddView(cornerRow);

        var sizeTitle = UiKit.Text(activity, LanguageManager.T("大小"), 10.5f,
            UiKit.TextMuted, true);
        sizeTitle.SetPadding(0, UiKit.Dp(activity, 14), 0, UiKit.Dp(activity, 2));
        root.AddView(sizeTitle);
        var sizeValue = UiKit.Text(activity, "", 10f, UiKit.TextMain, true);
        sizeValue.Gravity = GravityFlags.Right;
        root.AddView(sizeValue);
        var sizeBar = new SeekBar(activity)
        {
            Max = 18,
            Progress = Math.Clamp((int)Math.Round(FpsSettings.Size) - 10, 0, 18)
        };
        StyleSeekBar(sizeBar);
        sizeBar.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            FpsSettings.Size = 10f + e.Progress;
            sizeValue.Text = $"{FpsSettings.Size:0} sp";
            FpsSettings.Save(activity);
            changed?.Invoke();
        };
        sizeValue.Text = $"{FpsSettings.Size:0} sp";
        root.AddView(sizeBar);

        var opacityTitle = UiKit.Text(activity, LanguageManager.T("不透明度"), 10.5f,
            UiKit.TextMuted, true);
        opacityTitle.SetPadding(0, UiKit.Dp(activity, 10), 0, UiKit.Dp(activity, 2));
        root.AddView(opacityTitle);
        var opacityValue = UiKit.Text(activity, "", 10f, UiKit.TextMain, true);
        opacityValue.Gravity = GravityFlags.Right;
        root.AddView(opacityValue);
        var opacityBar = new SeekBar(activity)
        {
            Max = 80,
            Progress = Math.Clamp((int)Math.Round(FpsSettings.Opacity * 100) - 20, 0, 80)
        };
        StyleSeekBar(opacityBar);
        opacityBar.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            FpsSettings.Opacity = (20 + e.Progress) / 100f;
            opacityValue.Text = $"{Math.Round(FpsSettings.Opacity * 100):0}%";
            FpsSettings.Save(activity);
            changed?.Invoke();
        };
        opacityValue.Text = $"{Math.Round(FpsSettings.Opacity * 100):0}%";
        root.AddView(opacityBar);

        var colorTitle = UiKit.Text(activity, LanguageManager.T("颜色"), 10.5f,
            UiKit.TextMuted, true);
        colorTitle.SetPadding(0, UiKit.Dp(activity, 10), 0, UiKit.Dp(activity, 6));
        root.AddView(colorTitle);
        var colorRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var swatchViews = new TextView[Swatches.Length];
        Action refreshSwatches = null;
        for (var i = 0; i < Swatches.Length; i++)
        {
            var color = Swatches[i];
            var swatch = new TextView(activity);
            swatch.Clickable = true;
            swatch.Focusable = true;
            UiKit.Pressable(swatch, 0.92f);
            var lp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 30), UiKit.Dp(activity, 30));
            if (i > 0) lp.LeftMargin = UiKit.Dp(activity, 7);
            colorRow.AddView(swatch, lp);
            swatchViews[i] = swatch;
            swatch.Click += (_, _) =>
            {
                FpsSettings.ColorArgb = color;
                FpsSettings.Save(activity);
                refreshSwatches?.Invoke();
                changed?.Invoke();
            };
        }
        refreshSwatches = () =>
        {
            for (var i = 0; i < swatchViews.Length; i++)
            {
                var selected = Swatches[i] == FpsSettings.ColorArgb;
                var bg = new GradientDrawable();
                bg.SetCornerRadius(UiKit.Dp(activity, 15));
                bg.SetColor(Swatches[i]);
                bg.SetStroke(UiKit.Dp(activity, selected ? 2.5f : 1f),
                    selected ? UiKit.AccentDeep : UiKit.Stroke);
                swatchViews[i].Background = bg;
            }
        };
        refreshSwatches();
        root.AddView(colorRow);

        enableSwitch.CheckedChange += (_, e) =>
        {
            FpsSettings.Enabled = e.IsChecked;
            FpsSettings.Save(activity);
            changed?.Invoke();
        };

        dialog.SetCustomView(root);
        dialog.AddButton(LanguageManager.T("完成"), UiKit.AccentDeep, true, (_, _) => { });
        dialog.Show();
    }

    static void StyleNativeSwitch(Android.Widget.Switch sw)
    {
        if (sw == null) return;
        var states = new int[][]
        {
            new int[] { Android.Resource.Attribute.StateChecked },
            new int[0]
        };
        var thumb = new Android.Content.Res.ColorStateList(states,
            new[] { Color.White.ToArgb(), Color.White.ToArgb() });
        var track = new Android.Content.Res.ColorStateList(states,
            new[] { Color.Rgb(52, 199, 89).ToArgb(), Color.Rgb(233, 233, 234).ToArgb() });
        sw.ThumbTintList = thumb;
        sw.TrackTintList = track;
    }

    static void StyleSeekBar(SeekBar bar)
    {
        if (bar == null) return;
        var accent = Android.Content.Res.ColorStateList.ValueOf(UiKit.AccentDeep);
        var track = Android.Content.Res.ColorStateList.ValueOf(UiKit.Stroke);
        bar.ProgressTintList = accent;
        bar.ThumbTintList = accent;
        bar.ProgressBackgroundTintList = track;
    }

    static string CornerLabel(FpsCorner corner) => corner switch
    {
        FpsCorner.TopRight => LanguageManager.T("右上"),
        FpsCorner.BottomLeft => LanguageManager.T("左下"),
        FpsCorner.BottomRight => LanguageManager.T("右下"),
        _ => LanguageManager.T("左上")
    };

    static LinearLayout.LayoutParams TopMargin(Activity activity, int topDp)
        => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiKit.Dp(activity, topDp)
        };
}
