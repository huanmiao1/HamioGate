using Android.App;
using Android.Views;
using HarmonyLib;
using System;
using System.Reflection;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 游戏循环层优化（与 SMAPI 内核无关，4.3.2.5 和 4.5.2 都能用）：
/// 1. Game.DoUpdate 后清理超过 150ms 的 _accumulatedElapsedTime，防止一次卡顿后连跑十几帧补帧造成连续抽帧。
/// 2. Game.DoDraw 后累加真实绘制帧数，给帧率浮层提供准确 FPS。
/// 3. 在游戏线程上以 250ms 轮询方向，替代 MonoGame 默认的传感器监听器回调风暴（导致画面方向反复同步掉帧）。
/// </summary>
internal static class GameRuntimeOptimizer
{
    static bool installed;
    static Type gameType;
    static FieldInfo accumulatedField;
    static PropertyInfo windowProp;
    static PropertyInfo currentOrientationProp;
    static MethodInfo getAbsOrientationMethod;
    static MethodInfo supportedOrientationsMethod;
    static MethodInfo setOrientationMethod;
    static FieldInfo orientationListenerField;
    static Type orientationEnumType;

    static bool fieldBroken;
    static bool orientationContractReady;
    static bool orientationContractBroken;
    static bool orientationErrorLogged;

    // 方向轮询状态（仅游戏线程读写，active 用 volatile 供 Activity 生命周期切换）
    static volatile bool orientationActive;
    static long nextPollMs;

    public static void Install()
    {
        if (installed)
            return;
        installed = true;

        try
        {
            var mgAssembly = typeof(Microsoft.Xna.Framework.AndroidGameActivity).Assembly;
            gameType = mgAssembly.GetType("Microsoft.Xna.Framework.Game", throwOnError: false);
            if (gameType == null)
                return;

            accumulatedField = gameType.GetField("_accumulatedElapsedTime",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            windowProp = gameType.GetProperty("Window",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            orientationListenerField = typeof(Microsoft.Xna.Framework.AndroidGameActivity)
                .GetField("_orientationListener",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            var harmony = new Harmony("HamioGate.GameRuntimeOptimizer");

            var doUpdate = AccessTools.Method(gameType, "DoUpdate");
            if (doUpdate != null)
            {
                var post = typeof(GameRuntimeOptimizer).GetMethod(nameof(AfterDoUpdate),
                    BindingFlags.Static | BindingFlags.NonPublic);
                harmony.Patch(doUpdate, postfix: new HarmonyMethod(post));
            }

            var doDraw = AccessTools.Method(gameType, "DoDraw");
            if (doDraw != null)
            {
                var post = typeof(GameRuntimeOptimizer).GetMethod(nameof(AfterDoDraw),
                    BindingFlags.Static | BindingFlags.NonPublic);
                harmony.Patch(doDraw, postfix: new HarmonyMethod(post));
                FrameStats.MarkHookActive();
            }

            Console.WriteLine($"[HamioGate] GameRuntimeOptimizer installed: " +
                $"DoUpdate={doUpdate != null}, DoDraw={doDraw != null}, accumField={accumulatedField != null}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] GameRuntimeOptimizer install failed: " + ex);
        }
    }

    static void AfterDoDraw()
    {
        FrameStats.RecordDraw();
    }

    static void AfterDoUpdate(object __instance)
    {
        if (__instance == null)
            return;

        if (PerfSettings.CatchUpGuard && !fieldBroken && accumulatedField != null)
        {
            try
            {
                var ts = (TimeSpan)accumulatedField.GetValue(__instance);
                if (ts.TotalMilliseconds > 150.0)
                    accumulatedField.SetValue(__instance, TimeSpan.Zero);
            }
            catch (Exception ex)
            {
                fieldBroken = true;
                Console.WriteLine("[HamioGate] elapsed clamp disabled: " + ex.Message);
            }
        }

        if (orientationActive && PerfSettings.OrientationSync)
            PollOrientation(__instance);
    }

    internal static void ResumeOrientation(Microsoft.Xna.Framework.AndroidGameActivity activity)
    {
        PauseOrientation();
        if (activity == null || !PerfSettings.OrientationSync)
            return;

        try
        {
            EnsureOrientationContract(activity.GetType());
            if (orientationListenerField?.GetValue(activity) is OrientationEventListener listener)
                listener.Disable();

            nextPollMs = 0;
            orientationActive = true;
        }
        catch (Exception ex)
        {
            orientationActive = false;
            Console.WriteLine("[HamioGate] orientation sync fallback to MonoGame listener: " + ex.Message);
        }
    }

    internal static void PauseOrientation() => orientationActive = false;

    internal static void RefreshOrientationSetting(Microsoft.Xna.Framework.AndroidGameActivity activity)
    {
        if (PerfSettings.OrientationSync)
            ResumeOrientation(activity);
        else
        {
            PauseOrientation();
            try
            {
                if (orientationListenerField?.GetValue(activity) is OrientationEventListener l &&
                    l.CanDetectOrientation())
                    l.Enable();
            }
            catch { }
        }
    }

    static void EnsureOrientationContract(Type activityType)
    {
        if (orientationContractReady)
            return;
        if (orientationContractBroken)
            throw new InvalidOperationException("orientation contract unavailable");

        var mgAssembly = typeof(Microsoft.Xna.Framework.AndroidGameActivity).Assembly;
        if (gameType == null)
            gameType = mgAssembly.GetType("Microsoft.Xna.Framework.Game", throwOnError: true);

        windowProp ??= gameType.GetProperty("Window",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        var compatType = mgAssembly.GetType("Microsoft.Xna.Framework.AndroidCompatibility",
            throwOnError: true);
        getAbsOrientationMethod = compatType.GetMethod("GetAbsoluteOrientation",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        var windowType = mgAssembly.GetType("Microsoft.Xna.Framework.AndroidGameWindow",
            throwOnError: true);
        currentOrientationProp = windowType.GetProperty("CurrentOrientation",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        supportedOrientationsMethod = windowType.GetMethod("GetEffectiveSupportedOrientations",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        // SetOrientation 第一个参数是 MonoGame 自己的 DisplayOrientation 枚举，按枚举 + bool 签名查。
        foreach (var m in windowType.GetMethods(BindingFlags.Instance |
            BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (m.Name != "SetOrientation") continue;
            var ps = m.GetParameters();
            if (ps.Length == 2 && ps[0].ParameterType.IsEnum &&
                ps[1].ParameterType == typeof(bool))
            {
                setOrientationMethod = m;
                break;
            }
        }

        if (setOrientationMethod == null || getAbsOrientationMethod == null ||
            supportedOrientationsMethod == null || currentOrientationProp == null ||
            windowProp == null)
        {
            orientationContractBroken = true;
            throw new MissingMemberException("MonoGame orientation members incomplete");
        }

        orientationEnumType = setOrientationMethod.GetParameters()[0].ParameterType;
        orientationContractReady = true;
    }

    static void PollOrientation(object instance)
    {
        try
        {
            var now = Environment.TickCount64;
            if (now < nextPollMs)
                return;
            nextPollMs = now + 250;

            var window = windowProp.GetValue(instance);
            if (window == null)
                return;

            int read = Convert.ToInt32(getAbsOrientationMethod.Invoke(null, null));
            int supported = Convert.ToInt32(supportedOrientationsMethod.Invoke(window, null));
            int current = Convert.ToInt32(currentOrientationProp.GetValue(window));

            if ((read & supported) != 0 && read != current)
            {
                var enumValue = Enum.ToObject(orientationEnumType, read);
                setOrientationMethod.Invoke(window, new object[] { enumValue, true });
            }
        }
        catch (Exception ex)
        {
            if (!orientationErrorLogged)
            {
                orientationErrorLogged = true;
                Console.WriteLine("[HamioGate] orientation poll failed, disabling poller: " + ex.Message);
            }
            orientationActive = false;
        }
    }
}
