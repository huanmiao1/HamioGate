using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace SMAPIGameLoader.Lan;

internal sealed class LanPeer
{
    public uint PeerId { get; set; }
    public string Ip { get; set; } = "";
    public string Hostname { get; set; } = "";
    public bool IsPublicServer { get; set; }
    public bool HasOpenConn { get; set; }
    public bool IsRelayConn { get; set; }
}

internal sealed class LanSnapshot
{
    public bool Running { get; set; }
    public string MyIp { get; set; } = "";
    public uint MyPeerId { get; set; }
    public string MyHostname { get; set; } = "";
    public string DevName { get; set; } = "";
    public bool TunReady { get; set; }
    public string TunError { get; set; } = "";
    public string Error { get; set; } = "";
    public List<LanPeer> Peers { get; } = new();

    public IEnumerable<LanPeer> PublicPeers => Peers.Where(p => p.IsPublicServer);

    public bool RelayConnected => Peers.Any(p => p.IsPublicServer && p.HasOpenConn);

    /// <summary>成员只算非公共中继、非本机、且在 10.126.126.x 网段里的节点。</summary>
    public int MemberCount => Peers.Count(p => IsRoomMember(p));

    public bool HasOtherNode => Peers.Any(p => IsRoomMember(p));

    bool IsRoomMember(LanPeer p) =>
        !p.IsPublicServer && p.PeerId != MyPeerId && LanRules.IsRoomIp(p.Ip);
}

internal static class LanStatusParser
{
    public static LanSnapshot Parse(string json, string instanceName)
    {
        var snapshot = new LanSnapshot();
        if (string.IsNullOrWhiteSpace(json)) return snapshot;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // 兼容 {"map":{...}} 和 {"instance":{...}} 两种外壳
            var instance = FindInstance(root, instanceName);
            if (instance.ValueKind != JsonValueKind.Object) return snapshot;

            snapshot.Running = GetBool(instance, "running") ?? false;
            snapshot.DevName = GetString(instance, "dev_name", "devName") ?? "";
            snapshot.Error = GetString(instance, "error_msg", "errorMsg") ?? "";

            var my = Get(instance, "my_node_info", "myNodeInfo", "node_info", "nodeInfo", "my_info", "myInfo");
            if (my.ValueKind == JsonValueKind.Object)
            {
                snapshot.MyPeerId = (uint)(GetUInt(my, "peer_id", "peerId") ?? 0);
                snapshot.MyHostname = GetString(my, "hostname") ?? "";
                snapshot.MyIp = ParseIp(Get(my, "virtual_ipv4", "virtualIpv4"));
            }

            var events = Get(instance, "events");
            if (events.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in events.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    var raw = item.GetString() ?? "";
                    try
                    {
                        using var eventDoc = JsonDocument.Parse(raw);
                        if (!eventDoc.RootElement.TryGetProperty("event", out var ev)) continue;
                        if (ev.TryGetProperty("TunDeviceReady", out var ready) &&
                            ready.ValueKind == JsonValueKind.String)
                        {
                            snapshot.TunReady = true;
                            snapshot.TunError = "";
                            snapshot.DevName = ready.GetString() ?? "";
                            break;
                        }
                        else if (ev.TryGetProperty("TunDeviceError", out var error) &&
                                 error.ValueKind == JsonValueKind.String)
                        {
                            snapshot.TunReady = false;
                            snapshot.TunError = error.GetString() ?? "";
                            break;
                        }
                    }
                    catch (JsonException) { }
                }
            }

            var pairs = Get(instance, "peer_route_pairs", "peerRoutePairs");
            if (pairs.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in pairs.EnumerateArray())
                {
                    AddPeer(snapshot, Get(item, "route"), Get(item, "peer"));
                }
            }
            else
            {
                // 2.6.x 的另一种输出是 routes + peers 分开；老版本才是 peer_route_pairs。
                var routes = Get(instance, "routes");
                var peers = Get(instance, "peers");
                if (routes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var route in routes.EnumerateArray())
                    {
                        var peerId = GetUInt(route, "peer_id", "peerId") ?? 0;
                        var peer = default(JsonElement);
                        if (peers.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var candidate in peers.EnumerateArray())
                            {
                                if ((GetUInt(candidate, "peer_id", "peerId") ?? 0) == peerId)
                                {
                                    peer = candidate;
                                    break;
                                }
                            }
                        }
                        AddPeer(snapshot, route, peer);
                    }
                }

                // 有些 2.6.x 构建只给 peers、不给 routes（或 routes 为空）。
                // 之前只在 routes 循环里读 peers，结果“PC 已连上、手机列表里 0 个节点”。
                if (peers.ValueKind == JsonValueKind.Array)
                {
                    foreach (var candidate in peers.EnumerateArray())
                    {
                        var peerId = GetUInt(candidate, "peer_id", "peerId") ?? 0;
                        if (peerId != 0 && snapshot.Peers.Any(p => p.PeerId == peerId))
                            continue;
                        AddPeer(snapshot, candidate, candidate);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[Lan] status parse failed: " + ex.Message);
        }

        return snapshot;
    }


    static void AddPeer(LanSnapshot snapshot, JsonElement route, JsonElement peer)
    {
        if (route.ValueKind != JsonValueKind.Object) return;

        var node = new LanPeer
        {
            PeerId = (uint)(GetUInt(route, "peer_id", "peerId")
                ?? GetUInt(peer, "peer_id", "peerId") ?? 0),
            Hostname = GetString(route, "hostname")
                ?? GetString(peer, "hostname") ?? "",
            Ip = ParseIp(Get(route, "ipv4_addr", "ipv4Addr")),
        };

        // 2.6.x 有些版本把地址放在 peer 节点上，route 里是空的；
        // 不补这个兜底，手机就会出现“PC 能看到我、我列表里没有房主”。
        if (string.IsNullOrEmpty(node.Ip))
            node.Ip = ParseIp(Get(peer, "virtual_ipv4", "virtualIpv4",
                "ipv4_addr", "ipv4Addr"));

        var flag = Get(route, "feature_flag", "featureFlag");
        if (flag.ValueKind != JsonValueKind.Object)
            flag = Get(peer, "feature_flag", "featureFlag");
        if (flag.ValueKind == JsonValueKind.Object)
            node.IsPublicServer = GetBool(flag, "is_public_server", "isPublicServer") ?? false;

        if (peer.ValueKind == JsonValueKind.Object)
        {
            var conns = Get(peer, "conns");
            if (conns.ValueKind == JsonValueKind.Array)
            {
                foreach (var conn in conns.EnumerateArray())
                {
                    var closed = GetBool(conn, "is_closed", "isClosed") ?? false;
                    if (closed) continue;
                    node.HasOpenConn = true;
                    var tunnel = Get(conn, "tunnel");
                    var type = tunnel.ValueKind == JsonValueKind.Object
                        ? GetString(tunnel, "tunnel_type", "tunnelType") ?? ""
                        : "";
                    if (type.Contains("relay", StringComparison.OrdinalIgnoreCase))
                        node.IsRelayConn = true;
                }
            }
        }

        // 公共中继的 ipv4_addr 是 null；以前在这里被丢掉，UI 才会显示“中继未连接、0 节点”。
        if (!string.IsNullOrEmpty(node.Ip) || node.IsPublicServer || node.PeerId != 0)
            snapshot.Peers.Add(node);
    }

    static JsonElement FindInstance(JsonElement root, string instanceName)
    {
        if (root.ValueKind != JsonValueKind.Object) return default;

        var map = Get(root, "map");
        if (map.ValueKind == JsonValueKind.Object)
        {
            if (!string.IsNullOrEmpty(instanceName) && map.TryGetProperty(instanceName, out var exact))
                return exact;
            foreach (var prop in map.EnumerateObject()) return prop.Value;
        }

        foreach (var name in new[] { instanceName, LanRules.InstanceName })
        {
            if (!string.IsNullOrEmpty(name) && root.TryGetProperty(name, out var value))
                return value;
        }
        return default;
    }

    static JsonElement Get(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return default;
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value)) return value;
        }
        return default;
    }

    static string GetString(JsonElement element, params string[] names)
    {
        var value = Get(element, names);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    static uint? GetUInt(JsonElement element, params string[] names)
    {
        var value = Get(element, names);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String && uint.TryParse(value.GetString(), out var parsed))
            return parsed;
        return null;
    }

    static bool? GetBool(JsonElement element, params string[] names)
    {
        var value = Get(element, names);
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        return null;
    }

    /// <summary>
    /// protobuf 的 Ipv4Inet 经 serde 后可能是 "10.126.126.5/24"、[10,126,126,5] 或整数，
    /// 这里统一还原成点分 IPv4；解析不出来就留空，不猜测。
    /// </summary>
    static string ParseIp(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var text = element.GetString() ?? "";
            var slash = text.IndexOf('/');
            return slash > 0 ? text.Substring(0, slash) : text;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            var bytes = element.EnumerateArray()
                .Where(x => x.ValueKind == JsonValueKind.Number)
                .Select(x => (byte)x.GetInt32())
                .ToArray();
            if (bytes.Length == 4) return string.Join(".", bytes);
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            var address = Get(element, "address", "addr");
            if (address.ValueKind != JsonValueKind.Undefined && address.ValueKind != JsonValueKind.Object)
                return ParseIp(address);
            if (address.ValueKind == JsonValueKind.Object)
            {
                // {address: {addr: 123456}} 这类嵌套
                var inner = Get(address, "addr", "address");
                if (inner.ValueKind != JsonValueKind.Undefined) return ParseIp(inner);
            }
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var raw))
        {
            // 判断大小端：10.126.126.x 无论是 0x0A7E7E25 还是 0x257E7E0A，都能这样识别。
            var value = (uint)raw;
            if ((value >> 24) == 10) return $"10.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}";
            if ((value & 0xFF) == 10) return $"10.{(value >> 8) & 0xFF}.{(value >> 16) & 0xFF}.{(value >> 24) & 0xFF}";
        }

        return "";
    }
}
