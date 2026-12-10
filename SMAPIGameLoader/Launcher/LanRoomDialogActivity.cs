using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using System;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 游戏内联机弹窗：直接复用 LanRoomActivity 的整套联机界面，
/// 只是把窗口缩成一个居中浮层，关闭后回到游戏。
/// </summary>
[Activity(Label = "联机", Theme = "@style/LanDialogTheme",
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    WindowSoftInputMode = SoftInput.AdjustResize,
    Exported = false)]
public class LanRoomDialogActivity : LanRoomActivity
{
    protected override void OnCreate(Bundle savedInstanceState)
    {
        var intent = Intent ?? new Intent();
        intent.PutExtra(ExtraDialog, true);
        Intent = intent;

        base.OnCreate(savedInstanceState);

        // 全屏透明窗口；真正的 72%×90% 卡片由 LanRoomActivity 的 host 负责居中，
        // 这样 90% 是按整块屏幕算的，不受 floating dialog 的默认高度限制。
        Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        Window.SetFlags(WindowManagerFlags.Fullscreen, WindowManagerFlags.Fullscreen);
        Window.SetGravity(GravityFlags.Center);
        Window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
    }

    protected override void OnStop()
    {
        base.OnStop();
        // 离开联机弹窗（Home / 最近任务 / 锁屏）就收起，避免任务栈里留下
        // 一个孤立的弹窗。VPN 系统授权页也会让当前页 Stop，这时要保留它
        // 以便 OnActivityResult 回来继续创建房间。
        if (!IsChangingConfigurations && !VpnPromptActive)
            Finish();
    }

    protected override void OnUserLeaveHint()
    {
        base.OnUserLeaveHint();
        // 用户按 Home / 进最近任务时直接收起联机弹窗，避免弹窗留在任务栈里，
        // 再回来时只剩一个弹窗、游戏背景和输入都处于异常状态。
        // 首次开 VPN 的系统授权页也会让当前 Activity 暂时离开，这时不能把
        // 联机弹窗关掉，否则 OnActivityResult 回来时已经没有 UI 承接。
        if (!VpnPromptActive)
            Finish();
    }

}
