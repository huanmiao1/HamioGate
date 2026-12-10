using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 游戏内“虚拟按键布局”弹窗：贴着屏幕底部，点键盘/鼠标或手柄示意图里的键，
/// 会立即把该键加到游戏画面上。真正的拖动位置在另一个干净的覆盖层里。
/// </summary>
internal sealed class VirtualKeyPickerDialog : Dialog
{
    readonly Activity _activity;
    readonly bool _controllerMode;
    readonly Dictionary<string, TextView> _keyViews = new();
    TextView _count;
    LinearLayout _keyboardArea;

    public VirtualKeyPickerDialog(Activity activity) : base(activity)
    {
        _activity = activity;
        _controllerMode = VirtualControlsStore.Mode == VirtualControlMode.Controller;
        Build();
    }

    void Build()
    {
        var root = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(12), Dp(16), Dp(14));
        root.Background = UiKit.RoundRect(_activity, UiKit.Surface, 22f, UiKit.Stroke, 1f);
        root.Elevation = Dp(20);

        var bar = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.Text(_activity,
            _controllerMode ? "手柄按键布局" : "虚拟按键布局",
            17f, NexusStyle.TextMain, true);
        bar.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        _count = NexusStyle.Text(_activity, "", 11f, NexusStyle.TextMuted, true);
        bar.AddView(_count);
        var done = NexusStyle.TextButton(_activity, "完成");
        done.Click += (_, _) => Dismiss();
        bar.AddView(done);
        root.AddView(bar);

        var hint = NexusStyle.Text(_activity,
            _controllerMode
                ? "点下面的手柄键立即加到画面；文字固定，位置、大小和透明度都能调。"
                : "点下面的键立即加到游戏画面；想调位置就点“进入拖动布局”。",
            10.5f, NexusStyle.TextMuted);
        hint.SetPadding(0, Dp(3), 0, Dp(7));
        root.AddView(hint);

        var vscroll = new ScrollView(_activity)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = false
        };
        var hscroll = new HorizontalScrollView(_activity)
        {
            HorizontalScrollBarEnabled = false
        };
        _keyboardArea = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        if (_controllerMode)
        {
            var groups = new[] { "肩键 / 扳机", "", "摇杆", "十字键", "ABXY", "功能键" };
            for (var i = 0; i < VirtualControllerCatalog.Rows.Count; i++)
            {
                var group = i < groups.Length ? groups[i] : "";
                if (!string.IsNullOrEmpty(group))
                {
                    var label = NexusStyle.Text(_activity, group, 10.5f, NexusStyle.TextMuted, true);
                    label.SetPadding(0, Dp(i == 0 ? 2 : 8), 0, Dp(3));
                    _keyboardArea.AddView(label);
                }
                var rowView = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
                foreach (var spec in VirtualControllerCatalog.Rows[i])
                    AddControllerKeyView(rowView, spec);
                _keyboardArea.AddView(rowView);
            }
        }
        else
        {
            foreach (var row in VirtualKeyCatalog.Rows)
            {
                var rowView = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
                foreach (var spec in row)
                    AddKeyView(rowView, spec, false);
                _keyboardArea.AddView(rowView);
            }

            var mouseLabel = NexusStyle.Text(_activity, "鼠标", 10.5f, NexusStyle.TextMuted, true);
            mouseLabel.SetPadding(0, Dp(8), 0, Dp(3));
            _keyboardArea.AddView(mouseLabel);
            var mouseRow = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
            foreach (var spec in VirtualKeyCatalog.Mouse)
                AddKeyView(mouseRow, spec, true);
            _keyboardArea.AddView(mouseRow);
        }

        hscroll.AddView(_keyboardArea);
        vscroll.AddView(hscroll);
        var keyLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f);
        root.AddView(vscroll, keyLp);

        var drag = NexusStyle.Text(_activity, "进入拖动布局", 13f, Color.White, true);
        drag.Gravity = GravityFlags.Center;
        drag.SetPadding(Dp(16), 0, Dp(16), 0);
        drag.Clickable = true;
        drag.Focusable = true;
        drag.Background = UiKit.RoundRect(_activity, UiKit.Accent, 14f, UiKit.AccentDeep, 1f);
        drag.Elevation = Dp(3);
        drag.Click += (_, _) =>
        {
            Dismiss();
            VirtualControls.BeginDragEdit(_activity);
        };
        var dragLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(44));
        dragLp.TopMargin = Dp(8);
        root.AddView(drag, dragLp);

        SetContentView(root);
        RefreshHighlights();
    }

    protected override void OnStart()
    {
        base.OnStart();
        var metrics = _activity.Resources.DisplayMetrics;
        var sw = metrics.WidthPixels;
        var sh = metrics.HeightPixels;
        if (sh > sw) (sw, sh) = (sh, sw);
        var width = Math.Min(sw - Dp(24), Dp(860));
        var height = Math.Min((int)(sh * 0.62f), Dp(540));
        Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        Window.AddFlags(WindowManagerFlags.DimBehind);
        Window.SetDimAmount(0.38f);
        Window.SetGravity(GravityFlags.Bottom);
        Window.SetLayout(Math.Max(width, Dp(280)), Math.Max(height, Dp(220)));
    }

    void AddKeyView(LinearLayout row, VirtualKeySpec spec, bool mouse)
    {
        var key = new TextView(_activity)
        {
            Text = spec.Label,
            Gravity = GravityFlags.Center,
            TextSize = mouse ? 8.5f : (spec.Label.Length > 5 ? 6.2f : 7.2f),
            Clickable = true,
            Focusable = false
        };
        key.SetIncludeFontPadding(false);
        key.SetTextColor(Color.Rgb(50, 60, 64));
        key.Background = UiKit.RoundRect(_activity, Color.White, 5f,
            Color.Rgb(221, 228, 230), 1f);
        var lp = new LinearLayout.LayoutParams(Dp(mouse ? 56 : 30), Dp(26));
        lp.SetMargins(Dp(1), Dp(1), Dp(1), Dp(2));
        row.AddView(key, lp);
        _keyViews[spec.Id] = key;
        key.Click += (_, _) =>
        {
            var def = VirtualControls.AddKey(spec);
            if (def == null) return;
            RefreshHighlights();
            Toast.MakeText(_activity, $"已添加：{def.DisplayLabel}", ToastLength.Short)?.Show();
        };
    }

    void AddControllerKeyView(LinearLayout row, VirtualControllerSpec spec)
    {
        var key = new TextView(_activity)
        {
            Text = spec.Label,
            Gravity = GravityFlags.Center,
            TextSize = spec.Label.Length > 3 ? 6.8f : 7.8f,
            Clickable = true,
            Focusable = false
        };
        key.SetIncludeFontPadding(false);
        key.SetTextColor(Color.Rgb(50, 60, 64));
        key.Background = UiKit.RoundRect(_activity, Color.White, 5f,
            Color.Rgb(221, 228, 230), 1f);
        var lp = new LinearLayout.LayoutParams(Dp(spec.Label.Length > 2 ? 64 : 46), Dp(28));
        lp.SetMargins(Dp(2), Dp(2), Dp(2), Dp(3));
        row.AddView(key, lp);
        _keyViews[spec.Id] = key;
        key.Click += (_, _) =>
        {
            var def = VirtualControls.AddControllerKey(spec);
            if (def == null) return;
            RefreshHighlights();
            Toast.MakeText(_activity, $"已添加：{def.DisplayLabel}", ToastLength.Short)?.Show();
        };
    }

    void RefreshHighlights()
    {
        var cfg = VirtualControlsStore.Current;
        var keys = _controllerMode ? cfg.ControllerKeys : cfg.Keys;
        _count.Text = $"已添加 {keys.Count} 个";
        foreach (var pair in _keyViews)
        {
            var added = keys.Exists(k => k.Id == pair.Key);
            pair.Value.Background = UiKit.RoundRect(_activity,
                added ? UiKit.AccentSoft : Color.White, 5f,
                added ? UiKit.Accent : Color.Rgb(221, 228, 230), 1f);
            pair.Value.SetTextColor(added ? UiKit.AccentDeep : Color.Rgb(50, 60, 64));
        }
    }

    int Dp(int value) => (int)Math.Round(value * _activity.Resources.DisplayMetrics.Density);
}
