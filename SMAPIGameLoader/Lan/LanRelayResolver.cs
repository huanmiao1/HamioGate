using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// EasyTier 的 Android 原生库没有 /etc/resolv.conf，域名 peer 会直接 "resolve timeout"
/// （PC 端有系统解析器所以没事）。这里先用 Android 自己的 DNS 并行解析中继域名，
/// 再把 IP 写进配置，绕开原生库的解析器；解析失败时保留原域名，不影响其他节点。
/// </summary>
internal static class LanRelayResolver
{
    static string[] _cached;
    static DateTime _cachedAt = DateTime.MinValue;

    public static string[] GetPeers()
    {
        if (_cached != null && (DateTime.UtcNow - _cachedAt).TotalMinutes < 10)
            return _cached;

        var ordered = new List<string>();
        var pending = new List<(int index, string scheme, string host, string port, Task<IPAddress[]> task)>();

        for (var i = 0; i < LanRules.PublicPeers.Length; i++)
        {
            var peer = LanRules.PublicPeers[i];
            var split = peer.IndexOf("://", StringComparison.Ordinal);
            if (split <= 0) { ordered.Add(peer); continue; }
            var scheme = peer.Substring(0, split);
            var hostPort = peer.Substring(split + 3);
            var colon = hostPort.LastIndexOf(':');
            var host = colon > 0 ? hostPort.Substring(0, colon) : hostPort;
            var port = colon > 0 ? hostPort.Substring(colon) : "";

            if (IPAddress.TryParse(host, out _)) { ordered.Add(peer); continue; }

            // wss 依赖 TLS/SNI，保域名；其余按 IP 展开。
            if (scheme.Equals("wss", StringComparison.OrdinalIgnoreCase) ||
                scheme.Equals("ws", StringComparison.OrdinalIgnoreCase))
            {
                ordered.Add(peer);
                continue;
            }

            ordered.Add(null); // 占位，解析完填回原位
            pending.Add((ordered.Count - 1, scheme, host, port, SafeResolve(host)));
        }

        if (pending.Count > 0)
        {
            try { Task.WaitAll(pending.Select(p => (Task)p.task).ToArray(), 1800); } catch { }

            foreach (var (index, scheme, host, port, task) in pending)
            {
                string[] ips = Array.Empty<string>();
                try
                {
                    if (task.IsCompletedSuccessfully)
                        ips = task.Result
                            .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            .Select(a => a.ToString())
                            .Distinct()
                            .Take(2)
                            .ToArray();
                }
                catch { }

                ordered[index] = ips.Length == 0
                    ? scheme + "://" + host + port
                    : string.Join(",", ips.Select(ip => scheme + "://" + ip + port));
            }
        }

        _cached = ordered.Where(x => !string.IsNullOrEmpty(x))
            .SelectMany(x => x.Split(','))
            .Distinct()
            .ToArray();
        _cachedAt = DateTime.UtcNow;
        return _cached;
    }

    static Task<IPAddress[]> SafeResolve(string host)
    {
        try { return Dns.GetHostAddressesAsync(host); }
        catch { return Task.FromResult(Array.Empty<IPAddress>()); }
    }
}
