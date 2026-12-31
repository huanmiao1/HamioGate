using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     关于作者弹窗。自绘清爽奶油白卡片，横屏紧凑左标右值，内容在滚动区内、关闭按钮固定在底部，任何语言/方向都不裁切。
///     内置「软件更新」：手动输入 GitHub Releases 总地址，自动检测最新正式版与测试版，并支持多线程下载安装。
/// </summary>
internal static class AboutDialog
{
    public static void Show(Activity activity)
    {
        bool land = UiKit.IsLandscape(activity);
        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(UiKit.Dp(activity, land ? 20 : 18), UiKit.Dp(activity, land ? 12 : 16),
            UiKit.Dp(activity, land ? 20 : 18), UiKit.Dp(activity, land ? 10 : 14));
        root.Background = UiKit.RoundRect(activity, Color.Rgb(250, 253, 255), 22f, UiKit.Stroke);

        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);

        var iconId = activity.Resources.GetIdentifier("icon", "drawable", activity.PackageName);
        if (iconId == 0)
            iconId = activity.Resources.GetIdentifier("Icon", "drawable", activity.PackageName);
        View logoView;
        if (iconId != 0)
        {
            var image = new ImageView(activity);
            image.SetImageResource(iconId);
            image.SetScaleType(ImageView.ScaleType.CenterInside);
            image.Background = null;
            logoView = image;
        }
        else
        {
            var letter = UiKit.Text(activity, "H", 20f, UiKit.AccentDeep, true);
            letter.Gravity = GravityFlags.Center;
            letter.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 22f);
            logoView = letter;
        }
        int logoSize = land ? 38 : 44;
        header.AddView(logoView, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, logoSize), UiKit.Dp(activity, logoSize)));

        var titleCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var titleLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(activity, 12);
        header.AddView(titleCol, titleLp);

        titleCol.AddView(UiKit.Text(activity, LanguageManager.T("关于 HamioGate"),
            land ? 15.5f : 16f, UiKit.TextMain, true));
        var sub = UiKit.Text(activity, LanguageManager.T("HamioGate · SMAPI 启动器"), 10f, UiKit.TextMuted, true);
        sub.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        titleCol.AddView(sub);

        root.AddView(header, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var div = UiKit.Divider(activity, 0, land ? 4 : 6);
        root.AddView(div);

        var scroll = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.Never,
            FillViewport = false
        };
        var body = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        scroll.AddView(body, new ScrollView.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        AddInfo(activity, body, land, LanguageManager.T("作者"), "哔哩哔哩@鲩缪");
        AddInfo(activity, body, land, LanguageManager.T("辅助模型"), "DeepSeek V4.1 Flash");
        AddInfo(activity, body, land, LanguageManager.T("QQ 交流群"), "751138091");
        AddInfo(activity, body, land, LanguageManager.T("项目基础"),
            LanguageManager.T("GitHub 作者 NRTnarathip 开源的 NRT SMAPI-Android-1.1.7，二次开发完成"));

        // ---------------- 软件更新（Releases 地址由服务器控制台统一配置，不提供手动输入） ----------------
        body.AddView(UiKit.Divider(activity, land ? 2 : 4, land ? 4 : 6));

        var updateHead = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        updateHead.SetGravity(GravityFlags.CenterVertical);
        var upTitle = UiKit.Text(activity, LanguageManager.T("软件更新"), 13.5f, UiKit.TextMain, true);
        updateHead.AddView(upTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var curTv = UiKit.Text(activity,
            LanguageManager.T("当前版本：{0}", UpdateManager.CurrentVersionName(activity)),
            10.5f, UiKit.TextMuted, true);
        updateHead.AddView(curTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        body.AddView(updateHead);

        var srcHint = UiKit.Text(activity, LanguageManager.T("更新地址由服务器控制台统一配置"), 10f, UiKit.TextMuted);
        srcHint.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        body.AddView(srcHint);

        var checkRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        checkRow.SetGravity(GravityFlags.CenterVertical);
        var checkBtn = FrostKit.PillButton(activity, "检查更新", true, 38f, 12f);
        checkBtn.Gravity = GravityFlags.Center;
        checkRow.AddView(checkBtn, new LinearLayout.LayoutParams(UiKit.Dp(activity, 114), UiKit.Dp(activity, 38)));

        var annBtn = FrostKit.PillButton(activity, "获取公告", false, 38f, 12f);
        annBtn.Gravity = GravityFlags.Center;
        var annLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 104), UiKit.Dp(activity, 38));
        annLp.LeftMargin = UiKit.Dp(activity, 10);
        checkRow.AddView(annBtn, annLp);

        var crLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        crLp.TopMargin = UiKit.Dp(activity, 8);
        body.AddView(checkRow, crLp);

        var statusTv = UiKit.Text(activity, LanguageManager.T("正在从控制台获取更新源…"), 10.5f, UiKit.TextMuted);
        statusTv.SetLineSpacing(0f, 1.25f);
        var stLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        stLp.TopMargin = UiKit.Dp(activity, 8);
        body.AddView(statusTv, stLp);

        var resultsHost = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var rhLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        rhLp.TopMargin = UiKit.Dp(activity, 2);
        body.AddView(resultsHost, rhLp);

        bool checking = false;

        void AddReleaseCard(string badgeKey, UpdateManager.ReleaseInfo info)
        {
            if (info == null)
            {
                var none = UiKit.Text(activity, LanguageManager.T("未找到正式版"), 10.5f, UiKit.TextMuted);
                var nlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                nlp.TopMargin = UiKit.Dp(activity, 4);
                resultsHost.AddView(none, nlp);
                return;
            }

            var card = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            card.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 9), UiKit.Dp(activity, 12), UiKit.Dp(activity, 9));
            card.Background = UiKit.RoundRect(activity, Color.White, 15f, UiKit.Stroke);

            var top = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            top.SetGravity(GravityFlags.CenterVertical);
            bool beta = badgeKey == "最新测试版";
            var badge = UiKit.Text(activity, LanguageManager.T(badgeKey), 9.5f,
                beta ? Color.Rgb(186, 104, 20) : UiKit.AccentDeep, true);
            badge.SetPadding(UiKit.Dp(activity, 8), UiKit.Dp(activity, 3), UiKit.Dp(activity, 8), UiKit.Dp(activity, 3));
            badge.Background = UiKit.RoundRect(activity, beta ? Color.Rgb(255, 244, 229) : UiKit.AccentSoft, 9f);
            badge.SetSingleLine(true);
            top.AddView(badge);

            var tagTv = UiKit.Text(activity, info.VersionText, 13f, UiKit.TextMain, true);
            tagTv.SetSingleLine(true);
            tagTv.Ellipsize = TextUtils.TruncateAt.End;
            var tlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            tlp.LeftMargin = UiKit.Dp(activity, 8);
            top.AddView(tagTv, tlp);
            card.AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            string bodyText = (info.Body ?? "").Trim();
            if (bodyText.Length > 420) bodyText = bodyText.Substring(0, 420).TrimEnd() + "…";
            if (bodyText.Length > 0)
            {
                var bodyTv = UiKit.Text(activity, bodyText, 10.5f, UiKit.TextGray);
                bodyTv.SetLineSpacing(0f, 1.25f);
                var blp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                blp.TopMargin = UiKit.Dp(activity, 6);
                card.AddView(bodyTv, blp);
            }

            string current = UpdateManager.CurrentVersionName(activity);
            bool upToDate = UpdateManager.CompareVersions(info.VersionText, current) <= 0;
            if (upToDate)
            {
                var okTv = UiKit.Text(activity, LanguageManager.T("已是最新版本"), 11f, Color.Rgb(22, 132, 91), true);
                var olp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                olp.TopMargin = UiKit.Dp(activity, 8);
                card.AddView(okTv, olp);
            }
            else if (info.Apk == null)
            {
                var noTv = UiKit.Text(activity, LanguageManager.T("该版本未上传 APK 安装包"), 10.5f, UiKit.TextMuted);
                var nlp2 = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                nlp2.TopMargin = UiKit.Dp(activity, 8);
                card.AddView(noTv, nlp2);
            }
            else
            {
                var captured = info;
                var dlBtn = FrostKit.PillButton(activity, "下载并安装", true, 34f, 11.5f);
                dlBtn.Gravity = GravityFlags.Center;
                dlBtn.Click += (s, e) =>
                {
                    try { UpdateManager.StartDownloadAndInstall(activity, captured); }
                    catch (Exception ex) { UpdateManager.ShowAlert(activity, LanguageManager.T("下载失败"), ex.Message); }
                };
                var dlp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 118), UiKit.Dp(activity, 34));
                dlp.TopMargin = UiKit.Dp(activity, 8);
                card.AddView(dlBtn, dlp);
            }

            var cLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            cLp.TopMargin = UiKit.Dp(activity, 8);
            resultsHost.AddView(card, cLp);
        }

        async Task DoCheckFromServerAsync(bool forceRefresh)
        {
            if (checking) return;
            checking = true;
            checkBtn.Enabled = false;
            checkBtn.Alpha = 0.6f;
            statusTv.Text = LanguageManager.T("正在从控制台获取更新源…");
            try
            {
                UpdateManager.RemoteConfig cfg;
                try
                {
                    cfg = await UpdateManager.FetchRemoteConfigAsync(default, forceRefresh);
                }
                catch (Exception ex)
                {
                    if (!activity.IsFinishing && !activity.IsDestroyed)
                        statusTv.Text = LanguageManager.T("检查更新失败：{0}", ex.Message);
                    return;
                }
                if (activity.IsFinishing || activity.IsDestroyed) return;

                string url = (cfg?.ReleaseUrl ?? "").Trim();
                if (url.Length == 0)
                {
                    resultsHost.RemoveAllViews();
                    statusTv.Text = LanguageManager.T("控制台未设置 Releases 地址");
                    return;
                }
                if (!UpdateManager.TryParseReleasesUrl(url, out var owner, out var repo))
                {
                    resultsHost.RemoveAllViews();
                    statusTv.Text = LanguageManager.T("无法识别的 Releases 地址，应类似 https://github.com/用户名/仓库/releases");
                    return;
                }

                statusTv.Text = LanguageManager.T("正在检测最新正式版与测试版…");
                resultsHost.RemoveAllViews();

                UpdateManager.ReleasesResult res;
                try
                {
                    res = await UpdateManager.FetchReleasesAsync(owner, repo);
                }
                catch (Exception ex)
                {
                    if (!activity.IsFinishing && !activity.IsDestroyed)
                        statusTv.Text = LanguageManager.T("检查更新失败：{0}", ex.Message);
                    return;
                }
                if (activity.IsFinishing || activity.IsDestroyed) return;

                resultsHost.RemoveAllViews();
                var stable = res?.LatestStable;
                var beta = res?.LatestPrerelease;
                bool showBeta = UpdateManager.ShouldShowPrerelease(stable, beta);

                if (stable != null) AddReleaseCard("最新正式版", stable);
                else if (!showBeta) AddReleaseCard("最新正式版", null); // 未找到正式版

                // 测试版只有比最新正式版更新才显示；已有更新正式版（或同号已转正）则不显示测试版
                if (showBeta) AddReleaseCard("最新测试版", beta);

                statusTv.Text = LanguageManager.T("检测完成");
            }
            finally
            {
                checking = false;
                try { checkBtn.Enabled = true; checkBtn.Alpha = 1f; } catch { }
            }
        }

        checkBtn.Click += async (s, e) => await DoCheckFromServerAsync(true);

        annBtn.Click += async (s, e) =>
        {
            if (!annBtn.Enabled) return;
            annBtn.Enabled = false;
            annBtn.Alpha = 0.6f;
            try { await AnnouncementManager.CheckManualAsync(activity); }
            finally
            {
                try { annBtn.Enabled = true; annBtn.Alpha = 1f; } catch { }
            }
        };

        // 打开「关于软件」自动从控制台拉地址并检测，无需手动输入
        _ = DoCheckFromServerAsync(false);

        root.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        float closeH = land ? 36f : 40f;
        var close = UiKit.TonalButton(activity, LanguageManager.T("关闭"), closeH);
        var closeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, closeH));
        closeLp.TopMargin = UiKit.Dp(activity, land ? 8 : 10);
        root.AddView(close, closeLp);

        UiKit.RealScreenSize(activity, out var screenWidth, out var screenHeight);
        var width = land
            ? Math.Min(screenWidth - UiKit.Dp(activity, 48), UiKit.Dp(activity, 580))
            : Math.Min(screenWidth - UiKit.Dp(activity, 48), UiKit.Dp(activity, 380));
        var dialogHeight = land
            ? Math.Min(screenHeight - UiKit.Dp(activity, 28), UiKit.Dp(activity, 368))
            : Math.Min(screenHeight - UiKit.Dp(activity, 64), UiKit.Dp(activity, 480));

        var dialog = new Dialog(activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dialog.SetContentView(root);

        dialog.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window.SetDimAmount(0.38f);
        dialog.Show();

        var wlp = dialog.Window.Attributes;
        wlp.Width = width;
        wlp.Height = dialogHeight;
        wlp.Gravity = GravityFlags.Center;
        wlp.X = 0;
        wlp.Y = 0;
        dialog.Window.Attributes = wlp;
        dialog.Window.SetLayout(width, dialogHeight);
        dialog.Window.SetGravity(GravityFlags.Center);
        UiKit.AnimateDialogIn(root);

        close.Click += (s, e) => UiKit.HideDialogWithAnimation(dialog, root);
    }

    static void AddInfo(Activity activity, LinearLayout parent, bool land, string label, string value)
    {
        if (land)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.Top);
            row.SetPadding(0, UiKit.Dp(activity, 5), 0, UiKit.Dp(activity, 5));

            var labelView = UiKit.Text(activity, label, 10.5f, UiKit.TextMuted, true);
            row.AddView(labelView, new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 88), ViewGroup.LayoutParams.WrapContent));

            var valueView = UiKit.Text(activity, value, 12.5f, UiKit.TextMain);
            valueView.SetTextIsSelectable(true);
            valueView.SetLineSpacing(0f, 1.18f);
            row.AddView(valueView, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f));
            parent.AddView(row, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            var labelView = UiKit.Text(activity, label, 10f, UiKit.TextMuted, true);
            parent.AddView(labelView);

            var valueView = UiKit.Text(activity, value, 12.5f, UiKit.TextMain);
            valueView.SetTextIsSelectable(true);
            valueView.SetLineSpacing(0f, 1.15f);
            valueView.SetPadding(0, UiKit.Dp(activity, 3), 0, UiKit.Dp(activity, 10));
            parent.AddView(valueView);
        }
    }
}
