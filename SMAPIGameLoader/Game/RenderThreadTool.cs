using System;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 配合 RenderOnUIThread=false 的独立游戏线程模式：
/// MonoGame 的 GameView.Run() 启动 worker 线程前必须先调一次 Resume()，
/// 否则 worker 线程看到状态是 Exited_GameThread 会立即退出导致黑屏。
/// 与 NRT Launcher 2.4.0 的 RenderThreadTool 逻辑一致。
/// </summary>
internal static class RenderThreadTool
{
    static bool applied;

    public static void Apply(Harmony harmony)
    {
        if (applied) return;
        var run = AccessTools.Method(typeof(MonoGameAndroidGameView),
            nameof(MonoGameAndroidGameView.Run), Type.EmptyTypes);
        if (run is null)
        {
            Console.WriteLine("[HamioGate] MonoGameAndroidGameView.Run not found; render thread patch skipped");
            return;
        }

        harmony.Patch(run, prefix: new HarmonyMethod(
            AccessTools.Method(typeof(RenderThreadTool), nameof(BeforeRun))));
        applied = true;
        Console.WriteLine("[HamioGate] RenderThreadTool applied");
    }

    static void BeforeRun(MonoGameAndroidGameView __instance)
    {
        try
        {
            if (__instance != null && !__instance.RenderOnUIThread)
            {
                Console.WriteLine("[HamioGate] RenderThreadTool: Resume() before Run()");
                __instance.Resume();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] RenderThreadTool.BeforeRun error: " + ex.Message);
        }
    }
}
