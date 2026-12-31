using System;
using System.IO;

namespace SMAPIGameLoader;

/// <summary>
/// 把已安装 SMAPI 的开发者模式关掉。
/// 开着 DeveloperMode 时，SMAPI 会为每一次资源加载打一条 TRACE（Content Patcher 的大型整合包
/// 一个地图就是上千条），文件写入 + 字符串格式化的开销会直接顶在主线程上。
/// </summary>
internal static class SmapiPerformanceTuner
{
    public static void Apply()
    {
        try
        {
            var configPath = Path.Combine(GameAssemblyManager.AssembliesDirPath,
                "smapi-internal", "config.json");
            if (!File.Exists(configPath))
                return;

            var text = File.ReadAllText(configPath);
            if (text.IndexOf("\"DeveloperMode\": true", StringComparison.Ordinal) < 0)
                return;

            File.WriteAllText(configPath,
                text.Replace("\"DeveloperMode\": true", "\"DeveloperMode\": false"));
            Console.WriteLine("[HamioGate] SMAPI DeveloperMode disabled for performance");
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] tune SMAPI config failed: " + ex.Message);
        }
    }
}
