using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;

namespace SMAPIGameLoader.Game;

/// <summary>拖动布局里点按某个按键后弹出的设置：大小、透明度；键鼠模式还能改显示文字。</summary>
internal sealed class VirtualKeySettingsDialog : Dialog
{
    readonly Activity _activity;
    readonly VirtualKeyDef _def;
    readonly Action _onChanged;
    readonly bool _controller;
    EditText _label;
    SeekBar _size;
    SeekBar _alpha;
    TextView _sizeValue;
    TextView _alphaValue;

    public VirtualKeySettingsDialog(Activity activity, VirtualKeyDef def, Action onChanged,
        bool controller = false)
        : base(activity)
    {
        _activity = activity;
        _def = def;
        _onChanged = onChanged;
        _controller = controller;
        Build();
    }

    void Build()
    {
        var root = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(18), Dp(16), Dp(18), Dp(14));
        root.Background = UiKit.RoundRect(_activity, UiKit.Surface, 20f, UiKit.Stroke, 1f);
        root.Elevation = Dp(20);

        var title = NexusStyle.Text(_activity, _controller ? "手柄按键设置" : "按键设置",
            16f, NexusStyle.TextMain, true);
        root.AddView(title);
        var actual = _controller ? "Xbox 手柄 · " + _def.Label : _def.Label;
        var keyName = NexusStyle.Text(_activity,
            $"按键：{_def.Label}   实际输入：{actual}", 10.5f, NexusStyle.TextMuted);
        keyName.SetPadding(0, Dp(3), 0, Dp(8));
        root.AddView(keyName);

        if (_controller)
        {
            var fixedLabel = NexusStyle.Text(_activity,
                "手柄按键的文字固定，不能改；位置、大小和透明度都可以调。",
                10.5f, UiKit.AccentDeep, true);
            fixedLabel.SetPadding(0, 0, 0, Dp(6));
            root.AddView(fixedLabel);
        }
        else
        {
            var labelHint = NexusStyle.Text(_activity, "显示文字（可改成中文备注）", 10.5f,
                NexusStyle.TextMuted, true);
            root.AddView(labelHint);
            _label = new EditText(_activity)
            {
                Text = _def.CustomLabel ?? "",
                Hint = "例如：聊天"
            };
            _label.SetSingleLine(true);
            _label.SetTextSize(Android.Util.ComplexUnitType.Sp, 13f);
            _label.SetTextColor(NexusStyle.TextMain);
            _label.SetHintTextColor(NexusStyle.TextMuted);
            _label.SetPadding(Dp(12), Dp(8), Dp(12), Dp(8));
            _label.Background = UiKit.RoundRect(_activity, Color.White, 10f,
                Color.Rgb(221, 228, 230), 1f);
            var labelLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            labelLp.TopMargin = Dp(4);
            root.AddView(_label, labelLp);
        }

        _size = AddSlider(root, "大小", out _sizeValue);
        _size.Max = _controller ? 1700 : 900; // 手柄摇杆默认 145dp，允许到 200dp
        _alpha = AddSlider(root, "透明度", out _alphaValue);
        _size.Progress = Math.Clamp((int)Math.Round((_def.SizeDp - 30f) * 10f), 0, _size.Max);
        _alpha.Progress = Math.Clamp((int)Math.Round((_def.Alpha - 0.18f) / 0.82f * 1000f), 0, 1000);
        RefreshLabels();

        var buttons = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        buttons.SetGravity(GravityFlags.CenterVertical);
        var delete = NexusStyle.TextButton(_activity, "删除", Color.Rgb(184, 52, 58));
        delete.Click += (_, _) =>
        {
            var list = _controller
                ? VirtualControlsStore.Current.ControllerKeys
                : VirtualControlsStore.Current.Keys;
            list.Remove(_def);
            VirtualControlsStore.Save(VirtualControlsStore.Current);
            _onChanged?.Invoke();
            Dismiss();
        };
        buttons.AddView(delete, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var cancel = NexusStyle.TextButton(_activity, "取消");
        cancel.Click += (_, _) => Dismiss();
        buttons.AddView(cancel);
        var save = NexusStyle.TextButton(_activity, "保存");
        save.Click += (_, _) => Save();
        buttons.AddView(save);
        var btnLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        btnLp.TopMargin = Dp(8);
        root.AddView(buttons, btnLp);

        SetContentView(root);
    }

    SeekBar AddSlider(LinearLayout parent, string title, out TextView value)
    {
        var head = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(NexusStyle.Text(_activity, title, 10.5f, NexusStyle.TextMuted, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        value = NexusStyle.Text(_activity, "", 10.5f, NexusStyle.TextMain, true);
        head.AddView(value);
        parent.AddView(head);

        var bar = new SeekBar(_activity) { Max = 1000 };
        bar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        bar.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        parent.AddView(bar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(32)));
        bar.ProgressChanged += (_, e) => { if (e.FromUser) RefreshLabels(); };
        return bar;
    }

    void RefreshLabels()
    {
        _sizeValue.Text = (30f + _size.Progress / 10f).ToString("0") + "dp";
        _alphaValue.Text = Math.Round((0.18f + _alpha.Progress / 1000f * 0.82f) * 100) + "%";
    }

    void Save()
    {
        if (!_controller)
        {
            var custom = _label.Text?.Trim() ?? "";
            if (custom.Length > 8) custom = custom.Substring(0, 8);
            _def.CustomLabel = custom;
        }
        _def.SizeDp = 30f + _size.Progress / 10f;
        _def.Alpha = 0.18f + _alpha.Progress / 1000f * 0.82f;
        VirtualControlsStore.Save(VirtualControlsStore.Current);
        _onChanged?.Invoke();
        Dismiss();
    }

    protected override void OnStart()
    {
        base.OnStart();
        var metrics = _activity.Resources.DisplayMetrics;
        var width = Math.Min((int)(metrics.WidthPixels * .62f), Dp(460));
        Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        Window.SetGravity(GravityFlags.Center);
        Window.SetLayout(Math.Max(width, Dp(280)), ViewGroup.LayoutParams.WrapContent);
    }

    int Dp(float value) => (int)Math.Round(value * _activity.Resources.DisplayMetrics.Density);
}
