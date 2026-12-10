using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using OperationCanceledException = System.OperationCanceledException;
using ClipboardManager = Android.Content.ClipboardManager;
using Android.Text;
using Android.Text.Method;
using Android.Webkit;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Path = System.IO.Path;
using AndroidUri = Android.Net.Uri;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 原生 Nexus Mod 详情页。详情/依赖/文件列表用 Android 原生 View 构建，下载页交给内置浏览器。
/// 数据来自 Nexus 公开 GraphQL JSON；下载走 App 内置浏览器，不再需要 API Key。
/// </summary>
[Activity(
    Label = "模组详情",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    Exported = false
)]
public class NexusModDetailActivity : AppCompatActivity
{
    public const string ExtraModId = "nexus.mod.id";
    public const string ExtraJson = "nexus.mod.json";
    const int RequestCommunityTranslations = 8123;

    const string GameDomain = "stardewvalley";

    readonly CancellationTokenSource _lifetime = new();

    FrameLayout _contentHost;
    LinearLayout _bannerHost;
    TextView _banner;
    TextView _topTitle;
    ImageView _refresh;
    TextView _depBadge;
    TextView[] _tabLabels = Array.Empty<TextView>();
    View[] _tabUnderlines = Array.Empty<View>();
    LinearLayout[] _tabContainers = Array.Empty<LinearLayout>();
    bool _verticalTabs;
    ScrollView[] _tabPages = Array.Empty<ScrollView>();
    LinearLayout[] _tabContents = Array.Empty<LinearLayout>();

    LinearLayout _detailsContent;
    LinearLayout _depsContent;
    LinearLayout _translationContent;
    LinearLayout _filesContent;
    LinearLayout _modContent;

    NexusMod _mod;
    NexusApiClient _api;
    HttpClient _http;
    LocalModIndex _localIndex;
    NexusApiKeyDialog _apiKeyDialog;
    int _modId;
    int _selectedTab;
    bool _loading;
    bool _showOldFiles;
    readonly System.Collections.Generic.List<TextView> _attachmentButtons = new();
    bool _firstResume = true;
    string _languageCode = "";
    string _apiKey = "";
    string _initialError = "";

    // 社区翻译列表：来自 Nexus 页面 Translations 表格，按页面原样保留所有行。
    int _translationModId = -1;
    List<NexusCommunityTranslation> _communityTranslations = new();

    // 详情页内联翻译状态：原文、译文以及当前是否正在显示译文。
    TextView _detailSummaryView;
    TextView _detailDescView;
    TextView _detailAiButton;
    TextView _inlineNote;
    string _inlineOriginalSummary = "";
    string _inlineOriginalDesc = "";
    string _inlineTranslatedSummary = "";
    string _inlineTranslatedDesc = "";
    bool _inlineTranslated;
    bool _inlineTranslating;
    bool _inlinePartial;

    // 翻译 Tab 的后台读取 WebView：打开 Tab 时先在后台抓 Nexus 页面，
    // 成功就直接展示列表；遇到 Cloudflare 人机验证再让用户用内置浏览器接管。
    WebView _translationProbe;
    bool _translationProbeStarted;
    bool _translationProbeFailed;
    bool _translationProbeEvaluating;
    int _translationProbeAttempts;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        _languageCode = LanguageManager.CurrentCode;
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);
        // 详情页也使用全局壁纸/玻璃底图，页面本身不再铺一层不透明浅蓝。
        Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));
        SetupWindow();
        BuildScreen();

        _modId = Intent.GetIntExtra(ExtraModId, 0);
        var rawJson = Intent.GetStringExtra(ExtraJson);
        if (!string.IsNullOrWhiteSpace(rawJson))
        {
            try
            {
                _mod = NexusApiClient.ParseModJson(rawJson, _modId, GameDomain);
                if (_mod.ModId > 0) _modId = _mod.ModId;
            }
            catch (Exception ex)
            {
                _initialError = "收到的 JSON 无法解析：" + ex.Message;
            }
        }

        ShowLoadingState();
        _ = InitializeAsync();
    }

    void SetupWindow()
    {
        Window.SetStatusBarColor(Color.Transparent);
        Window.SetNavigationBarColor(Color.Transparent);
        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller != null)
        {
            controller.AppearanceLightStatusBars = true;
            controller.AppearanceLightNavigationBars = true;
        }
        UiKit.ApplyStatusBarVisibility(this);
    }

    void BuildScreen()
    {
        var landscape = UiKit.IsLandscape(this);
        // 横屏隐藏状态栏后顶栏直接从屏幕顶部开始；竖屏仍避开状态栏。
        var safeTop = landscape ? 0 : UiKit.StatusBarHeight(this);
        var safeBottom = UiKit.NavigationBarHeight(this) + Dp(26);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.Background = UiKit.PageBackground(this);

        var topBar = new LiquidGlassPanel(this)
        {
            RadiusDp = 0f,
            BevelDp = 0f,
            RefractDp = 0f,
            Tint = ThemeManager.HasCustomBackground ? 0.22f : 0.13f,
            Spec = 1.05f,
            BlurDp = 7f
        };
        // 左右各留 10dp，玻璃顶栏的圆角/裁切不会再把返回和刷新切掉。
        topBar.SetPadding(Dp(10), safeTop, Dp(10), 0);
        // 横屏压缩标题栏高度，让 Tab 栏和内容区整体上提，贴住顶部分隔线。
        root.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, safeTop + Dp(landscape ? 50 : 56)));
        BuildTopBar(topBar);
        var topDivider = new View(this);
        topDivider.SetBackgroundColor(NexusStyle.Stroke);
        var topDividerLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 1);
        topDividerLp.Gravity = GravityFlags.Bottom;
        topBar.AddView(topDivider, topDividerLp);

        LinearLayout contentColumn;
        if (landscape)
        {
            // 横屏把 Tab 栏竖放到左侧，内容区整体右移，避免横向 Tab 拉满屏宽。
            var body = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            body.SetGravity(GravityFlags.Top);
            body.SetPadding(Dp(12), Dp(4), Dp(12), 0);
            root.AddView(body, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));

            var tabRail = BuildTabBar();
            body.AddView(tabRail, new LinearLayout.LayoutParams(
                Dp(154), ViewGroup.LayoutParams.WrapContent));

            var gap = new Space(this);
            body.AddView(gap, new LinearLayout.LayoutParams(Dp(14), 1));

            contentColumn = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(contentColumn, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 1f));
        }
        else
        {
            root.AddView(BuildTabBar(), new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            contentColumn = root;
        }

        _bannerHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _bannerHost.SetPadding(Dp(16), Dp(landscape ? 0 : 7), Dp(16), 0);
        _bannerHost.Visibility = ViewStates.Gone;
        _banner = NexusStyle.Text(this, "", 10.5f, NexusStyle.TextSub, true);
        _banner.SetPadding(Dp(12), Dp(8), Dp(12), Dp(8));
        _banner.SetLineSpacing(0f, 1.2f);
        _bannerHost.AddView(_banner, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        contentColumn.AddView(_bannerHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _contentHost = new FrameLayout(this);
        _contentHost.SetBackgroundColor(Color.Transparent);
        contentColumn.AddView(_contentHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        SetContentView(UiKit.Constrain(this, root));
        _tabPages = new ScrollView[5];
        _tabContents = new LinearLayout[5];
        // _tabLabels / _tabUnderlines 已经由 BuildTabBar() 建好，不能在这里重置成空数组。

        // tab 0 在 BuildTabBar 里已经创建了 label，这里只补内容页。
        _detailsContent = CreateTabPage(0, safeBottom);
        _depsContent = CreateTabPage(1, safeBottom);
        _translationContent = CreateTabPage(2, safeBottom);
        _filesContent = CreateTabPage(3, safeBottom);
        _modContent = CreateTabPage(4, safeBottom);
        SelectTab(0);
    }

    LinearLayout CreateTabPage(int index, int safeBottom)
    {
        var scroll = new ScrollView(this);
        scroll.FillViewport = true;
        scroll.VerticalScrollBarEnabled = false;
        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        page.SetPadding(Dp(16), Dp(14), Dp(16), safeBottom);
        scroll.AddView(page, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        _contentHost.AddView(scroll, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        scroll.Visibility = index == 0 ? ViewStates.Visible : ViewStates.Gone;
        _tabPages[index] = scroll;
        _tabContents[index] = page;
        return page;
    }

    void BuildTopBar(FrameLayout topBar)
    {
        var back = NexusStyle.IconButton(
            this, Resource.Drawable.ic_action_back, NexusStyle.TextMain, 44f, "返回");
        back.Click += (s, e) => UiKit.FinishWithTransition(this);
        var backLp = new FrameLayout.LayoutParams(Dp(44), Dp(44));
        backLp.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        backLp.LeftMargin = Dp(6);
        topBar.AddView(back, backLp);

        _topTitle = NexusStyle.Text(this, "模组详情", 17f, NexusStyle.GreenBright, true);
        _topTitle.SetSingleLine(true);
        _topTitle.Ellipsize = TextUtils.TruncateAt.End;
        _topTitle.Gravity = GravityFlags.Center;
        var titleLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        titleLp.Gravity = GravityFlags.Center;
        titleLp.LeftMargin = Dp(62);
        titleLp.RightMargin = Dp(62);
        topBar.AddView(_topTitle, titleLp);

        _refresh = NexusStyle.IconButton(
            this, Resource.Drawable.ic_nexus_refresh, NexusStyle.TextMain, 40f, "刷新");
        _refresh.Click += (s, e) => RefreshAsync();
        var refreshLp = new FrameLayout.LayoutParams(Dp(40), Dp(40));
        refreshLp.Gravity = GravityFlags.End | GravityFlags.CenterVertical;
        refreshLp.RightMargin = Dp(6);
        topBar.AddView(_refresh, refreshLp);
    }

    View BuildTabBar()
    {
        if (UiKit.IsLandscape(this))
            return BuildVerticalTabBar();

        _verticalTabs = false;
        var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wrap.Background = null;

        var scroll = new HorizontalScrollView(this);
        scroll.HorizontalScrollBarEnabled = false;
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetPadding(Dp(8), Dp(3), Dp(8), 0);
        scroll.AddView(row, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        wrap.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var labels = new[] { "详情介绍", "前置依赖", "翻译", "当前文件", "MOD" };
        _tabLabels = new TextView[labels.Length];
        _tabUnderlines = new View[labels.Length];
        _tabContainers = new LinearLayout[labels.Length];

        for (var i = 0; i < labels.Length; i++)
        {
            var tab = new LinearLayout(this) { Orientation = Orientation.Vertical };
            tab.SetGravity(GravityFlags.Center);
            tab.SetPadding(Dp(8), Dp(9), Dp(8), 0);
            tab.SetMinimumHeight(Dp(46));
            tab.Clickable = true;
            tab.Focusable = true;
            tab.Background = NexusStyle.Ripple(
                this, Color.Transparent, 0f, NexusStyle.GreenSoft);

            var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            topRow.SetGravity(GravityFlags.Center);
            var label = NexusStyle.Text(this, labels[i], 12.5f,
                i == 0 ? NexusStyle.GreenBright : NexusStyle.TextSub, true);
            topRow.AddView(label, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

            if (i == 1)
            {
                _depBadge = NexusStyle.Text(this, "", 9f, Color.White, true);
                _depBadge.Gravity = GravityFlags.Center;
                _depBadge.SetPadding(Dp(4), Dp(1), Dp(4), Dp(1));
                _depBadge.SetMinWidth(Dp(15));
                _depBadge.SetMinHeight(Dp(15));
                _depBadge.Background = NexusStyle.RoundRect(this, NexusStyle.GreenBright, 100f);
                _depBadge.Visibility = ViewStates.Gone;
                var badgeLp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                badgeLp.LeftMargin = Dp(4);
                topRow.AddView(_depBadge, badgeLp);
            }

            tab.AddView(topRow, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

            var underline = new View(this);
            underline.SetBackgroundColor(NexusStyle.GreenBright);
            var underlineLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Dp(3));
            underlineLp.TopMargin = Dp(7);
            underline.Visibility = i == 0 ? ViewStates.Visible : ViewStates.Invisible;
            tab.AddView(underline, underlineLp);

            var index = i;
            tab.Click += (s, e) => SelectTab(index);
            row.AddView(tab, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            _tabLabels[i] = label;
            _tabUnderlines[i] = underline;
            _tabContainers[i] = tab;
        }

        var divider = new View(this);
        divider.SetBackgroundColor(Color.Argb(150, 255, 255, 255));
        wrap.AddView(divider, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 1));
        var tabGlass = GlassSurfaces.Panel(this, 0f, 0.10f, 1.02f);
        tabGlass.AddView(wrap, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return tabGlass;
    }

    View BuildVerticalTabBar()
    {
        _verticalTabs = true;
        var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wrap.SetPadding(Dp(8), Dp(8), Dp(8), Dp(8));
        wrap.Background = null;
        wrap.Elevation = 0;

        var labels = new[] { "详情介绍", "前置依赖", "翻译", "当前文件", "MOD" };
        _tabLabels = new TextView[labels.Length];
        _tabUnderlines = new View[labels.Length];
        _tabContainers = new LinearLayout[labels.Length];

        for (var i = 0; i < labels.Length; i++)
        {
            var tab = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            tab.SetGravity(GravityFlags.CenterVertical);
            tab.SetPadding(Dp(8), 0, Dp(8), 0);
            tab.SetMinimumHeight(Dp(48));
            tab.Clickable = true;
            tab.Focusable = true;

            var indicator = new View(this);
            indicator.SetBackgroundColor(NexusStyle.GreenBright);
            var indicatorLp = new LinearLayout.LayoutParams(Dp(3), Dp(20));
            indicatorLp.RightMargin = Dp(8);
            indicator.Visibility = i == 0 ? ViewStates.Visible : ViewStates.Invisible;
            tab.AddView(indicator, indicatorLp);

            var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            topRow.SetGravity(GravityFlags.CenterVertical);
            var label = NexusStyle.Text(this, labels[i], 13f,
                i == 0 ? NexusStyle.GreenBright : NexusStyle.TextSub, true);
            label.SetSingleLine(true);
            topRow.AddView(label);

            if (i == 1)
            {
                _depBadge = NexusStyle.Text(this, "", 9f, Color.White, true);
                _depBadge.Gravity = GravityFlags.Center;
                _depBadge.SetPadding(Dp(4), Dp(1), Dp(4), Dp(1));
                _depBadge.SetMinWidth(Dp(15));
                _depBadge.SetMinHeight(Dp(15));
                _depBadge.Background = NexusStyle.RoundRect(this, NexusStyle.GreenBright, 100f);
                _depBadge.Visibility = ViewStates.Gone;
                var badgeLp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                badgeLp.LeftMargin = Dp(4);
                topRow.AddView(_depBadge, badgeLp);
            }

            tab.AddView(topRow, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1f));

            var index = i;
            tab.Click += (s, e) => SelectTab(index);
            wrap.AddView(tab, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Dp(50)));
            _tabLabels[i] = label;
            _tabUnderlines[i] = indicator;
            _tabContainers[i] = tab;
        }

        var railGlass = GlassSurfaces.Panel(this, 18f, 0.11f, 1.04f);
        railGlass.AddView(wrap, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return railGlass;
    }

    void SelectTab(int index)
    {
        if (_tabPages == null || index < 0 || index >= _tabPages.Length) return;
        _selectedTab = index;
        if (index == 2 && _communityTranslations.Count == 0 && !_translationProbeStarted)
            StartTranslationProbe();
        for (var i = 0; i < _tabPages.Length; i++)
        {
            var page = _tabPages[i];
            if (page == null) continue;
            var selected = i == index;
            page.Visibility = selected ? ViewStates.Visible : ViewStates.Gone;
            if (selected)
            {
                page.Animate().Cancel();
                page.Alpha = 0f;
                page.Animate().Alpha(1f).SetDuration(170).Start();
            }

            if (_tabLabels != null && i < _tabLabels.Length)
            {
                var label = _tabLabels[i];
                if (label != null)
                {
                    label.SetTextColor(selected ? NexusStyle.GreenBright : NexusStyle.TextSub);
                    label.Typeface = Typeface.Create(
                        selected ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal);
                }
            }
            if (_tabUnderlines != null && i < _tabUnderlines.Length)
            {
                var underline = _tabUnderlines[i];
                if (underline != null)
                    underline.Visibility = selected
                        ? ViewStates.Visible : ViewStates.Invisible;
            }
            if (_verticalTabs && _tabContainers != null && i < _tabContainers.Length &&
                _tabContainers[i] != null)
            {
                _tabContainers[i].Background = selected
                    ? NexusStyle.RoundRect(this, NexusStyle.GreenSoft, 12f,
                        NexusStyle.GreenStroke, 1f)
                    : NexusStyle.Ripple(this, Color.Transparent, 12f,
                        NexusStyle.GreenSoft);
            }
        }
    }

    async Task InitializeAsync()
    {
        try
        {
            CreateApi();

            if (_mod != null)
            {
                await RefreshIndexAsync();
                RunOnUiThread(ApplyMod);
                return;
            }

            if (!string.IsNullOrWhiteSpace(_initialError))
            {
                RunOnUiThread(() => ShowError(_initialError));
                return;
            }

            if (_modId <= 0)
            {
                RunOnUiThread(() => ShowError("缺少 Nexus Mod 尾号。请从模组下载页重新进入。"));
                return;
            }

            await LoadAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RunOnUiThread(() => ShowError(ex.Message));
        }
    }

    void CreateApi()
    {
        try { _http?.Dispose(); } catch (Exception) { }
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(6) };
        // 详情和依赖走公开 GraphQL；下载完全交给内置浏览器，不再使用 API Key。
        _api = new NexusApiClient(_http, new NexusApiOptions());
    }

    async Task LoadAsync()
    {
        if (_loading || _modId <= 0) return;
        if (_api == null) CreateApi();
        _loading = true;
        SetRefreshState(true);
        ShowLoadingState();

        try
        {
            var mod = await _api.GetModAsync(GameDomain, _modId, _lifetime.Token);
            if (mod == null) throw new NexusApiException("Nexus 返回了空数据。");
            _mod = mod;
            await RefreshIndexAsync();
            RunOnUiThread(ApplyMod);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RunOnUiThread(() => ShowError(ex.Message));
        }
        finally
        {
            _loading = false;
            RunOnUiThread(() => SetRefreshState(false));
        }
    }

    void RefreshAsync()
    {
        if (_loading) return;
        _refresh.Animate().Cancel();
        _refresh.Rotation = 0f;
        _refresh.Animate().Rotation(360f).SetDuration(520).Start();
        _ = LoadAsync();
    }

    async Task RefreshIndexAsync()
    {
        if (_mod == null) return;
        var mod = _mod;
        var index = new LocalModIndex(VersionManager.LiveModsDir);
        await Task.Run(() =>
        {
            index.Refresh();
            index.ApplyInstalledState(mod.Dependencies);
        });
        _localIndex = index;
    }

    void ApplyMod()
    {
        if (_mod == null) return;

        // 换了一个 Mod 才清空翻译缓存；同一个 Mod 刷新后保留已读取的社区翻译。
        if (_translationModId != _mod.ModId)
        {
            _translationModId = _mod.ModId;
            DestroyTranslationProbe();
            _translationProbeStarted = false;
            _translationProbeFailed = false;
            _translationProbeAttempts = 0;
            _communityTranslations = new List<NexusCommunityTranslation>();
            _inlineOriginalSummary = "";
            _inlineOriginalDesc = "";
            _inlineTranslatedSummary = "";
            _inlineTranslatedDesc = "";
            _inlineTranslated = false;
            _inlinePartial = false;
        }

        _loading = false;
        SetRefreshState(false);
        _topTitle.Text = _mod.Name;
        BuildDetailsTab();
        BuildDependenciesTab();
        BuildTranslationTab();
        BuildFilesTab();
        BuildModTab();
        SelectTab(_selectedTab);

        if (_communityTranslations.Count == 0 && !_translationProbeStarted)
        {
            _detailsContent.PostDelayed(() =>
            {
                if (IsFinishing || _mod == null) return;
                if (_communityTranslations.Count == 0 && !_translationProbeStarted)
                    StartTranslationProbe();
            }, 450);
        }
    }

    void ShowLoadingState()
    {
        SetRefreshState(true);
        if (_tabContents == null) return;
        foreach (var page in _tabContents)
        {
            if (page == null) continue;
            page.RemoveAllViews();
        }

        var card = NexusStyle.Card(this, 20f);
        card.SetPadding(Dp(18), Dp(18), Dp(18), Dp(18));
        var title = NexusStyle.Text(this, "正在读取 Nexus 数据…", 15f, NexusStyle.TextMain, true);
        card.AddView(title);
        var sub = NexusStyle.Body(this, "详情、附件和前置依赖会一起加载；下载会打开 App 内置浏览器。", 11.5f);
        sub.SetPadding(0, Dp(7), 0, Dp(12));
        card.AddView(sub);
        var bar = new ProgressBar(this);
        bar.Indeterminate = true;
        bar.IndeterminateTintList = Android.Content.Res.ColorStateList.ValueOf(NexusStyle.GreenBright);
        card.AddView(bar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(3)));
        _detailsContent.AddView(card, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        for (var i = 1; i < _tabContents.Length; i++)
        {
            var page = _tabContents[i];
            if (page == null) continue;
            var hint = NexusStyle.Text(this, "正在加载…", 12.5f, NexusStyle.TextMuted);
            hint.SetPadding(Dp(2), Dp(18), 0, 0);
            page.AddView(hint);
        }
    }

    void ShowError(string message)
    {
        _loading = false;
        SetRefreshState(false);
        _topTitle.Text = "模组详情";
        if (_tabContents == null) return;
        SelectTab(0);
        foreach (var page in _tabContents)
        {
            if (page == null) continue;
            page.RemoveAllViews();
        }

        var card = NexusStyle.Card(this, 20f);
        card.SetPadding(Dp(18), Dp(18), Dp(18), Dp(18));
        var icon = NexusStyle.IconBadge(
            this, Resource.Drawable.ic_nexus_warning, NexusStyle.Red, NexusStyle.RedSoft, 42f);
        card.AddView(icon, new LinearLayout.LayoutParams(Dp(42), Dp(42)));
        var title = NexusStyle.Text(this, "加载失败", 17f, NexusStyle.TextMain, true);
        title.SetPadding(0, Dp(12), 0, 0);
        card.AddView(title);
        var body = NexusStyle.Body(this, message ?? "未知错误", 12f);
        body.SetPadding(0, Dp(7), 0, Dp(14));
        card.AddView(body);

        var retry = NexusStyle.GreenButton(this, "重新加载", 46f);
        retry.Click += (s, e) => { _loading = false; _ = LoadAsync(); };
        card.AddView(retry, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(46)));
        _detailsContent.AddView(card, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        for (var i = 1; i < _tabContents.Length; i++)
        {
            var page = _tabContents[i];
            if (page == null) continue;
            var hint = NexusStyle.Text(this, "详情加载失败，返回或重试后再看。", 12f, NexusStyle.TextMuted);
            hint.SetPadding(Dp(2), Dp(18), 0, 0);
            page.AddView(hint);
        }
    }

    void SetRefreshState(bool busy)
    {
        if (_refresh == null) return;
        _refresh.Enabled = !busy;
        _refresh.Alpha = busy ? 0.55f : 1f;
    }

    // ------------------------------------------------------------------ 详情介绍

    void BuildDetailsTab()
    {
        if (_mod == null || _detailsContent == null) return;
        _detailsContent.RemoveAllViews();

        AddCover(_detailsContent);
        AddInfoCard(_detailsContent);
        AddDownloadCard(_detailsContent);
        AddDescriptionCard(_detailsContent);
    }

    void AddCover(LinearLayout page)
    {
        var height = UiKit.IsLandscape(this) ? 150 : 188;
        var coverCard = new FrameLayout(this);
        coverCard.Background = NexusStyle.RoundRect(
            this, NexusStyle.GreenSoft, 20f, NexusStyle.GreenStroke, 1f);
        coverCard.ClipToOutline = true;
        coverCard.OutlineProvider = new NexusRoundOutlineProvider(Dp(20));

        var placeholder = NexusStyle.Text(this, "NEXUS MODS", 20f,
            NexusStyle.GreenBright, true);
        placeholder.Alpha = 0.35f;
        placeholder.Gravity = GravityFlags.Center;
        coverCard.AddView(placeholder, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var image = new ImageView(this);
        image.SetScaleType(ImageView.ScaleType.CenterCrop);
        image.SetBackgroundColor(Color.Transparent);
        coverCard.AddView(image, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        page.AddView(coverCard, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(height)));

        if (!string.IsNullOrWhiteSpace(_mod.PictureUrl))
            _ = NexusImageLoader.LoadAsync(image, _mod.PictureUrl, _lifetime.Token);
    }

    void AddInfoCard(LinearLayout page)
    {
        var card = NexusStyle.Card(this);
        card.SetPadding(Dp(17), Dp(17), Dp(17), Dp(16));

        var title = NexusStyle.Text(this, _mod.Name, 21f, NexusStyle.TextMain, true);
        title.SetLineSpacing(0f, 1.15f);
        card.AddView(title);

        var authorRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        authorRow.SetGravity(GravityFlags.CenterVertical);
        authorRow.SetPadding(0, Dp(9), 0, 0);
        var by = NexusStyle.Text(this, "作者", 11.5f, NexusStyle.TextMuted, true);
        authorRow.AddView(by);
        var author = NexusStyle.Text(this,
            string.IsNullOrWhiteSpace(_mod.Author) ? "未知作者" : _mod.Author,
            12.5f, NexusStyle.GreenBright, true);
        var authorLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        authorLp.LeftMargin = Dp(5);
        authorRow.AddView(author, authorLp);
        card.AddView(authorRow);

        var flow = new NexusFlowLayout(this);
        AddPill(flow, $"MODID {_mod.ModId}");
        if (!string.IsNullOrWhiteSpace(_mod.Category))
            AddPill(flow, _mod.Category);
        AddPill(flow, "下载 " + NexusStyle.FormatCount(_mod.Downloads));
        AddPill(flow, "推荐 " + NexusStyle.FormatCount(_mod.Endorsements));
        if (!string.IsNullOrWhiteSpace(_mod.Version))
            AddPill(flow, "v" + _mod.Version);
        var flowLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        flowLp.TopMargin = Dp(13);
        card.AddView(flow, flowLp);

        var compatTitle = NexusStyle.Text(this, "兼容性", 10.5f,
            NexusStyle.TextMuted, true);
        compatTitle.SetPadding(0, Dp(12), 0, 0);
        card.AddView(compatTitle);

        var compatFlow = new NexusFlowLayout(this);
        AddCompatPill(compatFlow, "1.5", HasCompatibility("1.5"));
        AddCompatPill(compatFlow, "1.6", HasCompatibility("1.6"));
        AddCompatPill(compatFlow, "Android", HasCompatibility("android"));
        var compatLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        compatLp.TopMargin = Dp(6);
        card.AddView(compatFlow, compatLp);

        var updated = NexusStyle.Text(this, _mod.UpdatedText, 10.5f, NexusStyle.TextMuted);
        updated.SetPadding(0, Dp(11), 0, 0);
        card.AddView(updated);

        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = Dp(12);
        page.AddView(card, cardLp);
    }

    void AddCompatPill(NexusFlowLayout flow, string version, bool supported)
    {
        var status = LanguageManager.T(supported ? "支持" : "未标注");
        var text = version + " " + status;
        var pill = NexusStyle.Pill(this, text, supported);
        if (!supported) pill.Alpha = 0.58f;
        flow.AddView(pill);
    }

    bool HasCompatibility(string token)
    {
        // 只认 Nexus 标签，避免把简介里无关的版本号误判为兼容。
        var text = string.Join(" ", _mod.Tags.Select(t => t.Name));
        return Regex.IsMatch(text ?? "", Regex.Escape(token),
            RegexOptions.IgnoreCase);
    }

    void AddPill(NexusFlowLayout flow, string text, bool green = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        flow.AddView(NexusStyle.Pill(this, text, green));
    }

    void OpenPrimaryDownload(NexusFile file)
    {
        if (file == null) return;
        // API Key 直链模式：不打开内置浏览器，直接多线程下载；
        // 浏览器模式或直链失败时才进入 Nexus 文件页。
        if (!NexusDirectDownload.TryHandle(this, _mod, file,
                () => OpenNexusFilePage(file)))
            OpenNexusFilePage(file);
    }

    void AddDownloadModeRow(LinearLayout card, TextView note)
    {
        var label = NexusStyle.Text(this, "下载方式", 10f, NexusStyle.TextMuted, true);
        label.SetPadding(0, Dp(10), 0, 0);
        card.AddView(label);

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var rowLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        rowLp.TopMargin = Dp(6);
        card.AddView(row, rowLp);

        var browser = NexusStyle.OutlinedButton(this, "内置浏览器", 34f);
        row.AddView(browser, new LinearLayout.LayoutParams(0, Dp(34), 1f));

        var api = NexusStyle.OutlinedButton(this, "API Key 直链", 34f);
        var apiLp = new LinearLayout.LayoutParams(0, Dp(34), 1f);
        apiLp.LeftMargin = Dp(8);
        row.AddView(api, apiLp);

        void ApplyStyle(TextView view, bool selected, bool enabled)
        {
            view.Background = selected
                ? UiKit.RoundRect(this, NexusStyle.GreenSoft, 10f,
                    NexusStyle.GreenStroke, 1f)
                : UiKit.RoundRect(this, UiKit.Surface, 10f, UiKit.Stroke, 1f);
            view.SetTextColor(selected ? NexusStyle.GreenBright : NexusStyle.TextMain);
            view.Alpha = enabled ? 1f : 0.45f;
        }

        void RefreshMode()
        {
            var mode = NexusDownloadSettings.Mode;
            var ready = NexusDownloadSettings.ApiReady;
            ApplyStyle(browser, mode == NexusDownloadMode.Browser, true);
            ApplyStyle(api, mode == NexusDownloadMode.Api, ready);
            note.Text = mode == NexusDownloadMode.Api
                ? "点下载会直接用 API 直链多线程下载，不打开浏览器，也不用等网页的 5 秒。"
                : "点下载会打开 App 内置浏览器并进入 Nexus 文件页；登录后点下载并等待 5 秒，ZIP 完成会自动导入 Mods。";
        }

        browser.Click += (s, e) =>
        {
            NexusDownloadSettings.Mode = NexusDownloadMode.Browser;
            RefreshMode();
            RefreshAttachmentButtons();
        };
        api.Click += (s, e) =>
        {
            if (!NexusDownloadSettings.ApiReady)
            {
                Toast.MakeText(this,
                    "需要先在「下载模组」页验证可用的 Premium API Key。",
                    ToastLength.Long).Show();
                return;
            }
            NexusDownloadSettings.Mode = NexusDownloadMode.Api;
            RefreshMode();
            RefreshAttachmentButtons();
        };

        RefreshMode();
    }

    void AddDownloadCard(LinearLayout page)
    {
        var file = _mod.PrimaryFile;
        var card = NexusStyle.Card(this);
        card.SetPadding(Dp(17), Dp(16), Dp(17), Dp(16));

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.SectionTitle(this, "下载");
        header.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var primaryButton = NexusStyle.GreenButton(this,
            file == null ? "无文件" : "下载", 44f);
        primaryButton.SetPadding(Dp(14), 0, Dp(14), 0);
        if (file == null)
        {
            primaryButton.Enabled = false;
            primaryButton.Alpha = 0.5f;
        }
        else
        {
            primaryButton.Click += (s, e) => OpenPrimaryDownload(file);
        }
        header.AddView(primaryButton, new LinearLayout.LayoutParams(Dp(132), Dp(44)));
        card.AddView(header);

        var fileName = file == null
            ? "Nexus 没有返回可下载的主文件。"
            : "默认文件：" + file.DisplayName;
        var sub = NexusStyle.Body(this, fileName, 12f);
        sub.SetPadding(0, Dp(8), 0, 0);
        card.AddView(sub);

        if (file != null && !string.IsNullOrWhiteSpace(file.MetaText))
        {
            var meta = NexusStyle.Text(this, file.MetaText, 10.5f, NexusStyle.TextMuted);
            meta.SetPadding(0, Dp(4), 0, 0);
            card.AddView(meta);
        }


        var note = NexusStyle.Text(this, "", 10f, NexusStyle.TextMuted);
        note.SetLineSpacing(0f, 1.25f);
        note.SetPadding(0, Dp(8), 0, 0);
        AddDownloadModeRow(card, note);
        card.AddView(note);

        var downloadList = NexusStyle.TextButton(this, "下载列表",
            NexusStyle.GreenBright);
        downloadList.Click += (s, e) => DownloadCenterActivity.Start(this);
        var listLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, Dp(30));
        listLp.TopMargin = Dp(4);
        card.AddView(downloadList, listLp);

        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = Dp(12);
        page.AddView(card, cardLp);
    }

    void AddDescriptionCard(LinearLayout page)
    {
        var card = NexusStyle.Card(this);
        card.SetPadding(Dp(17), Dp(16), Dp(17), Dp(18));

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.SectionTitle(this, "简介");
        header.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var ai = NexusStyle.TextButton(this,
            _inlineTranslated ? "显示原文" : "✦ AI 翻译", NexusStyle.GreenBright);
        ai.Click += (s, e) =>
        {
            if (_inlineTranslated)
            {
                _inlineTranslated = false;
                ApplyInlineTranslationState();
            }
            else
            {
                _ = TranslateDescriptionAsync(ai);
            }
        };
        _detailAiButton = ai;
        header.AddView(ai);
        card.AddView(header);

        var summary = _mod.Summary;
        if (string.IsNullOrWhiteSpace(summary)) summary = "暂无简介。";
        _inlineOriginalSummary = summary;
        var summaryText = _inlineTranslated && !string.IsNullOrWhiteSpace(_inlineTranslatedSummary)
            ? _inlineTranslatedSummary : summary;
        var summaryView = NexusStyle.Body(this, summaryText, 14f, NexusStyle.TextMain);
        summaryView.SetPadding(0, Dp(10), 0, 0);
        _detailSummaryView = summaryView;
        card.AddView(summaryView);

        var desc = DescriptionWithoutSummary();
        if (!string.IsNullOrWhiteSpace(desc))
        {
            _inlineOriginalDesc = desc;

            var divider = new View(this);
            divider.SetBackgroundColor(NexusStyle.Stroke);
            var dividerLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 1);
            dividerLp.TopMargin = Dp(15);
            dividerLp.BottomMargin = Dp(13);
            card.AddView(divider, dividerLp);

            var descTitle = NexusStyle.Text(this, "说明", 16f, NexusStyle.TextMain, true);
            card.AddView(descTitle);

            var descText = _inlineTranslated && !string.IsNullOrWhiteSpace(_inlineTranslatedDesc)
                ? _inlineTranslatedDesc : desc;
            var descView = NexusStyle.Body(this, descText, 14f, NexusStyle.TextMain);
            descView.SetPadding(0, Dp(8), 0, 0);
            _detailDescView = descView;
            card.AddView(descView);
        }
        else
        {
            _inlineOriginalDesc = "";
            _detailDescView = null;
        }

        _inlineNote = NexusStyle.Text(this,
            "译文由在线 Bing 翻译提供；断网时使用内置词表兜底，可能有误差。",
            9.5f, NexusStyle.TextMuted);
        _inlineNote.SetLineSpacing(0f, 1.3f);
        _inlineNote.SetPadding(0, Dp(10), 0, 0);
        _inlineNote.Visibility = _inlineTranslated ? ViewStates.Visible : ViewStates.Gone;
        card.AddView(_inlineNote);

        var footer = NexusStyle.Text(this,
            $"数据来自 Nexus Mods · Mod #{_mod.ModId}", 9.5f, NexusStyle.TextMuted);
        footer.SetPadding(0, Dp(14), 0, 0);
        card.AddView(footer);

        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = Dp(12);
        page.AddView(card, cardLp);
    }

    async Task TranslateDescriptionAsync(TextView button)
    {
        if (_mod == null || _inlineTranslating) return;
        if (!NexusMachineTranslator.CanTranslateTo(LanguageManager.CurrentCode))
        {
            ShowBanner(LanguageManager.T("当前界面语言是 English，简介原文就是英文；请先在设置里切换到中文或其他语言。"), true);
            return;
        }

        _inlineTranslating = true;
        button.Enabled = false;
        button.Alpha = 0.72f;
        try
        {
            _inlinePartial = false;

            var summary = _inlineOriginalSummary ?? "";
            var desc = _inlineOriginalDesc ?? "";
            var summaryLength = Math.Max(0, summary.Length);
            var descLength = Math.Max(0, desc.Length);
            var totalWeight = summaryLength + descLength;
            var summaryRatio = 0.0;
            var descRatio = 0.0;
            var lastPercent = 0;
            var progressLock = new object();

            void ReportProgress(int channel, int done, int total)
            {
                if (total <= 0) return;
                var ratio = Math.Min(1.0, Math.Max(0.0, (double)done / total));
                double percent;
                int displayPercent;
                lock (progressLock)
                {
                    if (channel == 0) summaryRatio = Math.Max(summaryRatio, ratio);
                    else descRatio = Math.Max(descRatio, ratio);

                    if (totalWeight <= 0) return;
                    percent = (summaryRatio * summaryLength + descRatio * descLength)
                              / totalWeight * 100.0;
                    var pct = Math.Min(99, Math.Max(0, (int)Math.Round(percent)));
                    if (pct <= lastPercent) return;
                    lastPercent = pct;
                    displayPercent = pct;
                }

                RunOnUiThread(() =>
                {
                    try
                    {
                        if (!_inlineTranslating || button == null) return;
                        button.Text = LanguageManager.T("翻译中 {0}%", displayPercent);
                    }
                    catch { }
                });
            }

            button.Text = LanguageManager.T("翻译中 {0}%", 0);

            // 简介和说明同时翻译，不要串行等两次；两段各自内部也并行分块。
            Task<MachineTranslationResult> summaryTask = null;
            Task<MachineTranslationResult> descTask = null;
            if (!string.IsNullOrWhiteSpace(summary))
                summaryTask = NexusMachineTranslator.TranslateAsync(
                    summary, LanguageManager.CurrentCode,
                    (done, total) => ReportProgress(0, done, total), _lifetime.Token);
            if (!string.IsNullOrWhiteSpace(desc))
                descTask = NexusMachineTranslator.TranslateAsync(
                    desc, LanguageManager.CurrentCode,
                    (done, total) => ReportProgress(1, done, total), _lifetime.Token);

            var pending = new List<Task>();
            if (summaryTask != null) pending.Add(summaryTask);
            if (descTask != null) pending.Add(descTask);
            if (pending.Count > 0)
                await Task.WhenAll(pending);

            if (summaryTask != null)
            {
                var result = await summaryTask;
                _inlineTranslatedSummary = result.Text;
                _inlinePartial |= result.IsPartial;
                ReportProgress(0, 1, 1);
            }
            if (descTask != null)
            {
                var result = await descTask;
                _inlineTranslatedDesc = result.Text;
                _inlinePartial |= result.IsPartial;
                ReportProgress(1, 1, 1);
            }

            if (string.IsNullOrWhiteSpace(_inlineTranslatedSummary) &&
                string.IsNullOrWhiteSpace(_inlineTranslatedDesc))
                throw new InvalidOperationException(LanguageManager.T("没有可显示的译文。"));

            // 防止在线接口把原文原样返回却把按钮切成「显示原文」，造成“看起来翻译了，
            // 实际还是英文”的假成功。
            var summaryUnchanged = string.IsNullOrWhiteSpace(summary) ||
                string.Equals(_inlineTranslatedSummary?.Trim(), summary.Trim(),
                    StringComparison.OrdinalIgnoreCase);
            var descUnchanged = string.IsNullOrWhiteSpace(desc) ||
                string.Equals(_inlineTranslatedDesc?.Trim(), desc.Trim(),
                    StringComparison.OrdinalIgnoreCase);
            if (summaryUnchanged && descUnchanged)
                throw new InvalidOperationException(
                    LanguageManager.T("翻译服务没有返回目标语言译文，请重试。"));

            _inlineTranslated = true;
            ApplyInlineTranslationState();
            // 成功不弹中文提示，按钮会变成「显示原文」。
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ShowBanner(LanguageManager.T("翻译失败：") + ex.Message, true);
        }
        finally
        {
            _inlineTranslating = false;
            if (button != null)
            {
                button.Enabled = true;
                button.Alpha = 1f;
                button.Text = LanguageManager.T(_inlineTranslated ? "显示原文" : "✦ AI 翻译");
            }
        }
    }

    void ApplyInlineTranslationState()
    {
        if (_detailSummaryView != null)
        {
            _detailSummaryView.Text = _inlineTranslated &&
                                      !string.IsNullOrWhiteSpace(_inlineTranslatedSummary)
                ? _inlineTranslatedSummary
                : _inlineOriginalSummary;
        }
        if (_detailDescView != null)
        {
            _detailDescView.Text = _inlineTranslated &&
                                   !string.IsNullOrWhiteSpace(_inlineTranslatedDesc)
                ? _inlineTranslatedDesc
                : _inlineOriginalDesc;
        }
        if (_detailAiButton != null)
        {
            _detailAiButton.Text = LanguageManager.T(_inlineTranslated ? "显示原文" : "✦ AI 翻译");
            _detailAiButton.Enabled = true;
            _detailAiButton.Alpha = 1f;
        }
        if (_inlineNote != null)
        {
            _inlineNote.Visibility = _inlineTranslated ? ViewStates.Visible : ViewStates.Gone;
            _inlineNote.Text = LanguageManager.T(
                "译文由在线 Bing 翻译提供；断网时使用内置词表兜底，可能有误差。");
        }
    }

    string DescriptionWithoutSummary()
    {
        var description = (_mod?.Description ?? "").Trim();
        var summary = (_mod?.Summary ?? "").Trim();
        if (string.IsNullOrWhiteSpace(description)) return "";
        if (description.Equals(summary, StringComparison.OrdinalIgnoreCase)) return "";
        if (summary.Length > 0 && description.StartsWith(summary, StringComparison.OrdinalIgnoreCase))
            return description.Substring(summary.Length).TrimStart();
        return description;
    }

    // ------------------------------------------------------------------ 前置依赖

    void BuildDependenciesTab()
    {
        if (_mod == null || _depsContent == null) return;
        _depsContent.RemoveAllViews();

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.SectionTitle(this, "前置依赖");
        header.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var recheck = NexusStyle.TextButton(this, "重新检测");
        recheck.Click += (s, e) => RefreshDependenciesAsync();
        header.AddView(recheck);
        _depsContent.AddView(header);

        var sub = NexusStyle.Text(this,
            "从 Nexus 的 requirements 读取；已装/缺失按本地 manifest.json 判断。缺失项标红，点击可打开对应 Mod。",
            11f, NexusStyle.TextMuted);
        sub.SetLineSpacing(0f, 1.35f);
        sub.SetPadding(0, Dp(5), 0, Dp(12));
        _depsContent.AddView(sub);

        _localIndex?.ApplyInstalledState(_mod.Dependencies);
        var count = _mod.Dependencies.Count;
        var missing = _mod.Dependencies.Count(d => !d.IsInstalled);
        UpdateDependencyBadge(count, missing);

        if (count == 0)
        {
            AddEmptyCard(_depsContent, "没有前置依赖",
                "这个 Mod 不依赖其他 Nexus 模组，可以直接下载。", false);
            return;
        }

        foreach (var dep in _mod.Dependencies)
        {
            var card = NexusStyle.Card(this, 16f);
            var glass = ThemeManager.LiquidGlassEnabled;
            var background = dep.IsInstalled
                ? (glass ? Color.Argb(188, 255, 255, 255) : NexusStyle.Surface)
                : (glass ? Color.Argb(210, 255, 238, 235) : NexusStyle.RedSoft);
            var stroke = dep.IsInstalled
                ? (glass ? Color.Argb(225, 255, 255, 255) : NexusStyle.Stroke)
                : Color.Rgb(244, 208, 205);
            card.Background = NexusStyle.RoundRect(this, background, 16f, stroke, 1f);
            card.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
            if (dep.ModId > 0 || !string.IsNullOrWhiteSpace(dep.Url))
            {
                card.Clickable = true;
                card.Click += (s, e) => OpenDependency(dep);
                UiKit.Pressable(card, 0.985f);
            }

            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            var badge = NexusStyle.IconBadge(
                this,
                dep.IsInstalled ? Resource.Drawable.ic_nexus_check : Resource.Drawable.ic_nexus_warning,
                dep.IsInstalled ? NexusStyle.GreenBright : NexusStyle.Red,
                dep.IsInstalled ? NexusStyle.GreenSoft : NexusStyle.RedSoft,
                32f);
            row.AddView(badge, new LinearLayout.LayoutParams(Dp(32), Dp(32)));

            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var name = NexusStyle.Text(this, dep.DisplayName, 13f, NexusStyle.TextMain, true);
            col.AddView(name);
            var statusRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            statusRow.SetGravity(GravityFlags.CenterVertical);
            statusRow.SetPadding(0, Dp(3), 0, 0);
            var statusDot = new View(this);
            statusDot.Background = NexusStyle.RoundRect(this,
                dep.IsInstalled ? NexusStyle.GreenBright : NexusStyle.Red, 3f);
            statusRow.AddView(statusDot, new LinearLayout.LayoutParams(Dp(5), Dp(5)));
            var status = NexusStyle.Text(this,
                $"#{dep.ModId} · {dep.StatusText}", 10f,
                dep.IsInstalled ? NexusStyle.GreenBright : NexusStyle.Red, true);
            var statusLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            statusLp.LeftMargin = Dp(5);
            statusRow.AddView(status, statusLp);
            col.AddView(statusRow);
            var colLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f);
            colLp.LeftMargin = Dp(10);
            row.AddView(col, colLp);

            var chevron = new ImageView(this);
            chevron.SetImageResource(Resource.Drawable.ic_nexus_chevron);
            chevron.SetColorFilter(NexusStyle.TextMuted, PorterDuff.Mode.SrcIn);
            chevron.SetPadding(Dp(4), Dp(4), Dp(4), Dp(4));
            row.AddView(chevron, new LinearLayout.LayoutParams(Dp(24), Dp(24)));
            card.AddView(row);
            _depsContent.AddView(card, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var gap = new View(this);
            _depsContent.AddView(gap, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Dp(7)));
        }
    }

    void UpdateDependencyBadge(int count, int missing)
    {
        if (_depBadge == null) return;
        if (count <= 0)
        {
            _depBadge.Visibility = ViewStates.Gone;
            return;
        }
        _depBadge.Visibility = ViewStates.Visible;
        _depBadge.Text = count.ToString();
        _depBadge.Background = NexusStyle.RoundRect(
            this, missing > 0 ? NexusStyle.Red : NexusStyle.GreenBright, 100f);
    }

    async void OpenDependency(NexusDependency dep)
    {
        if (dep == null) return;
        if (dep.ModId > 0)
        {
            OpenDependencyDetail(dep.ModId);
            return;
        }

        // 有些 Nexus 前置只给了名称、没有 mod_id，旧逻辑会直接丢给系统浏览器。
        // 先按名称在 Nexus 公开 GraphQL 里精确搜一次；搜到就进 App 内详情。
        var url = dep.Url ?? "";
        var urlMatch = Regex.Match(url,
            @"nexusmods\.com/([^/]+)/mods/(\d+)", RegexOptions.IgnoreCase);
        if (urlMatch.Success)
        {
            if (urlMatch.Groups[1].Value.Equals(GameDomain, StringComparison.OrdinalIgnoreCase))
            {
                OpenDependencyDetail(int.Parse(urlMatch.Groups[2].Value));
                return;
            }
        }

        if (!string.IsNullOrWhiteSpace(dep.Name) && _api != null)
        {
            try
            {
                ShowBanner(LanguageManager.T("正在查找前置 Mod…"), false);
                var results = await _api.SearchModsByNameAsync(
                    GameDomain, dep.Name, 10, _lifetime.Token);
                var exact = results.FirstOrDefault(x =>
                    NormalizeDependencyName(x.Name) == NormalizeDependencyName(dep.Name));
                if (exact != null)
                {
                    OpenDependencyDetail(exact.ModId);
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Console.WriteLine("resolve dependency mod failed: " + ex);
            }
        }

        if (string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(dep.Name))
            url = $"https://www.nexusmods.com/{GameDomain}/search?keyword=" +
                  Uri.EscapeDataString(dep.Name);
        if (string.IsNullOrWhiteSpace(url))
        {
            ShowBanner(LanguageManager.T("无法打开前置 Mod"), true);
            return;
        }

        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            OpenInAppBrowser(url, dep.DisplayName);
            return;
        }
        OpenExternal(url);
    }

    void OpenDependencyDetail(int modId)
    {
        if (modId <= 0) return;
        var intent = new Intent(this, typeof(NexusModDetailActivity));
        intent.PutExtra(ExtraModId, modId);
        UiKit.PushActivity(this, intent);
    }

    static string NormalizeDependencyName(string value)
        => Regex.Replace((value ?? "").Trim().ToLowerInvariant(), @"[^\p{L}\p{N}]+", "");

    async void RefreshDependenciesAsync()
    {
        if (_mod == null) return;
        try
        {
            var mod = _mod;
            var index = _localIndex ?? new LocalModIndex(VersionManager.LiveModsDir);
            await Task.Run(() =>
            {
                index.Refresh();
                index.ApplyInstalledState(mod.Dependencies);
            });
            _localIndex = index;
            RunOnUiThread(BuildDependenciesTab);
            ShowBanner("本地 Mods 已重新扫描。", false);
        }
        catch (Exception ex)
        {
            ShowBanner("重新检测失败：" + ex.Message, true);
        }
    }

    // ------------------------------------------------------------------ 翻译

    void BuildTranslationTab()
    {
        if (_mod == null || _translationContent == null) return;
        _translationContent.RemoveAllViews();

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.SectionTitle(this, "社区翻译");
        header.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        if (_communityTranslations.Count > 0)
        {
            var reload = NexusStyle.TextButton(this, "重新读取", NexusStyle.GreenBright);
            reload.Click += (s, e) => OpenCommunityTranslations();
            header.AddView(reload);
        }
        _translationContent.AddView(header);

        var sub = NexusStyle.Text(this,
            "列出 Nexus Mods 页面上这个 Mod 的全部社区翻译版本，包括其他语言、Other 和同一语言的多个作者版本。",
            11f, NexusStyle.TextMuted);
        sub.SetLineSpacing(0f, 1.35f);
        sub.SetPadding(0, Dp(5), 0, Dp(12));
        _translationContent.AddView(sub);

        if (_communityTranslations.Count == 0)
        {
            var empty = NexusStyle.Card(this, 18f);
            empty.SetPadding(Dp(17), Dp(18), Dp(17), Dp(17));
            var icon = NexusStyle.IconBadge(this,
                Resource.Drawable.ic_nexus_translate, NexusStyle.GreenBright,
                NexusStyle.GreenSoft, 42f);
            empty.AddView(icon, new LinearLayout.LayoutParams(Dp(42), Dp(42)));

            var reading = _translationProbeStarted && !_translationProbeFailed;
            var emptyTitle = NexusStyle.Text(this,
                reading ? "正在读取社区翻译…" : "读取 N 网上的社区翻译",
                15f, NexusStyle.TextMain, true);
            emptyTitle.SetPadding(0, Dp(11), 0, 0);
            empty.AddView(emptyTitle);

            var emptyBody = NexusStyle.Body(this,
                reading
                    ? "正在后台打开这个 Mod 的 Nexus 页面并读取 Translations 表格；如果 Nexus 要求人机验证，请点下面的按钮在内置浏览器里完成。"
                    : _translationProbeFailed
                        ? "后台没有拿到翻译表格，通常是 Nexus 人机验证或页面还在加载。点下面按钮会在内置浏览器打开这个 Mod 页面，读取到表格后自动返回。"
                        : "翻译列表来自 Nexus 页面里的 Translations 表格，不是把简介机翻成中文。点击下面按钮会在 App 内置浏览器打开这个 Mod 页面，读取到表格后自动返回。",
                11.5f);
            emptyBody.SetPadding(0, Dp(6), 0, reading ? Dp(9) : Dp(13));
            empty.AddView(emptyBody);

            if (reading)
            {
                var bar = new ProgressBar(this, null,
                    Android.Resource.Attribute.ProgressBarStyleHorizontal);
                bar.Indeterminate = true;
                bar.IndeterminateTintList = Android.Content.Res.ColorStateList.ValueOf(NexusStyle.GreenBright);
                empty.AddView(bar, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, Dp(2)));
                var gap = new View(this);
                empty.AddView(gap, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, Dp(10)));
            }

            var open = NexusStyle.GreenButton(this,
                reading ? "在浏览器中读取" : "读取翻译列表", 46f);
            open.Click += (s, e) => OpenCommunityTranslations();
            empty.AddView(open, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Dp(46)));

            var hint = NexusStyle.Text(this,
                _translationProbeFailed
                    ? "完成人机验证后，浏览器会自动读取并返回；如果仍没有表格，可点右上角刷新重试。"
                    : "如果 Nexus 弹出人机验证，请在浏览器里完成后再返回；没有表格时可点右上角刷新重试。",
                9.8f, NexusStyle.TextMuted);
            hint.SetLineSpacing(0f, 1.3f);
            hint.SetPadding(0, Dp(9), 0, 0);
            empty.AddView(hint);
            _translationContent.AddView(empty, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return;
        }

        var count = NexusStyle.Text(this,
            LanguageManager.T("{0} 个社区翻译版本", _communityTranslations.Count), 10.5f,
            NexusStyle.TextMuted, true);
        count.SetPadding(0, 0, 0, Dp(9));
        _translationContent.AddView(count);

        foreach (var item in _communityTranslations)
        {
            var card = NexusStyle.Card(this, 16f);
            card.SetPadding(Dp(14), Dp(12), Dp(12), Dp(12));
            if (!string.IsNullOrWhiteSpace(item.Url))
            {
                card.Clickable = true;
                card.Focusable = true;
                card.Click += (s, e) => OpenCommunityTranslation(item);
            }

            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);

            var flag = NexusStyle.Text(this, FlagFor(item.DisplayLanguage), 18f,
                NexusStyle.TextMain);
            flag.Gravity = GravityFlags.Center;
            row.AddView(flag, new LinearLayout.LayoutParams(Dp(31), Dp(38)));

            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var name = NexusStyle.Text(this, item.DisplayName, 13f,
                NexusStyle.TextMain, true);
            name.SetMaxLines(2);
            name.Ellipsize = TextUtils.TruncateAt.End;
            col.AddView(name);

            var authorName = string.IsNullOrWhiteSpace(item.Author)
                ? LanguageManager.T("未知作者")
                : item.Author.Trim();
            var author = NexusStyle.Text(this,
                LanguageManager.T("作者 · ") + authorName + "    " + item.DisplayLanguage,
                10.3f, NexusStyle.TextMuted);
            author.SetPadding(0, Dp(4), 0, 0);
            author.SetSingleLine(true);
            author.Ellipsize = TextUtils.TruncateAt.End;
            col.AddView(author);

            var colLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f);
            colLp.LeftMargin = Dp(8);
            row.AddView(col, colLp);

            var chevron = new ImageView(this);
            chevron.SetImageResource(Resource.Drawable.ic_nexus_chevron);
            chevron.SetColorFilter(NexusStyle.TextMuted, PorterDuff.Mode.SrcIn);
            chevron.SetPadding(Dp(3), Dp(3), Dp(3), Dp(3));
            row.AddView(chevron, new LinearLayout.LayoutParams(Dp(22), Dp(22)));
            card.AddView(row);

            _translationContent.AddView(card, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var gap = new View(this);
            _translationContent.AddView(gap, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Dp(7)));
        }
    }

    void StartTranslationProbe()
    {
        if (_mod == null || _communityTranslations.Count > 0 || _translationProbeStarted) return;

        var cached = NexusTranslationStore.Get(_mod.GameDomain, _mod.ModId);
        if (cached.Count > 0)
        {
            _communityTranslations = cached;
            _translationProbeStarted = true;
            _translationProbeFailed = false;
            BuildTranslationTab();
            return;
        }

        _translationProbeStarted = true;
        _translationProbeFailed = false;
        _translationProbeEvaluating = false;
        _translationProbeAttempts = 0;
        try
        {
            var web = new WebView(this);
            _translationProbe = web;
            var settings = web.Settings;
            settings.JavaScriptEnabled = true;
            settings.DomStorageEnabled = true;
            settings.DatabaseEnabled = true;
            settings.LoadWithOverviewMode = true;
            settings.UseWideViewPort = true;
            // 翻译列表只需要 DOM 文本，不下载图片，页面会明显更快。
            settings.BlockNetworkImage = true;
            settings.LoadsImagesAutomatically = false;
            settings.UserAgentString =
                "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";
            web.SetBackgroundColor(Color.Transparent);
            web.Alpha = 0f;
            CookieManager.Instance.SetAcceptCookie(true);
            CookieManager.Instance.SetAcceptThirdPartyCookies(web, true);
            web.SetWebViewClient(new TranslationProbeClient(this));
            web.SetWebChromeClient(new WebChromeClient());
            // 1x1 / 完全透明的 WebView 在部分 Android WebView 上不会真正排版，
            // 会导致 Nexus 页面一直停在挑战页或表格读不到。这里用全尺寸但压在最底层，
            // 既不影响界面，也能让页面正常执行 JS。
            web.Alpha = 0.01f;
            web.Clickable = false;
            web.Focusable = false;
            var lp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            _contentHost.AddView(web, 0, lp);

            var domain = string.IsNullOrWhiteSpace(_mod.GameDomain)
                ? GameDomain : _mod.GameDomain;
            var url = $"https://www.nexusmods.com/{domain}/mods/{_mod.ModId}?tab=description";
            web.LoadUrl(url);
            BuildTranslationTab();
        }
        catch (Exception ex)
        {
            _translationProbeFailed = true;
            DestroyTranslationProbe();
            BuildTranslationTab();
            SelectTab(2);
        }
    }

    void StopTranslationProbe()
    {
        DestroyTranslationProbe();
        if (_communityTranslations.Count == 0)
        {
            _translationProbeStarted = true;
            _translationProbeFailed = true;
            BuildTranslationTab();
        }
    }

    void DestroyTranslationProbe()
    {
        if (_translationProbe == null) return;
        try
        {
            if (_translationProbe.Parent is ViewGroup parent)
                parent.RemoveView(_translationProbe);
            _translationProbe.StopLoading();
            _translationProbe.SetWebChromeClient(null);
            _translationProbe.SetWebViewClient(null);
            _translationProbe.LoadUrl("about:blank");
            _translationProbe.Destroy();
        }
        catch (Exception) { }
        _translationProbe = null;
    }

    internal void OnTranslationProbePageFinished(string url, string title)
    {
        if (!_translationProbeStarted || _translationProbe == null || IsFinishing) return;
        if (ModBrowserActivity.IsChallengePage(url, title))
        {
            _translationProbeFailed = true;
            DestroyTranslationProbe();
            RunOnUiThread(BuildTranslationTab);
            return;
        }
        if (_translationProbeEvaluating) return;
        _translationProbeEvaluating = true;
        var web = _translationProbe;
        web.PostDelayed(() =>
        {
            if (IsFinishing || _translationProbe == null) return;
            try
            {
                _translationProbe.EvaluateJavascript(
                    ModBrowserActivity.TranslationTableJs,
                    new TranslationProbeCallback(this));
            }
            catch (Exception)
            {
                _translationProbeEvaluating = false;
                _translationProbeFailed = true;
                DestroyTranslationProbe();
                BuildTranslationTab();
            }
        }, 650);
    }

    internal void OnTranslationProbeJsResult(string raw)
    {
        _translationProbeEvaluating = false;
        if (!_translationProbeStarted || IsFinishing) return;

        var json = ModBrowserActivity.DecodeJsString(raw);
        var rows = NexusCommunityTranslationParser.Parse(json);
        if (rows.Count == 0)
        {
            // 页面可能是 AJAX 填充表格，给一次延迟重试再判定失败。
            if (_translationProbeAttempts == 0 && _translationProbe != null)
            {
                _translationProbeAttempts++;
                _translationProbeEvaluating = true;
                var web = _translationProbe;
                web.PostDelayed(() =>
                {
                    if (IsFinishing || _translationProbe == null) return;
                    try
                    {
                        _translationProbe.EvaluateJavascript(
                            ModBrowserActivity.TranslationTableJs,
                            new TranslationProbeCallback(this));
                    }
                    catch (Exception)
                    {
                        _translationProbeEvaluating = false;
                        _translationProbeFailed = true;
                        DestroyTranslationProbe();
                        BuildTranslationTab();
                    }
                }, 1200);
                return;
            }
            _translationProbeFailed = true;
            DestroyTranslationProbe();
            BuildTranslationTab();
            return;
        }

        _communityTranslations = rows;
        NexusTranslationStore.Put(_mod.GameDomain, _mod.ModId, rows);
        _translationProbeFailed = false;
        DestroyTranslationProbe();
        BuildTranslationTab();
        SelectTab(2);
        ShowBanner(LanguageManager.T("已读取 {0} 个社区翻译版本。", rows.Count), false);
    }

    sealed class TranslationProbeClient : WebViewClient
    {
        readonly NexusModDetailActivity owner;
        public TranslationProbeClient(NexusModDetailActivity owner) => this.owner = owner;

        public override void OnPageFinished(WebView view, string url)
        {
            base.OnPageFinished(view, url);
            owner.OnTranslationProbePageFinished(url, view?.Title);
        }
    }

    sealed class TranslationProbeCallback : Java.Lang.Object, IValueCallback
    {
        readonly NexusModDetailActivity owner;
        public TranslationProbeCallback(NexusModDetailActivity owner) => this.owner = owner;

        public void OnReceiveValue(Java.Lang.Object value)
        {
            owner.OnTranslationProbeJsResult(value?.ToString());
        }
    }

    static string FlagFor(string language)
    {
        var text = (language ?? "").ToLowerInvariant();
        if (text.Contains("simplified chinese") || text == "chinese") return "🇨🇳";
        if (text.Contains("portuguese")) return "🇵🇹";
        if (text.Contains("spanish")) return "🇪🇸";
        if (text.Contains("french")) return "🇫🇷";
        if (text.Contains("german")) return "🇩🇪";
        if (text.Contains("hungarian")) return "🇭🇺";
        if (text.Contains("italian")) return "🇮🇹";
        if (text.Contains("japanese")) return "🇯🇵";
        if (text.Contains("korean")) return "🇰🇷";
        if (text.Contains("polish")) return "🇵🇱";
        if (text.Contains("russian")) return "🇷🇺";
        if (text.Contains("turkish")) return "🇹🇷";
        if (text.Contains("vietnamese")) return "🇻🇳";
        return "🌐";
    }

    void OpenCommunityTranslations()
    {
        if (_mod == null) return;
        StopTranslationProbe();
        var domain = string.IsNullOrWhiteSpace(_mod.GameDomain)
            ? GameDomain : _mod.GameDomain;
        var url = $"https://www.nexusmods.com/{domain}/mods/{_mod.ModId}?tab=description";
        try
        {
            var intent = new Intent(this, typeof(ModBrowserActivity));
            intent.PutExtra(ModBrowserActivity.ExtraUrl, url);
            intent.PutExtra(ModBrowserActivity.ExtraTitle, "读取 " + _mod.Name + " 的翻译");
            intent.PutExtra(ModBrowserActivity.ExtraAutoImport, false);
            intent.PutExtra(ModBrowserActivity.ExtraTranslationMode, true);
            StartActivityForResult(intent, RequestCommunityTranslations);
        }
        catch (Exception ex)
        {
            ShowBanner("无法打开内置浏览器：" + ex.Message, true);
        }
    }

    void OpenCommunityTranslation(NexusCommunityTranslation item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.DisplayName)) return;
        _ = OpenCommunityTranslationAsync(item);
    }

    async Task OpenCommunityTranslationAsync(NexusCommunityTranslation item)
    {
        var match = Regex.Match(item.Url ?? "",
            @"nexusmods\.com/([^/]+)/mods/(\d+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var domain = match.Groups[1].Value;
            var modId = int.Parse(match.Groups[2].Value);
            if (domain.Equals(GameDomain, StringComparison.OrdinalIgnoreCase))
            {
                OpenTranslationDetail(modId);
                return;
            }

            OpenTranslationBrowser(item.Url, item.DisplayName);
            return;
        }

        // 表格里可能只给了名称、或者给了 /mods 列表链接，没有具体 Mod ID。
        // 用 Nexus 公开 GraphQL 按名称搜一次，能精确匹配就直接进详情页。
        try
        {
            if (_api != null)
            {
                ShowBanner(LanguageManager.T("正在查找翻译 Mod…"), false);
                var results = await _api.SearchModsByNameAsync(
                    GameDomain, item.DisplayName, 10, _lifetime.Token);
                var exact = results.FirstOrDefault(x =>
                    NormalizeTranslationName(x.Name) ==
                    NormalizeTranslationName(item.DisplayName));
                if (exact != null)
                {
                    OpenTranslationDetail(exact.ModId);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Console.WriteLine("resolve translation mod failed: " + ex);
        }

        var keyword = Uri.EscapeDataString(item.DisplayName);
        OpenTranslationBrowser(
            $"https://www.nexusmods.com/{GameDomain}/search?keyword={keyword}",
            item.DisplayName);
    }

    static string NormalizeTranslationName(string value)
        => Regex.Replace((value ?? "").Trim().ToLowerInvariant(), @"\s+", " ");

    void OpenTranslationDetail(int modId)
    {
        var intent = new Intent(this, typeof(NexusModDetailActivity));
        intent.PutExtra(ExtraModId, modId);
        UiKit.PushActivity(this, intent);
    }

    void OpenTranslationBrowser(string url, string title)
        => OpenInAppBrowser(url, title);

    void OpenInAppBrowser(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            var browser = new Intent(this, typeof(ModBrowserActivity));
            browser.PutExtra(ModBrowserActivity.ExtraUrl, url);
            browser.PutExtra(ModBrowserActivity.ExtraTitle, title ?? "");
            browser.PutExtra(ModBrowserActivity.ExtraAutoImport, false);
            UiKit.PushActivity(this, browser);
        }
        catch (Exception ex)
        {
            ShowBanner("无法打开链接：" + ex.Message, true);
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != RequestCommunityTranslations) return;

        if (resultCode == Result.Ok)
        {
            var json = data?.GetStringExtra(ModBrowserActivity.ExtraTranslationsJson) ?? "";
            var parsed = NexusCommunityTranslationParser.Parse(json);
            if (parsed.Count > 0)
            {
                _communityTranslations = parsed;
                NexusTranslationStore.Put(_mod.GameDomain, _mod.ModId, parsed);
                BuildTranslationTab();
                SelectTab(2);
                ShowBanner(LanguageManager.T("已读取 {0} 个社区翻译版本。", parsed.Count), false);
                return;
            }
        }
        // 失败提示放在翻译 Tab 内，不再用全局红色 Banner 打断详情页。
        _translationProbeFailed = true;
        BuildTranslationTab();
        SelectTab(2);
    }

    // ------------------------------------------------------------------ 当前文件

    void BuildFilesTab()
    {
        if (_mod == null || _filesContent == null) return;
        _filesContent.RemoveAllViews();

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.SectionTitle(this, "当前文件");
        header.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        _filesContent.AddView(header);

        var sub = NexusStyle.Text(this,
            "下载 ZIP 后会导入当前版本 Mods；7z/RAR 只保存文件，不会自动解压。",
            11f, NexusStyle.TextMuted);
        sub.SetLineSpacing(0f, 1.35f);
        sub.SetPadding(0, Dp(5), 0, Dp(12));
        _filesContent.AddView(sub);

        var primary = _mod.PrimaryFile;
        var card = NexusStyle.Card(this);
        card.SetPadding(Dp(17), Dp(15), Dp(17), Dp(16));
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var badge = NexusStyle.IconBadge(
            this, Resource.Drawable.ic_nexus_file, NexusStyle.GreenBright,
            NexusStyle.GreenSoft, 38f);
        row.AddView(badge, new LinearLayout.LayoutParams(Dp(38), Dp(38)));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var fileLabel = NexusStyle.Text(this, "主文件", 10f, NexusStyle.TextMuted, true);
        col.AddView(fileLabel);
        var fileName = NexusStyle.Text(this,
            primary == null ? "Nexus 没有返回主文件" : primary.DisplayName,
            15f, NexusStyle.TextMain, true);
        fileName.SetPadding(0, Dp(3), 0, 0);
        col.AddView(fileName);
        var meta = NexusStyle.Text(this,
            primary == null ? "" : primary.MetaText, 10.5f, NexusStyle.TextMuted);
        meta.SetPadding(0, Dp(4), 0, 0);
        col.AddView(meta);
        var colLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = Dp(11);
        row.AddView(col, colLp);
        if (primary != null)
        {
            var category = NexusStyle.Pill(this, primary.CategoryText);
            row.AddView(category);
        }
        card.AddView(row);

        var apiMode = NexusDownloadSettings.Mode == NexusDownloadMode.Api &&
            NexusDownloadSettings.ApiReady;
        var primaryButton = NexusStyle.GreenButton(this,
            primary == null ? "暂无文件"
                : (apiMode ? "API 直链下载" : "下载"), 48f);
        if (primary == null)
        {
            primaryButton.Enabled = false;
            primaryButton.Alpha = 0.5f;
        }
        else
        {
            primaryButton.Click += (s, e) => OpenPrimaryDownload(primary);
        }
        var buttonLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(48));
        buttonLp.TopMargin = Dp(13);
        card.AddView(primaryButton, buttonLp);


        var modeNote = NexusStyle.Text(this, "", 10f, NexusStyle.TextMuted);
        modeNote.SetLineSpacing(0f, 1.25f);
        modeNote.SetPadding(0, Dp(8), 0, 0);
        AddDownloadModeRow(card, modeNote);
        card.AddView(modeNote);

        var note = NexusStyle.Text(this,
            "下载 ZIP 后会自动导入 Mods；7z/RAR 不会自动解压，只会保存文件。",
            10f, NexusStyle.TextMuted);
        note.SetPadding(0, Dp(9), 0, 0);
        card.AddView(note);
        _filesContent.AddView(card, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        BuildAttachments();
    }

    void RefreshAttachmentButtons()
    {
        var api = NexusDownloadSettings.Mode == NexusDownloadMode.Api &&
                  NexusDownloadSettings.ApiReady;
        foreach (var button in _attachmentButtons)
            if (button != null)
                button.Text = api ? "API 直链" : "浏览器下载";
    }

    void BuildAttachments()
    {
        _attachmentButtons.Clear();
        var all = _mod.Files.Where(f => !f.IsPrimary).ToList();
        var oldCount = all.Count(f => f.IsOldVersion);
        var visible = _showOldFiles ? all : all.Where(f => !f.IsOldVersion).ToList();

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var title = NexusStyle.Text(this, "其他附件", 16f, NexusStyle.TextMain, true);
        header.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        if (oldCount > 0)
        {
            var old = NexusStyle.TextButton(this,
                _showOldFiles ? $"隐藏旧版本 ({oldCount})" : $"旧版本 {oldCount}");
            old.Click += (s, e) => { _showOldFiles = !_showOldFiles; BuildFilesTab(); };
            header.AddView(old);
        }
        var headerLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        headerLp.TopMargin = Dp(18);
        _filesContent.AddView(header, headerLp);

        if (visible.Count == 0)
        {
            AddEmptyCard(_filesContent, "没有其他附件",
                "这个 Mod 只有主文件，下载主文件即可。", false);
            return;
        }

        var hint = NexusStyle.Text(this,
            "附件默认只保存文件；如果选了「下载并安装到 Mods」，ZIP 会解压进当前版本 Mods。",
            10f, NexusStyle.TextMuted);
        hint.SetPadding(0, Dp(5), 0, Dp(10));
        _filesContent.AddView(hint);

        foreach (var file in visible)
        {
            var card = NexusStyle.Card(this, 16f);
            card.SetPadding(Dp(13), Dp(12), Dp(13), Dp(12));

            var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            top.SetGravity(GravityFlags.CenterVertical);
            var badge = NexusStyle.IconBadge(
                this, Resource.Drawable.ic_nexus_file, NexusStyle.TextSub,
                NexusStyle.TagBg, 32f);
            top.AddView(badge, new LinearLayout.LayoutParams(Dp(32), Dp(32)));
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var name = NexusStyle.Text(this, file.DisplayName, 13f, NexusStyle.TextMain, true);
            col.AddView(name);
            var meta = NexusStyle.Text(this, file.MetaText, 10f, NexusStyle.TextMuted);
            meta.SetPadding(0, Dp(3), 0, 0);
            col.AddView(meta);
            var colLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f);
            colLp.LeftMargin = Dp(9);
            top.AddView(col, colLp);

            var apiMode = NexusDownloadSettings.Mode == NexusDownloadMode.Api &&
                          NexusDownloadSettings.ApiReady;
            var action = NexusStyle.OutlinedButton(this,
                apiMode ? "API 直链" : "浏览器下载", 38f);
            action.SetPadding(Dp(6), 0, Dp(6), 0);
            action.Click += (s, e) =>
            {
                // 附件同样给「安装到 Mods / 只保存文件」的选择，和主文件一致；不打开浏览器。
                if (!NexusDirectDownload.TryHandle(this, _mod, file,
                        () => OpenNexusFilePage(file, autoImport: false)))
                    OpenNexusFilePage(file, autoImport: false);
            };
            _attachmentButtons.Add(action);
            top.AddView(action, new LinearLayout.LayoutParams(Dp(96), Dp(38)));
            card.AddView(top);

            _filesContent.AddView(card, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var gap = new View(this);
            _filesContent.AddView(gap, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Dp(8)));
        }
    }

    static bool HasNexusSession()
    {
        try
        {
            foreach (var host in new[]
                     {
                         "https://www.nexusmods.com",
                         "https://nexusmods.com",
                         "https://users.nexusmods.com"
                     })
            {
                var cookie = CookieManager.Instance.GetCookie(host) ?? "";
                if (cookie.IndexOf("nexusmods_session", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cookie.IndexOf("nexusmods_user", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    void OpenNexusFilePage(NexusFile file, bool autoImport = true)
    {
        if (_mod == null) return;
        var domain = string.IsNullOrWhiteSpace(_mod.GameDomain)
            ? "stardewvalley" : _mod.GameDomain;
        var url = $"https://www.nexusmods.com/{domain}/mods/{_mod.ModId}?tab=files";
        if (file != null && file.FileId > 0)
            url += "&file_id=" + file.FileId;
        // 没登录时直接打开 file_id 页，Nexus 会自己弹 “Something went wrong”。
        // 先走登录页并带回原文件页，登录成功后由内置浏览器继续解析下载直链。
        if (!HasNexusSession())
        {
            url = "https://users.nexusmods.com/auth/sign_in?redirect_url=" +
                  AndroidUri.Encode(url);
        }
        var intent = new Intent(this, typeof(ModBrowserActivity));
        intent.PutExtra(ModBrowserActivity.ExtraUrl, url);
        intent.PutExtra(ModBrowserActivity.ExtraTitle, _mod.Name);
        intent.PutExtra(ModBrowserActivity.ExtraAutoImport, autoImport);
        StartActivity(intent);
    }

    ProgressBar CreateDownloadProgress()
    {
        var bar = new ProgressBar(
            this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal);
        bar.Indeterminate = false;
        bar.Max = 100;
        bar.Progress = 0;
        bar.Visibility = ViewStates.Gone;
        bar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(NexusStyle.GreenBright);
        bar.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(
            UiKit.Stroke);
        return bar;
    }

    // ------------------------------------------------------------------ MOD

    void BuildModTab()
    {
        if (_mod == null || _modContent == null) return;
        _modContent.RemoveAllViews();

        var title = NexusStyle.SectionTitle(this, "MOD");
        _modContent.AddView(title);
        var sub = NexusStyle.Text(this, "本地安装状态和文件信息。",
            11f, NexusStyle.TextMuted);
        sub.SetPadding(0, Dp(5), 0, Dp(12));
        _modContent.AddView(sub);

        var local = FindLocalMod();
        var statusCard = NexusStyle.Card(this);
        statusCard.SetPadding(Dp(16), Dp(16), Dp(16), Dp(16));
        var statusRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        statusRow.SetGravity(GravityFlags.CenterVertical);
        var badge = NexusStyle.IconBadge(
            this,
            local == null ? Resource.Drawable.ic_nexus_file : Resource.Drawable.ic_nexus_check,
            local == null ? NexusStyle.TextMuted : NexusStyle.GreenBright,
            local == null ? NexusStyle.TagBg : NexusStyle.GreenSoft,
            40f);
        statusRow.AddView(badge, new LinearLayout.LayoutParams(Dp(40), Dp(40)));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var status = NexusStyle.Text(this, local == null ? "未安装" : "已安装",
            16f, local == null ? NexusStyle.TextSub : NexusStyle.GreenBright, true);
        col.AddView(status);
        var statusSub = NexusStyle.Text(this,
            local == null
                ? "下载主文件后会自动导入当前版本的 Mods。"
                : (string.IsNullOrWhiteSpace(local.Version) ? local.Name : local.Name + " · v" + local.Version),
            11f, NexusStyle.TextMuted);
        statusSub.SetLineSpacing(0f, 1.25f);
        statusSub.SetPadding(0, Dp(4), 0, 0);
        col.AddView(statusSub);
        var colLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = Dp(12);
        statusRow.AddView(col, colLp);
        statusCard.AddView(statusRow);
        if (local != null && !string.IsNullOrWhiteSpace(local.DirectoryPath))
        {
            var path = NexusStyle.Text(this, local.DirectoryPath, 9.5f, NexusStyle.TextMuted);
            path.SetPadding(0, Dp(8), 0, 0);
            statusCard.AddView(path);
        }
        _modContent.AddView(statusCard, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var actions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        actions.SetPadding(0, Dp(10), 0, 0);
        var rescan = NexusStyle.OutlinedButton(this, "重新扫描", 42f);
        rescan.Click += (s, e) => RescanAsync();
        actions.AddView(rescan, new LinearLayout.LayoutParams(0, Dp(42), 1f));
        var openMods = NexusStyle.OutlinedButton(this, "打开 Mods 目录", 42f);
        openMods.Click += (s, e) => FileTool.OpenAppFilesExternalFilesDir("Mods");
        var openLp = new LinearLayout.LayoutParams(0, Dp(42), 1f);
        openLp.LeftMargin = Dp(8);
        actions.AddView(openMods, openLp);
        _modContent.AddView(actions);

        var info = NexusStyle.Card(this);
        info.SetPadding(Dp(17), Dp(8), Dp(17), Dp(10));
        AddInfoRow(info, "Mod ID", "#" + _mod.ModId);
        AddInfoRow(info, "游戏", _mod.GameName);
        AddInfoRow(info, "分类", string.IsNullOrWhiteSpace(_mod.Category) ? "未分类" : _mod.Category);
        AddInfoRow(info, "版本", string.IsNullOrWhiteSpace(_mod.Version) ? "未知" : _mod.Version);
        AddInfoRow(info, "更新", _mod.UpdatedText);
        AddInfoRow(info, "作者", string.IsNullOrWhiteSpace(_mod.Author) ? "未知" : _mod.Author);
        var infoLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        infoLp.TopMargin = Dp(12);
        _modContent.AddView(info, infoLp);

        if (_mod.Tags.Count > 0)
        {
            var tagsCard = NexusStyle.Card(this);
            tagsCard.SetPadding(Dp(17), Dp(14), Dp(17), Dp(15));
            tagsCard.AddView(NexusStyle.Text(this, "标签", 10f, NexusStyle.TextMuted, true));
            var flow = new NexusFlowLayout(this);
            foreach (var tag in _mod.Tags.Take(14))
                flow.AddView(NexusStyle.Pill(this, tag.Name, false));
            var flowLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            flowLp.TopMargin = Dp(9);
            tagsCard.AddView(flow, flowLp);
            var tagsLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            tagsLp.TopMargin = Dp(12);
            _modContent.AddView(tagsCard, tagsLp);
        }

        var footer = NexusStyle.Text(this,
            "详情和依赖数据只读展示；登录和下载都在 App 内置浏览器中完成，不需要 API Key。",
            10f, NexusStyle.TextMuted);
        footer.SetLineSpacing(0f, 1.3f);
        footer.SetPadding(0, Dp(14), 0, 0);
        _modContent.AddView(footer);
    }

    void AddInfoRow(LinearLayout card, string label, string value)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.Top);
        row.SetPadding(0, Dp(7), 0, Dp(7));
        var key = NexusStyle.Text(this, label, 10.5f, NexusStyle.TextMuted, true);
        row.AddView(key, new LinearLayout.LayoutParams(Dp(66),
            ViewGroup.LayoutParams.WrapContent));
        var val = NexusStyle.Text(this, value, 12f, NexusStyle.TextMain);
        val.SetLineSpacing(0f, 1.25f);
        val.SetTextIsSelectable(true);
        row.AddView(val, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(row);
        var divider = new View(this);
        divider.SetBackgroundColor(NexusStyle.Stroke);
        card.AddView(divider, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 1));
    }

    LocalModInfo FindLocalMod()
    {
        if (_localIndex == null || _mod == null) return null;
        return _localIndex.FindInstalled(new NexusDependency
        {
            ModId = _mod.ModId,
            Name = _mod.Name
        });
    }

    async void RescanAsync()
    {
        try
        {
            await RefreshIndexAsync();
            RunOnUiThread(() =>
            {
                BuildDependenciesTab();
                BuildModTab();
            });
            ShowBanner("已重新扫描本地 Mods。", false);
        }
        catch (Exception ex)
        {
            ShowBanner("扫描失败：" + ex.Message, true);
        }
    }

    // ------------------------------------------------------------------ 下载

    void WithApiKey(Action<string> action)
    {
        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            action(_apiKey);
            return;
        }
        var dialog = new NexusApiKeyDialog(this, "", key =>
        {
            _apiKey = key;
            CreateApi();
            action(key);
            RunOnUiThread(BuildModTab);
        });
        dialog.ConfigureWindow();
        _apiKeyDialog = dialog;
        dialog.Show();
    }

    void OpenApiKeyDialog()
    {
        if (_apiKeyDialog != null && _apiKeyDialog.IsShowing) return;
        var dialog = new NexusApiKeyDialog(this, _apiKey, key =>
        {
            _apiKey = key;
            CreateApi();
            RunOnUiThread(() =>
            {
                BuildModTab();
                if (_selectedTab == 3) BuildFilesTab();
            });
        });
        dialog.ConfigureWindow();
        _apiKeyDialog = dialog;
        dialog.Show();
    }

    async Task DownloadPrimaryAsync(
        string key, TextView button, ProgressBar bar, TextView status)
    {
        var file = _mod?.PrimaryFile;
        if (file == null || button == null || bar == null || status == null) return;

        button.Enabled = false;
        button.Text = "准备下载…";
        bar.Visibility = ViewStates.Visible;
        bar.Progress = 0;
        status.Text = "正在获取下载直链…";
        status.SetTextColor(NexusStyle.TextMuted);

        var progress = new Progress<double>(p => RunOnUiThread(() =>
        {
            var value = Math.Max(0, Math.Min(100, (int)Math.Round(p)));
            bar.Progress = value;
            status.Text = $"下载中 {value}%";
        }));

        NexusApiClient api = null;
        try
        {
            api = BuildDownloadApi(key);
            var installer = new ModInstallService(api, VersionManager.LiveModsDir);
            status.Text = "正在下载主文件…";
            var result = await installer.DownloadAndInstallAsync(
                _mod, file, progress, _lifetime.Token);
            RunOnUiThread(() =>
            {
                bar.Progress = 100;
                status.Text = "已安装 · " + result.ModName;
                status.SetTextColor(NexusStyle.GreenBright);
                button.Text = "重新安装";
                button.Enabled = true;
                Toast.MakeText(this,
                    "已导入 Mods：" + result.ModName, ToastLength.Long).Show();
            });
            await RefreshIndexAsync();
            RunOnUiThread(() =>
            {
                BuildDependenciesTab();
                BuildModTab();
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                status.Text = ex.Message;
                status.SetTextColor(NexusStyle.Red);
                button.Text = "下载并安装";
                button.Enabled = true;
                bar.Visibility = ViewStates.Gone;
            });
            if (IsPremiumRequiredError(ex))
                ShowBanner("该账号不能使用 API 直链下载（Nexus 免费账号会返回 403）。请用「浏览器下载」下载 ZIP，再点「导入 ZIP」。", true);
            else if (LooksLikeAuthError(ex))
                ShowBanner("API Key 无效，请在「MOD」页更换 Key。", true);
            else
                ShowBanner("下载失败：" + ex.Message, true);
        }
        finally
        {
            try { api?.HttpClient.Dispose(); } catch (Exception) { }
        }
    }

    async Task DownloadAttachmentAsync(
        string key, NexusFile file, TextView button, ProgressBar bar, TextView status)
    {
        button.Enabled = false;
        button.Text = "下载中…";
        bar.Visibility = ViewStates.Visible;
        bar.Progress = 0;
        status.Text = "正在获取直链…";
        status.SetTextColor(NexusStyle.TextMuted);

        NexusApiClient api = null;
        try
        {
            api = BuildDownloadApi(key);
            var url = await api.GetDownloadUrlAsync(
                _mod.GameDomain, _mod.ModId, file.FileId, _lifetime.Token);
            status.Text = "开始下载附件…";

            var dir = Path.Combine(FileTool.ExternalFilesDir, "Downloads");
            Directory.CreateDirectory(dir);
            var name = SafeFileName(
                string.IsNullOrWhiteSpace(file.FileName) ? file.Name : file.FileName,
                "nexus-" + file.FileId);
            var target = UniquePath(Path.Combine(dir, name));

            using var response = await api.HttpClient.GetAsync(
                url, HttpCompletionOption.ResponseHeadersRead, _lifetime.Token);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var input = await response.Content.ReadAsStreamAsync(_lifetime.Token);
            await using var output = new FileStream(
                target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            var buffer = new byte[81920];
            long read = 0;
            while (true)
            {
                var n = await input.ReadAsync(buffer, _lifetime.Token);
                if (n <= 0) break;
                await output.WriteAsync(buffer.AsMemory(0, n), _lifetime.Token);
                read += n;
                if (total > 0)
                {
                    var percent = (int)Math.Round(read * 100d / total);
                    RunOnUiThread(() =>
                    {
                        bar.Progress = Math.Max(0, Math.Min(100, percent));
                        status.Text = $"下载中 {percent}%";
                    });
                }
            }

            RunOnUiThread(() =>
            {
                bar.Progress = 100;
                status.Text = "已保存 · " + Path.GetFileName(target);
                status.SetTextColor(NexusStyle.GreenBright);
                button.Text = "已下载";
                button.Enabled = true;
                Toast.MakeText(this,
                    "附件已保存到 Downloads", ToastLength.Long).Show();
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                status.Text = ex.Message;
                status.SetTextColor(NexusStyle.Red);
                button.Text = "下载";
                button.Enabled = true;
                bar.Visibility = ViewStates.Gone;
            });
            if (IsPremiumRequiredError(ex))
                ShowBanner("附件 API 直链下载只对 Nexus Premium 开放；免费账号请用浏览器下载。", true);
            else
                ShowBanner("附件下载失败：" + ex.Message, true);
        }
        finally
        {
            try { api?.HttpClient.Dispose(); } catch (Exception) { }
        }
    }

    NexusApiClient BuildDownloadApi(string key)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        return new NexusApiClient(http, new NexusApiOptions { ApiKey = key });
    }

    static bool LooksLikeAuthError(Exception ex)
    {
        var text = ex?.Message ?? "";
        return text.Contains("401") || text.Contains("API Key", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsPremiumRequiredError(Exception ex)
    {
        var text = ex?.Message ?? "";
        return text.Contains("Premium", StringComparison.OrdinalIgnoreCase)
            || text.Contains("HTTP 403") || text.Contains("免费账号");
    }

    static string SafeFileName(string name, string fallback)
    {
        var cleaned = Regex.Replace(name ?? "", @"[\\/:*?""<>|]", "_").Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = fallback;
        return cleaned.Length > 110 ? cleaned[..110] : cleaned;
    }

    static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, name + "-" + Guid.NewGuid().ToString("N")[..6] + ext);
    }

    // ------------------------------------------------------------------ 通用 UI

    void AddEmptyCard(LinearLayout page, string title, string body, bool warning)
    {
        var card = NexusStyle.Card(this, 18f);
        card.SetPadding(Dp(16), Dp(16), Dp(16), Dp(16));
        var badge = NexusStyle.IconBadge(
            this,
            warning ? Resource.Drawable.ic_nexus_warning : Resource.Drawable.ic_nexus_check,
            warning ? NexusStyle.Amber : NexusStyle.GreenBright,
            warning ? NexusStyle.AmberSoft : NexusStyle.GreenSoft,
            38f);
        card.AddView(badge, new LinearLayout.LayoutParams(Dp(38), Dp(38)));
        var titleView = NexusStyle.Text(this, title, 14.5f, NexusStyle.TextMain, true);
        titleView.SetPadding(0, Dp(10), 0, 0);
        card.AddView(titleView);
        var bodyView = NexusStyle.Body(this, body, 11.5f);
        bodyView.SetPadding(0, Dp(5), 0, 0);
        card.AddView(bodyView);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(12);
        page.AddView(card, lp);
    }

    void ShowBanner(string message, bool error)
    {
        if (_banner == null || _bannerHost == null) return;
        _bannerHost.Visibility = ViewStates.Visible;
        _banner.Text = LanguageManager.T(message);
        _banner.SetTextColor(error ? NexusStyle.Red : NexusStyle.GreenBright);
        _banner.Background = NexusStyle.RoundRect(
            this, error ? NexusStyle.RedSoft : NexusStyle.GreenSoft, 12f,
            error ? Color.Rgb(246, 213, 211) : NexusStyle.GreenStroke, 1f);
        var expected = message;
        _banner.PostDelayed(() =>
        {
            if (_banner != null && _banner.Text == expected)
                _bannerHost.Visibility = ViewStates.Gone;
        }, 5200);
    }

    void OpenExternal(string url)
    {
        try
        {
            var intent = new Intent(Intent.ActionView, AndroidUri.Parse(url));
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
        }
        catch (Exception ex)
        {
            ShowBanner("无法打开链接：" + ex.Message, true);
        }
    }

    int Dp(float value) => NexusStyle.Dp(this, value);

    public override void OnBackPressed()
    {
        UiKit.FinishWithTransition(this);
    }

    protected override void OnResume()
    {
        base.OnResume();
        UiKit.ApplyStatusBarVisibility(this);
        if (!string.Equals(_languageCode, LanguageManager.CurrentCode, StringComparison.Ordinal))
        {
            _languageCode = LanguageManager.CurrentCode;
            Recreate();
            return;
        }
        if (_firstResume)
        {
            _firstResume = false;
            return;
        }
        _ = RefreshAfterBrowserAsync();
    }

    async Task RefreshAfterBrowserAsync()
    {
        try
        {
            if (_mod == null || _loading) return;
            await RefreshIndexAsync();
            RunOnUiThread(() =>
            {
                if (IsFinishing) return;
                BuildDependenciesTab();
                BuildModTab();
                if (_selectedTab == 3) BuildFilesTab();
            });
        }
        catch (Exception) { }
    }

    protected override void OnDestroy()
    {
        DestroyTranslationProbe();
        _lifetime.Cancel();
        try { _http?.Dispose(); } catch (Exception) { }
        try
        {
            if (_apiKeyDialog != null && _apiKeyDialog.IsShowing)
                _apiKeyDialog.Dismiss();
        }
        catch (Exception) { }
        base.OnDestroy();
    }
}
