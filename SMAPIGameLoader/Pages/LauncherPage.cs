using System;
using System.Collections.Generic;
using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.Pages;

/// <summary>
/// MiuShell 清爽首页：
/// 顶部品牌行（含版本号与设置按钮）+ Hero 卡（进入游戏上移）+ 快捷功能宫格 + 简洁页脚，横竖屏各自适配居中舒展。
/// 保留全部原有业务跳转；不放帧率锁定/性能调节入口（游戏内侧边栏已有），不放底部冗余锁定与切换条。
/// </summary>
internal class LauncherPage : LinearLayout
{
    readonly Activity activity;
    readonly bool landscape;
    readonly LinearLayout content;
    readonly List<TextView> versionNameViews = new List<TextView>();
    readonly List<View> entranceCards = new List<View>();

    public View StickyCollapseBar { get; private set; } = null;

    public LauncherPage(Activity activity) : base(activity)
    {
        this.activity = activity;
        landscape = UiKit.IsLandscape(activity);
        Orientation = Orientation.Vertical;
        SetGravity(GravityFlags.CenterHorizontal);
        Background = null;

        var scroll = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = false,
            OverScrollMode = OverScrollMode.Never,
            FillViewport = true,
            Background = null
        };
        AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        content = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        // 页面铺满全屏（pageHost 竖屏与横屏都不再留上下 padding），状态栏与底部/悬浮导航的间距放进
        // 可滚动内容里，滚动时内容可穿过透明状态栏与悬浮导航条下方，不会被硬切。
        int insetTop = landscape ? 0 : UiKit.StatusBarHeight(activity) + UiKit.Dp(activity, 14);
        int insetBottom = landscape ? 0 : UiKit.NavigationBarHeight(activity) + UiKit.Dp(activity, 88);
        content.SetPadding(
            UiKit.Dp(activity, landscape ? 4 : 20),
            UiKit.Dp(activity, landscape ? 10 : 8) + insetTop,
            UiKit.Dp(activity, landscape ? 4 : 20),
            UiKit.Dp(activity, landscape ? 14 : 12) + insetBottom);
        if (landscape)
        {
            // 横屏一屏高度较矮：内容在可用高度里垂直居中，避免全挤在顶部下方大片空白
            content.SetGravity(GravityFlags.CenterVertical);
            scroll.AddView(content, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }
        else
        {
            scroll.AddView(content, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        BuildLayout();
    }

    bool entrancePlayed;
    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (!entrancePlayed)
        {
            entrancePlayed = true;
            Post(() =>
            {
                try { PlayEntranceStagger(); }
                catch (Exception ex) { Console.WriteLine("entrance anim err: " + ex); }
            });
        }
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (w <= 0) return;
        // 大屏/横屏内容居中限宽，视觉更接近 MiuShell 的舒展布局
        int maxW = landscape ? UiKit.Dp(activity, 760) : UiKit.Dp(activity, 560);
        int targetW = Math.Min(w, maxW);
        var scroll = GetChildAt(0);
        if (scroll != null)
        {
            var lp = scroll.LayoutParameters as LinearLayout.LayoutParams;
            if (lp != null && lp.Width != targetW)
            {
                lp.Width = targetW;
                scroll.LayoutParameters = lp;
            }
        }
    }

    void BuildLayout()
    {
        content.AddView(BuildBrandRow());

        var hero = BuildHeroCard();
        var heroLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        heroLp.TopMargin = UiKit.Dp(activity, landscape ? 10 : 14);
        content.AddView(hero, heroLp);
        entranceCards.Add(hero);

        var aiCard = BuildAiEntryCard();
        var aiCardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        aiCardLp.TopMargin = UiKit.Dp(activity, landscape ? 8 : 10);
        content.AddView(aiCard, aiCardLp);
        entranceCards.Add(aiCard);

        if (!landscape)
        {
            var sec = BuildSectionHead();
            var secLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            secLp.TopMargin = UiKit.Dp(activity, 20);
            secLp.BottomMargin = UiKit.Dp(activity, 10);
            content.AddView(sec, secLp);
        }

        // 快捷功能宫格：竖屏 2 列 x 3 行，横屏 3 列 x 2 行（横屏卡片加高，撑满一屏）
        var grid = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var actions = BuildActionItems();
        int cols = landscape ? 3 : 2;
        float cardH = landscape ? 58f : 88f;
        int gap = UiKit.Dp(activity, landscape ? 10 : 10);
        int rows = (int)Math.Ceiling(actions.Count / (double)cols);

        for (int r = 0; r < rows; r++)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            for (int c = 0; c < cols; c++)
            {
                int idx = r * cols + c;
                if (idx >= actions.Count) break;
                var item = actions[idx];
                var card = BuildQuickCard(item.Title, item.Sub, item.Icon, item.OnClick);
                var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, cardH), 1f);
                if (c > 0) lp.LeftMargin = gap;
                if (r < rows - 1) lp.BottomMargin = gap;
                row.AddView(card, lp);
            }
            grid.AddView(row, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        var gridLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        gridLp.TopMargin = UiKit.Dp(activity, landscape ? 10 : 0);
        content.AddView(grid, gridLp);

        // 页脚：品牌小蓝点 + 说明 + 右侧「关于」小字按钮
        var footer = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal
        };
        footer.SetGravity(GravityFlags.CenterVertical);
        var dot = new View(activity);
        var dotShape = new GradientDrawable();
        dotShape.SetShape(ShapeType.Oval);
        dotShape.SetColor(UiKit.Accent);
        dot.Background = dotShape;
        footer.AddView(dot, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 6), UiKit.Dp(activity, 6)));

        var footText = Text(LanguageManager.T("简洁的启动器") + " · NRT 4.5.2.6", 10f, UiKit.TextMuted, false);
        var ftLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        ftLp.LeftMargin = UiKit.Dp(activity, 8);
        footer.AddView(footText, ftLp);

        footer.AddView(new Space(activity), new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var about = Text(LanguageManager.T("关于"), landscape ? 11f : 10.5f, UiKit.Accent, true);
        about.Clickable = true;
        about.Focusable = true;
        about.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 4), UiKit.Dp(activity, 4));
        about.Click += (s, e) =>
        {
            try { AboutDialog.Show(activity); } catch (Exception ex) { Console.WriteLine(ex); }
        };
        footer.AddView(about);

        var footerLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        footerLp.TopMargin = UiKit.Dp(activity, landscape ? 8 : 10);
        content.AddView(footer, footerLp);
    }

    View BuildBrandRow()
    {
        var row = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal
        };
        row.SetGravity(GravityFlags.CenterVertical);

        int boxSize = UiKit.Dp(activity, landscape ? 36 : 42);
        var mark = new FrameLayout(activity);
        mark.Background = UiKit.RoundRect(activity, Color.Rgb(255, 255, 255), landscape ? 10f : 12f,
            Color.Rgb(216, 229, 242), 1f);
        var icon = new ImageView(activity);
        icon.SetScaleType(Android.Widget.ImageView.ScaleType.CenterInside);
        icon.SetImageResource(Resource.Drawable.Icon);
        int ip = UiKit.Dp(activity, landscape ? 4 : 5);
        icon.SetPadding(ip, ip, ip, ip);
        mark.AddView(icon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        row.AddView(mark, new LinearLayout.LayoutParams(boxSize, boxSize));

        var titles = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var title = Text("HamioGate", landscape ? 20f : 23f, Color.Rgb(20, 22, 26), true, bold: true);
        title.LetterSpacing = 0.01f;
        titles.AddView(title);
        var sub = Text("STARDEW VALLEY · SMAPI NRT", 9.5f, Color.Rgb(138, 148, 163), true);
        sub.LetterSpacing = 0.12f;
        sub.SetSingleLine(true);
        var subLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        subLp.TopMargin = UiKit.Dp(activity, 2);
        titles.AddView(sub, subLp);

        var tlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        tlp.LeftMargin = UiKit.Dp(activity, landscape ? 9 : 12);
        row.AddView(titles, tlp);

        string ver = "1.4.0";
        try
        {
            var info = activity.PackageManager.GetPackageInfo(activity.PackageName, 0);
            if (!string.IsNullOrWhiteSpace(info.VersionName)) ver = info.VersionName;
        }
        catch { }
        var verPill = Text("v" + ver, 11f, UiKit.AccentDeep, true);
        verPill.Gravity = GravityFlags.Center;
        verPill.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 11f);
        verPill.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 10), UiKit.Dp(activity, 4));

        // 设置按钮（原「主题与语言」入口）：紧贴 v1.3.0 版本胶囊左侧
        int setSize = UiKit.Dp(activity, landscape ? 36 : 38);
        var settings = new FrameLayout(activity);
        settings.Clickable = true;
        settings.Focusable = true;
        settings.ContentDescription = LanguageManager.T("设置");
        settings.Background = UiKit.Ripple(activity, UiKit.AccentSoft,
            landscape ? 18f : 19f, UiKit.AccentGhost, UiKit.AccentBorder, 1f);
        UiKit.Pressable(settings, 0.92f);
        var setIcon = new ImageView(activity);
        setIcon.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
        setIcon.SetImageResource(Resource.Drawable.ic_action_brush);
        setIcon.SetColorFilter(UiKit.Accent, PorterDuff.Mode.SrcIn);
        int setPad = UiKit.Dp(activity, landscape ? 8 : 9);
        setIcon.SetPadding(setPad, setPad, setPad, setPad);
        settings.AddView(setIcon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        settings.Click += (s, e) =>
        {
            try { ThemePickerDialog.Show(activity); }
            catch (Exception ex) { Console.WriteLine("open settings err: " + ex); }
        };
        var setLp = new LinearLayout.LayoutParams(setSize, setSize);
        setLp.RightMargin = UiKit.Dp(activity, 8);
        row.AddView(settings, setLp);
        row.AddView(verPill);

        return row;
    }

    View BuildAiEntryCard()
    {
        var card = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        card.SetGravity(GravityFlags.CenterVertical);
        int padH = landscape ? 14 : 15;
        card.SetPadding(UiKit.Dp(activity, padH), UiKit.Dp(activity, landscape ? 6 : 9),
            UiKit.Dp(activity, padH), UiKit.Dp(activity, landscape ? 6 : 9));
        card.SetMinimumHeight(UiKit.Dp(activity, landscape ? 44 : 54));
        card.Background = MiuCardRipple(18f);
        card.Clickable = true;
        card.Focusable = true;
        UiKit.Pressable(card, 0.97f);

        var iconBox = new FrameLayout(activity);
        iconBox.Background = UiKit.RoundRect(activity, UiKit.Accent, 10f);
        var icon = new ImageView(activity);
        icon.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
        icon.SetImageResource(Resource.Drawable.ic_ai_sparkle);
        icon.SetColorFilter(Color.White, PorterDuff.Mode.SrcIn);
        int ip = UiKit.Dp(activity, 6);
        icon.SetPadding(ip, ip, ip, ip);
        iconBox.AddView(icon, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        int boxS = UiKit.Dp(activity, landscape ? 28 : 32);
        card.AddView(iconBox, new LinearLayout.LayoutParams(boxS, boxS));

        var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var t1 = Text(LanguageManager.T("AI 助手"), landscape ? 12.5f : 13.5f, UiKit.TextMain, true);
        t1.SetSingleLine(true);
        texts.AddView(t1);
        var t2 = Text(LanguageManager.T("模组问答 · 前置自检 · 联网搜索 · 日志分析"), 10f, Color.Rgb(120, 135, 153), true);
        t2.SetSingleLine(true);
        t2.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var t2lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        t2lp.TopMargin = UiKit.Dp(activity, 2);
        texts.AddView(t2, t2lp);
        var textsLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        textsLp.LeftMargin = UiKit.Dp(activity, 11);
        textsLp.RightMargin = UiKit.Dp(activity, 8);
        card.AddView(texts, textsLp);

        var arrow = Text("›", 22f, UiKit.Accent, true);
        arrow.Gravity = GravityFlags.Center;
        card.AddView(arrow, new LinearLayout.LayoutParams(UiKit.Dp(activity, 20), ViewGroup.LayoutParams.WrapContent));

        card.Click += (s, e) =>
        {
            try { SMAPIGameLoader.Ai.AiChatPage.Open(activity); }
            catch (Exception ex) { Console.WriteLine("open AI card err: " + ex); }
        };
        return card;
    }

    View BuildHeroCard()
    {
        var card = new LinearLayout(activity);
        card.Orientation = landscape ? Orientation.Horizontal : Orientation.Vertical;
        card.SetGravity(landscape ? GravityFlags.CenterVertical : GravityFlags.Start);
        int padH = landscape ? 22 : 20;
        int padV = landscape ? 15 : 18;
        card.SetPadding(UiKit.Dp(activity, padH), UiKit.Dp(activity, padV),
            UiKit.Dp(activity, padH), UiKit.Dp(activity, padV));
        card.Background = MiuCardRipple(24f);

        var left = new LinearLayout(activity) { Orientation = Orientation.Vertical };

        var overline = Text("READY TO PLAY", landscape ? 10f : 9.5f, UiKit.Accent, true);
        overline.LetterSpacing = 0.16f;
        left.AddView(overline);

        if (!landscape)
        {
            var titleRow = new LinearLayout(activity)
            {
                Orientation = Orientation.Horizontal
            };
        titleRow.SetGravity(GravityFlags.CenterVertical);
            var title = Text(LanguageManager.T("星露谷物语"), 24f, Color.Rgb(20, 22, 26), true, bold: true);
            titleRow.AddView(title, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f));

            var pill = BuildCorePill(landscape: false);
            titleRow.AddView(pill);
            var tLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            tLp.TopMargin = UiKit.Dp(activity, 6);
            left.AddView(titleRow, tLp);

            var metaRow = new LinearLayout(activity)
            {
                Orientation = Orientation.Horizontal
            };
        metaRow.SetGravity(GravityFlags.CenterVertical);
            var versionName = Text(LanguageManager.VersionDisplayName(VersionManager.Active?.Name),
                11.5f, UiKit.AccentDeep, true);
            versionName.SetSingleLine(true);
            versionName.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            versionNameViews.Add(versionName);
            versionName.Clickable = true;
            versionName.Focusable = true;
            versionName.Background = UiKit.Ripple(activity, Color.Transparent, 8f,
                Color.Argb(36, UiKit.Accent.R, UiKit.Accent.G, UiKit.Accent.B));
            versionName.SetPadding(UiKit.Dp(activity, 2), UiKit.Dp(activity, 2),
                UiKit.Dp(activity, 8), UiKit.Dp(activity, 2));
            versionName.Click += (s, e) => OpenVersionPage();
            metaRow.AddView(versionName, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f));

            var mLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            mLp.TopMargin = UiKit.Dp(activity, 9);
            left.AddView(metaRow, mLp);
            metaRow.Clickable = true;
            metaRow.Click += (s, e) => OpenVersionPage();
        }
        else
        {
            var title = Text(LanguageManager.T("星露谷物语"), 24f, Color.Rgb(20, 22, 26), true, bold: true);
            var titleLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            titleLp.TopMargin = UiKit.Dp(activity, 1);
            left.AddView(title, titleLp);

            var metaRow = new LinearLayout(activity)
            {
                Orientation = Orientation.Horizontal
            };
        metaRow.SetGravity(GravityFlags.CenterVertical);
            metaRow.AddView(BuildCorePill(landscape: true));
            var meta = Text(LanguageManager.VersionDisplayName(VersionManager.Active?.Name), 12f, UiKit.AccentDeep, true);
            versionNameViews.Add(meta);
            meta.Clickable = true;
            meta.Focusable = true;
            meta.Background = UiKit.Ripple(activity, Color.Transparent, 8f,
                Color.Argb(36, UiKit.Accent.R, UiKit.Accent.G, UiKit.Accent.B));
            meta.SetPadding(UiKit.Dp(activity, 6), UiKit.Dp(activity, 3),
                UiKit.Dp(activity, 8), UiKit.Dp(activity, 3));
            meta.Click += (s, e) => OpenVersionPage();
            var metaLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            metaLp.LeftMargin = UiKit.Dp(activity, 4);
            metaRow.AddView(meta, metaLp);

            var mLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            mLp.TopMargin = UiKit.Dp(activity, 6);
            left.AddView(metaRow, mLp);
        }

        var playBtn = Text(LanguageManager.T("进入游戏"), landscape ? 16.5f : 16.5f, Color.White, true, bold: true);
        playBtn.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        playBtn.LetterSpacing = 0.05f;
        playBtn.Gravity = GravityFlags.Center;
        playBtn.Clickable = true;
        playBtn.Focusable = true;
        playBtn.Background = UiKit.GradientRipple(activity, UiKit.AccentPillStart, UiKit.AccentPillEnd,
            landscape ? 26f : 28f, Color.Argb(51, 255, 255, 255));
        UiKit.Pressable(playBtn, 0.97f);
        playBtn.Click += (s, e) =>
        {
            SplashOverlay.ShowLaunching(activity, () =>
            {
                try { SMAPIGameLoader.Launcher.LauncherActivity.Instance?.OnClickStartGame(); }
                catch (Exception ex) { Console.WriteLine("start game err: " + ex); }
            });
        };

        if (!landscape)
        {
            card.AddView(left, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var btnLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 56));
            btnLp.TopMargin = UiKit.Dp(activity, 16);
            card.AddView(playBtn, btnLp);
        }
        else
        {
            card.AddView(left, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f));
            var btnLp = new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 208), UiKit.Dp(activity, 52));
            btnLp.LeftMargin = UiKit.Dp(activity, 16);
            card.AddView(playBtn, btnLp);
        }

        return card;
    }

    View BuildCorePill(bool landscape)
    {
        var pill = Text("SMAPI 4.5.2.6", 11f, UiKit.AccentDeep, true);
        pill.Gravity = GravityFlags.Center;
        pill.SetSingleLine(true);
        pill.Clickable = true;
        pill.Focusable = true;
        pill.Background = UiKit.Ripple(activity, UiKit.AccentSoft,
            11f, UiKit.AccentGhost, UiKit.AccentBorder, 1f);
        pill.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 10), UiKit.Dp(activity, 4));
        pill.Click += (s, e) => ShowCoreInfo();
        return pill;
    }

    void ShowCoreInfo()
    {
        try { SMAPIInstaller.ShowLockedInfoDialog(); }
        catch (Exception ex) { Console.WriteLine("show core info err: " + ex); }
    }

    View BuildSectionHead()
    {
        var row = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(Text(LanguageManager.T("快捷功能"), 13.5f, Color.Rgb(20, 22, 26), true, bold: true));
        var en = Text("QUICK ACTIONS", 9f, UiKit.Accent, true);
        en.LetterSpacing = 0.12f;
        var elp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        elp.LeftMargin = UiKit.Dp(activity, 8);
        row.AddView(en, elp);
        return row;
    }

    class ActionItem
    {
        public string Title, Sub;
        public int Icon;
        public Action OnClick;
    }

    List<ActionItem> BuildActionItems()
    {
        return new List<ActionItem>
        {
            new() { Title = "联机", Sub = "好友房间", Icon = Resource.Drawable.ic_action_coop,
                OnClick = () => UiKit.PushActivity(activity, typeof(LanRoomActivity)) },
            new() { Title = "下载模组", Sub = "Nexus 直达", Icon = Resource.Drawable.ic_action_download,
                OnClick = () => UiKit.PushActivity(activity, typeof(ModDownloadActivity)) },
            new() { Title = "社区", Sub = "整合包分享", Icon = Resource.Drawable.ic_action_doc,
                OnClick = () => UiKit.PushActivity(activity, typeof(CommunityActivity)) },
            new() { Title = "下载管理", Sub = "任务队列", Icon = Resource.Drawable.ic_action_cycle,
                OnClick = () => UiKit.PushActivity(activity, typeof(DownloadCenterActivity)) },
            new() { Title = "版本管理", Sub = "独立版本", Icon = Resource.Drawable.ic_action_layers,
                OnClick = OpenVersionPage },
            new() { Title = "日志诊断", Sub = "全量日志", Icon = Resource.Drawable.ic_action_file,
                OnClick = OpenLogPage },
        };
    }

    View BuildQuickCard(string title, string sub, int iconRes, Action onClick)
    {
        var card = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        card.SetGravity(GravityFlags.CenterVertical);
        card.SetPadding(
            UiKit.Dp(activity, 13), UiKit.Dp(activity, landscape ? 8 : 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, landscape ? 8 : 10));
        card.Background = MiuCardRipple(20f);
        UiKit.Pressable(card, 0.96f);

        float boxDp = landscape ? 34f : 40f;
        var iconBox = new FrameLayout(activity);
        iconBox.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 12f);
        var iv = new ImageView(activity);
        iv.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
        iv.SetImageResource(iconRes);
        iv.SetColorFilter(UiKit.Accent, PorterDuff.Mode.SrcIn);
        int pad = UiKit.Dp(activity, landscape ? 8 : 9);
        iv.SetPadding(pad, pad, pad, pad);
        iconBox.AddView(iv, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        card.AddView(iconBox, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, boxDp), UiKit.Dp(activity, boxDp)));

        var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var t = Text(LanguageManager.T(title), landscape ? 14f : 13.5f, Color.Rgb(20, 22, 26), true);
        t.SetSingleLine(true);
        texts.AddView(t);
        var s = Text(LanguageManager.T(sub), landscape ? 10.5f : 10f, UiKit.TextGray, false);
        s.SetSingleLine(true);
        s.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var slp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        slp.TopMargin = UiKit.Dp(activity, 3);
        texts.AddView(s, slp);

        var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        lp.LeftMargin = UiKit.Dp(activity, 11);
        card.AddView(texts, lp);

        card.Click += (s, e) =>
        {
            try { onClick?.Invoke(); }
            catch (Exception ex) { Console.WriteLine("quick card click err: " + ex); }
        };
        return card;
    }

    View BuildEntryRow(int iconRes, string title, string sub, Action onClick)
    {
        var row = new LinearLayout(activity)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(activity, 13), UiKit.Dp(activity, 6),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 6));
        row.Background = MiuCardRipple(18f);
        UiKit.Pressable(row, 0.97f);

        int boxDp = landscape ? 30 : 36;
        var iconBox = new FrameLayout(activity);
        iconBox.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 11f);
        var iv = new ImageView(activity);
        iv.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
        iv.SetImageResource(iconRes);
        iv.SetColorFilter(UiKit.Accent, PorterDuff.Mode.SrcIn);
        int pad = UiKit.Dp(activity, landscape ? 6 : 8);
        iv.SetPadding(pad, pad, pad, pad);
        iconBox.AddView(iv, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        row.AddView(iconBox, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, boxDp), UiKit.Dp(activity, boxDp)));

        var texts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var t = Text(LanguageManager.T(title), landscape ? 11.5f : 13f, Color.Rgb(20, 22, 26), true);
        t.SetSingleLine(true);
        texts.AddView(t);
        if (!string.IsNullOrEmpty(sub))
        {
            var s = Text(LanguageManager.T(sub), landscape ? 9f : 10f, UiKit.TextGray, false);
            s.SetSingleLine(true);
            s.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            var slp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            slp.TopMargin = UiKit.Dp(activity, 2);
            texts.AddView(s, slp);
        }
        var tlp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        tlp.LeftMargin = UiKit.Dp(activity, landscape ? 8 : 11);
        row.AddView(texts, tlp);

        var chev = new ImageView(activity);
        chev.SetScaleType(Android.Widget.ImageView.ScaleType.FitCenter);
        chev.SetImageResource(Resource.Drawable.ic_action_chevron);
        chev.SetColorFilter(Color.Rgb(164, 184, 208), PorterDuff.Mode.SrcIn);
        row.AddView(chev, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 16), UiKit.Dp(activity, 16)));

        row.Click += (s, e) =>
        {
            try { onClick?.Invoke(); }
            catch (Exception ex) { Console.WriteLine("entry row click err: " + ex); }
        };
        return row;
    }

    void SafePushSubPage(string title, string subtitle, Action<LinearLayout> buildRows)
    {
        try
        {
            SlicerMotion.PushPage(activity, LanguageManager.T(title), LanguageManager.T(subtitle), rows =>
            {
                try { buildRows(rows); }
                catch (Exception ex)
                {
                    Android.Util.Log.Error("HamioGate", "SubPage rows build error: " + ex);
                    rows.AddView(Text("加载出错：" + ex.Message, 12f, Color.Rgb(210, 58, 58), false));
                }
            });
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("HamioGate", "PushPage error: " + ex);
            Toast.MakeText(activity, "页面打开失败：" + ex.Message, ToastLength.Long)?.Show();
        }
    }

    void OpenVersionPage() => SafePushSubPage("版本管理", "独立版本",
        rows => SlicedPageFactory.BuildVersionRows(activity, rows));

    void OpenLogPage() => SafePushSubPage("日志诊断", "全量日志",
        rows => SlicedPageFactory.BuildLogRows(activity, rows));

    void OpenBundlePage() => SafePushSubPage("整合包管理", "导入与导出整合包",
        rows => SlicedPageFactory.BuildBundleRows(activity, rows));

    Drawable MiuCardRipple(float radiusDp)
    {
        var content = UiKit.RoundRect(activity, Color.Argb(242, 250, 253, 255), radiusDp,
            UiKit.ShowStrokes ? Color.Rgb(216, 229, 242) : (Color?)null, 1f);
        var mask = UiKit.RoundRect(activity, Color.White, radiusDp);
        var a = UiKit.Accent;
        return new RippleDrawable(
            Android.Content.Res.ColorStateList.ValueOf(Color.Argb(24, a.R, a.G, a.B)), content, mask);
    }

    TextView Text(string text, float sp, Color color, bool medium = false, bool bold = false)
    {
        var tv = new TextView(activity)
        {
            Text = text
        };
        tv.Gravity = GravityFlags.Start;
        tv.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
        tv.SetTextColor(color);
        tv.SetIncludeFontPadding(false);
        tv.SetLineSpacing(0f, 1.12f);
        if (bold)
            tv.Typeface = Typeface.DefaultBold;
        else if (medium)
            tv.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        return tv;
    }

    void PlayEntranceStagger()
    {
        var ease = new PathInterpolator(0.22f, 1f, 0.36f, 1f);
        int index = 0;
        for (int i = 0; i < content.ChildCount; i++)
        {
            var child = content.GetChildAt(i);
            if (child == null) continue;
            // footer 放在最后轻微淡入
            bool isFooter = i == content.ChildCount - 1;
            child.Alpha = 0f;
            child.TranslationY = UiKit.Dp(activity, isFooter ? 4f : 6f);
            child.ScaleX = isFooter ? 1f : 0.992f;
            child.ScaleY = isFooter ? 1f : 0.992f;
            child.Animate().Alpha(1f).TranslationY(0f).ScaleX(1f).ScaleY(1f)
                .SetStartDelay(index * 22)
                .SetDuration(220)
                .SetInterpolator(ease)
                .Start();
            index++;
        }
    }

    public void OnShown()
    {
        UpdateVersionLabel();
    }

    public void UpdateVersionLabel()
    {
        string activeName = LanguageManager.VersionDisplayName(VersionManager.Active?.Name);
        foreach (var tv in versionNameViews)
            if (tv != null) tv.Text = activeName;
    }

    public bool CollapseQuickGridIfOpen() => false;
}
