using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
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
    Label = "GitHub 下载模组",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden,
    Exported = false
)]
public class GitHubModDownloadActivity : AppCompatActivity
{
    const string StateScrollKey = "hamiogate.github_mod.scroll";

    string _languageCode = "";
    ScrollView _scroll;
    LinearLayout _spaceCoreContainer;
    TextView _spaceCoreStatus;
    TextView _spaceCoreCountChip;
    ProgressBar _loadingBar;
    CancellationTokenSource _loadCts;
    List<GitHubModReleaseService.SpaceCoreRelease> _releases =
        new List<GitHubModReleaseService.SpaceCoreRelease>();
    string _loadError = "";
    bool _loading;
    int _loadSeq;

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

        if (_releases.Count == 0) _ = LoadReleasesAsync(false);
        else RenderReleases();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (_scroll != null) outState.PutInt(StateScrollKey, _scroll.ScrollY);
    }

    protected override void OnDestroy()
    {
        _loadSeq++;
        try { _loadCts?.Cancel(); } catch { }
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

        var spaceCoreCard = BuildSpaceCoreCard();

        // 下载更多（GitHub 搜索 + 安卓适配模组）
        var browsePanel = GlassSurfaces.Card(this, 20f, 15, 14, out var browseInner);
        var browseTop = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        browseTop.SetGravity(GravityFlags.CenterVertical);
        browseTop.AddView(UiKit.LineIconBadge(this, Resource.Drawable.ic_github, 34f, false),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 34), UiKit.Dp(this, 34)));
        var browseCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var browseColLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        browseColLp.LeftMargin = UiKit.Dp(this, 10);
        browseTop.AddView(browseCol, browseColLp);
        var browseTitle = UiKit.Text(this, LanguageManager.T("下载更多"),
            14.5f, UiKit.TextMain, true);
        browseTitle.SetSingleLine(true);
        browseTitle.Ellipsize = TextUtils.TruncateAt.End;
        browseCol.AddView(browseTitle);
        var browseSub = UiKit.Text(this,
            LanguageManager.T("搜索 GitHub 上的更多星露谷模组"), 10.5f, UiKit.TextGray);
        browseSub.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
        browseCol.AddView(browseSub);
        browseInner.AddView(browseTop);

        var openBtn = UiKit.PrimaryButton(this,
            LanguageManager.T("搜索并下载更多模组"), 44f);
        openBtn.SetSingleLine(true);
        openBtn.TextSize = 13f;
        var openLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
        openLp.TopMargin = UiKit.Dp(this, 12);
        browseInner.AddView(openBtn, openLp);
        openBtn.Click += (s, e) => UiKit.PushActivity(this, typeof(GitHubMoreModsActivity));

        var browseHint = UiKit.Text(this,
            LanguageManager.T("浏览星露谷专题全部仓库（附宣传图），或输入模组英文名搜索；点进模组即可看到所有可下载版本，ZIP 直链下载并一键安装。"),
            10f, UiKit.TextMuted);
        browseHint.SetLineSpacing(0f, 1.25f);
        browseHint.SetPadding(0, UiKit.Dp(this, 8), 0, 0);
        browseInner.AddView(browseHint);

        if (landscape)
        {
            var body = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            body.SetGravity(GravityFlags.Top);
            page.AddView(body, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(left, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 0.95f));
            left.AddView(browsePanel, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var gap = new Space(this);
            body.AddView(gap, new LinearLayout.LayoutParams(UiKit.Dp(this, 12), 1));

            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(right, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1.15f));
            right.AddView(spaceCoreCard, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            var scLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            scLp.BottomMargin = UiKit.Dp(this, 12);
            page.AddView(spaceCoreCard, scLp);
            page.AddView(browsePanel, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        RenderReleases();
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
        back.Click += (s, e) => UiKit.FinishWithTransition(this);
        header.AddView(back, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 38), UiKit.Dp(this, 38)));

        var titleCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 11);
        header.AddView(titleCol, titleLp);
        var title = UiKit.Text(this, LanguageManager.T("GitHub 下载模组"), 19f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        titleCol.AddView(title);
        var sub = UiKit.Text(this, "GITHUB · STARDEW VALLEY", 9f, UiKit.TextMuted, true);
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
        refresh.Click += (s, e) => _ = LoadReleasesAsync(true);
        var refreshLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 32), UiKit.Dp(this, 32));
        refreshLp.LeftMargin = UiKit.Dp(this, 4);
        header.AddView(refresh, refreshLp);
        return header;
    }

    View BuildSpaceCoreCard()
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
        var title = UiKit.Text(this, LanguageManager.T("下载适配 SpaceCore"),
            15f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        titleRow.AddView(title, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        _spaceCoreCountChip = UiKit.Chip(this, "", true);
        _spaceCoreCountChip.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        _spaceCoreCountChip.Visibility = ViewStates.Gone;
        var chipLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 22));
        chipLp.LeftMargin = UiKit.Dp(this, 6);
        titleRow.AddView(_spaceCoreCountChip, chipLp);
        col.AddView(titleRow);

        var sub = UiKit.Text(this, LanguageManager.T("安卓适配版 SpaceCore，直接下载 ZIP 安装"),
            10.5f, UiKit.TextGray);
        sub.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
        col.AddView(sub);

        var refreshPill = UiKit.ActionPill(this, LanguageManager.T("刷新"), true);
        refreshPill.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        refreshPill.SetMinimumWidth(UiKit.Dp(this, 58));
        refreshPill.SetSingleLine(true);
        refreshPill.Click += (s, e) => _ = LoadReleasesAsync(true);
        topRow.AddView(refreshPill, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 30)));
        inner.AddView(topRow);

        _loadingBar = new ProgressBar(this, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal);
        _loadingBar.Indeterminate = true;
        _loadingBar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        _loadingBar.Visibility = ViewStates.Gone;
        var barLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 3));
        barLp.TopMargin = UiKit.Dp(this, 10);
        inner.AddView(_loadingBar, barLp);

        _spaceCoreStatus = UiKit.Text(this, "", 11f, UiKit.TextGray);
        _spaceCoreStatus.SetLineSpacing(0f, 1.25f);
        _spaceCoreStatus.SetPadding(0, UiKit.Dp(this, 9), 0, 0);
        inner.AddView(_spaceCoreStatus);

        _spaceCoreContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        inner.AddView(_spaceCoreContainer, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    void RenderReleases()
    {
        if (_spaceCoreContainer == null) return;
        _spaceCoreContainer.RemoveAllViews();

        if (_loadingBar != null)
            _loadingBar.Visibility = _loading ? ViewStates.Visible : ViewStates.Gone;

        if (_spaceCoreCountChip != null)
        {
            if (_releases.Count > 0 && !_loading)
            {
                _spaceCoreCountChip.Text = LanguageManager.T("{0} 个版本", _releases.Count);
                _spaceCoreCountChip.Visibility = ViewStates.Visible;
            }
            else
            {
                _spaceCoreCountChip.Visibility = ViewStates.Gone;
            }
        }

        if (_spaceCoreStatus != null)
        {
            if (_loading && string.IsNullOrEmpty(_loadError))
            {
                _spaceCoreStatus.SetTextColor(UiKit.AccentDeep);
                if (string.IsNullOrWhiteSpace(_spaceCoreStatus.Text))
                    _spaceCoreStatus.Text = LanguageManager.T("正在从 GitHub 获取 SpaceCore 版本…");
            }
            else if (!string.IsNullOrEmpty(_loadError) && _releases.Count == 0)
            {
                _spaceCoreStatus.SetTextColor(UiKit.Danger);
                _spaceCoreStatus.Text = LanguageManager.T("获取失败：{0}", _loadError);
            }
            else if (_releases.Count > 0)
            {
                _spaceCoreStatus.SetTextColor(UiKit.TextGray);
                _spaceCoreStatus.Text = LanguageManager.T(
                    "已列出 {0} 个 SpaceCore 版本，点「下载」选择安装方式", _releases.Count);
            }
            else
            {
                _spaceCoreStatus.SetTextColor(UiKit.TextMuted);
                _spaceCoreStatus.Text = LanguageManager.T("点右上角刷新重新获取版本列表。");
            }
        }

        string latestStableTag = "";
        foreach (var r in _releases)
        {
            if (!r.Prerelease) { latestStableTag = r.Tag; break; }
        }

        if (_releases.Count == 0 && !_loading)
        {
            var retry = UiKit.PrimaryButton(this, LanguageManager.T("重新获取 SpaceCore 列表"), 44f);
            retry.SetSingleLine(true);
            retry.Click += (s, e) => _ = LoadReleasesAsync(true);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            lp.TopMargin = UiKit.Dp(this, 10);
            _spaceCoreContainer.AddView(retry, lp);
            return;
        }

        foreach (var item in _releases)
        {
            var captured = item;
            bool isLatest = !item.Prerelease && item.Tag == latestStableTag && !string.IsNullOrEmpty(latestStableTag);
            _spaceCoreContainer.AddView(BuildReleaseRow(captured, isLatest));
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
        if (item == null || _loading) return;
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
        dialog.SetTitle(item.Title);
        dialog.SetMessage(LanguageManager.T("这个 Release 没有 ZIP 安装包，可以在网页里查看它的其他附件。"));
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var webBtn = UiKit.PrimaryButton(this, LanguageManager.T("在浏览器中打开"), 44f);
        webBtn.Click += (s, e) => { dialog.Dismiss(); OpenBrowser(item.HtmlUrl, item.Title); };
        box.AddView(webBtn);
        dialog.SetCustomView(box);
        dialog.Show();
    }

    async Task RetrySingleReleaseAsync(GitHubModReleaseService.SpaceCoreRelease item)
    {
        Toast.MakeText(this, LanguageManager.T("正在重新获取该版本的下载文件…"), ToastLength.Short).Show();
        try
        {
            _loadCts?.Cancel();
        }
        catch { }
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        var updated = item.Clone();
        bool ok = false;
        try
        {
            ok = await GitHubModReleaseService.FetchAssetsForReleaseAsync(updated, token);
        }
        catch (Exception ex)
        {
            Console.WriteLine("retry spacecore asset failed: " + ex.Message);
        }

        RunOnUiThread(() =>
        {
            if (IsFinishing || IsDestroyed) return;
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

        var installBtn = UiKit.PrimaryButton(this,
            LanguageManager.T("下载并安装到 Mods"), 46f);
        installBtn.SetSingleLine(true);
        installBtn.Click += (s, e) =>
        {
            dialog.Dismiss();
            StartDownloadAndInstall(item, asset);
        };
        options.AddView(installBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 46)));

        var onlyBtn = UiKit.OutlinedButton(this,
            LanguageManager.T("仅下载到下载列表"), 44f);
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

    void OpenBrowser(string url, string title)
    {
        try
        {
            var intent = new Intent(this, typeof(ModBrowserActivity));
            intent.PutExtra(ModBrowserActivity.ExtraUrl, url);
            intent.PutExtra(ModBrowserActivity.ExtraTitle, title ?? "");
            intent.PutExtra(ModBrowserActivity.ExtraAutoImport, true);
            UiKit.PushActivity(this, intent);
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, LanguageManager.T("无法打开内置浏览器：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    async Task LoadReleasesAsync(bool force)
    {
        if (_loading) return;
        _loading = true;
        _loadError = "";
        if (force && _spaceCoreStatus != null) _spaceCoreStatus.Text = "";
        int seq = ++_loadSeq;
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        RunOnUiThread(() =>
        {
            if (seq != _loadSeq || IsFinishing || IsDestroyed) return;
            RenderReleases();
            if (_spaceCoreStatus != null)
                _spaceCoreStatus.Text = LanguageManager.T("正在从 GitHub 获取 SpaceCore 版本…");
        });

        List<GitHubModReleaseService.SpaceCoreRelease> loaded = null;
        string error = "";
        try
        {
            loaded = await GitHubModReleaseService.FetchSpaceCoreReleasesAsync(
                force, (done, total) =>
                {
                    RunOnUiThread(() =>
                    {
                        if (seq != _loadSeq || IsFinishing || IsDestroyed || _spaceCoreStatus == null) return;
                        if (_loading && total > 0)
                            _spaceCoreStatus.Text = LanguageManager.T(
                                "正在读取各版本的下载文件… {0}/{1}", done, total);
                    });
                }, token);
            if (loaded == null) loaded = new List<GitHubModReleaseService.SpaceCoreRelease>();
            if (loaded.Count == 0) error = LanguageManager.T("没有找到可下载的 SpaceCore 版本");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Console.WriteLine("FetchSpaceCoreReleases failed: " + ex);
        }

        RunOnUiThread(() =>
        {
            if (seq != _loadSeq || IsFinishing || IsDestroyed) return;
            _loading = false;
            if (loaded != null && loaded.Count > 0) _releases = loaded;
            else _releases = new List<GitHubModReleaseService.SpaceCoreRelease>();
            _loadError = _releases.Count == 0 ? error : "";
            RenderReleases();
        });
    }
}
