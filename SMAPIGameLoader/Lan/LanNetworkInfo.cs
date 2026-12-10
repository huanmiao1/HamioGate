using Android.Content;
using Android.Net;
using Java.Net;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// 取手机当前物理网络的 IPv4，用来做“本机端口转发”的兼容地址。
/// 游戏如果把自己的 UDP socket 绑在 Wi-Fi 网卡上，直连 10.126.126.1 会绕过 VPN；
/// 这时让游戏连手机自己的 Wi-Fi IP，应用内 EasyTier 再把它转发进虚拟网络。
/// </summary>
internal static class LanNetworkInfo
{
    public static string GetLocalIpv4(Context context)
    {
        try
        {
            var manager = (ConnectivityManager)context.GetSystemService(Context.ConnectivityService);
            if (manager == null) return "";

            // VPN 建立后 ActiveNetwork 是 tun，不是 Wi-Fi；必须遍历物理网络。
            var networks = manager.GetAllNetworks();
            string fallback = "";
            foreach (var network in networks)
            {
                var capabilities = manager.GetNetworkCapabilities(network);
                if (capabilities == null) continue;
                if (capabilities.HasTransport(TransportType.Vpn)) continue;

                var ip = GetIpv4(manager, network);
                if (string.IsNullOrEmpty(ip)) continue;
                if (capabilities.HasTransport(TransportType.Wifi))
                    return ip;
                if (string.IsNullOrEmpty(fallback)) fallback = ip;
            }
            return fallback;
        }
        catch (System.Exception ex)
        {
            System.Console.WriteLine("[Lan] local ip failed: " + ex.Message);
        }
        return "";
    }

    static string GetIpv4(ConnectivityManager manager, Network network)
    {
        var properties = manager.GetLinkProperties(network);
        if (properties == null) return "";
        foreach (var link in properties.LinkAddresses)
        {
            var address = link.Address;
            if (address is Inet4Address && !address.IsLoopbackAddress)
                return address.HostAddress ?? "";
        }
        return "";
    }

    /// <summary>游戏里可填的本机地址；取不到 Wi-Fi IP 时退回 127.0.0.1。</summary>
    public static string GetGameFriendlyAddress(Context context)
    {
        var ip = GetLocalIpv4(context);
        return string.IsNullOrWhiteSpace(ip) ? "127.0.0.1" : ip;
    }
}
