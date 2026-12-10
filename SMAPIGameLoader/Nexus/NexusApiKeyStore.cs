using System;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Nexus;

/// <summary>
/// Nexus API Key 只保存在本机。优先 SecureStorage，失败时回退到普通偏好，
/// 保证在没有 Keystore 的设备上也能下载。
/// 另外缓存一次校验结果（是否有效、是否 Premium、账号名），
/// 下载管理页和内置浏览器据此决定走 API 直链还是普通网页下载。
/// </summary>
internal static class NexusApiKeyStore
{
    const string SecureKey = "hamiogate.nexus.api_key";
    const string FallbackKey = "hamiogate.nexus.api_key.fallback";
    const string ValidFlagKey = "hamiogate.nexus.api_key.valid";
    const string PremiumFlagKey = "hamiogate.nexus.api_key.premium";
    const string UserNameKey = "hamiogate.nexus.api_key.user";
    const string CheckedAtKey = "hamiogate.nexus.api_key.checked_at";
    const string NetworkErrorKey = "hamiogate.nexus.api_key.network_error";
    const string LastErrorKey = "hamiogate.nexus.api_key.last_error";

    public static async Task<string> GetAsync()
    {
        try
        {
            var secure = await SecureStorage.GetAsync(SecureKey);
            if (!string.IsNullOrWhiteSpace(secure)) return secure.Trim();
        }
        catch (Exception) { }

        return (Preferences.Get(FallbackKey, "") ?? "").Trim();
    }

    public static async Task SaveAsync(string key)
    {
        key = (key ?? "").Trim();
        Preferences.Set(FallbackKey, key);
        try
        {
            await SecureStorage.SetAsync(SecureKey, key);
        }
        catch (Exception) { }
    }

    public static void Clear()
    {
        try { SecureStorage.Remove(SecureKey); } catch (Exception) { }
        Preferences.Remove(FallbackKey);
        ClearStatus();
    }

    /// <summary>本地缓存的 Key（同步读取，仅用于界面状态判断）。</summary>
    public static string CachedKey => (Preferences.Get(FallbackKey, "") ?? "").Trim();

    /// <summary>上次校验是否通过，且本地还存着 Key。</summary>
    public static bool IsVerified =>
        !string.IsNullOrWhiteSpace(CachedKey) && Preferences.Get(ValidFlagKey, false);

    public static bool IsPremium => Preferences.Get(PremiumFlagKey, false);

    public static string UserName => Preferences.Get(UserNameKey, "") ?? "";

    public static void SaveStatus(NexusKeyValidation result)
    {
        var valid = result != null && result.Valid;
        Preferences.Set(ValidFlagKey, valid);
        Preferences.Set(PremiumFlagKey, valid && result.Premium);
        Preferences.Set(UserNameKey, valid ? (result.UserName ?? "") : "");
        Preferences.Set(CheckedAtKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        // 网络失败和“Key 被拒绝”要区分：前者说明 Key 可能没问题，下载时仍值得先试一次。
        Preferences.Set(NetworkErrorKey, result != null && result.NetworkError && !valid);
        Preferences.Set(LastErrorKey, valid ? "" : (result?.Message ?? ""));
    }

    /// <summary>上次校验失败是因为网络没通（不是 Key 被拒绝）。</summary>
    public static bool LastNetworkError => Preferences.Get(NetworkErrorKey, false);

    public static string LastError => Preferences.Get(LastErrorKey, "") ?? "";

    /// <summary>有 Key，并且（验证通过且 Premium，或上次只是网络失败）。</summary>
    public static bool CanUseApiDownload =>
        !string.IsNullOrWhiteSpace(CachedKey) &&
        ((IsVerified && IsPremium) || LastNetworkError);

    /// <summary>直链获取成功 = Key 有效且具备 Premium 下载权限，刷新本地缓存状态。</summary>
    public static void MarkVerifiedPremium()
    {
        Preferences.Set(ValidFlagKey, true);
        Preferences.Set(PremiumFlagKey, true);
        Preferences.Set(NetworkErrorKey, false);
        Preferences.Set(LastErrorKey, "");
        Preferences.Set(CheckedAtKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    public static void ClearStatus()
    {
        Preferences.Set(ValidFlagKey, false);
        Preferences.Set(PremiumFlagKey, false);
        Preferences.Remove(UserNameKey);
        Preferences.Remove(CheckedAtKey);
        Preferences.Set(NetworkErrorKey, false);
        Preferences.Remove(LastErrorKey);
    }
}
