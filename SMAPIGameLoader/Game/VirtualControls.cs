using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Newtonsoft.Json;
using SMAPIGameLoader.UI;
using System;
using XnaButtons = Microsoft.Xna.Framework.Input.Buttons;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using System.Collections.Generic;
using System.Linq;

namespace SMAPIGameLoader.Game;

internal enum VirtualControlMode
{
    KeyboardMouse,
    Controller
}

internal sealed class VirtualKeyDef
{
    public string Id = "";
    public string Label = "";
    /// <summary>玩家自定义的显示文字；不改 KeyCode，例如 T 显示成“聊天”。</summary>
    public string CustomLabel = "";
    public int KeyCode;
    public float X = 0.5f;
    public float Y = 0.7f;
    public float SizeDp = 56f;
    public float Alpha = 0.78f;

    public string DisplayLabel => string.IsNullOrWhiteSpace(CustomLabel) ? Label : CustomLabel;
}

internal sealed class VirtualControlsConfig
{
    public string Mode = "keyboard";
    public bool Visible = true;
    public List<VirtualKeyDef> Keys = new();
    /// <summary>手柄按键独立存一份，切到键鼠模式时不会混进键盘列表。</summary>
    public List<VirtualKeyDef> ControllerKeys = new();
    /// <summary>旧配置首次升级时铺一套默认 Xbox 布局；用户删空后不再自动补回。</summary>
    public bool ControllerLayoutSeeded;
}

internal static class VirtualControlsStore
{
    const string PrefFile = "hamiogate.virtual.v1";
    const string PrefConfig = "config";
    static VirtualControlsConfig _current;

    public static VirtualControlsConfig Current
    {
        get
        {
            if (_current == null)
                _current = Load();
            return _current;
        }
    }

    public static VirtualControlMode Mode =>
        Current.Mode == "controller" ? VirtualControlMode.Controller : VirtualControlMode.KeyboardMouse;

    public static bool Visible => Current.Visible;

    public static VirtualControlMode ToggleMode()
    {
        Current.Mode = Mode == VirtualControlMode.Controller ? "keyboard" : "controller";
        Save(Current);
        return Mode;
    }

    public static bool ToggleVisible()
    {
        Current.Visible = !Current.Visible;
        Save(Current);
        return Current.Visible;
    }

    public static VirtualControlsConfig Load()
    {
        try
        {
            var prefs = Application.Context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            var raw = prefs.GetString(PrefConfig, null);
            if (string.IsNullOrWhiteSpace(raw))
                return EnsureControllerDefaults(new VirtualControlsConfig());
            var cfg = JsonConvert.DeserializeObject<VirtualControlsConfig>(raw);
            return EnsureControllerDefaults(Sanitize(cfg));
        }
        catch
        {
            return EnsureControllerDefaults(new VirtualControlsConfig());
        }
    }

    public static void Save(VirtualControlsConfig cfg)
    {
        cfg = EnsureControllerDefaults(Sanitize(cfg));
        _current = cfg;
        try
        {
            var prefs = Application.Context.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            prefs.Edit().PutString(PrefConfig, JsonConvert.SerializeObject(cfg)).Apply();
        }
        catch
        {
            // 存储失败不影响当前这次游戏内的虚拟按键。
        }
    }

    static VirtualControlsConfig Sanitize(VirtualControlsConfig cfg)
    {
        cfg ??= new VirtualControlsConfig();
        if (cfg.Mode != "controller") cfg.Mode = "keyboard";
        cfg.Keys ??= new List<VirtualKeyDef>();
        cfg.Keys = cfg.Keys.Where(k => k != null && !string.IsNullOrWhiteSpace(k.Id)).ToList();
        foreach (var key in cfg.Keys)
        {
            var spec = VirtualKeyCatalog.Find(key.Id);
            if (spec != null)
            {
                key.Label = spec.Label;
                key.KeyCode = (int)spec.Code;
            }
            key.CustomLabel ??= "";
            key.X = Math.Clamp(key.X, 0.02f, 0.98f);
            key.Y = Math.Clamp(key.Y, 0.02f, 0.98f);
            key.SizeDp = Math.Clamp(key.SizeDp, 30f, 200f);
            key.Alpha = Math.Clamp(key.Alpha, 0.18f, 1f);
        }

        cfg.ControllerKeys ??= new List<VirtualKeyDef>();
        cfg.ControllerKeys = cfg.ControllerKeys
            .Where(k => k != null && !string.IsNullOrWhiteSpace(k.Id))
            .GroupBy(k => k.Id).Select(g => g.First()).ToList();
        foreach (var key in cfg.ControllerKeys)
        {
            var spec = VirtualControllerCatalog.Find(key.Id);
            if (spec != null)
            {
                key.Label = spec.Label;
                key.KeyCode = (int)spec.Fallback;
            }
            // 手柄按键不允许改文字，清掉历史备注，避免串到别的布局。
            key.CustomLabel = "";
            key.X = Math.Clamp(key.X, 0.02f, 0.98f);
            key.Y = Math.Clamp(key.Y, 0.02f, 0.98f);
            key.SizeDp = Math.Clamp(key.SizeDp, 30f, 200f);
            key.Alpha = Math.Clamp(key.Alpha, 0.18f, 1f);
        }
        return cfg;
    }

    static VirtualControlsConfig EnsureControllerDefaults(VirtualControlsConfig cfg)
    {
        if (cfg.ControllerLayoutSeeded)
            return cfg;
        cfg.ControllerLayoutSeeded = true;
        foreach (var spec in VirtualControllerCatalog.All)
        {
            if (cfg.ControllerKeys.Any(k => k.Id == spec.Id))
                continue;
            cfg.ControllerKeys.Add(spec.CreateDef());
        }
        return cfg;
    }
}

internal sealed class VirtualKeySpec
{
    public string Id;
    public string Label;
    public Keycode Code;

    public VirtualKeySpec(string id, string label, Keycode code)
    {
        Id = id;
        Label = label;
        Code = code;
    }
}

internal static class VirtualKeyCatalog
{
    public static readonly List<List<VirtualKeySpec>> Rows = new();
    public static readonly List<VirtualKeySpec> Mouse = new();
    public static readonly List<VirtualKeySpec> All = new();
    static readonly Dictionary<string, VirtualKeySpec> ById = new();

    static VirtualKeyCatalog()
    {
        // 主键区（尽量按 104 键的物理位置排列，横屏编辑器里一眼能找到）
        Row(K("esc", "Esc", Keycode.Escape),
            K("f1", "F1", Keycode.F1), K("f2", "F2", Keycode.F2), K("f3", "F3", Keycode.F3),
            K("f4", "F4", Keycode.F4), K("f5", "F5", Keycode.F5), K("f6", "F6", Keycode.F6),
            K("f7", "F7", Keycode.F7), K("f8", "F8", Keycode.F8), K("f9", "F9", Keycode.F9),
            K("f10", "F10", Keycode.F10), K("f11", "F11", Keycode.F11), K("f12", "F12", Keycode.F12),
            K("prtsc", "PrtSc", Keycode.Sysrq), K("scrlk", "ScrLk", Keycode.ScrollLock),
            K("pause", "Pause", Keycode.Break));

        Row(K("grave", "`", Keycode.Grave),
            K("1", "1", Keycode.Num1), K("2", "2", Keycode.Num2), K("3", "3", Keycode.Num3),
            K("4", "4", Keycode.Num4), K("5", "5", Keycode.Num5), K("6", "6", Keycode.Num6),
            K("7", "7", Keycode.Num7), K("8", "8", Keycode.Num8), K("9", "9", Keycode.Num9),
            K("0", "0", Keycode.Num0), K("minus", "-", Keycode.Minus), K("equals", "=", Keycode.Equals),
            K("backspace", "Backspace", Keycode.Del), K("insert", "Ins", Keycode.Insert),
            K("home", "Home", Keycode.Home), K("pageup", "PgUp", Keycode.PageUp));

        Row(K("tab", "Tab", Keycode.Tab),
            K("q", "Q", Keycode.Q), K("w", "W", Keycode.W), K("e", "E", Keycode.E),
            K("r", "R", Keycode.R), K("t", "T", Keycode.T), K("y", "Y", Keycode.Y),
            K("u", "U", Keycode.U), K("i", "I", Keycode.I), K("o", "O", Keycode.O),
            K("p", "P", Keycode.P), K("lbracket", "[", Keycode.LeftBracket),
            K("rbracket", "]", Keycode.RightBracket), K("backslash", "\\", Keycode.Backslash),
            K("delete", "Del", Keycode.ForwardDel), K("end", "End", Keycode.MoveEnd),
            K("pagedown", "PgDn", Keycode.PageDown));

        Row(K("caps", "Caps", Keycode.CapsLock),
            K("a", "A", Keycode.A), K("s", "S", Keycode.S), K("d", "D", Keycode.D),
            K("f", "F", Keycode.F), K("g", "G", Keycode.G), K("h", "H", Keycode.H),
            K("j", "J", Keycode.J), K("k", "K", Keycode.K), K("l", "L", Keycode.L),
            K("semicolon", ";", Keycode.Semicolon), K("apostrophe", "'", Keycode.Apostrophe),
            K("enter", "Enter", Keycode.Enter));

        Row(K("lshift", "LShift", Keycode.ShiftLeft),
            K("z", "Z", Keycode.Z), K("x", "X", Keycode.X), K("c", "C", Keycode.C),
            K("v", "V", Keycode.V), K("b", "B", Keycode.B), K("n", "N", Keycode.N),
            K("m", "M", Keycode.M), K("comma", ",", Keycode.Comma),
            K("period", ".", Keycode.Period), K("slash", "/", Keycode.Slash),
            K("rshift", "RShift", Keycode.ShiftRight), K("up", "↑", Keycode.DpadUp));

        Row(K("lctrl", "LCtrl", Keycode.CtrlLeft), K("win", "Win", Keycode.MetaLeft),
            K("lalt", "LAlt", Keycode.AltLeft), K("space", "Space", Keycode.Space),
            K("ralt", "RAlt", Keycode.AltRight), K("fn", "Fn", Keycode.Function),
            K("rctrl", "RCtrl", Keycode.CtrlRight), K("left", "←", Keycode.DpadLeft),
            K("down", "↓", Keycode.DpadDown), K("right", "→", Keycode.DpadRight));

        // 小键盘
        Row(K("numlock", "Num", Keycode.NumLock), K("numdiv", "/", Keycode.NumpadDivide),
            K("nummul", "*", Keycode.NumpadMultiply), K("numsub", "-", Keycode.NumpadSubtract));
        Row(K("num7", "7", Keycode.Numpad7), K("num8", "8", Keycode.Numpad8),
            K("num9", "9", Keycode.Numpad9), K("numadd", "+", Keycode.NumpadAdd));
        Row(K("num4", "4", Keycode.Numpad4), K("num5", "5", Keycode.Numpad5),
            K("num6", "6", Keycode.Numpad6));
        Row(K("num1", "1", Keycode.Numpad1), K("num2", "2", Keycode.Numpad2),
            K("num3", "3", Keycode.Numpad3), K("numenter", "Enter", Keycode.NumpadEnter));
        Row(K("num0", "0", Keycode.Numpad0), K("numdot", ".", Keycode.NumpadDot));

        Mouse.Add(K("mouse_left", "鼠标左键", Keycode.Button1));
        Mouse.Add(K("mouse_right", "鼠标右键", Keycode.Button2));
        Mouse.Add(K("mouse_middle", "鼠标中键", Keycode.Button3));
        Mouse.Add(K("mouse_back", "侧键后", Keycode.Button4));
        Mouse.Add(K("mouse_forward", "侧键前", Keycode.Button5));
        Mouse.Add(K("mouse_wheel_up", "滚轮上", Keycode.Button6));
        Mouse.Add(K("mouse_wheel_down", "滚轮下", Keycode.Button7));

        foreach (var row in Rows)
        foreach (var spec in row)
            Register(spec);
        foreach (var spec in Mouse)
            Register(spec);
    }

    static VirtualKeySpec K(string id, string label, Keycode code) => new(id, label, code);

    static void Row(params VirtualKeySpec[] items) => Rows.Add(items.ToList());

    static void Register(VirtualKeySpec spec)
    {
        All.Add(spec);
        ById[spec.Id] = spec;
    }

    public static VirtualKeySpec Find(string id)
        => id != null && ById.TryGetValue(id, out var spec) ? spec : null;
}


internal enum VirtualControllerKind
{
    Button,
    Trigger,
    Stick
}

internal sealed class VirtualControllerSpec
{
    public string Id;
    public string Label;
    public VirtualControllerKind Kind;
    public XnaButtons Button;
    public Keycode Fallback;
    public bool Left;
    public float DefaultX;
    public float DefaultY;
    public float DefaultSize;
    public Color Color;

    public VirtualControllerSpec(string id, string label, VirtualControllerKind kind,
        XnaButtons button, Keycode fallback, bool left,
        float defaultX, float defaultY, float defaultSize, Color color)
    {
        Id = id;
        Label = label;
        Kind = kind;
        Button = button;
        Fallback = fallback;
        Left = left;
        DefaultX = defaultX;
        DefaultY = defaultY;
        DefaultSize = defaultSize;
        Color = color;
    }

    public VirtualKeyDef CreateDef() => new()
    {
        Id = Id,
        Label = Label,
        KeyCode = (int)Fallback,
        X = DefaultX,
        Y = DefaultY,
        SizeDp = DefaultSize,
        Alpha = 0.90f
    };
}

internal static class VirtualControllerCatalog
{
    public static readonly List<List<VirtualControllerSpec>> Rows = new();
    public static readonly List<VirtualControllerSpec> All = new();
    static readonly Dictionary<string, VirtualControllerSpec> ById = new();

    static VirtualControllerCatalog()
    {
        // 位置是相对屏幕的归一化坐标，默认值沿用 1.2.6 的 Xbox 拇指位。
        Row(
            Trigger("pad_lt", "LT", true, .056f, .087f, 60f),
            Trigger("pad_rt", "RT", false, .944f, .087f, 60f));
        Row(
            Pad("pad_lb", "LB", XnaButtons.LeftShoulder, Keycode.ButtonL1, .056f, .198f, 62f, Color.White),
            Pad("pad_rb", "RB", XnaButtons.RightShoulder, Keycode.ButtonR1, .944f, .198f, 62f, Color.White));
        Row(
            Stick("pad_lstick", "左摇杆", true, .089f, .802f, 145f),
            Stick("pad_rstick", "右摇杆", false, .750f, .817f, 135f));
        Row(
            Pad("pad_up", "↑", XnaButtons.DPadUp, Keycode.DpadUp, .214f, .735f, 56f, Color.White),
            Pad("pad_left", "←", XnaButtons.DPadLeft, Keycode.DpadLeft, .170f, .833f, 56f, Color.White),
            Pad("pad_down", "↓", XnaButtons.DPadDown, Keycode.DpadDown, .214f, .906f, 56f, Color.White),
            Pad("pad_right", "→", XnaButtons.DPadRight, Keycode.DpadRight, .259f, .833f, 56f, Color.White));
        Row(
            Pad("pad_y", "Y", XnaButtons.Y, Keycode.ButtonY, .893f, .644f, 72f, Color.Rgb(245, 185, 66)),
            Pad("pad_x", "X", XnaButtons.X, Keycode.ButtonX, .840f, .762f, 72f, Color.Rgb(45, 140, 255)),
            Pad("pad_b", "B", XnaButtons.B, Keycode.ButtonB, .946f, .762f, 72f, Color.Rgb(229, 83, 75)),
            Pad("pad_a", "A", XnaButtons.A, Keycode.ButtonA, .893f, .879f, 72f, Color.Rgb(99, 199, 69)));
        Row(
            Pad("pad_back", "BACK", XnaButtons.Back, Keycode.ButtonSelect, .463f, .940f, 44f, Color.Argb(215, 255, 255, 255)),
            Pad("pad_start", "START", XnaButtons.Start, Keycode.ButtonStart, .537f, .940f, 44f, Color.Argb(215, 255, 255, 255)));
    }

    static VirtualControllerSpec Pad(string id, string label, XnaButtons button, Keycode fallback,
        float x, float y, float size, Color color)
        => new(id, label, VirtualControllerKind.Button, button, fallback, false, x, y, size, color);

    static VirtualControllerSpec Trigger(string id, string label, bool left, float x, float y, float size)
        => new(id, label, VirtualControllerKind.Trigger, default(XnaButtons), Keycode.Unknown, left, x, y, size, Color.White);

    static VirtualControllerSpec Stick(string id, string label, bool left, float x, float y, float size)
        => new(id, label, VirtualControllerKind.Stick, default(XnaButtons), Keycode.Unknown, left, x, y, size, Color.White);

    static void Row(params VirtualControllerSpec[] items)
    {
        Rows.Add(items.ToList());
        foreach (var item in items)
        {
            All.Add(item);
            ById[item.Id] = item;
        }
    }

    public static VirtualControllerSpec Find(string id)
        => id != null && ById.TryGetValue(id, out var spec) ? spec : null;
}

internal static class VirtualControls
{
    static VirtualControlsOverlay _overlay;
    static VirtualKeyPickerDialog _picker;

    public static VirtualControlsOverlay Overlay => _overlay;

    public static void Ensure(SMAPIActivity activity)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed)
            return;
        if (_overlay != null && _overlay.IsAttached && _overlay.Owner == activity)
        {
            _overlay.Reload();
            return;
        }
        _overlay?.Detach();
        _overlay = null;
        if (activity.Window?.DecorView is not ViewGroup decor)
            return;
        _overlay = new VirtualControlsOverlay(activity, decor);
        if (VirtualControlsStore.Mode == VirtualControlMode.Controller)
            VirtualGamepad.Ensure();
    }

    public static void Refresh() => _overlay?.Reload();

    public static void ShowPicker(Activity activity)
    {
        if (activity == null || activity.IsFinishing)
            return;
        if (activity is SMAPIActivity game)
            Ensure(game);
        if (_picker != null)
            return;
        try
        {
            _picker = new VirtualKeyPickerDialog(activity);
            _picker.DismissEvent += (_, _) => _picker = null;
            _picker.Show();
        }
        catch
        {
            _picker = null;
        }
    }

    public static VirtualKeyDef AddKey(VirtualKeySpec spec)
    {
        if (spec == null) return null;
        var cfg = VirtualControlsStore.Current;
        var existing = cfg.Keys.FirstOrDefault(k => k.Id == spec.Id);
        if (existing != null)
            return existing;

        var n = cfg.Keys.Count;
        var def = new VirtualKeyDef
        {
            Id = spec.Id,
            Label = spec.Label,
            KeyCode = (int)spec.Code,
            X = Math.Clamp(0.05f + (n % 7) * 0.135f, 0.04f, 0.96f),
            // 空出顶部“拖动布局”栏的位置，避免刚加上的键被栏挡住。
            Y = Math.Clamp(0.12f + (n / 7) * 0.10f, 0.10f, 0.46f),
            SizeDp = 56f,
            Alpha = 0.80f
        };
        cfg.Visible = true;
        cfg.Keys.Add(def);
        VirtualControlsStore.Save(cfg);
        Refresh();
        return def;
    }

    public static VirtualKeyDef AddControllerKey(VirtualControllerSpec spec)
    {
        if (spec == null) return null;
        var cfg = VirtualControlsStore.Current;
        var existing = cfg.ControllerKeys.FirstOrDefault(k => k.Id == spec.Id);
        if (existing != null)
            return existing;

        var def = spec.CreateDef();
        cfg.Visible = true;
        cfg.ControllerLayoutSeeded = true;
        cfg.ControllerKeys.Add(def);
        VirtualControlsStore.Save(cfg);
        Refresh();
        return def;
    }

    public static void ToggleMode()
    {
        var mode = VirtualControlsStore.ToggleMode();
        if (mode == VirtualControlMode.Controller)
        {
            VirtualGamepad.Ensure();
        }
        else
        {
            VirtualGamepad.Restore();
        }
        Refresh();
    }

    public static void ToggleVisible()
    {
        VirtualControlsStore.ToggleVisible();
        Refresh();
    }

    public static void BeginDragEdit(Activity activity)
    {
        if (activity is SMAPIActivity game)
            Ensure(game);
        _overlay?.BeginEdit();
    }

    public static void Detach()
    {
        _overlay?.Detach();
        _overlay = null;
        VirtualGamepad.Restore();
    }
}

internal sealed class VirtualControlsOverlay
{
    readonly SMAPIActivity _activity;
    readonly FrameLayout _root;
    bool _reloadQueued;
    bool _editMode;

    public VirtualControlsOverlay(SMAPIActivity activity, ViewGroup decor)
    {
        _activity = activity;
        _root = new FrameLayout(activity)
        {
            Clickable = false,
            Focusable = false
        };
        _root.SetClipChildren(false);
        // 游戏时这层是整屏覆盖物，elevation 会让系统给整屏建离屏阴影层；
        // 播放态保持 0，编辑态再抬高盖住游戏画面。
        _root.Elevation = 0;
        decor.AddView(_root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        Reload();
    }

    public bool IsAttached => _root.Parent != null;

    public SMAPIActivity Owner => _activity;

    public void Detach()
    {
        if (_root.Parent is ViewGroup parent)
            parent.RemoveView(_root);
    }

    public void BeginEdit()
    {
        VirtualControlsStore.Current.Visible = true;
        VirtualControlsStore.Save(VirtualControlsStore.Current);
        _editMode = true;
        Reload();
    }

    public void EndEdit()
    {
        _editMode = false;
        VirtualControlsStore.Save(VirtualControlsStore.Current);
        Reload();
        Toast.MakeText(_activity, "虚拟按键布局已保存", ToastLength.Short)?.Show();
    }

    public void Reload()
    {
        if (!IsAttached)
            return;
        var cfg = VirtualControlsStore.Current;
        var visible = cfg.Visible || _editMode;
        _root.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
        _root.RemoveAllViews();
        _root.Clickable = _editMode;
        _root.Focusable = _editMode;
        _root.Elevation = _editMode ? Dp(90) : 0;
        _root.Background = _editMode
            ? new ColorDrawable(Color.Argb(224, 5, 9, 13))
            : null;
        if (!visible)
            return;
        if (_root.Width <= 0 || _root.Height <= 0)
        {
            if (_reloadQueued) return;
            _reloadQueued = true;
            _root.Post(() =>
            {
                _reloadQueued = false;
                Reload();
            });
            return;
        }

        if (_editMode)
        {
            BuildEditMode();
        }
        else if (VirtualControlsStore.Mode == VirtualControlMode.Controller)
        {
            BuildController();
        }
        else
        {
            foreach (var def in cfg.Keys)
                AddKeyButton(def);
        }
    }

    void BuildEditMode()
    {
        // 先铺所有按键，最后加顶部栏，保证顶部栏在上层。
        if (VirtualControlsStore.Mode == VirtualControlMode.Controller)
        {
            foreach (var def in VirtualControlsStore.Current.ControllerKeys)
            {
                var spec = VirtualControllerCatalog.Find(def.Id);
                if (spec != null)
                    AddControllerItem(def, spec, true);
            }
        }
        else
        {
            foreach (var def in VirtualControlsStore.Current.Keys)
                AddEditableButton(def);
        }
        AddEditBar();
    }

    void AddEditBar()
    {
        var wrap = new LinearLayout(_activity) { Orientation = Orientation.Vertical };
        wrap.SetPadding(Dp(16), Dp(10), Dp(16), Dp(11));
        wrap.Background = UiKit.RoundRect(_activity, Color.Argb(238, 255, 255, 255),
            16f, Color.Argb(150, 255, 255, 255), 1f);
        wrap.Elevation = Dp(30);

        var row = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.Text(_activity, "拖动布局", 16f, NexusStyle.TextMain, true);
        row.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var done = NexusStyle.TextButton(_activity, "完成");
        done.Click += (_, _) => EndEdit();
        row.AddView(done);
        wrap.AddView(row, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var hintText = VirtualControlsStore.Mode == VirtualControlMode.Controller
            ? "拖动按键到想要的位置；点按按键可调大小和透明度，手柄按键文字固定。"
            : "拖动按键到想要的位置；点按按键可调大小、透明度和备注。";
        var hint = NexusStyle.Text(_activity, hintText, 10.5f, NexusStyle.TextMuted);
        hint.SetPadding(0, Dp(3), 0, 0);
        wrap.AddView(hint);

        // 顶部栏只占中间一小段，避免盖住手柄的 LT/RT。
        var barWidth = Math.Min(Dp(360), Math.Max(Dp(220), _root.Width - Dp(24)));
        var lp = new FrameLayout.LayoutParams(barWidth, ViewGroup.LayoutParams.WrapContent);
        lp.Gravity = GravityFlags.Top | GravityFlags.CenterHorizontal;
        lp.TopMargin = Dp(8) + Math.Max(0, UiKit.StatusBarHeight(_activity));
        _root.AddView(wrap, lp);
    }

    void BuildKeyboard()
    {
        foreach (var def in VirtualControlsStore.Current.Keys)
            AddKeyButton(def);
    }

    void AddKeyButton(VirtualKeyDef def)
    {
        var size = Math.Max(Dp(30), Dp(def.SizeDp));
        var button = MakeButton(def.DisplayLabel, def.Alpha);
        var lp = new FrameLayout.LayoutParams(size, size);
        lp.LeftMargin = Clamp((int)(def.X * _root.Width) - size / 2, 0, Math.Max(0, _root.Width - size));
        lp.TopMargin = Clamp((int)(def.Y * _root.Height) - size / 2, 0, Math.Max(0, _root.Height - size));
        button.SetOnTouchListener(new VirtualKeyTouchListener((Keycode)def.KeyCode));
        _root.AddView(button, lp);
    }

    void AddEditableButton(VirtualKeyDef def)
    {
        var size = Math.Max(Dp(34), Dp(def.SizeDp));
        var button = MakeButton(def.DisplayLabel, Math.Max(def.Alpha, 0.72f));
        button.Background = UiKit.RoundRect(_activity, Color.Argb(220, 18, 26, 32), 10f,
            UiKit.Accent, Dp(2));
        button.Elevation = Dp(4);
        var lp = new FrameLayout.LayoutParams(size, size);
        lp.LeftMargin = Clamp((int)(def.X * _root.Width) - size / 2, 0, Math.Max(0, _root.Width - size));
        lp.TopMargin = Clamp((int)(def.Y * _root.Height) - size / 2, 0, Math.Max(0, _root.Height - size));
        button.SetOnTouchListener(new DragTouchListener(this, def, button));
        _root.AddView(button, lp);
    }

    void OpenKeySettings(VirtualKeyDef def)
    {
        var controller = VirtualControlsStore.Current.ControllerKeys.Contains(def);
        var dialog = new VirtualKeySettingsDialog(_activity, def, () =>
        {
            VirtualControlsStore.Save(VirtualControlsStore.Current);
            Reload();
        }, controller);
        dialog.Show();
    }

    TextView MakeButton(string label, float alpha, Color? color = null)
    {
        var text = new TextView(_activity)
        {
            Text = label,
            Gravity = GravityFlags.Center,
            TextSize = LabelTextSize(label),
            Clickable = true,
            Focusable = false
        };
        text.SetTextColor(color ?? Color.White);
        text.SetPadding(Dp(3), Dp(2), Dp(3), Dp(2));
        text.SetIncludeFontPadding(false);
        text.Background = UiKit.RoundRect(_activity, Color.Argb(225, 18, 26, 32), 10f,
            Color.Argb(160, 255, 255, 255), 1f);
        text.Alpha = Math.Clamp(alpha, 0.18f, 1f);
        text.Elevation = Dp(3);
        return text;
    }

    static float LabelTextSize(string label)
    {
        if (string.IsNullOrEmpty(label)) return 11f;
        if (label.Length <= 2) return 12f;
        if (label.Length <= 4) return 10f;
        if (label.Length <= 6) return 8.5f;
        return 7f;
    }

    void AddPositioned(View view, float nx, float ny, float size)
    {
        var lp = new FrameLayout.LayoutParams((int)size, (int)size);
        lp.LeftMargin = Clamp((int)(nx * _root.Width) - (int)size / 2, 0, Math.Max(0, _root.Width - (int)size));
        lp.TopMargin = Clamp((int)(ny * _root.Height) - (int)size / 2, 0, Math.Max(0, _root.Height - (int)size));
        _root.AddView(view, lp);
    }

    void BuildController()
    {
        // 1.2.0 正式版：手柄布局从固定 dp 坐标改为可编辑的归一化坐标。
        // 默认值仍沿用 1.2.6 的 Xbox 拇指位，用户拖动/缩放后会持久化。
        VirtualGamepad.Ensure();
        foreach (var def in VirtualControlsStore.Current.ControllerKeys)
        {
            var spec = VirtualControllerCatalog.Find(def.Id);
            if (spec != null)
                AddControllerItem(def, spec, false);
        }
    }

    void AddControllerItem(VirtualKeyDef def, VirtualControllerSpec spec, bool edit)
    {
        var size = Math.Max(Dp(30), Dp(def.SizeDp));
        if (spec.Kind == VirtualControllerKind.Stick)
        {
            var stick = new VirtualStickView(_activity, spec.Left,
                value =>
                {
                    if (!edit) VirtualGamepad.SetStick(spec.Left, value);
                }, !edit);
            stick.Alpha = edit ? Math.Max(def.Alpha, 0.72f) : def.Alpha;
            if (edit)
            {
                // 编辑时把摇杆包一层，触摸由拖动监听器接管；摇杆本身不响应触摸。
                var wrap = new FrameLayout(_activity);
                wrap.SetClipChildren(false);
                wrap.AddView(stick, new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                wrap.SetOnTouchListener(new DragTouchListener(this, def, wrap));
                AddPositioned(wrap, def.X, def.Y, size);
            }
            else
            {
                AddPositioned(stick, def.X, def.Y, size);
            }
            return;
        }

        var text = MakeButton(def.Label, edit ? Math.Max(def.Alpha, 0.72f) : def.Alpha, spec.Color);
        text.TextSize = Math.Max(11f, def.SizeDp * 0.30f);
        if (edit)
        {
            text.Background = UiKit.RoundRect(_activity, Color.Argb(220, 18, 26, 32), 10f,
                UiKit.Accent, Dp(2));
            text.Elevation = Dp(4);
            text.SetOnTouchListener(new DragTouchListener(this, def, text));
        }
        else if (spec.Kind == VirtualControllerKind.Trigger)
            text.SetOnTouchListener(new TriggerTouchListener(spec.Left));
        else
            text.SetOnTouchListener(new PadTouchListener(spec.Button, spec.Fallback));
        AddPositioned(text, def.X, def.Y, size);
    }

    void AddPadButton(string label, XnaButtons button, Keycode fallback,
        float nx, float ny, float size, Color color)
    {
        var text = MakeButton(label, .84f, color);
        text.TextSize = Math.Max(9f, size / _activity.Resources.DisplayMetrics.Density * 0.22f);
        text.SetOnTouchListener(new PadTouchListener(button, fallback));
        AddPositioned(text, nx, ny, size);
    }

    void AddTriggerButton(string label, bool left, float nx, float ny, float size)
    {
        var text = MakeButton(label, .82f, Color.White);
        text.TextSize = Math.Max(9f, size / _activity.Resources.DisplayMetrics.Density * 0.22f);
        text.SetOnTouchListener(new TriggerTouchListener(left));
        AddPositioned(text, nx, ny, size);
    }

    void AddPadButtonDp(string label, XnaButtons button, Keycode fallback,
        float cxDp, float cyDp, float sizeDp, Color color)
    {
        var size = Dp(sizeDp);
        var text = MakeButton(label, .92f, color);
        text.TextSize = Math.Max(11f, sizeDp * 0.30f);
        text.SetOnTouchListener(new PadTouchListener(button, fallback));
        AddPositionedDp(text, cxDp, cyDp, sizeDp);
    }

    void AddTriggerButtonDp(string label, bool left, float cxDp, float cyDp, float sizeDp)
    {
        var size = Dp(sizeDp);
        var text = MakeButton(label, .90f, Color.White);
        text.TextSize = Math.Max(11f, sizeDp * 0.28f);
        text.SetOnTouchListener(new TriggerTouchListener(left));
        AddPositionedDp(text, cxDp, cyDp, sizeDp);
    }

    void AddStickDp(bool left, float cxDp, float cyDp, float sizeDp)
    {
        var stick = new VirtualStickView(_activity, left,
            value => VirtualGamepad.SetStick(left, value));
        AddPositionedDp(stick, cxDp, cyDp, sizeDp);
    }

    void AddPositionedDp(View view, float cxDp, float cyDp, float sizeDp)
    {
        var size = Dp(sizeDp);
        var lp = new FrameLayout.LayoutParams(size, size);
        lp.LeftMargin = Clamp(Dp(cxDp) - size / 2, 0, Math.Max(0, _root.Width - size));
        lp.TopMargin = Clamp(Dp(cyDp) - size / 2, 0, Math.Max(0, _root.Height - size));
        _root.AddView(view, lp);
    }

    void AddStick(bool left, float nx, float ny, float size)
    {
        var stick = new VirtualStickView(_activity, left,
            value => VirtualGamepad.SetStick(left, value));
        AddPositioned(stick, nx, ny, size);
    }

    int Dp(float value) => (int)Math.Round(value * _activity.Resources.DisplayMetrics.Density);

    static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

    sealed class VirtualKeyTouchListener : Java.Lang.Object, View.IOnTouchListener
    {
        readonly Keycode _code;
        bool _down;

        public VirtualKeyTouchListener(Keycode code) => _code = code;

        public bool OnTouch(View v, MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    Send(true);
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    Send(false);
                    return true;
            }
            return false;
        }

        void Send(bool down)
        {
            if (down == _down) return;
            _down = down;
            try
            {
                var activity = SMAPIActivity.Instance;
                activity?.DispatchKeyEvent(new KeyEvent(
                    down ? KeyEventActions.Down : KeyEventActions.Up, _code));
            }
            catch
            {
                // 单个按键注入失败不影响其他按钮。
            }
        }
    }

    sealed class PadTouchListener : Java.Lang.Object, View.IOnTouchListener
    {
        readonly XnaButtons _button;
        readonly Keycode _fallback;
        bool _down;

        public PadTouchListener(XnaButtons button, Keycode fallback)
        {
            _button = button;
            _fallback = fallback;
        }

        public bool OnTouch(View v, MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    Set(true);
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    Set(false);
                    return true;
            }
            return false;
        }

        void Set(bool down)
        {
            if (down == _down) return;
            _down = down;
            if (VirtualGamepad.Ensure())
                VirtualGamepad.SetButton(_button, down);
            else
                VirtualGamepad.FallbackKey(_fallback, down);
        }
    }

    sealed class TriggerTouchListener : Java.Lang.Object, View.IOnTouchListener
    {
        readonly bool _left;
        bool _down;

        public TriggerTouchListener(bool left) => _left = left;

        public bool OnTouch(View v, MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    if (!_down)
                    {
                        _down = true;
                        if (VirtualGamepad.Ensure())
                            VirtualGamepad.SetTrigger(_left, true);
                    }
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    if (_down)
                    {
                        _down = false;
                        if (VirtualGamepad.Ensure())
                            VirtualGamepad.SetTrigger(_left, false);
                    }
                    return true;
            }
            return false;
        }
    }

    sealed class DragTouchListener : Java.Lang.Object, View.IOnTouchListener
    {
        readonly VirtualControlsOverlay _owner;
        readonly VirtualKeyDef _def;
        readonly View _view;
        float _rawX, _rawY, _startX, _startY;
        bool _dragging;

        public DragTouchListener(VirtualControlsOverlay owner, VirtualKeyDef def, View view)
        {
            _owner = owner;
            _def = def;
            _view = view;
        }

        public bool OnTouch(View v, MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _rawX = e.RawX;
                    _rawY = e.RawY;
                    _startX = _def.X;
                    _startY = _def.Y;
                    _dragging = false;
                    return true;
                case MotionEventActions.Move:
                    var dx = e.RawX - _rawX;
                    var dy = e.RawY - _rawY;
                    if (!_dragging && Math.Abs(dx) + Math.Abs(dy) < 10f)
                        return true;
                    _dragging = true;
                    _def.X = Math.Clamp(_startX + dx / _owner._root.Width, 0.02f, 0.98f);
                    _def.Y = Math.Clamp(_startY + dy / _owner._root.Height, 0.02f, 0.98f);
                    var lp = (FrameLayout.LayoutParams)_view.LayoutParameters;
                    lp.LeftMargin = Clamp((int)(_def.X * _owner._root.Width) - _view.Width / 2,
                        0, Math.Max(0, _owner._root.Width - _view.Width));
                    lp.TopMargin = Clamp((int)(_def.Y * _owner._root.Height) - _view.Height / 2,
                        0, Math.Max(0, _owner._root.Height - _view.Height));
                    _view.LayoutParameters = lp;
                    return true;
                case MotionEventActions.Up:
                    if (!_dragging)
                        _owner.OpenKeySettings(_def);
                    else
                        VirtualControlsStore.Save(VirtualControlsStore.Current);
                    _dragging = false;
                    return true;
                case MotionEventActions.Cancel:
                    if (_dragging)
                        VirtualControlsStore.Save(VirtualControlsStore.Current);
                    _dragging = false;
                    return true;
            }
            return false;
        }
    }

    sealed class VirtualStickView : View
    {
        readonly bool _left;
        readonly bool _interactive;
        readonly Action<XnaVector2> _changed;
        readonly Paint _basePaint;
        readonly Paint _ringPaint;
        readonly Paint _knobPaint;
        readonly Paint _textPaint;
        float _nx, _ny;
        bool _active;

        public VirtualStickView(Context context, bool left, Action<XnaVector2> changed,
            bool interactive = true)
            : base(context)
        {
            _left = left;
            _interactive = interactive;
            _changed = changed;
            Clickable = interactive;
            Focusable = false;
            _basePaint = new Paint(PaintFlags.AntiAlias) { Color = Color.Argb(105, 18, 26, 32) };
            _ringPaint = new Paint(PaintFlags.AntiAlias)
            {
                Color = Color.Argb(215, 255, 255, 255),
                StrokeWidth = Dp(2),
                StrokeCap = Paint.Cap.Round
            };
            _ringPaint.SetStyle(Paint.Style.Stroke);
            _knobPaint = new Paint(PaintFlags.AntiAlias) { Color = Color.Argb(150, 28, 38, 46) };
            _textPaint = new Paint(PaintFlags.AntiAlias)
            {
                Color = Color.Argb(150, 255, 255, 255),
                TextAlign = Paint.Align.Center,
                TextSize = Dp(12)
            };
        }

        protected override void OnDraw(Android.Graphics.Canvas canvas)
        {
            base.OnDraw(canvas);
            var cx = Width / 2f;
            var cy = Height / 2f;
            var r = Math.Min(Width, Height) / 2f - Dp(2);
            canvas.DrawCircle(cx, cy, r, _basePaint);
            canvas.DrawCircle(cx, cy, r, _ringPaint);
            var kx = cx + _nx * r * .55f;
            var ky = cy + _ny * r * .55f;
            canvas.DrawCircle(kx, ky, r * .39f, _knobPaint);
            canvas.DrawText(_left ? "L" : "R", cx, cy + Dp(4), _textPaint);
        }

        public override bool OnTouchEvent(MotionEvent e)
        {
            // 编辑模式下摇杆只做预览，触摸交给外层拖拽容器。
            if (!_interactive)
                return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _active = true;
                    Update(e);
                    return true;
                case MotionEventActions.Move:
                    if (_active) Update(e);
                    return true;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _active = false;
                    _nx = _ny = 0f;
                    _changed?.Invoke(XnaVector2.Zero);
                    Invalidate();
                    return true;
            }
            return true;
        }

        void Update(MotionEvent e)
        {
            var r = Math.Min(Width, Height) / 2f;
            if (r <= 0) return;
            _nx = Math.Clamp((e.GetX() - Width / 2f) / (r * .55f), -1f, 1f);
            _ny = Math.Clamp((e.GetY() - Height / 2f) / (r * .55f), -1f, 1f);
            _changed?.Invoke(new XnaVector2(_nx, -_ny));
            Invalidate();
        }

        int Dp(float value) => (int)Math.Round(value * Resources.DisplayMetrics.Density);
    }
}
