using System;
using System.Text;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// 生成手机端 EasyTier 配置（TOML）。
/// 房间身份只有 network_name / network_secret，hostname 只用于显示。
/// </summary>
internal static class LanConfigBuilder
{
    public static string Build(string ip, string room, string secret, string hostname,
        string instanceId, bool isHost = false, bool hostForward = false, string localIp = "",
        string directPeer = "")
    {
        var sb = new StringBuilder();
        sb.AppendLine("# HamioGate 手机对手机联机");
        sb.AppendLine("instance_name = \"" + LanRules.InstanceName + "\"");
        sb.AppendLine("instance_id = \"" + Escape(instanceId) + "\"");
        sb.AppendLine("hostname = \"" + Escape(hostname) + "\"");
        sb.AppendLine("ipv4 = \"" + Escape(ip) + "/24\"");
        // 静态地址，明确关闭 DHCP（顶层配置，不是 [flags]）。
        sb.AppendLine("dhcp = false");
        // 两台手机都监听 11010，才能直连/NAT 打洞，不只依赖公共中继。
        sb.AppendLine("listeners = [\"tcp://0.0.0.0:11010\", \"udp://0.0.0.0:11010\"]");
        sb.AppendLine();
        sb.AppendLine("[network_identity]");
        sb.AppendLine("network_name = \"" + Escape(room) + "\"");
        sb.AppendLine("network_secret = \"" + Escape(secret) + "\"");
        sb.AppendLine();

        // 直连房主优先：同一 Wi-Fi 下不依赖公共中继，中继被封也能进房间。
        foreach (var peer in LanRules.DirectPeerUris(directPeer))
        {
            sb.AppendLine("[[peer]]");
            sb.AppendLine("uri = \"" + Escape(peer) + "\"");
        }

        foreach (var peer in LanRelayResolver.GetPeers())
        {
            sb.AppendLine("[[peer]]");
            sb.AppendLine("uri = \"" + Escape(peer) + "\"");
        }

        // 纯 TUN 模式：不配置 port_forward，避免和游戏自己绑定 24642 冲突。
        // 游戏统一填房主虚拟 IP（10.126.126.1）。
        sb.AppendLine();
        sb.AppendLine("[flags]");
        // 静态 IP、无 DHCP、禁用 IPv6；TUN 由 VpnService 创建。
        sb.AppendLine("enable_ipv6 = false");
        sb.AppendLine("no_tun = false");
        sb.AppendLine("default_protocol = \"tcp\"");
        sb.AppendLine("enable_encryption = true");
        sb.AppendLine("mtu = 1300");
        sb.AppendLine("latency_first = false");
        sb.AppendLine("accept_dns = false");
        // Android 上不允许 SO_BINDTODEVICE，交给系统路由。
        sb.AppendLine("bind_device = false");
        sb.AppendLine("relay_network_whitelist = \"*\"");
        return sb.ToString();
    }

    static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
