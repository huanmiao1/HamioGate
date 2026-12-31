using HarmonyLib;
using StardewValley;
using System;
using System.Reflection;

namespace SMAPIGameLoader;

/// <summary>
/// 日志性能治理：
/// - 游戏 DefaultLogger.LogImpl：TRACE/Verbose 在开启抑制时直接跳过原方法（不再落盘/发 logcat），
///   其余级别照常执行原方法，不再额外 Console.WriteLine 打第二遍。
/// - SMAPI Monitor.LogImpl：SCore 在 Android 代码里强制 overrideDeveloperMode=true，
///   改 config.json 无效；必须在这里按级别拦截 TRACE，才不写入日志文件、不走颜色格式化与回调。
///   关掉「抑制 TRACE 日志」开关后恢复完整 TRACE，且全文不截断。
/// </summary>
[Harmony]
internal class Log
{
    public static void It(string message)
    {
        Console.WriteLine(message);
    }

    static bool smapiFilterInstalled;

    public static void Setup()
    {
        try
        {
            var harmony = new Harmony("SMAPIGameLoader");
            var defaultLogger = typeof(MainActivity).Assembly
                .GetType("StardewValley.Logging.DefaultLogger");
            var logImpl = defaultLogger != null ? AccessTools.Method(defaultLogger, "LogImpl") : null;
            if (logImpl != null)
            {
                harmony.Patch(logImpl, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(Log), nameof(PrefixLogImpl))));
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] DefaultLogger patch failed: " + ex.Message);
        }
    }

    public static void InstallSmapiLogFilter(Assembly smapiAssembly)
    {
        if (smapiFilterInstalled || smapiAssembly == null)
            return;
        try
        {
            var monitorType = smapiAssembly.GetType("StardewModdingAPI.Framework.Monitor");
            var logImpl = monitorType != null ? AccessTools.Method(monitorType, "LogImpl") : null;
            if (logImpl == null)
                return;

            new Harmony("HamioGate.SMAPI.LogFilter").Patch(logImpl,
                prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(Log), nameof(PrefixSmapiLogImpl))));
            smapiFilterInstalled = true;
            Console.WriteLine("[HamioGate] SMAPI Monitor.LogImpl trace filter installed");
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] SMAPI log filter failed: " + ex.Message);
        }
    }

    static bool PrefixLogImpl(string level, string message, Exception exception = null)
    {
        if (Game.PerfSettings.SuppressTrace &&
            (string.Equals(level, "Trace", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(level, "Verbose", StringComparison.OrdinalIgnoreCase)))
            return false;
        return true;
    }

    static bool PrefixSmapiLogImpl(object[] __args)
    {
        if (!Game.PerfSettings.SuppressTrace)
            return true;
        // Monitor.LogImpl(string source, string message, ConsoleLogLevel level) -> level 在索引 2。
        if (__args != null && __args.Length > 2)
        {
            var level = __args[2];
            if (level != null &&
                string.Equals(level.ToString(), "Trace", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }
}
