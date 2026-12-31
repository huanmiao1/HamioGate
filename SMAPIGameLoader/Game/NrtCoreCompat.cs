using HarmonyLib;
using System;
using System.Linq;
using System.Reflection;

namespace SMAPIGameLoader.Game;

/// <summary>
/// NRT 4.5.2.6 内核 Program.Main 的 Android 分支在代码里把 modsPath 重新写死成
/// ExternalFilesDir/Mods，覆盖了 --mods-path 参数和 SMAPI_MODS_PATH 环境变量。
/// 这里在 SCore 构造函数入口处把 modsPath 参数替换回 HamioGate 传入的目标目录
/// （支持版本档案的独立 Mods 目录切换），内核文件本身保持原版未修改。
/// </summary>
internal static class NrtCoreCompat
{
    static string targetModsPath;
    static bool installed;

    public static void Install(Assembly smapi, string modsPath)
    {
        targetModsPath = modsPath;
        if (installed || smapi == null) return;

        try
        {
            var scType = smapi.GetType("StardewModdingAPI.Framework.SCore");
            var ctor = scType?.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(c =>
                {
                    var ps = c.GetParameters();
                    return ps.Length >= 1 && ps[0].ParameterType == typeof(string)
                        && string.Equals(ps[0].Name, "modsPath", StringComparison.Ordinal);
                });
            if (ctor == null)
            {
                Console.WriteLine("[HamioGate] SCore(string modsPath,...) ctor not found; modsPath hook skipped");
                return;
            }

            var prefix = new HarmonyMethod(typeof(NrtCoreCompat).GetMethod(nameof(PrefixSCoreCtor),
                BindingFlags.Static | BindingFlags.NonPublic));
            new Harmony("HamioGate.NRT.Compat").Patch(ctor, prefix: prefix);
            installed = true;
            Console.WriteLine("[HamioGate] NRT SCore modsPath hook installed -> " + targetModsPath);
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] NrtCoreCompat install failed: " + ex);
        }
    }

    static void PrefixSCoreCtor(ref string modsPath)
    {
        if (!string.IsNullOrWhiteSpace(targetModsPath))
            modsPath = targetModsPath;
    }
}
