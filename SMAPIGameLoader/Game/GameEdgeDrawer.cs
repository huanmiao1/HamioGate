using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using System;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 游戏内左侧边缘右滑抽屉。没有悬浮球：屏幕左边缘约 22dp 的透明手势区，
/// 向右滑出 Drawer；提供联机入口和二次确认退出。
/// </summary>
internal sealed class GameEdgeDrawer
{
    readonly Activity _activity;
    readonly FrameLayout _root;
    readonly FrameLayout _drawer;
    readonly View _scrim;
    readonly LinearLayout _panel;
    readonly EdgeSwipeView _edge;
    readonly View _swipeHint;
    TextView _modeRow;
    TextView _virtualRow;
    TextView _fpsRow;
    TextView _limitRow;
    TextView _perfRow;
    TextView _aiRow;
    FpsMeterView _fps;
    bool _open;
    bool _hintShown;

    public GameEdgeDrawer(Activity activity, ViewGroup decor)
    {
        _activity = activity;
        FpsSettings.Load(activity);

        _root = new FrameLayout(activity)
        {
            Clickable = false,
            Focusable = false
        };
        _root.SetClipChildren(false);
        // 整屏覆盖层不要 elevation：否则系统会为整屏建离屏阴影，游戏每帧多一层合成。
        // 抽屉本身的阴影由 _panel 的 elevation 提供，视觉不变。
        _root.Elevation = 0;

        _drawer = new FrameLayout(activity)
        {
            Visibility = ViewStates.Gone,
            Clickable = true,
            Focusable = true
        };
        _root.AddView(_drawer, Match());

        _scrim = new View(activity);
        _scrim.SetBackgroundColor(Color.Argb(96, 8, 12, 16));
        _scrim.Clickable = true;
        _scrim.Click += (_, _) => CloseDrawer();
        _drawer.AddView(_scrim, Match());

        _panel = BuildPanel(activity);
        var panelLp = new FrameLayout.LayoutParams(Dp(302), ViewGroup.LayoutParams.MatchParent);
        panelLp.Gravity = GravityFlags.Left;
        _drawer.AddView(_panel, panelLp);

        _edge = new EdgeSwipeView(activity);
        _edge.Swiped += OpenDrawer;
        var edgeLp = new FrameLayout.LayoutParams(Dp(22), ViewGroup.LayoutParams.MatchParent);
        edgeLp.Gravity = GravityFlags.Left;
        _root.AddView(_edge, edgeLp);

        _swipeHint = BuildSwipeHint(activity);
        var hintLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        hintLp.Gravity = GravityFlags.Left | GravityFlags.CenterVertical;
        hintLp.LeftMargin = Dp(14);
        _root.AddView(_swipeHint, hintLp);

        _fps = new FpsMeterView(activity);
        _root.AddView(_fps, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        ApplyFpsSettings();
        FpsSettings.OverlayRefreshRequested += ApplyFpsSettings;

        decor.AddView(_root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    public bool IsAttached => _root.Parent != null;

    public bool CloseDrawerIfOpen()
    {
        if (!_open)
            return false;
        CloseDrawer();
        return true;
    }

    public void Detach()
    {
        FpsSettings.OverlayRefreshRequested -= ApplyFpsSettings;
        _fps?.Stop();
        if (_root.Parent is ViewGroup parent)
            parent.RemoveView(_root);
    }

    LinearLayout BuildPanel(Context ctx)
    {
        var panel = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(247, 255, 255, 255));
        bg.SetCornerRadii(new[]
        {
            0f, 0f,
            Dp(24), Dp(24),
            Dp(24), Dp(24),
            0f, 0f
        });
        panel.Background = bg;
        panel.Elevation = Dp(18);

        // 菜单项变多后，小屏幕横屏也能滚动，不会把“退出游戏”裁掉。
        var scroll = new ScrollView(ctx)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = true
        };
        panel.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        var content = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        content.SetPadding(Dp(20), Dp(26), Dp(20), Dp(22));
        scroll.AddView(content, new ScrollView.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var brand = new TextView(ctx)
        {
            Text = "HamioGate",
            TextSize = 21f,
            Typeface = Typeface.DefaultBold
        };
        brand.SetTextColor(Color.Rgb(38, 48, 53));
        content.AddView(brand, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var divider = new View(ctx);
        divider.SetBackgroundColor(Color.Argb(28, 54, 72, 80));
        var dividerLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(1));
        dividerLp.TopMargin = Dp(18);
        content.AddView(divider, dividerLp);

        var lan = MenuRow(ctx, content, LanguageManager.T("联机"), Color.Rgb(34, 112, 82),
            Color.Argb(28, 86, 160, 122), 18);
        lan.Click += (_, _) => OpenLanDialog();

        var virtualLayout = MenuRow(ctx, content, "虚拟按键布局", Color.Rgb(44, 56, 62),
            Color.Argb(20, 54, 72, 80), 10);
        virtualLayout.Click += (_, _) => OpenVirtualEditor();

        _modeRow = MenuRow(ctx, content, "", Color.Rgb(44, 56, 62),
            Color.Argb(18, 54, 72, 80), 8);
        _modeRow.Click += (_, _) =>
        {
            VirtualControls.ToggleMode();
            RefreshVirtualRows();
        };

        _virtualRow = MenuRow(ctx, content, "", Color.Rgb(44, 56, 62),
            Color.Argb(18, 54, 72, 80), 8);
        _virtualRow.Click += (_, _) =>
        {
            VirtualControls.ToggleVisible();
            RefreshVirtualRows();
        };

        _fpsRow = MenuRow(ctx, content, "", Color.Rgb(44, 56, 62),
            Color.Argb(18, 54, 72, 80), 8);
        _fpsRow.Click += (_, _) => OpenFpsSettings();

        _limitRow = MenuRow(ctx, content, "", Color.Rgb(44, 56, 62),
            Color.Argb(18, 54, 72, 80), 8);
        _limitRow.Click += (_, _) => OpenFrameLimitSettings();

        _perfRow = MenuRow(ctx, content, LanguageManager.T("性能与运行设置"), Color.Rgb(44, 56, 62),
            Color.Argb(18, 54, 72, 80), 8);
        _perfRow.Click += (_, _) => OpenPerformanceCenter();

        _aiRow = MenuRow(ctx, content, "", Color.Rgb(44, 56, 62),
            Color.Argb(18, 54, 72, 80), 8);
        _aiRow.Click += (_, _) =>
        {
            try
            {
                bool next = !InGameAiOverlay.IsEnabled(_activity);
                InGameAiOverlay.SetEnabled(_activity, next);
                RefreshAiRow();
                CloseDrawer();
                Toast.MakeText(_activity,
                    next ? LanguageManager.T("已开启 AI 悬浮球，点屏幕上的 AI 球即可提问")
                         : LanguageManager.T("已关闭游戏内 AI 助手"), ToastLength.Short)?.Show();
            }
            catch (Exception ex)
            {
                Console.WriteLine("GameEdgeDrawer AI toggle err: " + ex.Message);
            }
        };

        var quit = MenuRow(ctx, content, LanguageManager.T("退出游戏"), Color.Rgb(184, 52, 58),
            Color.Argb(25, 190, 58, 64), 10);
        quit.Click += (_, _) => ConfirmQuit();

        RefreshVirtualRows();
        RefreshFpsRow();
        RefreshFrameLimitRow();
        RefreshAiRow();
        return panel;
    }

    TextView MenuRow(Context ctx, LinearLayout parent, string text, Color textColor, Color backgroundColor, int topMargin)
    {
        var row = new TextView(ctx)
        {
            Text = text,
            TextSize = 15f,
            Gravity = GravityFlags.CenterVertical,
            Typeface = Typeface.DefaultBold
        };
        row.SetTextColor(textColor);
        row.SetPadding(Dp(16), Dp(13), Dp(16), Dp(13));
        var bg = new GradientDrawable();
        bg.SetColor(backgroundColor);
        bg.SetCornerRadius(Dp(14));
        row.Background = bg;
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(topMargin);
        parent.AddView(row, lp);
        return row;
    }

    void OpenFpsSettings()
    {
        CloseDrawer();
        try
        {
            FpsSettingsDialog.Show(_activity, ApplyFpsSettings);
        }
        catch (Exception ex)
        {
            // 游戏 Activity 不是 AppCompat 主题，个别 ROM 对原生控件也会在测量阶段抛异常；
            // 这里兜底并留下日志，至少不再直接闪退。
            Android.Util.Log.Error("HamioGateFps", ex.ToString());
            Toast.MakeText(_activity,
                LanguageManager.T("帧率设置打开失败：") + ex.Message,
                ToastLength.Short)?.Show();
        }
    }

    void OpenPerformanceCenter()
    {
        CloseDrawer();
        try
        {
            PerformanceCenterDialog.Show(_activity, ApplyFpsSettings);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("HamioGatePerf", ex.ToString());
            Toast.MakeText(_activity, "性能设置打开失败：" + ex.Message, ToastLength.Short)?.Show();
        }
    }

    void OpenFrameLimitSettings()
    {
        CloseDrawer();
        try
        {
            FrameLimitDialog.Show(_activity, ApplyFrameLimit);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("HamioGateFps", ex.ToString());
            Toast.MakeText(_activity, "锁帧设置打开失败：" + ex.Message,
                ToastLength.Short)?.Show();
        }
    }

    void ApplyFrameLimit()
    {
        FrameLimiter.Apply();
        RefreshFrameLimitRow();
    }

    void RefreshFrameLimitRow()
    {
        if (_limitRow == null)
            return;
        _limitRow.Text = FpsSettings.FrameLimit <= 0
            ? "锁帧 · 关"
            : "锁帧 · " + FpsSettings.FrameLimit + " 帧";
    }

    void ApplyFpsSettings()
    {
        if (_fps != null)
        {
            _fps.ApplySettings();
            _fps.Visibility = FpsSettings.Enabled && !_open
                ? ViewStates.Visible : ViewStates.Gone;
            if (FpsSettings.Enabled && !_open) _fps.Start();
            else _fps.Stop();
        }
        RefreshFpsRow();
    }

    void RefreshFpsRow()
    {
        if (_fpsRow == null) return;
        _fpsRow.Text = FpsSettings.Enabled
            ? LanguageManager.T("帧率显示") + " · " + LanguageManager.T("开") +
              " · " + FpsSettings.CornerText
            : LanguageManager.T("帧率显示") + " · " + LanguageManager.T("关");
    }

    void OpenVirtualEditor()
    {
        CloseDrawer();
        try
        {
            VirtualControls.ShowPicker(_activity);
        }
        catch (Exception ex)
        {
            Toast.MakeText(_activity, "虚拟按键布局打开失败：" + ex.Message, ToastLength.Long).Show();
        }
    }

    void RefreshVirtualRows()
    {
        if (_modeRow == null || _virtualRow == null) return;
        _modeRow.Text = VirtualControlsStore.Mode == VirtualControlMode.Controller
            ? "手柄模式（可编辑）"
            : "键鼠模式";
        _virtualRow.Text = VirtualControlsStore.Visible ? "隐藏虚拟按键" : "显示虚拟按键";
    }

    void RefreshAiRow()
    {
        if (_aiRow == null) return;
        bool on = InGameAiOverlay.IsEnabled(_activity);
        _aiRow.Text = LanguageManager.T("AI 助手") + " · " + LanguageManager.T(on ? "开" : "关");
    }

    void OpenLanDialog()
    {
        CloseDrawer();
        try
        {
            _activity.StartActivity(new Intent(_activity, typeof(LanRoomDialogActivity)));
        }
        catch (Exception ex)
        {
            Toast.MakeText(_activity, "联机页打开失败：" + ex.Message, ToastLength.Long).Show();
        }
    }

    void ConfirmQuit()
    {
        var dialog = new HamioDialog.Builder(_activity)
            .SetTitle(LanguageManager.T("退出游戏"))
            .SetMessage("确定退出游戏并关闭 HamioGate？")
            .SetPositiveButton(LanguageManager.T("是"), (_, _) => ForceQuitApp())
            .SetNegativeButton(LanguageManager.T("否"), (_, _) => { })
            .Create();
        dialog.Show();
    }

    void ForceQuitApp()
    {
        // “直接大退软件”：结束 Activity 后杀掉当前进程，不在后台留游戏/联机服务。
        try { _activity.FinishAndRemoveTask(); } catch { }
        try { Android.OS.Process.KillProcess(Android.OS.Process.MyPid()); } catch { }
        Java.Lang.JavaSystem.Exit(0);
    }

    public void ShowSwipeHint()
    {
        if (_open || _hintShown || _activity.IsFinishing || _activity.IsDestroyed)
            return;
        _hintShown = true;
        _swipeHint.Visibility = ViewStates.Visible;
        _swipeHint.Alpha = 0f;
        _swipeHint.TranslationX = -Dp(16);
        _swipeHint.Animate()
            .Alpha(1f)
            .TranslationX(0f)
            .SetDuration(180)
            .Start();
        _swipeHint.PostDelayed(HideSwipeHint, 2000);
    }

    void HideSwipeHint()
    {
        if (_swipeHint == null || _swipeHint.Visibility != ViewStates.Visible)
            return;
        _swipeHint.Animate()
            .Alpha(0f)
            .SetDuration(220)
            .WithEndAction(new Java.Lang.Runnable(() =>
            {
                if (_swipeHint != null)
                    _swipeHint.Visibility = ViewStates.Gone;
            }))
            .Start();
    }

    View BuildSwipeHint(Context ctx)
    {
        var card = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        card.SetGravity(GravityFlags.CenterVertical);
        card.SetPadding(Dp(14), Dp(11), Dp(16), Dp(11));
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(238, 26, 34, 38));
        bg.SetCornerRadius(Dp(16));
        card.Background = bg;
        card.Elevation = Dp(14);
        card.Clickable = false;
        card.Focusable = false;

        var arrow = new TextView(ctx)
        {
            Text = "→",
            TextSize = 24f,
            Typeface = Typeface.DefaultBold
        };
        arrow.SetTextColor(Color.Rgb(126, 217, 173));
        arrow.SetPadding(0, 0, Dp(12), 0);
        card.AddView(arrow);

        var text = new TextView(ctx)
        {
            Text = "从屏幕左边缘\n向右滑打开菜单",
            TextSize = 13f,
            Typeface = Typeface.DefaultBold
        };
        text.SetTextColor(Color.White);
        text.SetLineSpacing(0f, 1.15f);
        card.AddView(text);
        return card;
    }

    void OpenDrawer()
    {
        if (_open)
            return;
        HideSwipeHint();
        RefreshVirtualRows();
        RefreshAiRow();
        _open = true;
        ApplyFpsSettings();
        _edge.Visibility = ViewStates.Gone;
        _drawer.Visibility = ViewStates.Visible;
        _panel.TranslationX = -Dp(302);
        _scrim.Alpha = 0f;

        _panel.Animate()
            .TranslationX(0f)
            .SetDuration(220)
            .SetInterpolator(new DecelerateInterpolator())
            .Start();
        _scrim.Animate()
            .Alpha(1f)
            .SetDuration(180)
            .Start();
    }

    void CloseDrawer()
    {
        if (!_open)
            return;
        _open = false;
        _panel.Animate()
            .TranslationX(-Dp(302))
            .SetDuration(180)
            .SetInterpolator(new AccelerateInterpolator())
            .WithEndAction(new Java.Lang.Runnable(() =>
            {
                _drawer.Visibility = ViewStates.Gone;
                _edge.Visibility = ViewStates.Visible;
                ApplyFpsSettings();
            }))
            .Start();
        _scrim.Animate().Alpha(0f).SetDuration(160).Start();
    }

    int Dp(float value) => (int)Math.Round(value * _activity.Resources.DisplayMetrics.Density);

    static FrameLayout.LayoutParams Match()
        => new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

    /// <summary>左边缘透明手势区：只识别向右的横向滑动，不拦截游戏点击。</summary>
    sealed class EdgeSwipeView : View
    {
        readonly int _slop;
        float _downX;
        float _downY;
        bool _tracking;
        bool _fired;

        public event Action Swiped;

        public EdgeSwipeView(Context ctx) : base(ctx)
        {
            _slop = ViewConfiguration.Get(ctx).ScaledTouchSlop;
            Clickable = true;
        }

        public override bool OnTouchEvent(MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _downX = e.RawX;
                    _downY = e.RawY;
                    _tracking = true;
                    _fired = false;
                    return true;

                case MotionEventActions.Move:
                    if (!_tracking || _fired)
                        return true;
                    var dx = e.RawX - _downX;
                    var dy = e.RawY - _downY;
                    if (dx > Math.Max(_slop * 2, Dp(18)) && dx > Math.Abs(dy) * 1.35f)
                    {
                        _fired = true;
                        Swiped?.Invoke();
                    }
                    return true;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    _tracking = false;
                    return true;
            }
            return base.OnTouchEvent(e);
        }

        float Dp(float value) => value * Resources.DisplayMetrics.Density;
    }
}

internal static class InGameDrawer
{
    static GameEdgeDrawer _drawer;

    public static void Ensure(SMAPIActivity activity)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed)
            return;
        if (!ThemeManager.IsGameDrawerEnabled(activity))
            return;
        if (_drawer != null && _drawer.IsAttached)
            return;
        if (activity.Window?.DecorView is not ViewGroup decor)
            return;

        var created = new GameEdgeDrawer(activity, decor);
        _drawer = created;
        // 进游戏后给一次明显的滑出手势提示，只显示 2 秒。
        decor.PostDelayed(() =>
        {
            if (created.IsAttached)
                created.ShowSwipeHint();
        }, 1200);
    }

    public static bool HandleBack() => _drawer != null && _drawer.CloseDrawerIfOpen();

    public static void Detach()
    {
        _drawer?.Detach();
        _drawer = null;
    }
}
