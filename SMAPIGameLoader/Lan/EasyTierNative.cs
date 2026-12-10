using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// EasyTier 官方 C ABI（easytier-ffi）。原样调用，不修改协议、不另做房间服务器。
/// 实例在进程内运行，TUN 由 Android VpnService 创建后把 fd 交给它。
/// </summary>
internal static class EasyTierNative
{
    const string Lib = "easytier_ffi";

    [StructLayout(LayoutKind.Sequential)]
    struct KeyValuePair
    {
        public IntPtr Key;
        public IntPtr Value;
    }

    [DllImport(Lib, EntryPoint = "parse_config", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeParseConfig(IntPtr config);

    [DllImport(Lib, EntryPoint = "run_network_instance", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeRunNetworkInstance(IntPtr config);

    [DllImport(Lib, EntryPoint = "set_tun_fd", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeSetTunFd(IntPtr instanceName, int fd);

    [DllImport(Lib, EntryPoint = "retain_network_instance", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeRetainNetworkInstance(IntPtr names, UIntPtr length);

    [DllImport(Lib, EntryPoint = "collect_network_infos", CallingConvention = CallingConvention.Cdecl)]
    static extern int NativeCollectNetworkInfos(IntPtr pairs, UIntPtr maxLength);

    [DllImport(Lib, EntryPoint = "get_error_msg", CallingConvention = CallingConvention.Cdecl)]
    static extern void NativeGetErrorMsg(out IntPtr message);

    [DllImport(Lib, EntryPoint = "free_string", CallingConvention = CallingConvention.Cdecl)]
    static extern void NativeFreeString(IntPtr value);

    static readonly object Sync = new();
    static bool _loaded;
    static bool _loadError;

    public static bool IsAvailable
    {
        get
        {
            EnsureLoaded();
            return _loaded;
        }
    }

    public static string LoadError { get; private set; } = "";

    static void EnsureLoaded()
    {
        if (_loaded || _loadError) return;
        lock (Sync)
        {
            if (_loaded || _loadError) return;
            try
            {
                // 触发一次真实调用，确认 .so 能加载（缺符号会在这里暴露）。
                NativeGetErrorMsg(out var probe);
                if (probe != IntPtr.Zero) NativeFreeString(probe);
                _loaded = true;
            }
            catch (Exception ex)
            {
                _loadError = true;
                LoadError = ex.Message;
                Console.WriteLine("[Lan] EasyTier native load failed: " + ex);
            }
        }
    }

    static string LastError()
    {
        try
        {
            NativeGetErrorMsg(out var ptr);
            if (ptr == IntPtr.Zero) return "";
            var text = Marshal.PtrToStringUTF8(ptr) ?? "";
            NativeFreeString(ptr);
            return text;
        }
        catch (Exception)
        {
            return "";
        }
    }

    static IntPtr Utf8(string value)
    {
        return Marshal.StringToCoTaskMemUTF8(value ?? "");
    }

    /// <summary>只校验配置，不启动实例。配置非法时返回明确的错误。</summary>
    public static bool TryValidateConfig(string toml, out string error)
    {
        error = "";
        if (!IsAvailable)
        {
            error = "EasyTier 原生库未加载：" + LoadError;
            return false;
        }

        var ptr = Utf8(toml);
        try
        {
            var code = NativeParseConfig(ptr);
            if (code == 0) return true;
            error = LastError();
            if (string.IsNullOrWhiteSpace(error)) error = "配置解析失败（code " + code + "）";
            return false;
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    /// <summary>启动实例；成功 0，失败 -1 并带 error。</summary>
    public static bool TryRunInstance(string toml, out string error)
    {
        error = "";
        if (!IsAvailable)
        {
            error = "EasyTier 原生库未加载：" + LoadError;
            return false;
        }

        var ptr = Utf8(toml);
        try
        {
            var code = NativeRunNetworkInstance(ptr);
            if (code == 0) return true;
            error = LastError();
            if (string.IsNullOrWhiteSpace(error)) error = "EasyTier 实例启动失败（code " + code + "）";
            return false;
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    /// <summary>把 VpnService 建好的 TUN fd 交给实例。</summary>
    public static bool TrySetTunFd(string instanceName, int fd, out string error)
    {
        error = "";
        if (!IsAvailable)
        {
            error = "EasyTier 原生库未加载：" + LoadError;
            return false;
        }

        var name = Utf8(instanceName);
        try
        {
            var code = NativeSetTunFd(name, fd);
            if (code == 0) return true;
            error = LastError();
            if (string.IsNullOrWhiteSpace(error)) error = "TUN 交给 EasyTier 失败（code " + code + "）";
            return false;
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    /// <summary>停止全部实例并释放虚拟 IP。</summary>
    public static bool TryStopAll(out string error)
    {
        error = "";
        if (!IsAvailable)
        {
            error = "EasyTier 原生库未加载";
            return false;
        }

        var code = NativeRetainNetworkInstance(IntPtr.Zero, UIntPtr.Zero);
        if (code == 0) return true;
        error = LastError();
        return false;
    }

    /// <summary>读取运行状态 JSON（实例名 → NetworkInstanceRunningInfo）。</summary>
    public static string CollectInfos()
    {
        if (!IsAvailable) return "";

        const int MaxInfos = 8;
        var size = Marshal.SizeOf<KeyValuePair>();
        var buffer = Marshal.AllocHGlobal(size * MaxInfos);
        try
        {
            for (var i = 0; i < MaxInfos; i++)
                Marshal.StructureToPtr(new KeyValuePair(), IntPtr.Add(buffer, i * size), false);

            var count = NativeCollectNetworkInfos(buffer, new UIntPtr(MaxInfos));
            if (count <= 0) return "{}";

            var entries = new List<string>();
            for (var i = 0; i < count && i < MaxInfos; i++)
            {
                var pair = Marshal.PtrToStructure<KeyValuePair>(IntPtr.Add(buffer, i * size));
                if (pair.Key == IntPtr.Zero || pair.Value == IntPtr.Zero) continue;

                var key = Marshal.PtrToStringUTF8(pair.Key) ?? "";
                var value = Marshal.PtrToStringUTF8(pair.Value) ?? "";
                var escapedKey = key.Replace("\\", "\\\\").Replace("\"", "\\\"");
                entries.Add("\"" + escapedKey + "\":" +
                            (string.IsNullOrWhiteSpace(value) ? "{}" : value));

                NativeFreeString(pair.Key);
                NativeFreeString(pair.Value);
            }
            return "{" + string.Join(",", entries) + "}";
        }
        catch (Exception ex)
        {
            Console.WriteLine("[Lan] CollectInfos failed: " + ex.Message);
            return "{}";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
