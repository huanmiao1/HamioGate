using System;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Lan;

/// <summary>联机房间的本地状态。密码只落本地，不写日志。</summary>
internal static class LanRoomStore
{
    const string RoomKey = "hamiogate.lan.room";
    const string SecretKey = "hamiogate.lan.secret";
    const string HostKey = "hamiogate.lan.host";
    const string IpKey = "hamiogate.lan.ip";
    const string ActiveKey = "hamiogate.lan.active";
    const string InstanceKey = "hamiogate.lan.instance_id";
    const string HostRoleKey = "hamiogate.lan.is_host";
    const string DirectKey = "hamiogate.lan.direct_peer";
    const string GameHostKey = "hamiogate.lan.game_host";

    public static string InstanceId
    {
        get
        {
            var id = Preferences.Get(InstanceKey, "");
            if (string.IsNullOrWhiteSpace(id))
            {
                id = Guid.NewGuid().ToString();
                Preferences.Set(InstanceKey, id);
            }
            return id;
        }
    }

    public static bool Active => Preferences.Get(ActiveKey, false);

    public static bool IsHost => Preferences.Get(HostRoleKey, false);

    /// <summary>本机是否正在游戏里开世界（游戏主机）。与网络房主 .1 独立。</summary>
    public static bool LocalGameHost
    {
        get => Preferences.Get(GameHostKey, false);
        set => Preferences.Set(GameHostKey, value);
    }

    /// <summary>加入者填的房主地址（局域网/公网 IP 或 IP:端口），空表示只走公共中继。</summary>
    public static string DirectPeer => Preferences.Get(DirectKey, "");

    public static void SaveDirectPeer(string value) => Preferences.Set(DirectKey, value ?? "");

    public static (string Room, string Secret, string Hostname, string Ip) Load()
    {
        return (
            Preferences.Get(RoomKey, ""),
            Preferences.Get(SecretKey, ""),
            Preferences.Get(HostKey, ""),
            Preferences.Get(IpKey, ""));
    }

    public static void SaveActive(string room, string secret, string host, string ip, bool active,
        bool isHost = false)
    {
        Preferences.Set(RoomKey, room ?? "");
        Preferences.Set(SecretKey, secret ?? "");
        Preferences.Set(HostKey, host ?? "");
        Preferences.Set(IpKey, ip ?? "");
        Preferences.Set(ActiveKey, active);
        Preferences.Set(HostRoleKey, isHost);
    }

    public static void SaveDraft(string host) => Preferences.Set(HostKey, host ?? "");
}
