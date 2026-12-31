using Android.Content;
using System;
using System.Threading;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 游戏运行性能开关。volatile 字段保证游戏线程上的 Harmony 钩子每次读到最新值，
/// 在游戏内抽屉切换后立刻生效，不必重启游戏。
/// </summary>
internal static class PerfSettings
{
    const string PrefsName = "hamiogate_perf";
    const string KeySuppressTrace = "suppress_trace";
    const string KeyCatchUpGuard = "catchup_guard";
    const string KeyOrientationSync = "orientation_sync";
    const string KeyDedicatedThread = "dedicated_thread";

    static volatile bool suppressTrace = true;
    static volatile bool catchUpGuard = true;
    static volatile bool orientationSync = true;
    static volatile bool dedicatedThread = true;

    public static bool SuppressTrace
    {
        get => suppressTrace;
        set => suppressTrace = value;
    }

    public static bool CatchUpGuard
    {
        get => catchUpGuard;
        set => catchUpGuard = value;
    }

    public static bool OrientationSync
    {
        get => orientationSync;
        set => orientationSync = value;
    }

    public static bool DedicatedGameThread
    {
        get => dedicatedThread;
        set => dedicatedThread = value;
    }

    public static void Load(Context context)
    {
        if (context == null) return;
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            if (prefs == null) return;
            suppressTrace = prefs.GetBoolean(KeySuppressTrace, true);
            catchUpGuard = prefs.GetBoolean(KeyCatchUpGuard, true);
            orientationSync = prefs.GetBoolean(KeyOrientationSync, true);
            dedicatedThread = prefs.GetBoolean(KeyDedicatedThread, true);
        }
        catch
        {
        }
    }

    public static void Save(Context context)
    {
        if (context == null) return;
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            prefs?.Edit()
                .PutBoolean(KeySuppressTrace, suppressTrace)
                .PutBoolean(KeyCatchUpGuard, catchUpGuard)
                .PutBoolean(KeyOrientationSync, orientationSync)
                .PutBoolean(KeyDedicatedThread, dedicatedThread)
                .Apply();
        }
        catch
        {
        }
    }
}

/// <summary>
/// 真实游戏绘制帧计数：由 MonoGame Game.DoDraw 的 Harmony 后置钩子累加，
/// 不再依赖 Choreographer 的 UI 线程回调（独立渲染线程下 UI 刷新率不等于游戏帧率）。
/// </summary>
internal static class FrameStats
{
    static long drawFrames;
    static long lastSampleTimeMs;
    static long lastSampleFrames;
    static int fpsHookActive;

    public static bool DrawHookActive => Volatile.Read(ref fpsHookActive) != 0;

    internal static void MarkHookActive() => Volatile.Write(ref fpsHookActive, 1);

    public static void RecordDraw() => Interlocked.Increment(ref drawFrames);

    public static long CurrentDrawCount => Interlocked.Read(ref drawFrames);

    public static void ResetBaseline()
    {
        lastSampleFrames = CurrentDrawCount;
        lastSampleTimeMs = Android.OS.SystemClock.ElapsedRealtime();
    }

    /// <summary>返回自上次调用以来的平均 FPS；调用间隔不到 0.8 秒时返回 null（保持上一次显示）。</summary>
    public static int? SampleFps()
    {
        var now = Android.OS.SystemClock.ElapsedRealtime();
        var frames = CurrentDrawCount;
        if (lastSampleTimeMs == 0)
        {
            lastSampleTimeMs = now;
            lastSampleFrames = frames;
            return null;
        }

        var dt = now - lastSampleTimeMs;
        if (dt < 800)
            return null;

        var delta = frames - lastSampleFrames;
        lastSampleFrames = frames;
        lastSampleTimeMs = now;
        if (delta <= 0)
            return 0;
        return (int)Math.Round(delta * 1000.0 / dt);
    }
}
