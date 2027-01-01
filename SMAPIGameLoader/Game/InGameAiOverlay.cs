using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using SMAPIGameLoader.Ai;
using SMAPIGameLoader.UI;
using System;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 游戏内 AI 悬浮球 + 悬浮对话窗。
/// 侧边栏开关开启后出现可拖动的 AI 悬浮球；点击弹出悬浮对话窗，可直接问攻略、模组和报错。
/// 采用应用内独立 Dialog 悬浮窗口（无需系统悬浮窗权限）：悬浮球不吃返回键/手柄按键焦点，
/// 悬浮窗关闭后回到悬浮球，点窗口外的区域仍可正常操作游戏。
/// </summary>
internal static class InGameAiOverlay
{
    const string PrefFile = "hamiogate.game.ai.overlay";
    const string KeyEnabled = "enabled";
    const string KeyBallX = "ball_x";
    const string KeyBallY = "ball_y";
    const string KeyWinX = "win_x";
    const string KeyWinY = "win_y";

    static Host host;

    public static bool IsEnabled(Context ctx)
    {
        try
        {
            if (ctx == null) return false;
            var prefs = ctx.ApplicationContext.GetSharedPreferences(PrefFile, FileCreationMode.Private);
            return prefs.GetBoolean(KeyEnabled, false);
        }
        catch { return false; }
    }

    public static void SetEnabled(Context ctx, bool on)
    {
        try
        {
            if (ctx == null) return;
            ctx.ApplicationContext.GetSharedPreferences(PrefFile, FileCreationMode.Private)
                .Edit().PutBoolean(KeyEnabled, on).Apply();

            var act = ctx as Activity ?? SMAPIActivity.Instance;
            if (act == null) return;
            act.RunOnUiThread(() =>
            {
                try
                {
                    if (on)
                    {
                        var gameAct = act as SMAPIActivity ?? SMAPIActivity.Instance;
                        if (gameAct != null) Ensure(gameAct);
                    }
                    else host?.ApplySwitch(false);
                }
                catch (Exception ex) { Console.WriteLine("InGameAiOverlay SetEnabled err: " + ex.Message); }
            });
        }
        catch (Exception ex) { Console.WriteLine("InGameAiOverlay SetEnabled err: " + ex.Message); }
    }

    public static void Ensure(SMAPIActivity activity)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed) return;
        try
        {
            activity.RunOnUiThread(() =>
            {
                try
                {
                    if (activity.IsFinishing || activity.IsDestroyed) return;
                    if (host != null && ReferenceEquals(host.Activity, activity) && !host.Disposed)
                    {
                        host.ApplySwitch(IsEnabled(activity));
                        return;
                    }
                    host?.DisposeAll();
                    host = new Host(activity);
                    host.ApplySwitch(IsEnabled(activity));
                }
                catch (Exception ex) { Console.WriteLine("InGameAiOverlay Ensure err: " + ex); }
            });
        }
        catch (Exception ex) { Console.WriteLine("InGameAiOverlay Ensure err: " + ex.Message); }
    }

    public static bool HandleBack()
    {
        try
        {
            if (host != null && !host.Disposed && host.IsChatOpen)
            {
                host.Activity.RunOnUiThread(() =>
                {
                    try { host?.CloseChatToBall(); } catch { }
                });
                return true;
            }
        }
        catch { }
        return false;
    }

    public static void Detach()
    {
        try
        {
            var h = host;
            host = null;
            h?.Activity?.RunOnUiThread(() => { try { h.DisposeAll(); } catch { } });
        }
        catch { }
    }

    static OverlayDialog NewOverlayDialog(Activity act)
    {
        int themeId = act.Resources.GetIdentifier("GameAiOverlayDialogTheme", "style", act.PackageName);
        if (themeId == 0) themeId = (int)Android.Resource.Style.ThemeMaterialLightNoActionBar;
        var dlg = new OverlayDialog(act, themeId);
        dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
        return dlg;
    }

    sealed class OverlayDialog : Dialog
    {
        public Action BackCallback;

        public OverlayDialog(Activity act, int themeId) : base(act, themeId)
        {
            SetCancelable(false);
            SetCanceledOnTouchOutside(false);
        }

        public override void OnBackPressed()
        {
            if (BackCallback != null)
            {
                try { BackCallback(); } catch { }
                return;
            }
            base.OnBackPressed();
        }
    }

    sealed class ImeListener : Java.Lang.Object, AndroidX.Core.View.IOnApplyWindowInsetsListener
    {
        readonly Action<int> cb;
        public ImeListener(Action<int> callback) { cb = callback; }

        public AndroidX.Core.View.WindowInsetsCompat OnApplyWindowInsets(View v, AndroidX.Core.View.WindowInsetsCompat insets)
        {
            try
            {
                int ime = insets?.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.Ime()).Bottom ?? 0;
                if (ime < 0) ime = 0;
                cb?.Invoke(ime);
            }
            catch { }
            return insets;
        }
    }

    sealed class Host
    {
        readonly SMAPIActivity act;
        ISharedPreferences Prefs => act.ApplicationContext.GetSharedPreferences(PrefFile, FileCreationMode.Private);

        // 悬浮球
        OverlayDialog ballDlg;
        TextView ballView;
        int ballSize;
        int ballX, ballY;
        bool ballShown;
        int ballOriginDx, ballOriginDy;
        bool ballOriginMeasured;

        // 悬浮窗
        OverlayDialog winDlg;
        LinearLayout winCard;
        FrameLayout chatContentHost;
        TextView loadingTv;
        AiChatController chatCtrl;
        View chatRootView;
        bool chatShown;
        bool chatDesiredOpen;
        bool buildingChat;
        bool disposed;

        int normalWinW, normalWinH;
        int baseWinX, baseWinY;
        int curWinX, curWinY, curWinW, curWinH;
        int winOriginDx, winOriginDy;
        bool winOriginMeasured;
        bool imeActive;

        public SMAPIActivity Activity => act;
        public bool Disposed => disposed;
        public bool IsChatOpen => chatShown && chatDesiredOpen;

        static int Dp(Android.Content.Context c, float v) => UiKit.Dp(c, v);

        public Host(SMAPIActivity activity)
        {
            act = activity;
            ComputeNormalWindowSize();
        }

        public void ApplySwitch(bool on)
        {
            if (disposed) return;
            try
            {
                if (on)
                {
                    if (!chatShown) ShowBall();
                }
                else
                {
                    chatDesiredOpen = false;
                    HideChatWindow();
                    HideBall();
                }
            }
            catch (Exception ex) { Console.WriteLine("InGameAiOverlay ApplySwitch err: " + ex.Message); }
        }

        void GetScreen(out int sw, out int sh)
        {
            var m = act.Resources.DisplayMetrics;
            sw = Math.Max(Dp(act, 200), m.WidthPixels);
            sh = Math.Max(Dp(act, 200), m.HeightPixels);
        }

        void ComputeNormalWindowSize()
        {
            GetScreen(out int sw, out int sh);
            normalWinW = Math.Min(sw - Dp(act, 28), Math.Clamp((int)(sw * 0.76f), Dp(act, 480), Dp(act, 700)));
            normalWinH = Math.Min(sh - Dp(act, 20), Math.Max(Dp(act, 240), (int)(sh * 0.86f)));
        }

        void ShowBall()
        {
            if (disposed || !IsEnabled(act)) return;
            if (chatShown) return;
            GetScreen(out int sw, out int sh);
            ballSize = Dp(act, 54);

            if (ballDlg == null) BuildBallDialog();

            float rx = Prefs.GetFloat(KeyBallX, -1f);
            float ry = Prefs.GetFloat(KeyBallY, -1f);
            if (rx < 0f || ry < 0f || float.IsNaN(rx) || float.IsNaN(ry))
            {
                // 默认放在屏幕右上偏中位置，避开左边缘侧滑手势与常用虚拟按键
                ballX = sw - ballSize - Dp(act, 30);
                ballY = (int)(sh * 0.22f);
            }
            else
            {
                ballX = (int)(rx * sw);
                ballY = (int)(ry * sh);
            }
            ballX = Math.Clamp(ballX, Dp(act, 4), Math.Max(Dp(act, 4), sw - ballSize - Dp(act, 4)));
            ballY = Math.Clamp(ballY, Dp(act, 4), Math.Max(Dp(act, 4), sh - ballSize - Dp(act, 4)));

            ballShown = true;
            ballDlg.Show();
            ApplyBallRect(ballX, ballY);
            MeasureBallOriginOnce();
        }

        void HideBall()
        {
            if (ballDlg != null && ballShown)
            {
                try { ballDlg.Hide(); } catch { }
            }
            ballShown = false;
        }

        void BuildBallDialog()
        {
            ballDlg = NewOverlayDialog(act);
            ballView = new TextView(act)
            {
                Text = "AI",
                TextSize = 18f,
                Typeface = Typeface.DefaultBold,
                Gravity = GravityFlags.Center
            };
            ballView.SetTextColor(Color.White);
            var oval = new GradientDrawable(GradientDrawable.Orientation.TlBr,
                new[] { Color.Rgb(92, 191, 248).ToArgb(), Color.Rgb(42, 144, 224).ToArgb() });
            oval.SetShape(ShapeType.Oval);
            oval.SetStroke(Dp(act, 2), Color.Argb(235, 255, 255, 255));
            ballView.Background = oval;
            ballView.Elevation = Dp(act, 6);
            ballView.Clickable = true;

            ballSize = Dp(act, 54);
            float slop = ViewConfiguration.Get(act).ScaledTouchSlop;
            float downRawX = 0f, downRawY = 0f;
            int startBX = 0, startBY = 0;
            bool dragging = false;

            ballView.Touch += (s, e) =>
            {
                try
                {
                    var ev = e.Event;
                    if (ev == null) { e.Handled = true; return; }
                    switch (ev.ActionMasked)
                    {
                        case MotionEventActions.Down:
                            downRawX = ev.RawX;
                            downRawY = ev.RawY;
                            startBX = ballX;
                            startBY = ballY;
                            dragging = false;
                            e.Handled = true;
                            break;
                        case MotionEventActions.Move:
                        {
                            float dx = ev.RawX - downRawX;
                            float dy = ev.RawY - downRawY;
                            if (!dragging && (float)Math.Sqrt(dx * dx + dy * dy) > slop) dragging = true;
                            if (dragging)
                            {
                                GetScreen(out int sw, out int sh);
                                int nx = Math.Clamp(startBX + (int)dx, Dp(act, 4), Math.Max(Dp(act, 4), sw - ballSize - Dp(act, 4)));
                                int ny = Math.Clamp(startBY + (int)dy, Dp(act, 4), Math.Max(Dp(act, 4), sh - ballSize - Dp(act, 4)));
                                ballX = nx;
                                ballY = ny;
                                ApplyBallRect(ballX, ballY);
                            }
                            e.Handled = true;
                            break;
                        }
                        case MotionEventActions.Up:
                            if (!dragging)
                            {
                                try { OpenChatWindow(); } catch (Exception ex) { Console.WriteLine("OpenChatWindow err: " + ex.Message); }
                            }
                            else
                            {
                                GetScreen(out int sw, out int sh);
                                try
                                {
                                    Prefs.Edit()
                                        .PutFloat(KeyBallX, (float)ballX / Math.Max(1, sw))
                                        .PutFloat(KeyBallY, (float)ballY / Math.Max(1, sh))
                                        .Apply();
                                }
                                catch { }
                            }
                            e.Handled = true;
                            break;
                        case MotionEventActions.Cancel:
                            dragging = false;
                            e.Handled = true;
                            break;
                        default:
                            e.Handled = true;
                            break;
                    }
                }
                catch { e.Handled = true; }
            };

            ballDlg.SetContentView(ballView);
            var w = ballDlg.Window;
            if (w != null)
            {
                // NotFocusable 必须在 Show 前加，避免悬浮球抢走游戏的手柄/键盘/返回键焦点
                w.AddFlags(WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchModal);
                w.ClearFlags(WindowManagerFlags.DimBehind | WindowManagerFlags.Fullscreen);
            }
        }

        void ApplyBallRect(int screenX, int screenY)
        {
            var w = ballDlg?.Window;
            if (w == null) return;
            try
            {
                var lp = w.Attributes;
                lp.Gravity = GravityFlags.Top | GravityFlags.Start;
                lp.Width = ballSize;
                lp.Height = ballSize;
                lp.WindowAnimations = 0;
                lp.X = screenX + (ballOriginMeasured ? ballOriginDx : 0);
                lp.Y = screenY + (ballOriginMeasured ? ballOriginDy : 0);
                w.Attributes = lp;
                w.WindowManager?.UpdateViewLayout(w.DecorView, lp);
            }
            catch (Exception ex) { Console.WriteLine("ApplyBallRect err: " + ex.Message); }
        }

        void MeasureBallOriginOnce()
        {
            if (ballOriginMeasured || ballDlg == null) return;
            var w = ballDlg.Window;
            if (w == null) return;
            w.DecorView.Post(() =>
            {
                try
                {
                    if (ballOriginMeasured || ballDlg == null) return;
                    int[] loc = new int[2];
                    w.DecorView.GetLocationOnScreen(loc);
                    var lp = w.Attributes;
                    ballOriginDx = lp.X - loc[0];
                    ballOriginDy = lp.Y - loc[1];
                    ballOriginMeasured = true;
                    ApplyBallRect(ballX, ballY);
                }
                catch { }
            });
        }

        public void OpenChatWindow()
        {
            if (disposed || act.IsFinishing || act.IsDestroyed) return;
            if (!IsEnabled(act)) return;
            chatDesiredOpen = true;
            HideBall();

            ComputeNormalWindowSize();
            GetScreen(out int sw, out int sh);
            if (winDlg == null)
            {
                BuildChatWindow();
                // BuildChatWindow 里已 Show 一次并完成首次定位；触发首帧后直接展示
                return;
            }

            // 已建好的窗口：恢复上次（非键盘遮挡时）位置与尺寸，再 Show
            if (!imeActive)
            {
                curWinW = normalWinW;
                curWinH = normalWinH;
                curWinX = Math.Clamp(baseWinX, 0, Math.Max(0, sw - curWinW));
                curWinY = Math.Clamp(baseWinY, 0, Math.Max(0, sh - curWinH));
            }

            chatShown = true;
            winDlg.Show();
            ApplyChatRect(curWinX, curWinY, curWinW, curWinH);
            MeasureWinOriginOnce();
            chatCtrl?.OverlayOnShown();
        }

        public void CloseChatToBall()
        {
            chatDesiredOpen = false;
            HideChatWindow();
            if (!disposed && IsEnabled(act)) ShowBall();
        }

        void HideChatWindow()
        {
            chatDesiredOpen = false;
            if (winDlg != null && chatShown)
            {
                try { chatCtrl?.OverlayOnHidden(); } catch { }
                try
                {
                    var imm = (InputMethodManager)act.GetSystemService(Context.InputMethodService);
                    var token = winDlg.Window?.DecorView?.WindowToken;
                    if (token != null) imm?.HideSoftInputFromWindow(token, 0);
                }
                catch { }
                try { winDlg.Hide(); } catch { }
            }
            chatShown = false;
            imeActive = false;
            try { chatCtrl?.SetCompactToolsVisible(true); } catch { }
            curWinW = normalWinW;
            curWinH = normalWinH;
            curWinX = baseWinX;
            curWinY = baseWinY;
        }

        void BuildChatWindow()
        {
            GetScreen(out int sw, out int sh);
            winCard = new LinearLayout(act)
            {
                Orientation = Orientation.Vertical,
                Background = UiKit.RoundRect(act, Color.Rgb(251, 253, 255), 20f, Color.Rgb(176, 216, 246), 1.2f)
            };
            winCard.ClipToOutline = true;
            winCard.Clickable = true; // 窗口内部触摸不穿透给游戏
            winCard.Focusable = true;

            // 顶部标题栏（可拖动移动悬浮窗位置）
            var header = AiUiCommon.HBox(act);
            header.SetGravity(GravityFlags.CenterVertical);
            header.SetPadding(Dp(act, 12), 0, Dp(act, 8), 0);
            header.Background = UiKit.RoundRect(act, Color.Rgb(240, 249, 255), 0f);

            var badge = AiUiCommon.Label(act, "AI", 11f, Color.White, true);
            badge.Gravity = GravityFlags.Center;
            badge.Background = UiKit.RoundRect(act, UiKit.AccentDeep, 8f, null, 0f);
            header.AddView(badge, new LinearLayout.LayoutParams(Dp(act, 26), Dp(act, 20)) { RightMargin = Dp(act, 8) });

            var title = AiUiCommon.Label(act, AiUiCommon.Tr("AI 助手"), 14.5f, UiKit.TextMain, true);
            title.SetSingleLine(true);
            header.AddView(title);

            var subtitle = AiUiCommon.Label(act, " · " + AiUiCommon.Tr("攻略问答"), 11f, UiKit.TextMuted, false);
            subtitle.SetSingleLine(true);
            header.AddView(subtitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            var closeBtn = AiUiCommon.Label(act, "✕", 15f, UiKit.TextMuted, true);
            closeBtn.Gravity = GravityFlags.Center;
            closeBtn.Background = UiKit.RoundRect(act, Color.Rgb(228, 241, 251), 17f, null, 0f);
            closeBtn.Clickable = true;
            closeBtn.Click += (s, e) => { try { CloseChatToBall(); } catch { } };
            header.AddView(closeBtn, new LinearLayout.LayoutParams(Dp(act, 32), Dp(act, 32)) { LeftMargin = Dp(act, 8) });

            float hSlop = ViewConfiguration.Get(act).ScaledTouchSlop;
            float hDownX = 0f, hDownY = 0f;
            int hStartX = 0, hStartY = 0;
            bool hDragging = false;
            header.Touch += (s, e) =>
            {
                try
                {
                    var ev = e.Event;
                    if (ev == null) { e.Handled = false; return; }
                    switch (ev.ActionMasked)
                    {
                        case MotionEventActions.Down:
                            hDownX = ev.RawX;
                            hDownY = ev.RawY;
                            hStartX = curWinX;
                            hStartY = curWinY;
                            hDragging = false;
                            e.Handled = true;
                            break;
                        case MotionEventActions.Move:
                            float dx = ev.RawX - hDownX;
                            float dy = ev.RawY - hDownY;
                            if (!hDragging && (float)Math.Sqrt(dx * dx + dy * dy) > hSlop) hDragging = true;
                            if (hDragging)
                            {
                                GetScreen(out int sw2, out int sh2);
                                int nx = Math.Clamp(hStartX + (int)dx, 0, Math.Max(0, sw2 - curWinW));
                                int ny = Math.Clamp(hStartY + (int)dy, 0, Math.Max(0, sh2 - curWinH));
                                curWinX = nx;
                                curWinY = ny;
                                if (!imeActive)
                                {
                                    baseWinX = nx;
                                    baseWinY = ny;
                                }
                                ApplyChatRect(nx, ny, curWinW, curWinH);
                            }
                            e.Handled = true;
                            break;
                        case MotionEventActions.Up:
                            if (hDragging && !imeActive)
                            {
                                GetScreen(out int sw3, out int sh3);
                                try
                                {
                                    Prefs.Edit()
                                        .PutFloat(KeyWinX, (float)curWinX / Math.Max(1, sw3))
                                        .PutFloat(KeyWinY, (float)curWinY / Math.Max(1, sh3))
                                        .Apply();
                                }
                                catch { }
                            }
                            e.Handled = true;
                            break;
                        default:
                            e.Handled = true;
                            break;
                    }
                }
                catch { e.Handled = true; }
            };

            winCard.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(act, 44)));
            var div = new View(act);
            div.SetBackgroundColor(Color.Argb(120, 176, 216, 246));
            winCard.AddView(div, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(act, 1))));

            chatContentHost = new FrameLayout(act);
            loadingTv = AiUiCommon.Label(act, AiUiCommon.Tr("正在加载对话…"), 12.5f, UiKit.TextMuted, false);
            loadingTv.Gravity = GravityFlags.Center;
            chatContentHost.AddView(loadingTv, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            winCard.AddView(chatContentHost, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

            // 读取上次保存的悬浮窗位置
            ComputeNormalWindowSize();
            float wx = Prefs.GetFloat(KeyWinX, -1f);
            float wy = Prefs.GetFloat(KeyWinY, -1f);
            if (wx >= 0f && wy >= 0f && !float.IsNaN(wx) && !float.IsNaN(wy))
            {
                baseWinX = (int)(wx * sw);
                baseWinY = (int)(wy * sh);
            }
            else
            {
                baseWinX = (sw - normalWinW) / 2;
                baseWinY = (int)((sh - normalWinH) * 0.46f);
            }
            curWinW = normalWinW;
            curWinH = normalWinH;
            curWinX = Math.Clamp(baseWinX, 0, Math.Max(0, sw - curWinW));
            curWinY = Math.Clamp(baseWinY, 0, Math.Max(0, sh - curWinH));
            baseWinX = curWinX;
            baseWinY = curWinY;

            winDlg = NewOverlayDialog(act);
            winDlg.BackCallback = CloseChatToBall;
            winDlg.SetContentView(winCard);

            var w = winDlg.Window;
            if (w != null)
            {
                w.AddFlags(WindowManagerFlags.NotTouchModal);
                w.ClearFlags(WindowManagerFlags.DimBehind | WindowManagerFlags.Fullscreen);
                w.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateUnspecified);
                w.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                w.DecorView.SetPadding(0, 0, 0, 0);
            }

            // 软键盘高度监听，悬浮窗始终停在键盘上方
            AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(winCard, new ImeListener(OnImeChanged));
            winCard.RequestApplyInsets();
            maxDecorHeight = curWinH;
            winCard.ViewTreeObserver.GlobalLayout += (s, e) =>
            {
                if (disposed || !chatShown) return;
                try
                {
                    // 兜底：Android 11 以下部分 ROM 的 IME insets 不回调时，用窗口自身被压缩的高度差估算键盘
                    if (Build.VERSION.SdkInt < BuildVersionCodes.R && winCard.RootView != null)
                    {
                        int rootH = winCard.RootView.Height;
                        if (rootH > maxDecorHeight) maxDecorHeight = rootH;
                        int diff = maxDecorHeight - rootH;
                        OnImeChanged(diff > Dp(act, 120) ? diff : 0);
                    }
                }
                catch { }
            };

            chatShown = true;
            winDlg.Show();
            ApplyChatRect(curWinX, curWinY, curWinW, curWinH);
            MeasureWinOriginOnce();

            // 后台读历史，避免卡游戏 UI 线程
            buildingChat = true;
            Task.Run(() =>
            {
                var history = AiConfigStore.LoadHistorySync();
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        buildingChat = false;
                        if (disposed || winDlg == null || winDlg.Window == null) return;
                        chatCtrl = new AiChatController(act, history, out var rootView, true, winDlg.Window);
                        chatRootView = rootView;
                        loadingTv.Visibility = ViewStates.Gone;
                        chatContentHost.AddView(chatRootView, new FrameLayout.LayoutParams(
                            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                        if (chatShown && chatDesiredOpen)
                            chatCtrl.OverlayOnShown();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("Build AiChatController in game err: " + ex);
                        try
                        {
                            loadingTv.Visibility = ViewStates.Visible;
                            loadingTv.Text = AiUiCommon.Tr("打开对话失败，请重试");
                        }
                        catch { }
                    }
                });
            });
        }

        void ApplyChatRect(int x, int y, int w, int h)
        {
            var win = winDlg?.Window;
            if (win == null) return;
            try
            {
                var lp = win.Attributes;
                lp.Gravity = GravityFlags.Top | GravityFlags.Start;
                lp.Width = w;
                lp.Height = h;
                lp.WindowAnimations = 0;
                int ox = winOriginMeasured ? winOriginDx : 0;
                int oy = winOriginMeasured ? winOriginDy : 0;
                lp.X = x + ox;
                lp.Y = y + oy;
                win.Attributes = lp;
                win.WindowManager?.UpdateViewLayout(win.DecorView, lp);
                curWinX = x; curWinY = y; curWinW = w; curWinH = h;
            }
            catch (Exception ex) { Console.WriteLine("ApplyChatRect err: " + ex.Message); }
        }

        void MeasureWinOriginOnce()
        {
            if (winOriginMeasured || winDlg == null) return;
            var w = winDlg.Window;
            if (w == null) return;
            w.DecorView.Post(() =>
            {
                try
                {
                    if (winOriginMeasured || winDlg == null) return;
                    int[] loc = new int[2];
                    w.DecorView.GetLocationOnScreen(loc);
                    var lp = w.Attributes;
                    winOriginDx = lp.X - loc[0];
                    winOriginDy = lp.Y - loc[1];
                    winOriginMeasured = true;
                    ApplyChatRect(curWinX, curWinY, curWinW, curWinH);
                }
                catch { }
            });
        }

        int maxDecorHeight;

        void OnImeChanged(int imeBottomPx)
        {
            try
            {
                if (disposed || winDlg == null || !chatShown || !chatDesiredOpen) return;
                bool kbOpen = imeBottomPx > Dp(act, 90);
                GetScreen(out int sw, out int sh);
                chatCtrl?.SetCompactToolsVisible(!kbOpen);

                if (kbOpen)
                {
                    imeActive = true;
                    int keyboardTop = sh - imeBottomPx;
                    int availH = keyboardTop - Dp(act, 12);
                    int targetH = Math.Max(Dp(act, 135), Math.Min(normalWinH, availH));
                    int targetW = Math.Min(normalWinW, sw - Dp(act, 16));
                    int targetY = keyboardTop - Dp(act, 8) - targetH;
                    if (targetY < Dp(act, 4)) targetY = Dp(act, 4);
                    int targetX = Math.Clamp(baseWinX, 0, Math.Max(0, sw - targetW));
                    if (targetX != curWinX || targetY != curWinY || targetW != curWinW || targetH != curWinH)
                        ApplyChatRect(targetX, targetY, targetW, targetH);
                }
                else if (imeActive)
                {
                    imeActive = false;
                    curWinW = normalWinW;
                    curWinH = normalWinH;
                    int tx = Math.Clamp(baseWinX, 0, Math.Max(0, sw - curWinW));
                    int ty = Math.Clamp(baseWinY, 0, Math.Max(0, sh - curWinH));
                    ApplyChatRect(tx, ty, curWinW, curWinH);
                }
            }
            catch (Exception ex) { Console.WriteLine("OnImeChanged err: " + ex.Message); }
        }

        public void DisposeAll()
        {
            if (disposed) return;
            disposed = true;
            try { chatCtrl?.Dispose(); } catch { }
            try { if (ballDlg != null) ballDlg.Dismiss(); } catch { }
            try { if (winDlg != null) winDlg.Dismiss(); } catch { }
            chatShown = false;
            ballShown = false;
        }
    }
}
