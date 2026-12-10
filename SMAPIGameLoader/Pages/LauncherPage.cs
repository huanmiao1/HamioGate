using Android.App;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Pages;

/// <summary>
/// 旧版浅蓝白首页：品牌栏、准备卡片、快捷操作。
/// 这一版不再使用大图 Hero 和底部 iOS 标签栏。
/// </summary>
internal class LauncherPage : ScrollView
{
    readonly Activity activity;
    TextView versionValue;
    readonly bool landscape;

    public LauncherPage(Activity activity) : base(activity)
    {
        this.activity = activity;
        landscape = UiKit.IsLandscape(activity);
        Background = UiKit.PageBackground(activity);
        VerticalScrollBarEnabled = false;
        FillViewport = true;

        var content = new LinearLayout(activity);
        LinearLayout left;
        LinearLayout right = null;

        if (landscape)
        {
            // 横屏：页头通栏，下面是等宽双栏。页头、双栏和页脚都共用同一条中轴，
            // 不再让左栏比右栏宽、也不再把“关于”和页脚塞进不同列造成底部错位。
            content.Orientation = Orientation.Vertical;
            content.SetPadding(UiKit.Dp(activity, 8), UiKit.Dp(activity, 2),
                UiKit.Dp(activity, 8), UiKit.Dp(activity, 6));

            var header = BuildHeader();
            content.AddView(header, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            content.AddView(UiKit.Spacer(activity, 6));

            var columns = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            left = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            right = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            columns.AddView(left, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f));
            columns.AddView(new Space(activity), new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 16), 1));
            // 右栏跟随双栏高度，底部页脚才能和左栏下边缘对齐。
            columns.AddView(right, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.MatchParent, 1f));
            content.AddView(columns, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            content.Orientation = Orientation.Vertical;
            content.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 4),
                UiKit.Dp(activity, 20),
                UiKit.UseNavRail(activity)
                    ? UiKit.Dp(activity, 12)
                    : UiKit.NavigationBarHeight(activity) + UiKit.Dp(activity, 82));
            left = content;
        }

        AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (!landscape)
            left.AddView(BuildHeader());
        left.AddView(UiKit.Spacer(activity, landscape ? 2 : 4));
        left.AddView(UiKit.Overline(activity, LanguageManager.T("STARDEW VALLEY")));

        var headline = UiKit.Text(activity, LanguageManager.T("星露谷物语"),
            landscape ? 20f : 22f, UiKit.TextMain, true);
        headline.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        left.AddView(headline);

        var sub = UiKit.Text(activity, LanguageManager.T("Android · SMAPI · 每个版本独立运行"),
            landscape ? 10.5f : 11.5f, UiKit.TextGray);
        sub.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        left.AddView(sub);
        left.AddView(UiKit.Spacer(activity, landscape ? 4 : 6));
        left.AddView(BuildReadyCard());

        // 横屏把社区放在“进入游戏”和“关于”之间，左栏不再只有一张准备卡，
        // 右栏也能腾出高度给下载入口和方卡网格。
        if (landscape)
        {
            var communityLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            communityLp.TopMargin = UiKit.Dp(activity, 6);
            left.AddView(BuildCommunityRow(), communityLp);
        }

        var aboutCompact = landscape ? BuildAboutRow(true) : null;
        if (aboutCompact != null)
        {
            var lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            lp.TopMargin = UiKit.Dp(activity, 1);
            lp.BottomMargin = UiKit.Dp(activity, 2);
            left.AddView(aboutCompact, lp);
        }

        if (landscape)
        {
            // 右栏：快捷操作标题、下载模组、六张方卡，页脚放在右栏底部，
            // 和左栏的“准备卡 + 社区 + 关于”形成接近等高的两条竖列。
            AddQuickHeader(right);
            var downloadLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            downloadLp.BottomMargin = UiKit.Dp(activity, 6);
            right.AddView(BuildDownloadRow(), downloadLp);

            var gridHost = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            AddActionGrid(gridHost);
            right.AddView(gridHost);

            // 用弹性空白把页脚压到右栏底部；左栏内容更高时两栏底边仍然齐平。
            right.AddView(new Space(activity),
                new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            var footerLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            footerLp.TopMargin = UiKit.Dp(activity, 8);
            right.AddView(BuildFooter(true), footerLp);
        }
        else
        {
            left.AddView(BuildQuickSection());
            var aboutLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            aboutLp.TopMargin = UiKit.Dp(activity, 2);
            aboutLp.BottomMargin = UiKit.Dp(activity, 2);
            left.AddView(BuildAboutRow(false), aboutLp);
            left.AddView(BuildFooter());
        }

        UpdateVersionLabel();
    }

    LinearLayout BuildHeader()
    {
        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);

        var icon = new ImageView(activity);
        var iconId = activity.Resources.GetIdentifier("icon", "drawable", activity.PackageName);
        if (iconId == 0)
            iconId = activity.Resources.GetIdentifier("Icon", "drawable", activity.PackageName);
        if (iconId != 0) icon.SetImageResource(iconId);
        icon.SetScaleType(ImageView.ScaleType.CenterInside);
        icon.Background = null;
        var iconSize = landscape ? 40 : 44;
        header.AddView(icon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, iconSize), UiKit.Dp(activity, iconSize)));

        var brand = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var brandLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        brandLp.LeftMargin = UiKit.Dp(activity, 12);
        header.AddView(brand, brandLp);
        brand.AddView(UiKit.Text(activity, "HamioGate", 18f, UiKit.TextMain, true));
        var brandSub = UiKit.Text(activity, "SMAPI LOADER · STARDEW VALLEY",
            9f, UiKit.TextMuted, true);
        brandSub.SetSingleLine(true);
        brandSub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        brandSub.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        brand.AddView(brandSub);

        var right = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        right.SetGravity(GravityFlags.CenterVertical);

        var theme = NewGlassPanel(15f, 0.075f, 10f, 14f);
        theme.ContentDescription = LanguageManager.T("主题配色");
        theme.Clickable = true;
        theme.Focusable = true;
        var brush = new ImageView(activity);
        brush.SetImageResource(Resource.Drawable.ic_action_brush);
        brush.SetScaleType(ImageView.ScaleType.CenterInside);
        brush.SetColorFilter(UiKit.AccentDeep, PorterDuff.Mode.SrcIn);
        var brushLp = new FrameLayout.LayoutParams(
            UiKit.Dp(activity, 16), UiKit.Dp(activity, 16));
        brushLp.Gravity = GravityFlags.Center;
        theme.AddView(brush, brushLp);
        theme.Click += (s, e) => ThemePickerDialog.Show(activity);
        UiKit.Pressable(theme, 0.96f, true);
        right.AddView(theme, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 30), UiKit.Dp(activity, 30)));

        var versionBadge = UiKit.Text(activity, "v" + AppInfo.VersionString, 9.5f,
            UiKit.AccentDeep, true);
        versionBadge.Gravity = GravityFlags.Center;
        versionBadge.SetPadding(UiKit.Dp(activity, 9), 0, UiKit.Dp(activity, 9), 0);
        versionBadge.Background = null;
        var versionGlass = NewGlassPanel(14f, 0.045f, 8f, 12f);
        versionGlass.AddView(versionBadge, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent));
        var badgeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 28));
        // 主题按钮和版本胶囊之间留出呼吸位，横屏右上角不再挤成一团。
        badgeLp.LeftMargin = UiKit.Dp(activity, landscape ? 18 : 10);
        right.AddView(versionGlass, badgeLp);

        header.AddView(right);
        return header;
    }

    View BuildReadyCard()
    {
        var panel = NewGlassCard(22f, 0.055f, 14,
            landscape ? 6 : 8, out var card);

        var status = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        status.SetGravity(GravityFlags.CenterVertical);
        var dot = new View(activity);
        dot.Background = UiKit.RoundRect(activity, UiKit.Accent, 4f);
        status.AddView(dot, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 6), UiKit.Dp(activity, 6)));

        var ready = UiKit.Text(activity, "READY TO PLAY", 10f,
            UiKit.AccentDeep, true);
        var readyLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        readyLp.LeftMargin = UiKit.Dp(activity, 7);
        status.AddView(ready, readyLp);
        status.AddView(UiKit.Text(activity, "ANDROID", 9.5f,
            UiKit.TextMuted, true));
        card.AddView(status);

        var titleRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        titleRow.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        titleRow.AddView(UiKit.Text(activity, LanguageManager.T("农场已准备就绪"),
            landscape ? 15f : 16f, UiKit.TextMain, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var smapi = UiKit.Text(activity, "SMAPI " + SMAPIInstaller.BuiltInVersion,
            9.5f, UiKit.TextGray, true);
        smapi.Gravity = GravityFlags.Center;
        smapi.SetPadding(UiKit.Dp(activity, 9), 0, UiKit.Dp(activity, 9), 0);
        smapi.Background = UiKit.RoundRect(activity,
            ThemeManager.LiquidGlassEnabled
                ? Color.Argb(150, 255, 255, 255)
                : Color.Rgb(246, 250, 248), 9f,
            ThemeManager.LiquidGlassEnabled
                ? Color.Argb(105, 255, 255, 255)
                : Color.Rgb(232, 240, 235));
        titleRow.AddView(smapi, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 22)));
        card.AddView(titleRow);

        var versionRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        versionRow.SetGravity(GravityFlags.CenterVertical);
        var padV = landscape ? 4 : 7;
        versionRow.SetPadding(UiKit.Dp(activity, 11), UiKit.Dp(activity, padV),
            UiKit.Dp(activity, 11), UiKit.Dp(activity, padV));
        versionRow.Background = UiKit.RoundRect(activity,
            ThemeManager.LiquidGlassEnabled
                ? Color.Argb(118, 255, 255, 255)
                : Color.Rgb(246, 250, 248), 17f,
            ThemeManager.LiquidGlassEnabled
                ? Color.Argb(96, 255, 255, 255)
                : Color.Rgb(232, 240, 235));
        versionRow.Clickable = true;
        versionRow.Focusable = true;

        var versionTexts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        versionRow.AddView(versionTexts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        versionTexts.AddView(UiKit.Text(activity, LanguageManager.T("当前版本"),
            10f, UiKit.TextMuted));
        versionValue = UiKit.Text(activity, "", 13.5f, UiKit.AccentDeep, true);
        versionValue.SetSingleLine(true);
        versionValue.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        versionValue.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        versionTexts.AddView(versionValue);
        versionRow.AddView(UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
            20f, UiKit.AccentDeep), new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 20), UiKit.Dp(activity, 20)));
        versionRow.Click += (s, e) => ShowVersionDialog();
        UiKit.Pressable(versionRow, 0.985f);

        var versionLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        versionLp.TopMargin = UiKit.Dp(activity, landscape ? 3 : 5);
        card.AddView(versionRow, versionLp);

        var startHeight = landscape ? 42f : 48f;
        var start = BuildGlassStartButton(LanguageManager.T("进入游戏"), startHeight);
        var startLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, startHeight));
        startLp.TopMargin = UiKit.Dp(activity, landscape ? 3 : 4);
        card.AddView(start, startLp);
        return panel;
    }

    LinearLayout BuildQuickSection()
    {
        var host = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        AddQuickHeader(host);

        var communityLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        communityLp.BottomMargin = UiKit.Dp(activity, 6);
        host.AddView(BuildCommunityRow(), communityLp);

        var downloadLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        downloadLp.BottomMargin = UiKit.Dp(activity, 6);
        host.AddView(BuildDownloadRow(), downloadLp);

        AddActionGrid(host);
        return host;
    }

    void AddQuickHeader(LinearLayout host)
    {
        var header = BuildQuickHeader();
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = UiKit.Dp(activity, 4);
        host.AddView(header, lp);
    }

    View BuildQuickHeader()
    {
        var section = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        section.SetGravity(GravityFlags.CenterVertical);
        section.AddView(UiKit.Text(activity, LanguageManager.T("快捷操作"), 14f,
            UiKit.TextMain, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        section.AddView(UiKit.Overline(activity, LanguageManager.T("QUICK ACTIONS")));
        return section;
    }

    View BuildCommunityRow()
        => BuildInfoRow(Resource.Drawable.ic_action_doc,
            LanguageManager.T("社区"),
            LanguageManager.T("整合包下载与交友"),
            () => UiKit.PushActivity(activity, typeof(CommunityActivity)));

    View BuildDownloadRow()
        => BuildInfoRow(Resource.Drawable.ic_action_download,
            LanguageManager.T("下载模组"),
            LanguageManager.T("输入 Nexus 尾号，内置浏览器打开"),
            () => UiKit.PushActivity(activity, typeof(ModDownloadActivity)));

    void AddActionGrid(LinearLayout host)
    {
        var grid = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var gridLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        gridLp.TopMargin = UiKit.Dp(activity, 4);
        host.AddView(grid, gridLp);

        // 第一排：联机、下载管理、切换 SMAPI 版本，全部改成和下面一样的方卡。
        AddCardRow(grid,
            BuildActionCard(Resource.Drawable.ic_action_coop, LanguageManager.T("联机"),
                LanguageManager.T("创建或加入房间"),
                () => UiKit.PushActivity(activity, typeof(LanRoomActivity))),
            BuildActionCard(Resource.Drawable.ic_action_download, LanguageManager.T("下载管理"),
                LanguageManager.T("查看下载与安装记录"),
                () => UiKit.PushActivity(activity, typeof(DownloadCenterActivity))),
            BuildActionCard(Resource.Drawable.ic_action_layers, LanguageManager.T("切换 SMAPI"),
                LanguageManager.T("内置包与本地 zip"),
                () => SMAPIInstaller.OnClickSwitchSMAPI(null, EventArgs.Empty)));

        // 第二排：原有三张诊断/版本方卡。
        AddCardRow(grid,
            BuildActionCard(Resource.Drawable.ic_action_copy, "启动日志",
                "复制诊断信息",
                () => LogParser.OnClickCopyLog(null, EventArgs.Empty)),
            BuildActionCard(Resource.Drawable.ic_action_doc, "SMAPI 日志",
                "复制错误日志",
                () => LogParser.OnClickCopySMAPILog(null, EventArgs.Empty)),
            BuildActionCard(Resource.Drawable.ic_action_layers, "版本管理",
                "独立模组存档", ShowVersionDialog));
    }

    void ShowVersionDialog()
    {
        try { UiKit.PushActivity(activity, typeof(VersionManagerActivity)); }
        catch (Exception ex) { ErrorDialogTool.Show(ex, "打开版本列表失败"); }
    }

    public void OnShown() => UpdateVersionLabel();

    public void UpdateVersionLabel()
    {
        if (versionValue != null)
            versionValue.Text = LanguageManager.VersionDisplayName(VersionManager.Active.Name);
    }

    /// <summary>一行等宽卡片；平板给更高的卡片，避免三张卡在大屏上显得扁。</summary>
    void AddCardRow(LinearLayout grid, params View[] cards)
    {
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var rowLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        rowLp.BottomMargin = UiKit.Dp(activity, 6);
        grid.AddView(row, rowLp);

        var height = UiKit.IsTablet(activity) ? 118 : (landscape ? 98 : 106);
        for (var i = 0; i < cards.Length; i++)
        {
            var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, height), 1f);
            if (i > 0)
                lp.LeftMargin = UiKit.Dp(activity, 4);
            if (i < cards.Length - 1)
                lp.RightMargin = UiKit.Dp(activity, 4);
            row.AddView(cards[i], lp);
        }
    }

    View BuildActionCard(int iconResId, string title, string subtitle, Action click)
    {
        var panel = NewGlassCard(18f, 0.06f, 12, 10, out var card);
        panel.Clickable = true;
        panel.Focusable = true;

        card.AddView(UiKit.LineIconBadge(activity, iconResId, 30f),
            new LinearLayout.LayoutParams(UiKit.Dp(activity, 30), UiKit.Dp(activity, 30)));

        var titleView = UiKit.Text(activity, title, 12.5f, UiKit.TextMain, true);
        titleView.SetSingleLine(true);
        titleView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        titleView.SetPadding(0, UiKit.Dp(activity, 7), 0, 0);
        card.AddView(titleView);

        var subView = UiKit.Text(activity, subtitle, 9.5f, UiKit.TextGray);
        subView.SetMaxLines(2);
        subView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        subView.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        card.AddView(subView);

        panel.Click += (s, e) => click();
        UiKit.Pressable(panel, 0.98f);
        return panel;
    }

    View BuildInfoRow(int iconResId, string title, string subtitle,
        Action click, bool compact = false)
    {
        var padH = compact ? 9 : 11;
        var padV = compact ? 5 : 8;
        var panel = NewGlassCard(compact ? 14f : 16f, 0.06f,
            padH, padV, out var row);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);
        panel.Clickable = true;
        panel.Focusable = true;

        var badgeSize = compact ? 24 : 30;
        row.AddView(UiKit.LineIconBadge(activity, iconResId, badgeSize),
            new LinearLayout.LayoutParams(
                UiKit.Dp(activity, badgeSize), UiKit.Dp(activity, badgeSize)));

        var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var textLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        textLp.LeftMargin = UiKit.Dp(activity, compact ? 9 : 11);
        row.AddView(texts, textLp);
        texts.AddView(UiKit.Text(activity, title, compact ? 11.5f : 12.5f,
            UiKit.TextMain, true));
        var sub = UiKit.Text(activity, subtitle, compact ? 8.8f : 9.5f,
            UiKit.TextMuted);
        sub.SetPadding(0, UiKit.Dp(activity, compact ? 2 : 3), 0, 0);
        texts.AddView(sub);

        var chevronSize = compact ? 16 : 20;
        row.AddView(UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
            chevronSize, UiKit.AccentDeep), new LinearLayout.LayoutParams(
            UiKit.Dp(activity, chevronSize), UiKit.Dp(activity, chevronSize)));

        panel.Click += (s, e) =>
        {
            try { click(); }
            catch (Exception ex) { ErrorDialogTool.Show(ex, title); }
        };
        UiKit.Pressable(panel, 0.985f);
        return panel;
    }

    View BuildAboutRow(bool compact)
    {
        return BuildInfoRow(Resource.Drawable.ic_action_info,
            LanguageManager.T("关于 HamioGate"),
            LanguageManager.T("版本、作者与详情"),
            () => AboutDialog.Show(activity), compact);
    }

    LiquidGlassPanel NewGlassPanel(float radiusDp, float tint,
        float bevelDp, float refractDp)
    {
        return new LiquidGlassPanel(activity)
        {
            RadiusDp = radiusDp,
            Tint = tint + (ThemeManager.HasCustomBackground ? 0.16f : 0.0f),
            BevelDp = bevelDp,
            RefractDp = refractDp,
            Dispersion = 0.14f,
            Spec = 1f
        };
    }

    LiquidGlassPanel NewGlassCard(float radiusDp, float tint,
        int padH, int padV, out LinearLayout content)
    {
        var panel = NewGlassPanel(radiusDp, tint,
            Math.Min(radiusDp, 20f), Math.Min(radiusDp * 1.35f, 34f));
        content = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        content.SetPadding(UiKit.Dp(activity, padH), UiKit.Dp(activity, padV),
            UiKit.Dp(activity, padH), UiKit.Dp(activity, padV));
        panel.AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    View BuildGlassStartButton(string text, float heightDp)
    {
        var panel = NewGlassPanel(heightDp / 2f, 0.018f,
            Math.Min(18f, heightDp * 0.32f), 24f);
        panel.FlatFill = Color.Rgb(246, 250, 248);
        var label = UiKit.Text(activity, text, 14.5f, UiKit.TextMain, true);
        label.Gravity = GravityFlags.Center;
        panel.AddView(label, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        panel.Clickable = true;
        panel.Focusable = true;
        panel.Click += (s, e) =>
        {
            try { global::SMAPIGameLoader.Launcher.LauncherActivity.Instance.OnClickStartGame(); }
            catch (Exception ex) { ErrorDialogTool.Show(ex, "启动游戏失败"); }
        };
        UiKit.Pressable(panel, 0.985f, true);
        return panel;
    }

    LinearLayout BuildFooter(bool alignRight = false)
    {
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        row.SetGravity(alignRight
            ? GravityFlags.CenterVertical | GravityFlags.End
            : GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(activity, 2),
            UiKit.Dp(activity, landscape ? 2 : 3), 0, 0);

        var dot = new View(activity);
        dot.Background = UiKit.RoundRect(activity, UiKit.Accent, 3f);
        row.AddView(dot, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 6), UiKit.Dp(activity, 6)));

        var text = UiKit.Text(activity, LanguageManager.T("HamioGate · 简洁的 SMAPI 启动器"),
            9.5f, UiKit.TextMuted);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        lp.LeftMargin = UiKit.Dp(activity, 6);
        row.AddView(text, lp);
        return row;
    }
}
