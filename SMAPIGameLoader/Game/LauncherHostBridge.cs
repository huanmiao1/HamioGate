using Android.App;

namespace Launcher;

/// <summary>
/// NRT 4.5.2.6 内核的 GameActivity.ResolveHostActivity() 固定查找
/// 类型 "Launcher.SMAPIActivity, SMAPIGameLoader" 的 public static Instance 属性。
/// 这里桥接到 HamioGate 真实的 SMAPIGameLoader.SMAPIActivity 实例，
/// 内核只把它当 Android.App.Activity 使用（SetContentView / RunOnUiThread / Finish）。
/// </summary>
public sealed class SMAPIActivity
{
    public static Android.App.Activity Instance => global::SMAPIGameLoader.SMAPIActivity.Instance;
}

/// <summary>NRT 内核启动横幅可选读取的启动器构建标签（const 字段供 GetRawConstantValue 读取）。</summary>
public static class LauncherBuildInfo
{
    public const string CommitHash = "hamiogate-nrt4.5.2.6";
    public const bool IsDirty = false;
}
