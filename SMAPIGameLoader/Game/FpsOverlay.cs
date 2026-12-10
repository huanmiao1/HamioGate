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

    public static bool Enabled { get; set; } = true;
    public static FpsCorner Corner { get; set; } = FpsCorner.TopLeft;
    public static float Size { get; set; } = 12f;
    public static float Opacity { get; set; } = 1f;
    public static int ColorArgb { get; set; } = unchecked((int)0xFFFFFFFF);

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

internal sealed class FpsMeterView : TextView, Choreographer.IFrameCallback
{
    bool _running;
    long _windowStartNanos;
    int _frames;
    int _lastFps;

    public FpsMeterView(Context context) : base(context)
    {
        SetIncludeFontPadding(false);
        Gravity = GravityFlags.Center;
        Clickable = false;
        Focusable = false;
        ImportantForAccessibility = ImportantForAccessibility.No;
        Typeface = Typeface.Create(Typeface.Monospace, TypefaceStyle.Bold);
        SetShadowLayer(Dp(3), 0, Dp(1), Color.Argb(190, 0, 0, 0));
        ApplySettings();
    }

    public void ApplySettings()
    {
        TextSize = FpsSettings.Size;
        var argb = FpsSettings.ColorArgb;
        var alpha = (int)Math.Round(255 * FpsSettings.Opacity);
        SetTextColor(Color.Argb(alpha, (argb >> 16) & 0xff,
            (argb >> 8) & 0xff, argb & 0xff));
        // 阴影跟着透明度一起变淡，低不透明度时不会留下一圈黑边。
        SetShadowLayer(Dp(3), 0, Dp(1),
            Color.Argb((int)Math.Round(185 * FpsSettings.Opacity), 0, 0, 0));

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
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _windowStartNanos = 0;
        _frames = 0;
        _lastFps = 0;
        Text = "-- FPS";
        Choreographer.Instance.PostFrameCallback(this);
    }

    public void Stop()
    {
        _running = false;
    }

    public void DoFrame(long frameTimeNanos)
    {
        if (!_running) return;
        if (_windowStartNanos == 0)
            _windowStartNanos = frameTimeNanos;

        _frames++;
        var elapsed = (frameTimeNanos - _windowStartNanos) / 1_000_000_000d;
        if (elapsed >= 0.5d)
        {
            _lastFps = (int)Math.Round(_frames / elapsed);
            _frames = 0;
            _windowStartNanos = frameTimeNanos;
            Text = _lastFps + " FPS";
        }
        Choreographer.Instance.PostFrameCallback(this);
    }

    protected override void OnDetachedFromWindow()
    {
        Stop();
        base.OnDetachedFromWindow();
    }

    int Dp(float value) => (int)Math.Round(value * Resources.DisplayMetrics.Density);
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
