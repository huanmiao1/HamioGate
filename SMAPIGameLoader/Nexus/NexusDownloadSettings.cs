using System;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Nexus;

/// <summary>下载方式：走内置浏览器，还是用 API Key 直链直接下载。</summary>
public enum NexusDownloadMode
{
    Browser = 0,
    Api = 1
}

/// <summary>下载偏好：下载方式与多线程数量。</summary>
public static class NexusDownloadSettings
{
    const string ModeKey = "hamiogate.nexus.download.mode";
    const string ThreadsKey = "hamiogate.nexus.download.threads";

    public const int MinThreads = 1;
    public const int MaxThreads = 128;
    public const int DefaultThreads = 60;

    public static NexusDownloadMode Mode
    {
        get => Preferences.Get(ModeKey, (int)NexusDownloadMode.Browser) ==
               (int)NexusDownloadMode.Api
            ? NexusDownloadMode.Api
            : NexusDownloadMode.Browser;
        set => Preferences.Set(ModeKey, (int)value);
    }

    public static int Threads
    {
        get => Math.Clamp(Preferences.Get(ThreadsKey, DefaultThreads),
            MinThreads, MaxThreads);
        set => Preferences.Set(ThreadsKey, Math.Clamp(value, MinThreads, MaxThreads));
    }

    /// <summary>
    /// 有 Key 且值得尝试直链：已验证 Premium，或上次只是网络失败（此时 Key 可能有效）。
    /// 真正的权限在下载时由 Nexus 判定，失败会回退浏览器，避免本地缓存状态把用户挡在门外。
    /// </summary>
    public static bool ApiReady => NexusApiKeyStore.CanUseApiDownload;
}
