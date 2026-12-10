using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Lan;

/// <summary>
/// 手机对手机的 EasyTier 数据面自检。
/// 房主在 10.126.126.1:24643 开一个 UDP echo（24642 留给星露谷），
/// 加入者往这个地址发一个包并等待回包。它不依赖游戏，能单独判断
/// “房间显示 Connected” 到底是控制面通，还是 TUN 数据面也真的通。
/// </summary>
internal static class LanSelfTest
{
    public const int Port = 24643;
    const string Magic = "HAMIOGATE-SELFTEST";

    static UdpClient _server;
    static CancellationTokenSource _cancel;
    static Task _loop;
    static readonly object Sync = new();

    public static bool IsRunning { get; private set; }
    public static string LastMessage { get; private set; } = "未开启";

    public static string StartHost()
    {
        lock (Sync)
        {
            if (IsRunning) return LastMessage;
            try
            {
                var server = new UdpClient(AddressFamily.InterNetwork);
                server.Client.Bind(new IPEndPoint(IPAddress.Parse(LanRules.HostIp), Port));
                _server = server;
                _cancel = new CancellationTokenSource();
                IsRunning = true;
                LastMessage = "房主自检服务已开启：" + LanRules.HostIp + ":" + Port;
                _loop = Task.Run(() => ServerLoop(server, _cancel.Token));
                return LastMessage;
            }
            catch (Exception ex)
            {
                LastMessage = "自检服务启动失败：" + ex.Message;
                return LastMessage;
            }
        }
    }

    public static void Stop()
    {
        lock (Sync)
        {
            try { _cancel?.Cancel(); } catch { }
            try { _server?.Dispose(); } catch { }
            _server = null;
            _cancel = null;
            _loop = null;
            IsRunning = false;
            LastMessage = "未开启";
        }
    }

    static async Task ServerLoop(UdpClient server, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await server.ReceiveAsync();
            }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) break;
                LastMessage = "自检服务收包失败：" + ex.Message;
                continue;
            }

            try
            {
                var text = Encoding.UTF8.GetString(result.Buffer);
                if (text == Magic)
                {
                    var reply = Encoding.UTF8.GetBytes(Magic + "-OK");
                    await server.SendAsync(reply, reply.Length, result.RemoteEndPoint);
                    LastMessage = "已收到 " + result.RemoteEndPoint + " 的自检包";
                }
            }
            catch (Exception ex)
            {
                LastMessage = "自检服务回包失败：" + ex.Message;
            }
        }
        IsRunning = false;
    }

    /// <summary>加入者调用。成功返回 null，失败返回原因。</summary>
    public static string ProbeGuest(int timeoutMs = 1800)
    {
        try
        {
            using var client = new UdpClient(AddressFamily.InterNetwork);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            client.Client.ReceiveTimeout = timeoutMs;
            var payload = Encoding.UTF8.GetBytes(Magic);
            var target = new IPEndPoint(IPAddress.Parse(LanRules.HostIp), Port);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            client.Send(payload, payload.Length, target);

            IPEndPoint remote = null;
            var reply = client.Receive(ref remote);
            sw.Stop();
            var text = Encoding.UTF8.GetString(reply);
            if (text == Magic + "-OK")
            {
                LastMessage = "自检通过：房主回包 " + sw.ElapsedMilliseconds + " ms";
                return null;
            }
            LastMessage = "收到未知回包：" + text;
            return LastMessage;
        }
        catch (SocketException ex)
        {
            LastMessage = "自检失败：" + ex.SocketErrorCode + "（" + ex.Message + "）";
            return LastMessage;
        }
        catch (Exception ex)
        {
            LastMessage = "自检失败：" + ex.Message;
            return LastMessage;
        }
    }
}
