using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OperationCanceledException = System.OperationCanceledException;

namespace SMAPIGameLoader.Launcher;

[Activity(
    Label = "下载更多",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden,
    Exported = false
)]
public class GitHubMoreModsActivity : AppCompatActivity
{
    const string StateScrollKey = "hamiogate.github_more.scroll";

    string _languageCode = "";
    ScrollView _scroll;
    EditText _searchInput;
    string _searchText = "";

    // 列表模式（模组仓库列表）
    bool _searchMode;
    bool _androidOnly;
    string _activeQuery = "";
    int _savedListScrollY;
    List<GitHubModReleaseService.GitHubRepo> _repos = new List<GitHubModReleaseService.GitHubRepo>();
    int _page = 1;
    int _pageCount = 1;
    int _totalCount;
    bool _searchLoading;
    bool _loadingMore;
    string _searchError = "";
    int _searchSeq;
    LinearLayout _repoContainer;
    TextView _searchStatus;
    TextView _resultChip;
    ProgressBar _searchBar;
    LinearLayout _loadMoreHost;

    // 详情模式（某个仓库的 Releases 版本列表）
    GitHubModReleaseService.GitHubRepo _detailRepo;
    List<GitHubModReleaseService.SpaceCoreRelease> _releases =
        new List<GitHubModReleaseService.SpaceCoreRelease>();
    bool _releasesLoading;
    string _releasesError = "";
    int _releasesSeq;
    LinearLayout _releasesContainer;
    TextView _releasesStatus;
    TextView _releasesChip;
    ProgressBar _releasesBar;

    CancellationTokenSource _loadCts;
    CancellationTokenSource _promoCts = new CancellationTokenSource();

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        _languageCode = LanguageManager.CurrentCode;
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);
        Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));
        SetupWindow();
        BuildScreen();

        if (savedInstanceState != null)
        {
            int y = savedInstanceState.GetInt(StateScrollKey, 0);
            if (y > 0 && _scroll != null) _scroll.Post(() => _scroll?.ScrollTo(0, y));
        }

        if (_detailRepo == null && !_searchMode && !_androidOnly && _repos.Count == 0)
            _ = LoadTopicPageAsync(1, false);
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (_scroll != null) outState.PutInt(StateScrollKey, _scroll.ScrollY);
    }

    protected override void OnDestroy()
    {
        _searchSeq++;
        _releasesSeq++;
        try { _loadCts?.Cancel(); } catch { }
        try { _promoCts?.Cancel(); } catch { }
        base.OnDestroy();
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (!string.Equals(_languageCode, LanguageManager.CurrentCode, StringComparison.Ordinal))
        {
            _languageCode = LanguageManager.CurrentCode;
            Recreate();
        }
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        int scrollY = _scroll?.ScrollY ?? 0;
        SetupWindow();
        BuildScreen();
        if (_scroll != null && scrollY > 0)
            _scroll.Post(() => _scroll?.ScrollTo(0, scrollY));
    }

    public override void OnBackPressed()
    {
        if (_detailRepo != null)
        {
            CloseDetail();
            return;
        }
        base.OnBackPressed();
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

    void ScrollTop()
    {
        if (_scroll != null) _scroll.Post(() => _scroll?.ScrollTo(0, 0));
    }

    void HideKeyboard()
    {
        try
        {
            var imm = (InputMethodManager)GetSystemService(InputMethodService);
            var target = CurrentFocus ?? (View)_searchInput;
            if (imm != null && target != null)
                imm.HideSoftInputFromWindow(target.WindowToken, 0);
        }
        catch { }
    }

    void CancelLoad()
    {
        try { _loadCts?.Cancel(); } catch { }
        _searchSeq++;
        _releasesSeq++;
        _searchLoading = false;
        _loadingMore = false;
        _releasesLoading = false;
    }

    // ------------------------------------------------------------------ 界面搭建

    void ResetPromoTasks()
    {
        try { _promoCts?.Cancel(); } catch { }
        _promoCts = new CancellationTokenSource();
    }

    void BuildScreen()
    {
        ResetPromoTasks();
        var landscape = UiKit.IsLandscape(this);
        var safeTop = (landscape ? 0 : UiKit.StatusBarHeight(this)) + UiKit.Dp(this, 8);
        var safeBottom = landscape
            ? UiKit.Dp(this, 16)
            : UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 16);

        var root = new FrameLayout(this);
        root.Background = UiKit.PageBackground(this);

        if (ThemeManager.HasCustomBackground)
        {
            var headerScrim = new View(this);
            headerScrim.Background = UiKit.HeaderScrim(this, 164f);
            headerScrim.Clickable = false;
            headerScrim.Focusable = false;
            root.AddView(headerScrim, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 164), GravityFlags.Top));
        }

        var scroll = new ScrollView(this);
        scroll.VerticalScrollBarEnabled = false;
        scroll.FillViewport = true;
        _scroll = scroll;

        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        page.SetPadding(UiKit.Dp(this, landscape ? 16 : 20), safeTop,
            UiKit.Dp(this, landscape ? 16 : 20), safeBottom);
        scroll.AddView(page, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SetContentView(UiKit.Constrain(this, root));

        page.AddView(BuildHeader());
        page.AddView(UiKit.Spacer(this, landscape ? 10 : 12));

        if (_detailRepo != null)
            BuildDetailBody(page, landscape);
        else
            BuildListBody(page, landscape);

        if (_detailRepo != null) RenderReleases();
        else RenderSearchState();
    }

    View BuildHeader()
    {
        var header = new LinearLayout(this);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);

        var back = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_back, 38f, false);
        back.ContentDescription = LanguageManager.T("返回");
        back.Clickable = true;
        back.Focusable = true;
        back.Click += (s, e) =>
        {
            if (_detailRepo != null) CloseDetail();
            else UiKit.FinishWithTransition(this);
        };
        header.AddView(back, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 38), UiKit.Dp(this, 38)));

        var titleCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 11);
        header.AddView(titleCol, titleLp);
        var title = UiKit.Text(this, LanguageManager.T("下载更多"), 19f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        titleCol.AddView(title);
        var sub = UiKit.Text(this, "GITHUB · STARDEW VALLEY MODS", 9f, UiKit.TextMuted, true);
        sub.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        titleCol.AddView(sub);

        var listBtn = UiKit.TextButton(this, LanguageManager.T("下载列表"), UiKit.AccentDeep);
        listBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 12f);
        listBtn.SetSingleLine(true);
        listBtn.Gravity = GravityFlags.Center;
        listBtn.SetPadding(UiKit.Dp(this, 8), 0, UiKit.Dp(this, 8), 0);
        listBtn.Click += (s, e) => DownloadCenterActivity.Start(this);
        header.AddView(listBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 38)));

        var refresh = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_cycle, 32f, false);
        refresh.ContentDescription = LanguageManager.T("刷新");
        refresh.Clickable = true;
        refresh.Click += (s, e) => OnHeaderRefresh();
        var refreshLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 32), UiKit.Dp(this, 32));
        refreshLp.LeftMargin = UiKit.Dp(this, 4);
        header.AddView(refresh, refreshLp);
        return header;
    }

    void OnHeaderRefresh()
    {
        if (_detailRepo != null)
        {
            _ = LoadRepoReleasesAsync(_detailRepo.Owner, _detailRepo.Name, true);
            return;
        }
        if (_searchMode)
        {
            _ = LoadSearchPageAsync(_activeQuery, 1, false);
            return;
        }
        if (_androidOnly)
        {
            RenderSearchState();
            return;
        }
        _ = LoadTopicPageAsync(1, false, true);
    }

    // ------------------------------------------------------------------ 列表模式

    void BuildListBody(LinearLayout page, bool landscape)
    {
        var searchCard = BuildSearchCard();
        var resultsCard = BuildResultsCard();

        if (landscape)
        {
            var body = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            body.SetGravity(GravityFlags.Top);
            page.AddView(body, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(left, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 0.85f));
            left.AddView(searchCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var gap = new Space(this);
            body.AddView(gap, new LinearLayout.LayoutParams(UiKit.Dp(this, 12), 1));

            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(right, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1.15f));
            right.AddView(resultsCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            page.AddView(searchCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var resLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            resLp.TopMargin = UiKit.Dp(this, 12);
            page.AddView(resultsCard, resLp);
        }
    }

    View BuildSearchCard()
    {
        var panel = GlassSurfaces.Card(this, 20f, 14, 12, out var inner);

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);

        _searchInput = new EditText(this);
        _searchInput.SetSingleLine(true);
        _searchInput.Hint = LanguageManager.T("搜索模组名，如 Automate");
        _searchInput.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        _searchInput.SetTextColor(UiKit.TextMain);
        _searchInput.SetHintTextColor(UiKit.TextMuted);
        _searchInput.SetPadding(UiKit.Dp(this, 13), 0, UiKit.Dp(this, 13), 0);
        _searchInput.Gravity = GravityFlags.CenterVertical;
        _searchInput.Background = UiKit.FieldBackground(this, 14f);
        _searchInput.ImeOptions = ImeAction.Search;
        _searchInput.InputType = InputTypes.ClassText;
        if (!string.IsNullOrEmpty(_searchText)) _searchInput.Text = _searchText;
        _searchInput.TextChanged += (s, e) => { _searchText = _searchInput?.Text ?? ""; };
        _searchInput.EditorAction += (s, e) =>
        {
            var action = e.ActionId;
            if (action == ImeAction.Search || action == ImeAction.Go || action == ImeAction.Done)
            {
                e.Handled = true;
                StartSearch(_searchInput?.Text);
            }
        };
        row.AddView(_searchInput, new LinearLayout.LayoutParams(0, UiKit.Dp(this, 46), 1f));

        var searchBtn = UiKit.ActionPill(this, LanguageManager.T("搜索"), true);
        searchBtn.SetSingleLine(true);
        searchBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 12.5f);
        searchBtn.Gravity = GravityFlags.Center;
        searchBtn.SetPadding(UiKit.Dp(this, 14), 0, UiKit.Dp(this, 14), 0);
        searchBtn.Click += (s, e) => StartSearch(_searchInput?.Text);
        var btnLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 46));
        btnLp.LeftMargin = UiKit.Dp(this, 8);
        row.AddView(searchBtn, btnLp);
        inner.AddView(row);

        var hint = UiKit.Text(this,
            LanguageManager.T("留空浏览星露谷专题全部仓库；输入英文模组名可搜索更多仓库"),
            10f, UiKit.TextMuted);
        hint.SetLineSpacing(0f, 1.25f);
        hint.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 8), UiKit.Dp(this, 2), 0);
        inner.AddView(hint);
        return panel;
    }

    View BuildResultsCard()
    {
        var panel = GlassSurfaces.Card(this, 20f, 15, 14, out var inner);

        var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);
        topRow.AddView(UiKit.LineIconBadge(this, Resource.Drawable.ic_github, 34f, true),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 34), UiKit.Dp(this, 34)));

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var colLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 10);
        colLp.RightMargin = UiKit.Dp(this, 8);
        topRow.AddView(col, colLp);

        var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        string titleText = _searchMode
            ? LanguageManager.T("GitHub 搜索结果")
            : (_androidOnly ? LanguageManager.T("安卓适配模组") : LanguageManager.T("GitHub 星露谷专题"));
        var title = UiKit.Text(this, titleText, 15f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        titleRow.AddView(title, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        _resultChip = UiKit.Chip(this, "", true);
        _resultChip.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        _resultChip.Visibility = ViewStates.Gone;
        var chipLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 22));
        chipLp.LeftMargin = UiKit.Dp(this, 6);
        titleRow.AddView(_resultChip, chipLp);
        col.AddView(titleRow);

        string subText = _searchMode
            ? LanguageManager.T("点开仓库即可查看可下载的 ZIP 版本")
            : (_androidOnly
                ? LanguageManager.T("安卓适配模组，点开查看所有可下载版本")
                : "github.com/topics/stardew-valley");
        var sub = UiKit.Text(this, subText, 10.5f, UiKit.TextGray);
        sub.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
        col.AddView(sub);

        var refreshPill = UiKit.ActionPill(this, LanguageManager.T("刷新"), true);
        refreshPill.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        refreshPill.SetMinimumWidth(UiKit.Dp(this, 58));
        refreshPill.SetSingleLine(true);
        refreshPill.Click += (s, e) =>
        {
            if (_searchMode) _ = LoadSearchPageAsync(_activeQuery, 1, false);
            else if (_androidOnly) RenderSearchState();
            else _ = LoadTopicPageAsync(1, false, true);
        };
        topRow.AddView(refreshPill, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 30)));
        inner.AddView(topRow);

        // 「专题全部 / 安卓适配」切换条（搜索态下点击可一键回到对应列表）
        var tabRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var tabLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 32));
        tabLp.TopMargin = UiKit.Dp(this, 10);
        inner.AddView(tabRow, tabLp);

        bool topicSelected = !_searchMode && !_androidOnly;
        var tabTopic = UiKit.ActionPill(this, LanguageManager.T("专题全部"), topicSelected);
        tabTopic.SetSingleLine(true);
        tabTopic.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        tabTopic.Click += (s, e) => SwitchListTab(false);
        tabRow.AddView(tabTopic, new LinearLayout.LayoutParams(0, UiKit.Dp(this, 32), 1f));

        var tabAndroid = UiKit.ActionPill(this, LanguageManager.T("安卓适配"), _androidOnly && !_searchMode);
        tabAndroid.SetSingleLine(true);
        tabAndroid.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        tabAndroid.Click += (s, e) => SwitchListTab(true);
        var tabAndroidLp = new LinearLayout.LayoutParams(0, UiKit.Dp(this, 32), 1f);
        tabAndroidLp.LeftMargin = UiKit.Dp(this, 8);
        tabRow.AddView(tabAndroid, tabAndroidLp);

        _searchBar = new ProgressBar(this, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal);
        _searchBar.Indeterminate = true;
        _searchBar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        _searchBar.Visibility = ViewStates.Gone;
        var barLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 3));
        barLp.TopMargin = UiKit.Dp(this, 10);
        inner.AddView(_searchBar, barLp);

        _searchStatus = UiKit.Text(this, "", 11f, UiKit.TextGray);
        _searchStatus.SetLineSpacing(0f, 1.25f);
        _searchStatus.SetPadding(0, UiKit.Dp(this, 9), 0, 0);
        inner.AddView(_searchStatus);

        _repoContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        inner.AddView(_repoContainer, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _loadMoreHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        inner.AddView(_loadMoreHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    void RenderSearchState()
    {
        if (_repoContainer == null) return;
        ResetPromoTasks();
        _repoContainer.RemoveAllViews();
        if (_loadMoreHost != null) _loadMoreHost.RemoveAllViews();
        if (_searchBar != null)
            _searchBar.Visibility = _searchLoading ? ViewStates.Visible : ViewStates.Gone;

        if (!_searchMode && _androidOnly)
        {
            var curated = GitHubModReleaseService.CuratedAndroidMods;
            if (_resultChip != null)
            {
                _resultChip.Text = LanguageManager.T("{0} 个模组", curated.Length);
                _resultChip.Visibility = ViewStates.Visible;
            }
            if (_searchStatus != null)
            {
                _searchStatus.SetTextColor(UiKit.TextGray);
                _searchStatus.Text = LanguageManager.T("已列出 {0} 个安卓适配模组，点开选择版本下载",
                    curated.Length);
            }
            foreach (var c in curated)
            {
                var repo = new GitHubModReleaseService.GitHubRepo
                {
                    Owner = c.Owner,
                    Name = c.Repo,
                    DisplayTitle = c.Title,
                    Description = c.Subtitle
                };
                _repoContainer.AddView(BuildRepoRow(repo));
            }
            return;
        }

        bool topicMode = !_searchMode && !_androidOnly;
        if (_resultChip != null)
        {
            if (_repos.Count > 0)
            {
                _resultChip.Text = LanguageManager.T(topicMode ? "{0} 个仓库" : "{0} 个模组",
                    _totalCount > 0 ? _totalCount : _repos.Count);
                _resultChip.Visibility = ViewStates.Visible;
            }
            else
            {
                _resultChip.Visibility = ViewStates.Gone;
            }
        }

        if (_searchStatus != null)
        {
            if (_searchLoading && _repos.Count == 0)
            {
                _searchStatus.SetTextColor(UiKit.AccentDeep);
                _searchStatus.Text = LanguageManager.T(
                    topicMode ? "正在加载 GitHub 星露谷专题…" : "正在搜索 GitHub 模组…");
            }
            else if (!string.IsNullOrEmpty(_searchError) && _repos.Count == 0)
            {
                _searchStatus.SetTextColor(UiKit.Danger);
                _searchStatus.Text = LanguageManager.T("获取失败：{0}", _searchError);
            }
            else if (_repos.Count > 0 && topicMode)
            {
                _searchStatus.SetTextColor(UiKit.TextGray);
                int total = Math.Max(_totalCount, _repos.Count);
                _searchStatus.Text = _page < _pageCount
                    ? LanguageManager.T("已显示 {0}/{1} 个仓库，点下方「加载更多」继续", _repos.Count, total)
                    : LanguageManager.T("已显示全部 {0} 个仓库", _repos.Count);
            }
            else if (_repos.Count > 0)
            {
                _searchStatus.SetTextColor(UiKit.TextGray);
                _searchStatus.Text = LanguageManager.T("共 {0} 个相关模组，点开查看可下载版本",
                    Math.Max(_totalCount, _repos.Count));
            }
            else
            {
                _searchStatus.SetTextColor(UiKit.TextMuted);
                _searchStatus.Text = LanguageManager.T("没有找到相关模组，换个关键词试试。");
            }
        }

        if (!_searchLoading && !string.IsNullOrEmpty(_searchError) && _repos.Count == 0)
        {
            var retry = UiKit.PrimaryButton(this,
                LanguageManager.T(topicMode ? "重新加载" : "重新搜索"), 44f);
            retry.SetSingleLine(true);
            retry.Click += (s, e) =>
            {
                if (topicMode) _ = LoadTopicPageAsync(1, false, true);
                else StartSearch(_activeQuery);
            };
            var retryLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            retryLp.TopMargin = UiKit.Dp(this, 10);
            _repoContainer.AddView(retry, retryLp);
            return;
        }

        if (_repos.Count == 0) return;

        foreach (var item in _repos)
        {
            var captured = item;
            _repoContainer.AddView(BuildRepoRow(captured));
        }

        if (_loadMoreHost != null && _page < _pageCount)
        {
            var more = UiKit.OutlinedButton(this,
                _loadingMore ? LanguageManager.T("正在加载…") : LanguageManager.T("加载更多"), 42f);
            more.SetSingleLine(true);
            more.Enabled = !_loadingMore;
            more.Clickable = !_loadingMore;
            more.Click += (s, e) =>
            {
                if (_loadingMore || _searchLoading) return;
                if (topicMode) _ = LoadTopicPageAsync(_page + 1, true);
                else _ = LoadSearchPageAsync(_activeQuery, _page + 1, true);
            };
            var moreLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 42));
            moreLp.TopMargin = UiKit.Dp(this, 10);
            _loadMoreHost.AddView(more, moreLp);
        }
    }

    View BuildRepoRow(GitHubModReleaseService.GitHubRepo repo)
    {
        var captured = repo;
        var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        card.SetGravity(GravityFlags.CenterVertical);
        card.SetPadding(UiKit.Dp(this, 12), UiKit.Dp(this, 11), UiKit.Dp(this, 10), UiKit.Dp(this, 11));
        card.Background = UiKit.RoundRect(this, UiKit.SurfaceSoft, 14f, UiKit.Stroke, 1f);
        card.Clickable = true;
        card.Focusable = true;
        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = UiKit.Dp(this, 8);
        card.LayoutParameters = cardLp;
        UiKit.Pressable(card, 0.98f);

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.AddView(col, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        bool hasTitle = !string.IsNullOrWhiteSpace(repo.DisplayTitle);
        var title = UiKit.Text(this,
            hasTitle ? repo.DisplayTitle : repo.FullName,
            13.5f, UiKit.TextMain, true);
        title.SetSingleLine(false);
        title.SetMaxLines(2);
        title.Ellipsize = TextUtils.TruncateAt.End;
        col.AddView(title);

        string secondLine = hasTitle ? repo.FullName : (repo.Description ?? "");
        if (!string.IsNullOrWhiteSpace(secondLine))
        {
            var desc = UiKit.Text(this, secondLine, 10.5f, UiKit.TextGray);
            desc.SetSingleLine(false);
            desc.SetMaxLines(2);
            desc.Ellipsize = TextUtils.TruncateAt.End;
            desc.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
            col.AddView(desc);
        }

        var metaParts = new List<string>();
        if (!hasTitle && !string.IsNullOrWhiteSpace(repo.Language)) metaParts.Add(repo.Language);
        if (!hasTitle && repo.Stars > 0) metaParts.Add("★ " + repo.Stars);
        if (!hasTitle && !string.IsNullOrWhiteSpace(repo.UpdatedDate)) metaParts.Add(repo.UpdatedDate);
        if (metaParts.Count > 0)
        {
            var meta = UiKit.Text(this, string.Join(" · ", metaParts), 10f, UiKit.TextMuted);
            meta.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
            col.AddView(meta);
        }

        // 右侧宣传图缩略图：有图加载成功后才显示，不预留空白、不改变卡片默认高度
        var thumb = new ImageView(this);
        thumb.SetScaleType(ImageView.ScaleType.CenterCrop);
        thumb.Background = UiKit.RoundRect(this, UiKit.SurfaceSoft, 10f);
        thumb.OutlineProvider = new NexusRoundOutlineProvider(UiKit.Dp(this, 10));
        thumb.ClipToOutline = true;
        thumb.Visibility = ViewStates.Gone;
        var thumbLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 74), UiKit.Dp(this, 56));
        thumbLp.LeftMargin = UiKit.Dp(this, 8);
        card.AddView(thumb, thumbLp);
        BindRowPromo(captured.Owner, captured.Name, thumb);

        var chevron = UiKit.LineIcon(this, Resource.Drawable.ic_action_chevron, 18f, UiKit.TextMuted);
        var chLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 18), UiKit.Dp(this, 18));
        chLp.LeftMargin = UiKit.Dp(this, 6);
        card.AddView(chevron, chLp);

        card.Click += (s, e) => OpenRepo(captured);
        return card;
    }

    void BindRowPromo(string owner, string name, ImageView target)
    {
        if (target == null) return;
        var token = _promoCts.Token;
        _ = LoadPromoIntoAsync(target, owner, name, 360, token);
    }

    static async Task LoadPromoIntoAsync(ImageView target, string owner, string name, int maxEdge,
        CancellationToken token)
    {
        try
        {
            string url = "";
            if (!GitHubModReleaseService.TryGetCachedPromoImageUrl(owner, name, out url) ||
                string.IsNullOrEmpty(url))
            {
                url = await GitHubModReleaseService.GetPromoImageUrlAsync(owner, name, false, token);
            }
            if (string.IsNullOrEmpty(url) || token.IsCancellationRequested) return;
            await GitHubPromoImageLoader.LoadAsync(target, url, maxEdge, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
    }

    void OpenRepo(GitHubModReleaseService.GitHubRepo repo)
    {
        if (repo == null) return;
        HideKeyboard();
        _savedListScrollY = _scroll?.ScrollY ?? 0;
        CancelLoad();
        _detailRepo = repo.Clone();
        _releases = new List<GitHubModReleaseService.SpaceCoreRelease>();
        _releasesError = "";
        _releasesLoading = true;
        _releasesSeq++;
        BuildScreen();
        ScrollTop();
        _ = LoadRepoReleasesAsync(_detailRepo.Owner, _detailRepo.Name, false);
    }

    void CloseDetail()
    {
        HideKeyboard();
        CancelLoad();
        _detailRepo = null;
        _releases = new List<GitHubModReleaseService.SpaceCoreRelease>();
        _releasesError = "";
        int restoreY = _savedListScrollY;
        BuildScreen();
        if (restoreY > 0 && _scroll != null)
            _scroll.Post(() => _scroll?.ScrollTo(0, restoreY));
        else
            ScrollTop();

        if (!_searchMode && !_androidOnly && _repos.Count == 0)
            _ = LoadTopicPageAsync(1, false);
    }

    // ------------------------------------------------------------------ 专题列表与搜索

    void SwitchListTab(bool androidOnly)
    {
        HideKeyboard();
        CancelLoad();
        _androidOnly = androidOnly;
        _searchMode = false;
        _activeQuery = "";
        _searchText = "";
        _searchError = "";
        _searchLoading = !androidOnly;
        _repos = new List<GitHubModReleaseService.GitHubRepo>();
        _page = 1;
        _pageCount = 1;
        _totalCount = 0;
        BuildScreen();
        ScrollTop();
        if (!androidOnly) _ = LoadTopicPageAsync(1, false);
    }

    async Task LoadTopicPageAsync(int page, bool append, bool force = false)
    {
        try { _loadCts?.Cancel(); } catch { }
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        int seq = ++_searchSeq;
        if (append) _loadingMore = true;
        else _searchLoading = true;
        _searchError = "";
        RenderSearchState();

        GitHubModReleaseService.GitHubRepoSearchPage result = null;
        string error = "";
        try
        {
            result = await GitHubModReleaseService.FetchTopicReposAsync(page, force, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Console.WriteLine("FetchTopicRepos failed: " + ex);
        }

        RunOnUiThread(() =>
        {
            if (seq != _searchSeq || IsFinishing || IsDestroyed) return;
            _searchLoading = false;
            _loadingMore = false;
            if (result == null)
            {
                _searchError = error;
                RenderSearchState();
                return;
            }
            if (append)
            {
                foreach (var r in result.Repos)
                {
                    if (!_repos.Any(old => string.Equals(old.Key, r.Key, StringComparison.OrdinalIgnoreCase)))
                        _repos.Add(r);
                }
            }
            else
            {
                _repos = result.Repos;
            }
            _page = result.Page;
            _pageCount = result.PageCount;
            _totalCount = result.TotalCount;
            RenderSearchState();
        });
    }

    void StartSearch(string raw)
    {
        HideKeyboard();
        string q = (raw ?? "").Trim();
        if (q.Length == 0)
        {
            SwitchListTab(_androidOnly);
            return;
        }
        CancelLoad();
        _searchText = q;
        _searchMode = true;
        _activeQuery = q;
        _repos = new List<GitHubModReleaseService.GitHubRepo>();
        _page = 1;
        _pageCount = 1;
        _totalCount = 0;
        _searchError = "";
        _searchLoading = true;
        BuildScreen();
        ScrollTop();
        _ = LoadSearchPageAsync(q, 1, false);
    }

    async Task LoadSearchPageAsync(string rawQuery, int page, bool append)
    {
        try { _loadCts?.Cancel(); } catch { }
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        int seq = ++_searchSeq;
        if (append) _loadingMore = true;
        else _searchLoading = true;
        _searchError = "";
        RunOnUiThread(RenderSearchState);

        GitHubModReleaseService.GitHubRepoSearchPage result = null;
        string error = "";
        try
        {
            result = await GitHubModReleaseService.SearchReposAsync(rawQuery, page, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Console.WriteLine("SearchRepos failed: " + ex);
        }

        RunOnUiThread(() =>
        {
            if (seq != _searchSeq || IsFinishing || IsDestroyed) return;
            _searchLoading = false;
            _loadingMore = false;
            if (result == null)
            {
                _searchError = error;
                RenderSearchState();
                return;
            }
            if (append)
            {
                foreach (var r in result.Repos)
                {
                    bool exists = false;
                    foreach (var old in _repos)
                    {
                        if (string.Equals(old.Key, r.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists) _repos.Add(r);
                }
            }
            else
            {
                _repos = result.Repos;
            }
            _page = result.Page;
            _pageCount = result.PageCount;
            _totalCount = result.TotalCount;
            RenderSearchState();
        });
    }

    // ------------------------------------------------------------------ 详情模式：仓库 Releases

    void BuildDetailBody(LinearLayout page, bool landscape)
    {
        var repoCard = BuildRepoCard();
        var releasesCard = BuildReleasesCard();

        if (landscape)
        {
            var body = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            body.SetGravity(GravityFlags.Top);
            page.AddView(body, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(left, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 0.85f));
            left.AddView(repoCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var gap = new Space(this);
            body.AddView(gap, new LinearLayout.LayoutParams(UiKit.Dp(this, 12), 1));

            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(right, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1.15f));
            right.AddView(releasesCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            page.AddView(repoCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var relLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            relLp.TopMargin = UiKit.Dp(this, 12);
            page.AddView(releasesCard, relLp);
        }
    }

    View BuildRepoCard()
    {
        var panel = GlassSurfaces.Card(this, 20f, 15, 14, out var inner);
        var repo = _detailRepo ?? new GitHubModReleaseService.GitHubRepo();

        var backBtn = UiKit.TextButton(this, "‹ " + LanguageManager.T("返回模组列表"), UiKit.AccentDeep);
        backBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 12f);
        backBtn.SetSingleLine(true);
        backBtn.SetPadding(0, 0, 0, 0);
        backBtn.Gravity = GravityFlags.Left | GravityFlags.CenterVertical;
        backBtn.Click += (s, e) => CloseDetail();
        inner.AddView(backBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 30)));

        var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);
        var topLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        topLp.TopMargin = UiKit.Dp(this, 6);
        inner.AddView(topRow, topLp);
        topRow.AddView(UiKit.LineIconBadge(this, Resource.Drawable.ic_github, 34f, true),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 34), UiKit.Dp(this, 34)));

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var colLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 10);
        topRow.AddView(col, colLp);

        bool hasTitle = !string.IsNullOrWhiteSpace(repo.DisplayTitle);
        var title = UiKit.Text(this, hasTitle ? repo.DisplayTitle : repo.FullName,
            15.5f, UiKit.TextMain, true);
        title.SetSingleLine(false);
        title.SetMaxLines(2);
        title.Ellipsize = TextUtils.TruncateAt.End;
        col.AddView(title);

        string descText = hasTitle ? repo.FullName : (repo.Description ?? "");
        if (!string.IsNullOrWhiteSpace(descText))
        {
            var desc = UiKit.Text(this, descText, 10.5f, UiKit.TextGray);
            desc.SetSingleLine(false);
            desc.SetMaxLines(3);
            desc.Ellipsize = TextUtils.TruncateAt.End;
            desc.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
            col.AddView(desc);
        }

        if (!hasTitle)
        {
            var metaParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(repo.Language)) metaParts.Add(repo.Language);
            if (repo.Stars > 0) metaParts.Add("★ " + repo.Stars);
            if (!string.IsNullOrWhiteSpace(repo.UpdatedDate)) metaParts.Add(repo.UpdatedDate);
            if (metaParts.Count > 0)
            {
                var meta = UiKit.Text(this, string.Join(" · ", metaParts), 10f, UiKit.TextMuted);
                meta.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
                col.AddView(meta);
            }
        }

        // 仓库宣传图横幅：仅在仓库确实有宣传图并加载成功时展示
        var banner = new ImageView(this);
        banner.SetScaleType(ImageView.ScaleType.CenterCrop);
        banner.Background = UiKit.RoundRect(this, UiKit.SurfaceSoft, 12f);
        banner.OutlineProvider = new NexusRoundOutlineProvider(UiKit.Dp(this, 12));
        banner.ClipToOutline = true;
        banner.Visibility = ViewStates.Gone;
        var bannerLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 132));
        bannerLp.TopMargin = UiKit.Dp(this, 10);
        inner.AddView(banner, bannerLp);
        var bannerToken = _promoCts.Token;
        _ = LoadPromoIntoAsync(banner, repo.Owner, repo.Name, 1080, bannerToken);
        return panel;
    }

    View BuildReleasesCard()
    {
        var panel = GlassSurfaces.Card(this, 20f, 15, 14, out var inner);

        var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);
        topRow.AddView(UiKit.LineIconBadge(this, Resource.Drawable.ic_action_layers, 34f, true),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 34), UiKit.Dp(this, 34)));

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var colLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 10);
        colLp.RightMargin = UiKit.Dp(this, 8);
        topRow.AddView(col, colLp);

        var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        var title = UiKit.Text(this, LanguageManager.T("可下载版本"), 15f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        titleRow.AddView(title, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        _releasesChip = UiKit.Chip(this, "", true);
        _releasesChip.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        _releasesChip.Visibility = ViewStates.Gone;
        var chipLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 22));
        chipLp.LeftMargin = UiKit.Dp(this, 6);
        titleRow.AddView(_releasesChip, chipLp);
        col.AddView(titleRow);

        var sub = UiKit.Text(this, LanguageManager.T("ZIP 直链下载 · 选择版本"), 10.5f, UiKit.TextGray);
        sub.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
        col.AddView(sub);

        var refreshPill = UiKit.ActionPill(this, LanguageManager.T("刷新"), true);
        refreshPill.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        refreshPill.SetMinimumWidth(UiKit.Dp(this, 58));
        refreshPill.SetSingleLine(true);
        refreshPill.Click += (s, e) =>
        {
            if (_detailRepo != null)
                _ = LoadRepoReleasesAsync(_detailRepo.Owner, _detailRepo.Name, true);
        };
        topRow.AddView(refreshPill, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 30)));
        inner.AddView(topRow);

        _releasesBar = new ProgressBar(this, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal);
        _releasesBar.Indeterminate = true;
        _releasesBar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        _releasesBar.Visibility = ViewStates.Gone;
        var barLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 3));
        barLp.TopMargin = UiKit.Dp(this, 10);
        inner.AddView(_releasesBar, barLp);

        _releasesStatus = UiKit.Text(this, "", 11f, UiKit.TextGray);
        _releasesStatus.SetLineSpacing(0f, 1.25f);
        _releasesStatus.SetPadding(0, UiKit.Dp(this, 9), 0, 0);
        inner.AddView(_releasesStatus);

        _releasesContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        inner.AddView(_releasesContainer, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    async Task LoadRepoReleasesAsync(string owner, string repo, bool force)
    {
        try { _loadCts?.Cancel(); } catch { }
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        int seq = ++_releasesSeq;
        _releasesLoading = true;
        _releasesError = "";
        if (_releasesStatus != null)
            _releasesStatus.Text = LanguageManager.T("正在从 GitHub 获取该仓库的下载版本…");
        RenderReleases();

        List<GitHubModReleaseService.SpaceCoreRelease> loaded = null;
        string error = "";
        try
        {
            loaded = await GitHubModReleaseService.FetchReleasesForRepoAsync(owner, repo, force,
                (done, total) =>
                {
                    RunOnUiThread(() =>
                    {
                        if (seq != _releasesSeq || IsFinishing || IsDestroyed || _releasesStatus == null) return;
                        if (_releasesLoading && total > 0)
                            _releasesStatus.Text = LanguageManager.T(
                                "正在读取各版本的下载文件… {0}/{1}", done, total);
                    });
                }, token);
            if (loaded == null)
                loaded = new List<GitHubModReleaseService.SpaceCoreRelease>();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Console.WriteLine("FetchReleasesForRepo failed: " + ex);
        }

        RunOnUiThread(() =>
        {
            if (seq != _releasesSeq || IsFinishing || IsDestroyed) return;
            _releasesLoading = false;
            _releases = loaded ?? new List<GitHubModReleaseService.SpaceCoreRelease>();
            _releasesError = _releases.Count == 0 ? error : "";
            RenderReleases();
        });
    }

    void RenderReleases()
    {
        if (_releasesContainer == null) return;
        _releasesContainer.RemoveAllViews();
        if (_releasesBar != null)
            _releasesBar.Visibility = _releasesLoading ? ViewStates.Visible : ViewStates.Gone;

        if (_releasesChip != null)
        {
            if (_releases.Count > 0 && !_releasesLoading)
            {
                _releasesChip.Text = LanguageManager.T("{0} 个版本", _releases.Count);
                _releasesChip.Visibility = ViewStates.Visible;
            }
            else
            {
                _releasesChip.Visibility = ViewStates.Gone;
            }
        }

        if (_releasesStatus != null)
        {
            if (_releasesLoading)
            {
                _releasesStatus.SetTextColor(UiKit.AccentDeep);
                if (string.IsNullOrWhiteSpace(_releasesStatus.Text))
                    _releasesStatus.Text = LanguageManager.T("正在从 GitHub 获取该仓库的下载版本…");
            }
            else if (!string.IsNullOrEmpty(_releasesError) && _releases.Count == 0)
            {
                _releasesStatus.SetTextColor(UiKit.Danger);
                _releasesStatus.Text = LanguageManager.T("获取失败：{0}", _releasesError);
            }
            else if (_releases.Count > 0)
            {
                _releasesStatus.SetTextColor(UiKit.TextGray);
                _releasesStatus.Text = LanguageManager.T(
                    "已列出 {0} 个可下载版本，点「下载」选择安装方式", _releases.Count);
            }
            else
            {
                _releasesStatus.SetTextColor(UiKit.TextMuted);
                _releasesStatus.Text = LanguageManager.T("这个仓库没有发布可下载的 ZIP 安装包；有些仓库只提供源码或放在其他平台下载。");
            }
        }

        string latestStableTag = "";
        foreach (var r in _releases)
        {
            if (!r.Prerelease) { latestStableTag = r.Tag; break; }
        }

        if (_releases.Count == 0 && !_releasesLoading)
        {
            var retry = UiKit.PrimaryButton(this, LanguageManager.T("重新获取版本列表"), 44f);
            retry.SetSingleLine(true);
            retry.Click += (s, e) =>
            {
                if (_detailRepo != null)
                    _ = LoadRepoReleasesAsync(_detailRepo.Owner, _detailRepo.Name, true);
            };
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            lp.TopMargin = UiKit.Dp(this, 10);
            _releasesContainer.AddView(retry, lp);
            return;
        }

        foreach (var item in _releases)
        {
            var captured = item;
            bool isLatest = !item.Prerelease && item.Tag == latestStableTag && !string.IsNullOrEmpty(latestStableTag);
            _releasesContainer.AddView(BuildReleaseRow(captured, isLatest));
        }
    }

    View BuildReleaseRow(GitHubModReleaseService.SpaceCoreRelease item, bool isLatest)
    {
        var captured = item;
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetPadding(UiKit.Dp(this, 12), UiKit.Dp(this, 11), UiKit.Dp(this, 12), UiKit.Dp(this, 11));
        card.Background = UiKit.RoundRect(this, UiKit.SurfaceSoft, 14f, UiKit.Stroke, 1f);
        card.Clickable = true;
        card.Focusable = true;
        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = UiKit.Dp(this, 8);
        card.LayoutParameters = cardLp;
        UiKit.Pressable(card, 0.98f);

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        card.AddView(row);

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        var title = UiKit.Text(this, string.IsNullOrWhiteSpace(item.Title) ? item.Tag : item.Title,
            13.5f, UiKit.TextMain, true);
        title.SetSingleLine(false);
        title.SetMaxLines(2);
        title.Ellipsize = TextUtils.TruncateAt.End;
        titleRow.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        if (isLatest || item.Prerelease)
        {
            var chip = UiKit.Chip(this, LanguageManager.T(isLatest ? "最新" : "测试版"), isLatest);
            chip.SetTextSize(Android.Util.ComplexUnitType.Sp, 9.5f);
            chip.SetPadding(UiKit.Dp(this, 8), 0, UiKit.Dp(this, 8), 0);
            var chipLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 20));
            chipLp.LeftMargin = UiKit.Dp(this, 6);
            titleRow.AddView(chip, chipLp);
        }
        col.AddView(titleRow);

        var asset = item.PrimaryZip;
        if (asset != null)
        {
            var fileTv = UiKit.Text(this, asset.Name, 10.5f, UiKit.TextGray);
            fileTv.SetSingleLine(true);
            fileTv.Ellipsize = TextUtils.TruncateAt.Middle;
            fileTv.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
            col.AddView(fileTv);

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(asset.SizeText)) parts.Add(asset.SizeText);
            if (!string.IsNullOrWhiteSpace(item.PublishedDate)) parts.Add(item.PublishedDate);
            if (item.ZipAssets.Count > 1)
                parts.Add(LanguageManager.T("含 {0} 个 ZIP", item.ZipAssets.Count));
            if (parts.Count > 0)
            {
                var metaTv = UiKit.Text(this, string.Join(" · ", parts), 10f, UiKit.TextMuted);
                metaTv.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
                col.AddView(metaTv);
            }
        }
        else if (!item.AssetsLoaded)
        {
            var retryTv = UiKit.Text(this, LanguageManager.T("下载文件列表暂未加载，点卡片重试"),
                10.5f, UiKit.AccentDeep);
            retryTv.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
            col.AddView(retryTv);
        }
        else
        {
            var noneTv = UiKit.Text(this, LanguageManager.T("该版本未提供 ZIP 安装包"), 10.5f, UiKit.TextMuted);
            noneTv.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
            col.AddView(noneTv);
        }

        if (item.ZipAssets.Count > 0 || !item.AssetsLoaded)
        {
            var dl = UiKit.TonalButton(this, LanguageManager.T("下载"), 34f);
            dl.SetMinimumWidth(UiKit.Dp(this, 72));
            dl.SetPadding(UiKit.Dp(this, 12), 0, UiKit.Dp(this, 12), 0);
            dl.SetTextSize(Android.Util.ComplexUnitType.Sp, 12f);
            dl.SetSingleLine(true);
            dl.Clickable = true;
            dl.Click += (s, e) => OnReleaseClicked(captured);
            var dlLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 34));
            dlLp.LeftMargin = UiKit.Dp(this, 8);
            row.AddView(dl, dlLp);
        }

        card.Click += (s, e) => OnReleaseClicked(captured);
        return card;
    }

    void OnReleaseClicked(GitHubModReleaseService.SpaceCoreRelease item)
    {
        if (item == null || _releasesLoading) return;
        if (item.ZipAssets.Count == 1)
        {
            ShowAssetOptionsDialog(item, item.ZipAssets[0]);
            return;
        }
        if (item.ZipAssets.Count > 1)
        {
            ShowZipPickerDialog(item);
            return;
        }
        if (!item.AssetsLoaded)
        {
            _ = RetrySingleReleaseAsync(item);
            return;
        }

        var dialog = new HamioDialog(this);
        dialog.SetTitle(string.IsNullOrWhiteSpace(item.Title) ? item.Tag : item.Title);
        dialog.SetMessage(LanguageManager.T("这个版本没有提供 ZIP 安装包。"));
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var okBtn = UiKit.OutlinedButton(this, LanguageManager.T("知道了"), 44f);
        okBtn.Click += (s, e) => dialog.Dismiss();
        box.AddView(okBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44)));
        dialog.SetCustomView(box);
        dialog.Show();
    }

    async Task RetrySingleReleaseAsync(GitHubModReleaseService.SpaceCoreRelease item)
    {
        Toast.MakeText(this, LanguageManager.T("正在重新获取该版本的下载文件…"), ToastLength.Short).Show();
        try { _loadCts?.Cancel(); } catch { }
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        string owner = _detailRepo?.Owner ?? "";
        string repo = _detailRepo?.Name ?? "";
        var updated = item.Clone();
        bool ok = false;
        try
        {
            ok = await GitHubModReleaseService.FetchAssetsForRepoReleaseAsync(owner, repo, updated, token);
        }
        catch (Exception ex)
        {
            Console.WriteLine("retry repo asset failed: " + ex.Message);
        }

        RunOnUiThread(() =>
        {
            if (IsFinishing || IsDestroyed) return;
            if (_detailRepo == null ||
                !string.Equals(_detailRepo.Owner, owner, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_detailRepo.Name, repo, StringComparison.OrdinalIgnoreCase))
                return;
            int idx = _releases.FindIndex(r => r.Tag == item.Tag);
            if (idx >= 0) _releases[idx] = updated;
            RenderReleases();
            if (!ok || updated.ZipAssets.Count == 0)
            {
                Toast.MakeText(this, LanguageManager.T("还是没有获取到下载文件，请检查网络后重试。"),
                    ToastLength.Long).Show();
                return;
            }
            OnReleaseClicked(updated);
        });
    }

    void ShowZipPickerDialog(GitHubModReleaseService.SpaceCoreRelease item)
    {
        var dialog = new HamioDialog(this);
        dialog.SetTitle(item.Title);
        dialog.SetMessage(LanguageManager.T("这个版本包含多个 ZIP，选择要下载的文件："));
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foreach (var asset in item.ZipAssets)
        {
            var captured = asset;
            var btn = UiKit.OutlinedButton(this, asset.Name, 44f);
            btn.Gravity = GravityFlags.CenterVertical;
            btn.TextSize = 12f;
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            lp.TopMargin = UiKit.Dp(this, 8);
            btn.Click += (s, e) => { dialog.Dismiss(); ShowAssetOptionsDialog(item, captured); };
            list.AddView(btn, lp);
        }
        dialog.SetCustomView(list);
        dialog.Show();
    }

    void ShowAssetOptionsDialog(GitHubModReleaseService.SpaceCoreRelease item,
        GitHubModReleaseService.SpaceCoreAsset asset)
    {
        var dialog = new HamioDialog(this);
        dialog.SetTitle(item.Title);
        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(asset.SizeText)) metaParts.Add(asset.SizeText);
        if (!string.IsNullOrWhiteSpace(item.PublishedDate)) metaParts.Add(item.PublishedDate);
        metaParts.Add(LanguageManager.T("ZIP 直链下载"));
        dialog.SetMessage(asset.Name + "\n" + string.Join(" · ", metaParts));

        var options = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var installBtn = UiKit.PrimaryButton(this, LanguageManager.T("下载并安装到 Mods"), 46f);
        installBtn.SetSingleLine(true);
        installBtn.Click += (s, e) =>
        {
            dialog.Dismiss();
            StartDownloadAndInstall(item, asset);
        };
        options.AddView(installBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 46)));

        var onlyBtn = UiKit.OutlinedButton(this, LanguageManager.T("仅下载到下载列表"), 44f);
        onlyBtn.SetSingleLine(true);
        onlyBtn.Click += (s, e) =>
        {
            dialog.Dismiss();
            StartDownloadOnly(item, asset);
        };
        var onlyLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
        onlyLp.TopMargin = UiKit.Dp(this, 8);
        options.AddView(onlyBtn, onlyLp);

        var cancel = UiKit.TextButton(this, LanguageManager.T("取消"), UiKit.TextMuted);
        cancel.Gravity = GravityFlags.Center;
        var cancelLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 38));
        cancelLp.TopMargin = UiKit.Dp(this, 4);
        cancel.Click += (s, e) => dialog.Dismiss();
        options.AddView(cancel, cancelLp);

        dialog.SetCustomView(options);
        dialog.Show();
    }

    void StartDownloadAndInstall(GitHubModReleaseService.SpaceCoreRelease item,
        GitHubModReleaseService.SpaceCoreAsset asset)
    {
        try
        {
            var intent = new Intent(this, typeof(ModInstallTargetActivity));
            intent.PutExtra(ModInstallTargetActivity.ExtraDirectUrl, asset.Url);
            intent.PutExtra(ModInstallTargetActivity.ExtraDirectFileName, asset.Name);
            intent.PutExtra(ModInstallTargetActivity.ExtraDirectTitle,
                string.IsNullOrWhiteSpace(item.Title) ? asset.Name : item.Title);
            intent.PutExtra(ModInstallTargetActivity.ExtraDirectReferer, item.HtmlUrl);
            intent.PutExtra(ModInstallTargetActivity.ExtraDirectUserAgent,
                GitHubModReleaseService.BrowserUa);
            intent.PutExtra(ModInstallTargetActivity.ExtraInstallMode, ModInstallTargetActivity.ModeNormal);
            intent.PutExtra(ModInstallTargetActivity.ExtraSourceName, asset.Name);
            UiKit.PushActivity(this, intent);
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, LanguageManager.T("无法选择安装合集：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    void StartDownloadOnly(GitHubModReleaseService.SpaceCoreRelease item,
        GitHubModReleaseService.SpaceCoreAsset asset)
    {
        try
        {
            string title = string.IsNullOrWhiteSpace(item.Title) ? asset.Name : item.Title;
            var record = NexusDownloadStore.Add(
                title, asset.Name, asset.Url, -1, true, false, false,
                "", "", asset.Name, GitHubModReleaseService.BrowserUa, "", item.HtmlUrl, false);
            if (!NexusDownloadEngine.Start(this, record))
                throw new Exception(LanguageManager.T("下载任务没有启动。"));

            Toast.MakeText(this,
                LanguageManager.T("已开始下载：{0}，可在下载列表查看进度。", asset.Name),
                ToastLength.Long).Show();
            DownloadCenterActivity.Start(this);
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, LanguageManager.T("开始下载失败：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }
}
