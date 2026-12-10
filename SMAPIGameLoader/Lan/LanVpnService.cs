using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net;
using Android.OS;
using System;
using System.Linq;
using System.Threading;

using SMAPIGameLoader.Launcher;
namespace SMAPIGameLoader.Lan;

/// <summary>
/// 真正的 TUN 承载：Android VpnService 建 TUN，再把 fd 交给 EasyTier core。
/// 没有 TUN 就没有联机（--no-tun 只能做诊断，这里不使用）。
/// </summary>
[Service(
    Name = "io.hamiogate.gameloader.LanVpnService",
    Permission = "android.permission.BIND_VPN_SERVICE",
    Exported = false)]
[IntentFilter(new[] { "android.net.VpnService" })]
public class LanVpnService : VpnService
{
    public const string ActionStart = "io.hamiogate.lan.START";
    public const string ActionStop = "io.hamiogate.lan.STOP";
    public const string ExtraIp = "lan_ip";
    public const string ExtraRoom = "lan_room";
    public const string ExtraSecret = "lan_secret";
    public const string ExtraHost = "lan_host";
    public const string ExtraIsHost = "lan_is_host";
    public const string ExtraDirect = "lan_direct";

    const string ChannelId = "lan_room";
    const int NotificationId = 4201;

    static readonly object Gate = new();
    static LanVpnService _instance;

    ParcelFileDescriptor _tun;
    ParcelFileDescriptor _tunDup;
    ConnectivityManager.NetworkCallback _networkCallback;
    Timer _reconnectTimer;
    bool _running;
    string _ip = "";
    string _room = "";
    string _secret = "";
    string _host = "";
    bool _isHost;
    bool _hostForwardActive;

    public static bool IsRunning { get; private set; }
    public static string LastError { get; private set; } = "";
    public static int TunFdValue => _instance?._tun?.Fd ?? -1;

    public override void OnCreate()
    {
        base.OnCreate();
        _instance = this;
        ClearLegacyNotification();
    }

    public override StartCommandResult OnStartCommand(Intent intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == ActionStop)
        {
            StopRoom("已退出房间");
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        var ip = intent?.GetStringExtra(ExtraIp);
        var room = intent?.GetStringExtra(ExtraRoom);
        var secret = intent?.GetStringExtra(ExtraSecret);
        var host = intent?.GetStringExtra(ExtraHost);
        var isHost = intent?.GetBooleanExtra(ExtraIsHost, false) ?? false;
        var directPeer = intent?.GetStringExtra(ExtraDirect) ?? "";

        // 进程被杀后系统重启服务：从本地保存的房间信息恢复。
        if (string.IsNullOrWhiteSpace(room))
        {
            var saved = LanRoomStore.Load();
            if (!LanRoomStore.Active || string.IsNullOrWhiteSpace(saved.Room))
            {
                StopSelf();
                return StartCommandResult.NotSticky;
            }
            ip = saved.Ip;
            room = saved.Room;
            secret = saved.Secret;
            host = saved.Hostname;
            isHost = LanRoomStore.IsHost || saved.Ip == LanRules.HostIp;
        }

        // 网络房主固定 .1；加入者从 .2 起，冲突时由 LanController 顺序换到 .254。
        if (isHost)
            ip = LanRules.HostIp;
        else if (!LanRules.IsGuestIp(ip))
            ip = "10.126.126.2";

        LanRoomStore.SaveDirectPeer(directPeer);
        StartForegroundSafely(room, ip);

        if (_running && ip == _ip && room == _room && secret == _secret &&
            isHost == _isHost)
            return StartCommandResult.Sticky;

        _ip = ip;
        _room = room;
        _secret = secret;
        _host = host;
        _isHost = isHost;
        _ = System.Threading.Tasks.Task.Run(() => Connect(ip, room, secret, host, false, isHost, false));
        return StartCommandResult.Sticky;
    }

    void StartForegroundSafely(string room, string ip)
    {
        // 不再把服务提到前台：用户不要通知栏里的“手机联机”常驻提示。
        // 联机期间由前台的游戏/LAN 页面托住进程；离开前台后由系统回收。
    }

    void ClearLegacyNotification()
    {
        try
        {
            var manager = (NotificationManager)GetSystemService(NotificationService);
            if (manager == null) return;
            manager.Cancel(NotificationId);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                manager.DeleteNotificationChannel(ChannelId);
        }
        catch
        {
            // 清理旧版通知失败不影响联机。
        }
    }

    Notification BuildNotification(string room, string ip, string text)
    {
        var open = new Intent(this, typeof(LanRoomActivity));
        open.AddFlags(ActivityFlags.SingleTop);
        var pending = PendingIntent.GetActivity(this, 0, open,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        return new Notification.Builder(this, ChannelId)
            .SetContentTitle("手机联机：" + (string.IsNullOrEmpty(room) ? "-" : room))
            .SetContentText((string.IsNullOrEmpty(ip) ? "" : ip + " · ") + text)
            .SetSmallIcon(Resource.Drawable.ic_nav_launch)
            .SetOngoing(true)
            .SetContentIntent(pending)
            .Build();
    }

    void CreateChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
        var manager = (NotificationManager)GetSystemService(NotificationService);
        if (manager == null) return;
        var channel = new NotificationChannel(ChannelId, "手机联机", NotificationImportance.Low)
        {
            Description = "EasyTier 房间连接状态"
        };
        manager.CreateNotificationChannel(channel);
    }

    void Connect(string ip, string room, string secret, string host, bool reuseTun,
        bool isHost, bool hostForward)
    {
        lock (Gate)
        {
            LastError = "";
            try
            {
                // 重连时复用已有 TUN：VpnService 已经建立过接口，重复 Establish 会失败。
                var keepTun = reuseTun && _tun != null;
                if (keepTun)
                {
                    EasyTierNative.TryStopAll(out _);
                    _running = false;
                }
                else
                {
                    TeardownInstance();
                }

                if (!EasyTierNative.IsAvailable)
                {
                    Fail("EasyTier 原生库不可用：" + EasyTierNative.LoadError);
                    return;
                }

                var localIp = LanNetworkInfo.GetLocalIpv4(this);
                var config = LanConfigBuilder.Build(ip, room, secret, host,
                    LanRoomStore.InstanceId, isHost, false, localIp, "");
                const bool noTun = false;

                if (!EasyTierNative.TryValidateConfig(config, out var configError))
                {
                    Fail("联机配置无效：" + configError);
                    return;
                }

                // 官方 Android 流程：先启动 EasyTier 实例，再创建 VpnService TUN，
                // 最后把 fd 交给实例。先建 TUN 会让虚拟 IP 提前出现在网卡上，
                // EasyTier 启动时可能把它当成物理接口，数据面容易只连不上。
                if (!EasyTierNative.TryRunInstance(config, out var runError))
                {
                    CloseTun();
                    Fail("EasyTier 启动失败：" + runError);
                    return;
                }

                if (!keepTun)
                    _tun = BuildTun(ip);
                if (_tun == null)
                {
                    EasyTierNative.TryStopAll(out _);
                    Fail("系统没有授予 VPN/TUN（请在弹窗里允许 VPN 权限）");
                    return;
                }

                var tunFd = _tun.Fd;
                if (tunFd <= 0)
                {
                    // 极少数设备上 Establish 返回的 fd 可能落在 0；EasyTier 会把
                    // fd<=0 当成“解绑”而不报错，表现为成员在线但数据面全断。
                    try
                    {
                        _tunDup = _tun.Dup();
                        if (_tunDup != null) tunFd = _tunDup.Fd;
                    }
                    catch (Exception) { }
                }
                if (tunFd <= 0)
                {
                    EasyTierNative.TryStopAll(out _);
                    CloseTun();
                    Fail("TUN fd 无效（" + tunFd + "），请退出房间重试");
                    return;
                }

                if (!noTun)
                {
                    var attached = false;
                    var fdError = "";
                    for (var attempt = 0; attempt < 3 && !attached; attempt++)
                    {
                        if (!EasyTierNative.TrySetTunFd(LanRules.InstanceName,
                                tunFd, out fdError))
                        {
                            // 实例线程可能还没就绪，短暂等待后重试。
                            Thread.Sleep(350);
                            continue;
                        }

                        // FFI 的 set_tun_fd 是异步 attach，返回 0 不代表挂载成功。
                        // 读 EasyTier 的 TunDeviceReady/TunDeviceError 事件确认。
                        for (var wait = 0; wait < 6; wait++)
                        {
                            Thread.Sleep(250);
                            var snap = LanStatusParser.Parse(
                                EasyTierNative.CollectInfos(), LanRules.InstanceName);
                            if (snap.TunReady) { attached = true; break; }
                            if (!string.IsNullOrEmpty(snap.TunError))
                            {
                                fdError = snap.TunError;
                                break;
                            }
                        }

                        if (!attached && !string.IsNullOrEmpty(fdError))
                        {
                            Console.WriteLine("[Lan] TUN attach failed: " + fdError);
                            // 再给一次机会；有些设备第一次 attach 会瞬时报错。
                            tunFd = _tunDup?.Fd ?? _tun.Fd;
                            if (tunFd <= 0) break;
                        }
                    }

                    if (!attached && !string.IsNullOrEmpty(fdError))
                    {
                        Console.WriteLine("[Lan] TUN give up: " + fdError);
                        // 不直接停实例：控制面仍然可用，UI 会显示真实 TUN 错误，
                        // 便于定位是权限、fd 还是驱动问题。
                    }
                }

                _ip = ip;
                _room = room;
                _secret = secret;
                _host = host;
                _isHost = isHost;
                _hostForwardActive = hostForward;
                _running = true;
                IsRunning = true;
                LanRoomStore.SaveActive(room, secret, host, ip, true, isHost);
                LanController.NotifyServiceRunning(ip);
                RefreshNotification(room, ip, isHost
                    ? "网络房主房间已建立，成员加入后可在列表看到"
                    : "虚拟网络已建立，等待中继/成员…");
                RegisterNetworkCallback();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Lan] connect failed: " + ex);
                Fail("联机启动异常：" + ex.Message);
            }
        }
    }

    ParcelFileDescriptor BuildTun(string ip)
    {
        // 与 EasyTier 官方 Tauri Android 插件保持一致：TUN fd 必须非阻塞。
        // 阻塞 fd 会让 tokio AsyncFd 的读循环卡住，表现就是成员在线但游戏包不过去。
        var builder = new Builder(this)
            .SetSession("HamioGate 联机")
            .SetBlocking(false)
            .SetMtu(1300);

        builder.AddAddress(ip, 24);
        // 只把房间网段送进隧道，其余流量照常走系统网络。
        builder.AddRoute("10.126.126.0", 24);

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            builder.SetMetered(false);

        return builder.Establish();
    }

    void Fail(string message)
    {
        LastError = message;
        _running = false;
        IsRunning = false;
        Console.WriteLine("[Lan] " + message);
        LanController.NotifyServiceError(message);
        RefreshNotification(_room, _ip, message);
    }

    void RegisterNetworkCallback()
    {
        if (_networkCallback != null) return;
        try
        {
            var manager = (ConnectivityManager)GetSystemService(ConnectivityService);
            if (manager == null) return;
            _networkCallback = new NetworkCallbackImpl(this);
            manager.RegisterDefaultNetworkCallback(_networkCallback);
        }
        catch (Exception ex)
        {
            Console.WriteLine("[Lan] network callback failed: " + ex.Message);
        }
    }

    sealed class NetworkCallbackImpl : ConnectivityManager.NetworkCallback
    {
        readonly LanVpnService _service;
        public NetworkCallbackImpl(LanVpnService service) => _service = service;

        public override void OnAvailable(Network network) => _service.ScheduleReconnect();

        public override void OnLost(Network network) => _service.ScheduleReconnect();
    }

    /// <summary>切 Wi‑Fi / 断网重连后延迟复核，必要时重建实例。</summary>
    void ScheduleReconnect()
    {
        if (!_running) return;
        _reconnectTimer?.Dispose();
        _reconnectTimer = new Timer(_ =>
        {
            try
            {
                if (!_running) return;
                var json = EasyTierNative.CollectInfos();
                var snapshot = LanStatusParser.Parse(json, LanRules.InstanceName);
                var connected = snapshot.Peers.Any(p => p.HasOpenConn);
                if (connected) return;

                Console.WriteLine("[Lan] network changed, reconnecting…");
                Connect(_ip, _room, _secret, _host, true, _isHost, _hostForwardActive);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Lan] reconnect failed: " + ex.Message);
            }
        }, null, 2500, Timeout.Infinite);
    }

    void RefreshNotification(string room, string ip, string text)
    {
        // 通知已停用，保留方法避免旧调用链断裂。
    }

    void TeardownInstance()
    {
        EasyTierNative.TryStopAll(out _);
        CloseTun();
        _running = false;
        IsRunning = false;
    }

    void CloseTun()
    {
        try { _tunDup?.Close(); } catch (Exception) { }
        _tunDup = null;
        try { _tun?.Close(); } catch (Exception) { }
        _tun = null;
    }

    void StopRoom(string reason)
    {
        lock (Gate)
        {
            _running = false;
            IsRunning = false;
            TeardownInstance();
            UnregisterNetworkCallback();
            LanRoomStore.SaveActive("", "", "", "", false);
            LanController.NotifyServiceStopped(reason);
        }
        StopForeground(StopForegroundFlags.Remove);
    }

    void UnregisterNetworkCallback()
    {
        try
        {
            if (_networkCallback != null)
            {
                var manager = (ConnectivityManager)GetSystemService(ConnectivityService);
                manager?.UnregisterNetworkCallback(_networkCallback);
            }
        }
        catch (Exception) { }
        _networkCallback = null;
        _reconnectTimer?.Dispose();
        _reconnectTimer = null;
    }

    public override void OnRevoke()
    {
        // 用户在系统里关掉了 VPN：必须停房间并明确报错，不能装作还在房间里。
        StopRoom("VPN 已被系统关闭，请重新加入房间");
        StopSelf();
        base.OnRevoke();
    }

    public override void OnDestroy()
    {
        _running = false;
        IsRunning = false;
        TeardownInstance();
        UnregisterNetworkCallback();
        if (_instance == this) _instance = null;
        base.OnDestroy();
    }

    /// <summary>供 UI 主动退出。</summary>
    public static void RequestStop(Context context)
    {
        var intent = new Intent(context, typeof(LanVpnService));
        intent.SetAction(ActionStop);
        context.StartService(intent);
    }
}
