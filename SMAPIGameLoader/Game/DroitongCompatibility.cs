using Android.OS;
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Runtime.InteropServices;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 卓易通（Droitong / EasyAbroad）与华为容器环境检测，以及容器内 MonoMod 平台识别修正。
/// 普通安卓真机上 Matches 返回 null，不改动任何运行时状态。
/// </summary>
internal static class DroitongCompatibility
{
    public static bool DetectAndApply(out string reason)
    {
        reason = null;
        try
        {
            string cgroup = ReadProc("/proc/self/cgroup", 16384);
            string mountInfo = ReadProc("/proc/self/mountinfo", 65536);
            string installer = null;
            try
            {
                var pm = Android.App.Application.Context.PackageManager;
                installer = Build.VERSION.SdkInt < BuildVersionCodes.R
                    ? pm.GetInstallerPackageName(Android.App.Application.Context.PackageName)
                    : pm.GetInstallSourceInfo(Android.App.Application.Context.PackageName)
                        ?.InstallingPackageName;
            }
            catch { }

            reason = MatchReason(Build.Display, Build.Fingerprint, cgroup,
                Build.Manufacturer, Build.Brand, installer, mountInfo);
            if (reason == null)
                return false;

            ApplyMonoModPlatformFix();
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] Droitong check failed: " + ex.Message);
            reason = null;
            return false;
        }
    }

    static string MatchReason(string display, string fingerprint, string cgroup,
        string manufacturer, string brand, string installer, string mountInfo)
    {
        if (HasMarker(display) || HasMarker(fingerprint))
            return "branded-build";
        if (HasMarker(cgroup) || HasMarker(mountInfo))
            return "branded-container";
        if (string.Equals(installer, "com.zhuoyi.appstore.lite", StringComparison.Ordinal))
            return "droitong-installer";
        if ((string.Equals(manufacturer?.Trim(), "HUAWEI", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(brand?.Trim(), "HUAWEI", StringComparison.OrdinalIgnoreCase)) &&
            (HasContainerPath(cgroup) || HasContainerPath(mountInfo)))
            return "huawei-container";
        return null;
    }

    static bool HasMarker(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        return value.Contains("zhuoyi", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("droitong", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("EasyAbroad", StringComparison.OrdinalIgnoreCase) ||
               HasToken(value, "droi");
    }

    static bool HasContainerPath(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        return HasToken(value, "isulad") || HasToken(value, "lxc") || HasToken(value, "anco");
    }

    static bool HasToken(string value, string token)
    {
        int num = 0;
        while (num < value.Length)
        {
            int num2 = value.IndexOf(token, num, StringComparison.OrdinalIgnoreCase);
            if (num2 < 0) return false;
            int num3 = num2 + token.Length;
            if ((num2 == 0 || !char.IsLetterOrDigit(value[num2 - 1])) &&
                (num3 == value.Length || !char.IsLetterOrDigit(value[num3])))
                return true;
            num = num3;
        }
        return false;
    }

    static void ApplyMonoModPlatformFix()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            return;

        var detector = typeof(MonoMod.Utils.DynamicMethodDefinition).Assembly
            .GetType("MonoMod.Utils.PlatformDetection", throwOnError: false);
        if (detector == null)
            return;

        var fieldOs = detector.GetField("os",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        var fieldArch = detector.GetField("arch",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (fieldOs == null || fieldArch == null)
            return;

        fieldOs.SetValue(null, Enum.Parse(fieldOs.FieldType, "Android", true));
        fieldArch.SetValue(null, Enum.Parse(fieldArch.FieldType, "Arm64", true));
        Thread.MemoryBarrier();
        Console.WriteLine("[HamioGate] Droitong MonoMod platform forced to Android/Arm64");
    }

    static string ReadProc(string path, int limit)
    {
        try
        {
            using var reader = new StreamReader(path);
            var chars = new char[limit];
            int read = reader.ReadBlock(chars, 0, chars.Length);
            return new string(chars, 0, read);
        }
        catch
        {
            return null;
        }
    }
}
