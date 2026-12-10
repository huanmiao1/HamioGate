using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// 同一 Wi-Fi 下找正在监听 11010 的 EasyTier 房主（PC 端默认监听 11010）。
/// 找到后写进 peer 列表直连，完全不依赖公共中继；PC 端无需任何改动。
/// </summary>
internal static class LanDiscovery
{
    public static string[] FindHosts(string localIp, int port = 11010, int timeoutMs = 260)
    {
        if (string.IsNullOrWhiteSpace(localIp)) return Array.Empty<string>();
        if (!IsPrivate(localIp)) return Array.Empty<string>();

        var dot = localIp.LastIndexOf('.');
        if (dot <= 0) return Array.Empty<string>();
        var prefix = localIp.Substring(0, dot + 1);

        var found = new List<string>();
        var gate = new SemaphoreSlim(64);
        var tasks = new List<Task>();
        for (var i = 1; i <= 254; i++)
        {
            var ip = prefix + i;
            if (ip == localIp) continue;
            gate.Wait();
            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    using var client = new TcpClient();
                    var connect = client.ConnectAsync(ip, port);
                    var done = await Task.WhenAny(connect, Task.Delay(timeoutMs));
                    if (done == connect && client.Connected)
                        lock (found) found.Add(ip);
                }
                catch { }
                finally { gate.Release(); }
            }));
        }

        try { Task.WaitAll(tasks.ToArray(), 2500); } catch { }
        return found.OrderBy(x => x).Take(3).ToArray();
    }

    static bool IsPrivate(string ip)
    {
        if (!IPAddress.TryParse(ip, out var address)) return false;
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31);
    }
}
