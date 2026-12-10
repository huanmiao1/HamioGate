using Android.Views;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using System.Reflection;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 把虚拟手柄状态注入 MonoGame 的 GamePad 状态里。
/// Stardew Android 的输入不是读 Android 触摸事件，而是每帧轮询
/// Microsoft.Xna.Framework.Input.GamePad；所以只发 KeyEvent 不会被识别。
/// 这里反射 MonoGame 的 GamePads[0]（内部 AndroidGamePad），直接改它的
/// 摇杆/扳机/按钮字段，游戏下一次 GetState 就能看到。
/// </summary>
internal static class VirtualGamepad
{
    static object _pad;
    static Array _pads;
    static object _originalPad;
    static Type _padType;
    static FieldInfo _gamePadsField;
    static readonly System.Collections.Generic.Dictionary<string, FieldInfo> _fields = new();
    static Buttons _buttons;
    static float _leftTrigger;
    static float _rightTrigger;
    static Vector2 _leftStick;
    static Vector2 _rightStick;

    public static bool Supported { get; private set; }

    public static bool Ensure()
    {
        if (_pad != null)
        {
            // 只有 MonoGame 真的重置了槽位才重新反射，避免拖动摇杆时每帧查找字段。
            if (_pads == null || _pads.Length == 0 || !ReferenceEquals(_pads.GetValue(0), _pad))
            {
                try
                {
                    var field = typeof(GamePad).GetField("GamePads",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (field?.GetValue(null) is Array pads)
                    {
                        _pads = pads;
                        if (pads.Length > 0) pads.SetValue(_pad, 0);
                    }
                }
                catch { }
            }
            Apply();
            return true;
        }

        try
        {
            var gamePadType = typeof(GamePad);
            _gamePadsField = gamePadType.GetField("GamePads",
                BindingFlags.Static | BindingFlags.NonPublic);
            _pads = _gamePadsField?.GetValue(null) as Array;
            if (_pads == null || _pads.Length == 0)
                return false;

            _padType = gamePadType.Assembly.GetType(
                "Microsoft.Xna.Framework.Input.AndroidGamePad", throwOnError: false);
            if (_padType == null)
                return false;

            var device = FindDevice();
            if (device == null)
                return false;

            var ctor = _padType.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(InputDevice) }, null);
            if (ctor == null)
                return false;

            _pad = ctor.Invoke(new object[] { device });
            _originalPad = _pads.GetValue(0);
            SetField("_isConnected", true);
            SetField("_deviceId", device.Id);
            SetField("_buttons", default(Buttons));
            SetField("_leftTrigger", 0f);
            SetField("_rightTrigger", 0f);
            SetField("_leftStick", Vector2.Zero);
            SetField("_rightStick", Vector2.Zero);
            TryFillCapabilities();
            try { _padType.GetField("_device", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(_pad, device); } catch { }

            _pads.SetValue(_pad, 0);
            Supported = true;
            Apply();
            Android.Util.Log.Info("HamioGate", "virtual gamepad injected into MonoGame GamePads[0]");
            return true;
        }
        catch (Exception ex)
        {
            Supported = false;
            _pad = null;
            Android.Util.Log.Warn("HamioGate", "virtual gamepad inject failed: " + ex.Message);
            return false;
        }
    }

    static InputDevice FindDevice()
    {
        try
        {
            var ids = InputDevice.GetDeviceIds();
            InputDevice fallback = null;
            foreach (var id in ids)
            {
                var device = InputDevice.GetDevice(id);
                if (device == null) continue;
                fallback ??= device;
                // 0x401 = SOURCE_GAMEPAD；有真手柄时优先拿它的设备句柄。
                if (((int)device.Sources & 0x401) == 0x401)
                    return device;
            }
            return fallback;
        }
        catch
        {
            return null;
        }
    }

    static void TryFillCapabilities()
    {
        try
        {
            var capField = _padType.GetField("_capabilities",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (capField == null) return;
            var cap = capField.GetValue(_pad);
            if (cap == null) return;
            var capType = cap.GetType();
            foreach (var field in capType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                if (field.Name.Contains("k__BackingField") && field.FieldType == typeof(bool))
                    field.SetValue(cap, true);
            }
            foreach (var field in capType.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                if (field.Name.Contains("DisplayName") && field.FieldType == typeof(string))
                    field.SetValue(cap, "HamioGate Virtual Xbox");
                if (field.Name.Contains("Identifier") && field.FieldType == typeof(string))
                    field.SetValue(cap, "hamiogate-virtual-xbox");
            }
            capField.SetValue(_pad, cap);
        }
        catch
        {
            // 能力位只影响部分游戏的自检，失败时仍可尝试直接注入状态。
        }
    }

    public static void SetButton(Buttons button, bool down)
    {
        if (!Ensure()) return;
        if (down) _buttons |= button;
        else _buttons &= ~button;
        Apply();
    }

    public static void SetTrigger(bool left, bool down)
    {
        if (!Ensure()) return;
        if (left) _leftTrigger = down ? 1f : 0f;
        else _rightTrigger = down ? 1f : 0f;
        Apply();
    }

    public static void SetStick(bool left, Vector2 value)
    {
        if (!Ensure()) return;
        value = new Vector2(Math.Clamp(value.X, -1f, 1f), Math.Clamp(value.Y, -1f, 1f));
        if (left) _leftStick = value;
        else _rightStick = value;
        Apply();
    }

    public static void Reset()
    {
        _buttons = default;
        _leftTrigger = 0f;
        _rightTrigger = 0f;
        _leftStick = Vector2.Zero;
        _rightStick = Vector2.Zero;
        if (_pad != null) Apply();
    }

    /// <summary>退出虚拟手柄模式时，把真实手柄槽位恢复回去。</summary>
    public static void Restore()
    {
        try
        {
            if (_pads != null)
                _pads.SetValue(_originalPad, 0);
        }
        catch { }
        _pad = null;
        _originalPad = null;
        _pads = null;
        _gamePadsField = null;
        _padType = null;
        _fields.Clear();
        Supported = false;
    }

    static void Apply()
    {
        if (_pad == null) return;
        SetField("_isConnected", true);
        SetField("_buttons", _buttons);
        SetField("_leftTrigger", _leftTrigger);
        SetField("_rightTrigger", _rightTrigger);
        SetField("_leftStick", _leftStick);
        SetField("_rightStick", _rightStick);
    }

    static void SetField(string name, object value)
    {
        try
        {
            if (_padType == null || _pad == null) return;
            if (!_fields.TryGetValue(name, out var field))
            {
                field = _padType.GetField(name,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                _fields[name] = field;
            }
            field?.SetValue(_pad, value);
        }
        catch { }
    }

    public static void FallbackKey(Keycode code, bool down)
    {
        try
        {
            var activity = SMAPIActivity.Instance;
            if (activity == null) return;
            activity.DispatchKeyEvent(new KeyEvent(
                down ? KeyEventActions.Down : KeyEventActions.Up, code));
        }
        catch { }
    }
}
