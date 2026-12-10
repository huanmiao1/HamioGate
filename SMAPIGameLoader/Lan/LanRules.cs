using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// 联机房间的固定规则。房间只认 network-name / network-secret，
/// 网络房主固定 10.126.126.1，加入者使用 10.126.126.2–254。
/// PC 1.2.1 已发布，PC 加入者自己随机 .2–.253；Android 端从 .2 顺序重试。
/// </summary>
internal static class LanRules
{
    public const string HostIp = "10.126.126.1";
    public const string SubnetCidr = "10.126.126.0/24";
    public const string InstanceName = "hamiogate";
    public const int RpcPort = 15990;

    /// <summary>和 PC 端一致的公共中继，按顺序尝试，WSS 兜底封 11010 的网络。</summary>
    public static readonly string[] PublicPeers =
    {
        // 与 HarvestGate PC 端 src/lib/easytier.js 的 PUBLIC_PEERS 完全一致。
        // PC 端注释明确：public.easytier.top / public.easytier.cn 在 2026 年末已解析失败，
        // 所以这里不再放官方域名，避免手机端多一次必然失败的 DNS。
        "tcp://easytier.weiai.org.cn:11010",
        "tcp://et1.fuis.top:11010",
        "tcp://225284.xyz:11010",
        "tcp://183.230.36.171:11010",
        "udp://us01.225284.xyz:11010",
        "wss://et.chinokou.cn",
    };

    /// <summary>把“房主局域网/公网地址”展开成 EasyTier peer 列表；空表示不启用直连。</summary>
    public static string[] DirectPeerUris(string direct)
    {
        var list = new List<string>();
        var value = (direct ?? "").Trim();
        if (value.Length == 0) return Array.Empty<string>();

        // 支持 "ip1,ip2" 这种自动发现结果；逐项展开。
        if (value.Contains(','))
        {
            foreach (var part in value.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var uri in DirectPeerUris(part))
                    list.Add(uri);
            }
            return list.Distinct().ToArray();
        }

        if (value.Contains("://"))
        {
            list.Add(value);
            return list.ToArray();
        }

        var port = 11010;
        var host = value;
        var colon = value.LastIndexOf(':');
        if (colon > 0 && int.TryParse(value.Substring(colon + 1), out var parsed) && parsed > 0 && parsed <= 65535)
        {
            port = parsed;
            host = value.Substring(0, colon);
        }

        list.Add("tcp://" + host + ":" + port);
        list.Add("udp://" + host + ":" + port);
        return list.ToArray();
    }

    public static bool IsValidDirectPeer(string value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return true;
        if (v.Length > 96) return false;
        return !v.Any(char.IsWhiteSpace);
    }

    public static bool IsValidRoomName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value;
        if (v.Length < 1 || v.Length > 64) return false;
        return !v.Any(char.IsWhiteSpace);
    }

    public static bool IsValidSecret(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        if (value.Length < 6 || value.Length > 64) return false;
        return !value.Any(char.IsWhiteSpace);
    }

    public static bool IsValidHostname(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Length < 1 || value.Length > 32) return false;
        return !value.Any(char.IsWhiteSpace);
    }

    /// <summary>加入者随机取 10.126.126.2 – 10.126.126.254，绝不使用 .0/.1/.255。</summary>
    public static string RandomGuestIp(int? exclude = null)
    {
        var random = new Random(unchecked(Environment.TickCount * 31 + Guid.NewGuid().GetHashCode()));
        for (var i = 0; i < 32; i++)
        {
            var last = random.Next(2, 255);
            if (exclude.HasValue && last == exclude.Value) continue;
            return "10.126.126." + last;
        }
        return "10.126.126." + (exclude.GetValueOrDefault(0) % 253 + 2);
    }

    /// <summary>
    /// Android 端按 .2 → .254 顺序尝试；冲突时下一个，最多 253 次。
    /// PC 端不读这个值，仍使用它自己已发布的随机 .2–.253。
    /// </summary>
    public static string NextGuestIp(string current)
    {
        if (!IPAddress.TryParse(current ?? "", out var address) ||
            !IsGuestIp(current))
            return "10.126.126.2";

        var last = address.GetAddressBytes()[3];
        return last >= 254 ? "" : "10.126.126." + (last + 1);
    }

    public static bool IsHostIp(string ip) => ip == HostIp;

    public static bool IsRoomIp(string ip) => IsHostIp(ip) || IsGuestIp(ip);

    public static bool IsGuestIp(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        var parts = ip.Split('.');
        if (parts.Length != 4) return false;
        if (parts[0] != "10" || parts[1] != "126" || parts[2] != "126") return false;
        return int.TryParse(parts[3], out var last) && last >= 2 && last <= 254;
    }

    /// <summary>PC 的邀请文本：房间名：xxx　密码：yyy，支持冒号/空格的中英文混排。</summary>
    public static bool TryParseInvite(string text, out string room, out string secret)
    {
        room = "";
        secret = "";
        if (string.IsNullOrWhiteSpace(text)) return false;

        var roomMatch = Regex.Match(text, @"房间名\s*[:：]\s*(\S+)");
        var secretMatch = Regex.Match(text, @"(?:密码|口令|secret)\s*[:：]\s*(\S+)",
            RegexOptions.IgnoreCase);

        if (!roomMatch.Success || !secretMatch.Success) return false;
        room = roomMatch.Groups[1].Value.Trim();
        secret = secretMatch.Groups[1].Value.Trim();
        return IsValidRoomName(room) && IsValidSecret(secret);
    }
}
