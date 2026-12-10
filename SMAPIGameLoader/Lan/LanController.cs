using Android.Content;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SMAPIGameLoader.Lan;

internal enum LanState
{
    Idle,
    Starting,
    Running,
    Connected,
    Error
}

internal enum LanRole
{
    Guest = 0,
    Host = 1
}

internal sealed class LanMember
{
    public string Ip = "";
    public string Hostname = "";
    public uint PeerId;
    public bool IsSelf;
    public bool IsHost;
    public bool Connected;

    public string RoleText => IsHost ? "房主" : IsSelf ? "本机" : "成员";
}

/// <summary>
/// 房间状态机：启动 VpnService → 轮询 EasyTier 状态 → 判定中继/成员/IP 冲突。
/// 手机对手机：创建房间的人固定 10.126.126.1，同时负责在游戏里开世界；
/// 加入者从 10.126.126.2 顺序尝试到 .254。UI 只读这里的状态。
/// </summary>
internal static class LanController
{
    static readonly object Sync = new();
    static Timer _poller;
    static DateTime _startedAt;
    static int _conflictRetries;
    static List<LanMember> _members = new();

    public static LanState State { get; private set; } = LanState.Idle;
    public static LanRole Role { get; private set; } = LanRole.Guest;
    public static string Room { get; private set; } = "";
    public static string Secret { get; private set; } = "";
    public static string Ip { get; private set; } = "";
    public static string Hostname { get; private set; } = "";

    /// <summary>加入者填的房主地址（走直连，不依赖公共中继）；空表示仅用公共中继。</summary>
    public static string HostAddress { get; private set; } = "";
    public static bool RelayConnected { get; private set; }
    public static string TunName { get; private set; } = "";
    public static bool TunReady { get; private set; }
    public static string TunError { get; private set; } = "";
    public static string Error { get; private set; } = "";

    /// <summary>最近一次 EasyTier 状态快照，用于“复制联机诊断”，不做推断。</summary>
    public static string LastSnapshotJson { get; private set; } = "";
    public static int LastPeerCount { get; private set; }
    public static int LastMemberCount { get; private set; }

    /// <summary>本次实际写入配置的中继（域名已解析成 IP）。</summary>
    public static string[] RelayPeers { get; private set; } = Array.Empty<string>();

    /// <summary>加入时自动扫到的同网段 EasyTier 节点。</summary>
    public static string[] DiscoveredHosts { get; private set; } = Array.Empty<string>();

    /// <summary>本机物理网卡 IPv4，仅用于诊断信息，不参与数据转发。</summary>
    public static string LocalWifiIp { get; private set; } = "";
    /// <summary>24642 实际绑定地址的可读描述，给 UI 和诊断用。</summary>
    public static string GamePortText { get; private set; } = "";

    public static string HostIp => LanRules.HostIp;
    public static bool IsHost => Role == LanRole.Host;
    public static bool LocalGameHost { get; private set; }
    public static IReadOnlyList<LanMember> Members => _members;
    public static int MembersCount => _members.Count;
    public static int GuestCount => _members.Count(m => !m.IsSelf);
    public static string InviteText => string.IsNullOrEmpty(Room)
        ? ""
        : "房间名：" + Room + "　密码：" + Secret;
    public static string MemberIpsText => string.Join("\n",
        _members.Where(m => !string.IsNullOrEmpty(m.Ip)).Select(m => m.Ip));

    public static event Action Changed;

    public static bool InRoom => State != LanState.Idle;

    public static void Start(Context context, string room, string secret, string hostname,
        bool createRoom, string hostAddress = "")
    {
        lock (Sync)
        {
            if (InRoom) return;

            var saved = LanRoomStore.Load();
            var ip = createRoom
                ? LanRules.HostIp
                : (LanRules.IsGuestIp(saved.Ip) && saved.Room == room
                    ? saved.Ip
                    : "10.126.126.2");

            Role = createRoom ? LanRole.Host : LanRole.Guest;
            Room = room;
            Secret = secret ?? "";
            Hostname = hostname;
            // 手机端这版把“创建房间的人”和“开世界的人”合并，少一个变量。
            LocalGameHost = createRoom;
            LanRoomStore.LocalGameHost = createRoom;
            HostAddress = createRoom ? "" : (hostAddress ?? "").Trim();
            DiscoveredHosts = Array.Empty<string>();

            // 手机对手机默认走 EasyTier 公共节点；同一 Wi-Fi 可手填房主局域网 IP。
            // 中继域名解析放到 VpnService 后台线程里做，避免点“创建/加入”时卡 UI。
            RelayPeers = Array.Empty<string>();
            LanRoomStore.SaveDirectPeer(HostAddress);
            Ip = ip;
            _members = new List<LanMember>();
            RelayConnected = false;
            Error = "";
            _conflictRetries = 0;
            _startedAt = DateTime.UtcNow;
            State = LanState.Starting;

            LanRoomStore.SaveActive(room, Secret, hostname, ip, true, createRoom);
            StartService(context, ip, room, Secret, hostname, createRoom);
        }
        Raise();
        StartPolling(context.ApplicationContext);
    }

    /// <summary>进程重启后如果还有未退出的房间，自动恢复并重新拉起服务。</summary>
    public static void RestoreIfActive(Context context)
    {
        if (!LanRoomStore.Active) return;
        var saved = LanRoomStore.Load();
        if (string.IsNullOrWhiteSpace(saved.Room) || !LanRules.IsValidRoomName(saved.Room))
            return;

        lock (Sync)
        {
            if (State != LanState.Idle) return;
            var host = LanRoomStore.IsHost || saved.Ip == LanRules.HostIp;
            Role = host ? LanRole.Host : LanRole.Guest;
            Room = saved.Room;
            Secret = saved.Secret ?? "";
            Hostname = saved.Hostname;
            Ip = host ? LanRules.HostIp
                : LanRules.IsGuestIp(saved.Ip) ? saved.Ip : "10.126.126.2";
            HostAddress = "";
            // 手机端固定：房主就是游戏主机，加入者只负责进游戏。
            LocalGameHost = host;
            LanRoomStore.LocalGameHost = host;
            _members = new List<LanMember>();
            State = LanState.Starting;
            Error = "";
            _startedAt = DateTime.UtcNow;
            StartService(context, Ip, saved.Room, Secret, saved.Hostname, host);
        }
        Raise();
        StartPolling(context.ApplicationContext);
    }

    public static void Stop(Context context)
    {
        lock (Sync)
        {
            LanVpnService.RequestStop(context);
            Reset();
        }
        Raise();
    }

    /// <summary>
    /// 兼容旧调用：手机版固定“房主=游戏主机”，正常流程不需要手动切换。
    /// </summary>
    public static void SetLocalGameHost(Context context, bool value)
    {
        lock (Sync)
        {
            LocalGameHost = value;
            LanRoomStore.LocalGameHost = value;
        }
        Raise();
    }

    static void Reset()
    {
        LanSelfTest.Stop();
        _poller?.Dispose();
        _poller = null;
        State = LanState.Idle;
        Role = LanRole.Guest;
        Room = "";
        Secret = "";
        Ip = "";
        Hostname = "";
        HostAddress = "";
        DiscoveredHosts = Array.Empty<string>();
        _members = new List<LanMember>();
        RelayConnected = false;
        TunReady = false;
        TunError = "";
        Error = "";
    }

    static void StartService(Context context, string ip, string room, string secret,
        string host, bool isHost)
    {
        var intent = new Intent(context, typeof(LanVpnService));
        intent.SetAction(LanVpnService.ActionStart);
        intent.PutExtra(LanVpnService.ExtraIp, ip);
        intent.PutExtra(LanVpnService.ExtraRoom, room);
        intent.PutExtra(LanVpnService.ExtraSecret, secret);
        intent.PutExtra(LanVpnService.ExtraHost, host);
        intent.PutExtra(LanVpnService.ExtraIsHost, isHost);
        intent.PutExtra(LanVpnService.ExtraDirect, HostAddress);
        // 用户明确不要后台常驻通知：不用前台服务，直接以前台 Activity 为宿主启动。
        // 联机时游戏/LAN 页面保持在前台，服务随进程存活；切到后台后由系统回收。
        context.StartService(intent);
    }

    static void StartPolling(Context context)
    {
        _poller?.Dispose();
        _poller = new Timer(_ => Poll(context), null, 900, 1500);
    }

    static void Poll(Context context)
    {
        try
        {
            if (State == LanState.Idle) return;

            var json = EasyTierNative.CollectInfos();
            var snapshot = LanStatusParser.Parse(json, LanRules.InstanceName);
            LastSnapshotJson = json ?? "";
            LastPeerCount = snapshot.Peers.Count;
            LastMemberCount = snapshot.MemberCount;

            lock (Sync)
            {
                if (State == LanState.Idle) return;

                if (!string.IsNullOrWhiteSpace(snapshot.MyIp) &&
                    LanRules.IsRoomIp(snapshot.MyIp))
                {
                    Ip = snapshot.MyIp;
                    LanRoomStore.SaveActive(Room, Secret, Hostname, Ip, true, IsHost);
                }

                RelayConnected = snapshot.RelayConnected;
                // EasyTier 的事件日志只保留最近 20 条，TunDeviceReady 很快会被
                // 后续的 peer/conn 事件挤出去，导致 UI 从“已挂载”退回“等待挂载”。
                // 挂载成功是不可逆状态，这里必须latch住。
                if (snapshot.TunReady)
                {
                    TunReady = true;
                    TunError = "";
                    if (!string.IsNullOrEmpty(snapshot.DevName)) TunName = snapshot.DevName;
                }
                else if (!string.IsNullOrEmpty(snapshot.TunError) && !TunReady)
                {
                    TunError = snapshot.TunError;
                }
                _members = BuildMembers(snapshot);
                if (string.IsNullOrEmpty(LocalWifiIp))
                    LocalWifiIp = LanNetworkInfo.GetLocalIpv4(context);
                GamePortText = "UDP 24642（星露谷直接监听）";
                // 手机对手机走纯 TUN：游戏监听 0.0.0.0:24642 时，虚拟 IP 的
                // 24642 由游戏自己接；不再做绑定 .1:24642 的本地桥接。

                // IP 冲突：自己的地址出现在别的节点上，立即处理。
                var conflict = snapshot.Peers.FirstOrDefault(p =>
                    p.PeerId != snapshot.MyPeerId && !string.IsNullOrEmpty(p.Ip) &&
                    p.Ip == Ip);
                if (conflict != null)
                {
                    if (IsHost)
                    {
                        State = LanState.Error;
                        Error = "房主 IP " + LanRules.HostIp +
                                " 已被占用。请让对方退出后重试，或换一个房间名。";
                        return;
                    }

                    var newIp = LanRules.NextGuestIp(Ip);
                    if (_conflictRetries < 253 && !string.IsNullOrEmpty(newIp))
                    {
                        _conflictRetries++;
                        Console.WriteLine($"[Lan] IP conflict {Ip}, switching to {newIp}");
                        Ip = newIp;
                        Error = "虚拟 IP " + conflict.Ip + " 已被占用，正在换到 " + newIp + " 重新加入…";
                        LanRoomStore.SaveActive(Room, Secret, Hostname, Ip, true, false);
                        StartService(context, Ip, Room, Secret, Hostname, false);
                        return;
                    }

                    State = LanState.Error;
                    Error = "虚拟 IP 已从 .2 顺序试到 .254，仍然冲突。请退出房间后重试。";
                    return;
                }

                if (!snapshot.Running)
                {
                    if (State == LanState.Starting && (DateTime.UtcNow - _startedAt).TotalSeconds > 30)
                    {
                        State = LanState.Error;
                        Error = "EasyTier 实例没有运行起来，请退出后重试，或检查 VPN 权限。";
                    }
                    return;
                }

                if (!string.IsNullOrWhiteSpace(snapshot.Error))
                {
                    State = LanState.Error;
                    Error = "EasyTier 报错：" + snapshot.Error;
                    return;
                }

                var otherMembers = _members.Count(m => !m.IsSelf);
                if (IsHost)
                {
                    // 房主一个人也是合法房间，不能因为没有加入者就报错。
                    State = otherMembers > 0 ? LanState.Connected : LanState.Running;
                    Error = "";
                    return;
                }

                // 加入者：能看到房主/其他成员才算真正进了房间。
                if (otherMembers > 0)
                {
                    State = LanState.Connected;
                    Error = "";
                    return;
                }

                State = LanState.Running;
                if ((DateTime.UtcNow - _startedAt).TotalSeconds > 30)
                {
                    State = LanState.Error;
                    if (!string.IsNullOrWhiteSpace(HostAddress))
                    {
                        Error = "直连房主地址 " + HostAddress +
                                " 没有连上：确认房主手机已建房，两台手机在同一 Wi-Fi，" +
                                "且路由器没开 AP 隔离。";
                    }
                    else if (RelayConnected)
                    {
                        Error = "已连上公共中继，但看不到房主：房间名或密码可能不一致，或房主还没进入房间。";
                    }
                    else
                    {
                        Error = "连不上任何公共中继，也还没和房主建立直连。";
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[Lan] poll failed: " + ex.Message);
        }
        finally
        {
            Raise();
        }
    }

    static List<LanMember> BuildMembers(LanSnapshot snapshot)
    {
        var list = new List<LanMember>();
        var myIp = !string.IsNullOrEmpty(snapshot.MyIp) && LanRules.IsRoomIp(snapshot.MyIp)
            ? snapshot.MyIp
            : Ip;

        if (!string.IsNullOrEmpty(myIp))
        {
            list.Add(new LanMember
            {
                Ip = myIp,
                Hostname = string.IsNullOrWhiteSpace(snapshot.MyHostname)
                    ? Hostname
                    : snapshot.MyHostname,
                PeerId = snapshot.MyPeerId,
                IsSelf = true,
                IsHost = IsHost || myIp == LanRules.HostIp,
                Connected = true
            });
        }

        foreach (var peer in snapshot.Peers)
        {
            if (peer.IsPublicServer) continue;
            if (string.IsNullOrEmpty(peer.Ip)) continue;
            if (!LanRules.IsRoomIp(peer.Ip)) continue;
            if (peer.PeerId != 0 && peer.PeerId == snapshot.MyPeerId) continue;
            if (peer.Ip == myIp) continue;
            if (list.Any(m => m.Ip == peer.Ip)) continue;

            list.Add(new LanMember
            {
                Ip = peer.Ip,
                Hostname = peer.Hostname ?? "",
                PeerId = peer.PeerId,
                IsSelf = false,
                IsHost = peer.Ip == LanRules.HostIp,
                Connected = peer.HasOpenConn
            });
        }

        return list
            .OrderByDescending(m => m.IsHost)
            .ThenByDescending(m => m.IsSelf)
            .ThenBy(m => IpLastOctet(m.Ip))
            .ToList();
    }

    static int IpLastOctet(string ip)
    {
        var parts = ip?.Split('.');
        return parts != null && parts.Length == 4 && int.TryParse(parts[3], out var last)
            ? last
            : 999;
    }

    public static void NotifyServiceRunning(string ip)
    {
        lock (Sync)
        {
            if (LanRules.IsRoomIp(ip)) Ip = ip;
            if (State == LanState.Idle) State = LanState.Starting;
        }
        Raise();
    }

    public static void NotifyServiceError(string message)
    {
        lock (Sync)
        {
            Error = message;
            State = LanState.Error;
        }
        Raise();
    }

    public static void NotifyServiceStopped(string reason)
    {
        lock (Sync)
        {
            _poller?.Dispose();
            _poller = null;
            State = LanState.Idle;
            Role = LanRole.Guest;
            _members = new List<LanMember>();
            RelayConnected = false;
            TunReady = false;
            TunError = "";
            Error = "";
        }
        Raise();
    }

    static void Raise() => Changed?.Invoke();
}
