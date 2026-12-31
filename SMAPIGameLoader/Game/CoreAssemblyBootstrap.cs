using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 在加载 StardewModdingAPI.dll 之前装好依赖解析器。
/// 优先返回 AppDomain 已加载的同标识程序集（防止 StardewValley 或 Harmony 被加载两次导致
/// 模组类型不匹配），其次查 smapi-internal 和游戏根目录，最后兜底别名 Stardew Valley.dll。
/// </summary>
internal static class CoreAssemblyBootstrap
{
    static ResolveEventHandler handler;

    public static void Install(string root)
    {
        try
        {
            if (handler != null)
                AppDomain.CurrentDomain.AssemblyResolve -= handler;

            string[] probeDirs =
            {
                root,
                Path.Combine(root, "smapi-internal")
            };

            handler = (_, request) =>
            {
                try
                {
                    var name = new AssemblyName(request.Name);
                    if (string.IsNullOrWhiteSpace(name.Name) ||
                        Path.GetFileName(name.Name) != name.Name)
                        return null;

                    // 已在当前进程加载的同标识程序集直接复用，避免重复加载。
                    foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try
                        {
                            if (AssemblyName.ReferenceMatchesDefinition(name, loaded.GetName()))
                                return loaded;
                        }
                        catch
                        {
                        }
                    }

                    foreach (var dir in probeDirs)
                    {
                        var candidate = Path.Combine(dir, name.Name + ".dll");
                        if (File.Exists(candidate))
                            return Assembly.LoadFrom(candidate);
                    }

                    if (string.Equals(name.Name, "Stardew Valley", StringComparison.OrdinalIgnoreCase))
                    {
                        var alt = Path.Combine(root, "StardewValley.dll");
                        if (File.Exists(alt))
                            return Assembly.LoadFrom(alt);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[HamioGate] CoreAssemblyResolve failed for " +
                        request.Name + ": " + ex.Message);
                }
                return null;
            };

            AppDomain.CurrentDomain.AssemblyResolve += handler;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] CoreAssemblyBootstrap install failed: " + ex.Message);
        }
    }
}
