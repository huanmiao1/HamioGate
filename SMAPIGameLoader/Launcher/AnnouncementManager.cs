using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;
using System.Threading.Tasks;
using Activity = Android.App.Activity;
using Path = System.IO.Path;
using OperationCanceledException = System.OperationCanceledException;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 开屏与回前台公告：开屏动画结束后拉取服务器公告弹出；切回前台（节流）也会补拉，后台刚发公告切回来就能看到。
/// 后台可设置是否启用、是否允许关闭（× / 返回键 / 点外部）、是否允许「不再提示」。
/// </summary>
internal static class AnnouncementManager
{
    static Dialog activeDialog;
    static string shownKeyThisSession = "";
    static DateTime lastAutoCheckUtc = DateTime.MinValue;
    static bool inFlight;
    static readonly object sync = new object();

    public static void ShowAfterSplash(Activity activity)
    {
        ScheduleAutoCheck(activity, minIntervalSeconds: 3, delayMs: 120);
    }

    /// <summary>LauncherActivity.OnResume 调用：跳过开屏动画期间（由开屏回调负责首次检查），其余回前台按节流补拉。</summary>
    public static void OnHostResume(Activity activity)
    {
        try
        {
            if (SplashOverlay.IsShowing) return;
        }
        catch { }
        ScheduleAutoCheck(activity, minIntervalSeconds: 10, delayMs: 450);
    }

    static void ScheduleAutoCheck(Activity activity, double minIntervalSeconds, int delayMs)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed) return;
        try
        {
            var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper);
            handler.PostDelayed(() =>
            {
                try { RunAutoCheck(activity, minIntervalSeconds); }
                catch (Exception ex) { Console.WriteLine("announcement auto err: " + ex.Message); }
            }, delayMs);
        }
        catch (Exception ex)
        {
            Console.WriteLine("announcement schedule err: " + ex.Message);
        }
    }

    static string AnnKey(UpdateManager.RemoteAnnouncement ann)
    {
        if (!string.IsNullOrWhiteSpace(ann.Id)) return "id:" + ann.Id.Trim();
        return "txt:" + (ann.Title ?? "") + "|" + (ann.Content ?? "");
    }

    static void RunAutoCheck(Activity activity, double minIntervalSeconds)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed) return;

        lock (sync)
        {
            if (inFlight) return;
            if (activeDialog != null)
            {
                try { if (activeDialog.IsShowing) return; } catch { }
                activeDialog = null;
            }
            if ((DateTime.UtcNow - lastAutoCheckUtc).TotalSeconds < minIntervalSeconds) return;
            inFlight = true;
            lastAutoCheckUtc = DateTime.UtcNow;
        }

        Task.Run(async () =>
        {
            UpdateManager.RemoteAnnouncement ann = null;
            try
            {
                var cfg = await UpdateManager.FetchRemoteConfigAsync().ConfigureAwait(false);
                ann = cfg?.Announcement;
            }
            catch (Exception ex)
            {
                Console.WriteLine("announcement fetch err: " + ex.Message);
            }
            finally
            {
                lock (sync) { inFlight = false; }
            }

            if (ann == null || !ann.Enabled) return;
            if (string.IsNullOrWhiteSpace(ann.Title) && string.IsNullOrWhiteSpace(ann.Content)) return;

            string key = AnnKey(ann);
            var ctx = activity.ApplicationContext ?? activity;
            string dismissedKey = UpdateManager.GetDontShowId(ctx);
            if (!string.IsNullOrEmpty(dismissedKey) && dismissedKey == key) return;

            activity.RunOnUiThread(() =>
            {
                try
                {
                    if (activity.IsFinishing || activity.IsDestroyed) return;
                    if (activeDialog != null)
                    {
                        try { if (activeDialog.IsShowing) return; } catch { }
                        activeDialog = null;
                    }
                    if (shownKeyThisSession == key) return;
                    shownKeyThisSession = key;
                    ShowDialog(activity, ann);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("announcement dialog err: " + ex);
                }
            });
        });
    }

    /// <summary>
    /// 手动拉取并展示服务器公告（供「关于软件 → 获取公告」测试/查看用）。
    /// 忽略「本次已弹过」与「不再提示」过滤；失败时弹出具体错误原因。返回最新配置（失败返回 null）。
    /// </summary>
    public static async Task<UpdateManager.RemoteConfig> CheckManualAsync(Activity activity)
    {
        if (activity == null || activity.IsFinishing || activity.IsDestroyed) return null;
        try
        {
            var cfg = await UpdateManager.FetchRemoteConfigAsync(default, true); // 强制刷新并保持在 UI 同步上下文继续执行
            if (activity.IsFinishing || activity.IsDestroyed) return cfg;
            var ann = cfg?.Announcement;
            if (ann == null || !ann.Enabled || (string.IsNullOrWhiteSpace(ann.Title) && string.IsNullOrWhiteSpace(ann.Content)))
            {
                Toast.MakeText(activity, LanguageManager.T("当前没有已发布的公告"), ToastLength.Short)?.Show();
                return cfg;
            }
            ShowDialog(activity, ann);
            return cfg;
        }
        catch (Exception ex)
        {
            activity.RunOnUiThread(() =>
            {
                if (!activity.IsFinishing && !activity.IsDestroyed)
                    UpdateManager.ShowAlert(activity, LanguageManager.T("获取公告失败"), ex.Message);
            });
            return null;
        }
    }

    static TextView MakeText(Android.Content.Context c, string text, float sp, Color color, bool bold)
    {
        var tv = new TextView(c);
        tv.Text = text ?? "";
        tv.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
        tv.SetTextColor(color);
        tv.SetIncludeFontPadding(false);
        tv.SetLineSpacing(0f, 1.25f);
        if (bold) tv.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        return tv;
    }

    static void ShowDialog(Activity activity, UpdateManager.RemoteAnnouncement ann)
    {
        bool land = UiKit.IsLandscape(activity);
        var card = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        card.SetPadding(UiKit.Dp(activity, land ? 22 : 18), UiKit.Dp(activity, land ? 16 : 18),
            UiKit.Dp(activity, land ? 22 : 18), UiKit.Dp(activity, land ? 14 : 16));
        card.Background = UiKit.RoundRect(activity, Color.Rgb(250, 253, 255), 22f, UiKit.Stroke);
        card.Elevation = UiKit.Dp(activity, 12);

        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        string titleText = string.IsNullOrWhiteSpace(ann.Title) ? LanguageManager.T("官方公告") : ann.Title;
        var titleView = MakeText(activity, titleText, land ? 15.5f : 17f, FrostKit.Ink, true);
        header.AddView(titleView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = UiKit.Dp(activity, 8) });

        Dialog dialog = null;
        CheckBox dontShow = null;
        Action dismiss = () => { try { dialog?.Dismiss(); } catch { } };

        if (ann.Closable)
        {
            var closeBtn = new TextView(activity);
            closeBtn.Text = "✕";
            closeBtn.Gravity = GravityFlags.Center;
            closeBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 12f);
            closeBtn.SetTextColor(FrostKit.InkSub);
            closeBtn.Background = FrostKit.RippleGlass(activity, 16f, 150);
            closeBtn.Clickable = true;
            closeBtn.Focusable = true;
            var clp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 32), UiKit.Dp(activity, 32));
            header.AddView(closeBtn, clp);
            closeBtn.Click += (s, e) => dismiss();
        }
        card.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var contentView = MakeText(activity, ann.Content ?? "", 13f, FrostKit.Ink, false);
        contentView.SetLineSpacing(UiKit.Dp(activity, 3), 1.32f);
        contentView.SetTextIsSelectable(true);
        var bodyScroll = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.Never
        };
        bodyScroll.AddView(contentView, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var bodyLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        bodyLp.TopMargin = UiKit.Dp(activity, 10);
        card.AddView(bodyScroll, bodyLp);

        UiKit.RealScreenSize(activity, out _, out var screenH);
        int maxBodyH = (int)(screenH * (land ? 0.42 : 0.38));
        bodyScroll.Post(() =>
        {
            try
            {
                if (contentView.Height > maxBodyH)
                {
                    var lp = (LinearLayout.LayoutParams)bodyScroll.LayoutParameters;
                    lp.Height = maxBodyH;
                    bodyScroll.LayoutParameters = lp;
                }
            }
            catch { }
        });

        var footer = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        footer.SetGravity(GravityFlags.CenterVertical);
        var flp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        flp.TopMargin = UiKit.Dp(activity, 14);
        card.AddView(footer, flp);

        if (ann.DontShowAgain)
        {
            dontShow = new CheckBox(activity);
            dontShow.Text = LanguageManager.T("不再提示");
            dontShow.SetTextSize(Android.Util.ComplexUnitType.Sp, 11.5f);
            dontShow.SetTextColor(FrostKit.InkSub);
            dontShow.SetPadding(0, 0, 0, 0);
            try { dontShow.ButtonTintList = ColorStateList.ValueOf(UiKit.Accent); } catch { }
            dontShow.SetMinHeight(UiKit.Dp(activity, 32));
            footer.AddView(dontShow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }
        var spacer = new Space(activity);
        footer.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));

        var okBtn = FrostKit.PillButton(activity, "我知道了", true, 38f, 12.5f);
        okBtn.Gravity = GravityFlags.Center;
        footer.AddView(okBtn, new LinearLayout.LayoutParams(UiKit.Dp(activity, 112), UiKit.Dp(activity, 38)));

        okBtn.Click += (s, e) => dismiss();

        var frame = new FrameLayout(activity);
        frame.SetPadding(UiKit.Dp(activity, land ? 56 : 22), UiKit.Dp(activity, 24),
            UiKit.Dp(activity, land ? 56 : 22), UiKit.Dp(activity, 24));
        int maxW = land ? UiKit.Dp(activity, 560) : ViewGroup.LayoutParams.MatchParent;
        frame.AddView(card, new FrameLayout.LayoutParams(maxW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        frame.Click += (s, e) => { };

        dialog = new Dialog(activity, Android.Resource.Style.ThemeTranslucentNoTitleBar);
        dialog.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window?.SetDimAmount(0.42f);
        dialog.Window?.AddFlags(WindowManagerFlags.DimBehind);
        dialog.SetCancelable(ann.Closable);
        dialog.SetCanceledOnTouchOutside(ann.Closable);
        dialog.SetContentView(frame);

        bool cleaned = false;
        Action cleanup = () =>
        {
            if (cleaned) return;
            cleaned = true;
            try
            {
                if (ReferenceEquals(activeDialog, dialog)) activeDialog = null;
                if (dontShow != null && dontShow.Checked)
                {
                    var ctx = activity.ApplicationContext ?? activity;
                    UpdateManager.SetDontShowId(ctx, AnnKey(ann));
                }
            }
            catch { }
        };
        dialog.DismissEvent += (s, e) => cleanup();
        dialog.CancelEvent += (s, e) => cleanup();

        activeDialog = dialog;
        dialog.Show();
        dialog.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        UiKit.AnimateDialogIn(card);
    }
}
