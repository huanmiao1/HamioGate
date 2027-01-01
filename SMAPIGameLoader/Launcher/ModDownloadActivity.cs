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
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Launcher;

[Activity(
    Label = "下载模组",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden,
    Exported = false
)]
public class ModDownloadActivity : AppCompatActivity
{
    const string LastIdKey = "hamiogate.nexus.last.id";
    const string StateInputKey = "hamiogate.download.input";
    const string StateSelectionKey = "hamiogate.download.selection";
    const string StateScrollKey = "hamiogate.download.scroll";
    const string StateErrorVisibleKey = "hamiogate.download.error.visible";
    const string StateErrorTextKey = "hamiogate.download.error.text";
    const string StateFocusKey = "hamiogate.download.focus";
    const string StateApiKeyKey = "hamiogate.download.apikey";

    string _languageCode = "";
    ScrollView _scroll;
    EditText idInput;
    TextView floatingLabel;
    TextView urlPreview;
    TextView errorView;
    float floatingLabelRestY;
    bool floatingLabelUp;
    EditText apiKeyInput;
    TextView apiKeyButton;
    TextView apiKeyStatus;
    TextView apiKeyHint;
    string apiKeyDraft;
    bool apiKeyChecking;
    bool apiKeyCheckedOnce;
    TextView modeBrowserButton;
    TextView modeApiButton;
    TextView threadValue;
    SeekBar threadBar;
    TextView downloadButton;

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

        if (savedInstanceState != null && savedInstanceState.ContainsKey(StateInputKey))
        {
            idInput.Text = savedInstanceState.GetString(StateInputKey) ?? "";
            var selection = savedInstanceState.GetInt(StateSelectionKey, idInput.Text.Length);
            idInput.SetSelection(Math.Max(0, Math.Min(selection, idInput.Text.Length)));
        }
        else
        {
            var lastId = Preferences.Get(LastIdKey, "");
            if (!string.IsNullOrEmpty(lastId))
            {
                idInput.Text = lastId;
                idInput.SetSelection(idInput.Text.Length);
            }
        }
        if (savedInstanceState != null && savedInstanceState.ContainsKey(StateApiKeyKey) &&
            apiKeyInput != null)
            apiKeyInput.Text = savedInstanceState.GetString(StateApiKeyKey) ?? "";
        UpdatePreview();
        RestoreTransientState(savedInstanceState);
        _ = LoadApiKeyAsync();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (idInput != null)
        {
            outState.PutString(StateInputKey, idInput.Text);
            outState.PutInt(StateSelectionKey, idInput.SelectionStart);
            outState.PutBoolean(StateFocusKey, idInput.IsFocused);
        }
        if (apiKeyInput != null)
            outState.PutString(StateApiKeyKey, apiKeyInput.Text);
        if (_scroll != null)
            outState.PutInt(StateScrollKey, _scroll.ScrollY);
        if (errorView != null)
        {
            outState.PutBoolean(StateErrorVisibleKey,
                errorView.Visibility == ViewStates.Visible);
            outState.PutString(StateErrorTextKey, errorView.Text);
        }
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);

        // 旋转时不要重建 Activity；保留输入、错误状态、焦点和滚动位置，只切换两栏/单栏布局。
        var input = idInput?.Text ?? "";
        var selection = idInput?.SelectionStart ?? input.Length;
        var focused = idInput?.IsFocused == true;
        var errorVisible = errorView?.Visibility == ViewStates.Visible;
        var errorText = errorView?.Text ?? "";
        var scrollY = _scroll?.ScrollY ?? 0;
        var keyDraft = apiKeyInput?.Text ?? apiKeyDraft ?? "";

        SetupWindow();
        BuildScreen();

        if (apiKeyInput != null)
            apiKeyInput.Text = keyDraft;

        idInput.Text = input;
        idInput.SetSelection(Math.Max(0, Math.Min(selection, input.Length)));
        UpdatePreview();
        if (errorVisible && errorView != null)
        {
            errorView.Text = errorText;
            errorView.Visibility = ViewStates.Visible;
        }

        if (_scroll != null)
            _scroll.Post(() => _scroll.ScrollTo(0, scrollY));
        if (focused && idInput != null)
        {
            idInput.Post(() =>
            {
                idInput.RequestFocus();
                var imm = (InputMethodManager)GetSystemService(InputMethodService);
                imm?.ShowSoftInput(idInput, ShowFlags.Implicit);
            });
        }
    }

    void RestoreTransientState(Bundle state)
    {
        if (state == null)
            return;

        if (state.ContainsKey(StateErrorVisibleKey) &&
            state.GetBoolean(StateErrorVisibleKey) && errorView != null)
        {
            errorView.Text = state.GetString(StateErrorTextKey) ?? "";
            errorView.Visibility = ViewStates.Visible;
        }

        var scrollY = state.GetInt(StateScrollKey, 0);
        if (_scroll != null && scrollY > 0)
            _scroll.Post(() => _scroll.ScrollTo(0, scrollY));

        if (state.GetBoolean(StateFocusKey, false) && idInput != null)
        {
            idInput.Post(() =>
            {
                idInput.RequestFocus();
            });
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        UpdateApiKeyStatus();
        if (!string.Equals(_languageCode, LanguageManager.CurrentCode, StringComparison.Ordinal))
        {
            _languageCode = LanguageManager.CurrentCode;
            Recreate();
        }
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
        var safeBottom = UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 14);

        var root = new FrameLayout(this);
        root.Background = UiKit.PageBackground(this);

        if (ThemeManager.HasCustomBackground)
        {
            var headerScrim = new View(this);
            headerScrim.Background = UiKit.HeaderScrim(this, 164f);
            headerScrim.Clickable = false;
            headerScrim.Focusable = false;
            headerScrim.ImportantForAccessibility = ImportantForAccessibility.No;
            root.AddView(headerScrim, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 164),
                GravityFlags.Top));
        }

        var scroll = new ScrollView(this);
        scroll.VerticalScrollBarEnabled = false;
        scroll.FillViewport = true;
        _scroll = scroll;

        var page = new LinearLayout(this);
        page.Orientation = Orientation.Vertical;
        page.SetPadding(UiKit.Dp(this, landscape ? 16 : 20), safeTop,
            UiKit.Dp(this, landscape ? 16 : 20), safeBottom);
        scroll.AddView(page, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SetContentView(UiKit.Constrain(this, root));

        page.AddView(BuildHeader());
        page.AddView(UiKit.Spacer(this, landscape ? 10 : 14));

        // 标题区单独抽出来，横屏时放到左栏，避免整页被一张超宽输入卡撑满。
        var intro = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var headline = UiKit.Text(this, LanguageManager.T("下载模组"),
            landscape ? 28f : 30f, UiKit.TextMain, true);
        headline.SetPadding(0, 0, 0, 0);
        intro.AddView(headline);

        var sub = UiKit.Text(this, LanguageManager.T("输入模组尾号，直接打开原生模组详情页"),
            11.5f, UiKit.TextGray);
        sub.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
        intro.AddView(sub);

        var cardPanel = GlassSurfaces.Card(this, 22f, 16, 15, out var card);

        // 浮动标签输入框：空且未聚焦时标签在框内，聚焦或有内容时缩到框上方。
        floatingLabel = UiKit.Text(this, LanguageManager.Translate("尾号"), 14f,
            UiKit.TextMuted, true);
        floatingLabel.SetSingleLine(true);
        floatingLabel.Clickable = true;
        floatingLabel.Focusable = false;
        floatingLabel.ContentDescription = LanguageManager.Translate("尾号");

        var inputBox = new FrameLayout(this);
        inputBox.Clickable = true;
        inputBox.Focusable = false;
        var inputBoxLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 62));
        card.AddView(inputBox, inputBoxLp);

        idInput = new EditText(this);
        idInput.SetSingleLine(true);
        idInput.Hint = "";
        idInput.SetTextSize(Android.Util.ComplexUnitType.Sp, 18f);
        idInput.SetTextColor(UiKit.TextMain);
        idInput.SetPadding(UiKit.Dp(this, 13), 0, UiKit.Dp(this, 13), 0);
        idInput.Gravity = GravityFlags.CenterVertical;
        idInput.Background = UiKit.FieldBackground(this, 14f);
        idInput.InputType = InputTypes.ClassNumber;
        idInput.SetFilters(new IInputFilter[] { new Android.Text.InputFilterLengthFilter(12) });
        idInput.ImeOptions = ImeAction.Go;
        var inputLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 46));
        inputLp.Gravity = GravityFlags.Bottom;
        inputBox.AddView(idInput, inputLp);

        var floatingLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        floatingLp.Gravity = GravityFlags.Top | GravityFlags.Left;
        floatingLp.LeftMargin = UiKit.Dp(this, 14);
        inputBox.AddView(floatingLabel, floatingLp);
        floatingLabel.PivotX = 0;
        floatingLabel.PivotY = 0;
        floatingLabelRestY = UiKit.Dp(this, 28);
        floatingLabel.TranslationY = floatingLabelRestY;

        void FocusInput()
        {
            idInput.RequestFocus();
            var imm = (InputMethodManager)GetSystemService(InputMethodService);
            imm?.ShowSoftInput(idInput, ShowFlags.Implicit);
        }
        floatingLabel.Click += (s, e) => FocusInput();
        inputBox.Click += (s, e) => FocusInput();

        urlPreview = UiKit.Text(this, "", 10.5f, UiKit.AccentDeep);
        urlPreview.SetSingleLine(true);
        urlPreview.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
        urlPreview.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 9),
            UiKit.Dp(this, 2), 0);
        card.AddView(urlPreview);

        var accountRow = new LinearLayout(this);
        accountRow.Orientation = Orientation.Horizontal;
        var accountLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        accountLp.TopMargin = UiKit.Dp(this, 9);
        card.AddView(accountRow, accountLp);

        var login = UiKit.OutlinedButton(this, LanguageManager.T("登录 N 网账号"), 40f);
        login.Click += (s, e) => OpenNexusLogin();
        accountRow.AddView(login, new LinearLayout.LayoutParams(0, UiKit.Dp(this, 40), 1f));

        var accountHint = UiKit.Text(this,
            LanguageManager.T("登录会在 App 内置浏览器中打开；登录一次后，下载按钮也会直接进入内置浏览器。下面的 API Key 是可选加速方式。"),
            10f, UiKit.TextMuted);
        accountHint.SetLineSpacing(0f, 1.25f);
        accountHint.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 6),
            UiKit.Dp(this, 2), 0);
        card.AddView(accountHint);

        // ---------- Nexus API Key：整段收进一个按钮，点开再填/验证/清除 ----------
        card.AddView(UiKit.Divider(this, 14, 4));

        apiKeyButton = UiKit.OutlinedButton(this, LanguageManager.T("Nexus API Key（可选）"), 44f);
        var apiKeyButtonLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
        apiKeyButtonLp.TopMargin = UiKit.Dp(this, 10);
        card.AddView(apiKeyButton, apiKeyButtonLp);
        apiKeyButton.Click += (s, e) => OpenApiKeyDialog();
        UpdateApiKeyStatus();

        // ---------- 下载方式：内置浏览器 / API Key 直链 ----------
        card.AddView(UiKit.Divider(this, 14, 4));

        var modeTitle = UiKit.Text(this, LanguageManager.T("下载方式"),
            11.5f, UiKit.TextMain, true);
        card.AddView(modeTitle);

        var modeRow = new LinearLayout(this);
        modeRow.Orientation = Orientation.Horizontal;
        var modeRowLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        modeRowLp.TopMargin = UiKit.Dp(this, 8);
        card.AddView(modeRow, modeRowLp);

        modeBrowserButton = UiKit.OutlinedButton(this,
            LanguageManager.T("内置浏览器"), 40f);
        modeBrowserButton.Click += (s, e) => SelectDownloadMode(NexusDownloadMode.Browser);
        modeRow.AddView(modeBrowserButton,
            new LinearLayout.LayoutParams(0, UiKit.Dp(this, 40), 1f));

        modeApiButton = UiKit.OutlinedButton(this,
            LanguageManager.T("API Key 直链"), 40f);
        var modeApiLp = new LinearLayout.LayoutParams(0, UiKit.Dp(this, 40), 1f);
        modeApiLp.LeftMargin = UiKit.Dp(this, 8);
        modeApiButton.Click += (s, e) => SelectDownloadMode(NexusDownloadMode.Api);
        modeRow.AddView(modeApiButton, modeApiLp);

        var modeHint = UiKit.Text(this,
            LanguageManager.T("详情页点「下载」时按这里的方式执行；API Key 直链不会打开浏览器，需要可用的 Premium Key。"),
            9.5f, UiKit.TextMuted);
        modeHint.SetLineSpacing(0f, 1.25f);
        modeHint.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 6),
            UiKit.Dp(this, 2), 0);
        card.AddView(modeHint);

        card.AddView(UiKit.Divider(this, 14, 4));

        errorView = UiKit.Text(this, "", 10.5f, UiKit.Danger, true);
        errorView.Visibility = ViewStates.Gone;
        errorView.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 6),
            UiKit.Dp(this, 2), 0);
        card.AddView(errorView);

        downloadButton = UiKit.PrimaryButton(this,
            LanguageManager.T("打开模组详情"), 48f);
        var openLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 48));
        openLp.TopMargin = UiKit.Dp(this, 14);
        card.AddView(downloadButton, openLp);
        downloadButton.Click += (s, e) => OpenDetail();
        RefreshDownloadModeUi();

        idInput.TextChanged += (s, e) =>
        {
            if (errorView != null)
                errorView.Visibility = ViewStates.Gone;
            UpdatePreview();
            UpdateFloatingLabel(true);
        };
        idInput.FocusChange += (s, e) => UpdateFloatingLabel(true);
        UpdateFloatingLabel(false);
        idInput.EditorAction += (s, e) =>
        {
            if (e.ActionId == ImeAction.Go)
            {
                OpenDetail();
                e.Handled = true;
            }
        };

        var downloadList = UiKit.OutlinedButton(this,
            LanguageManager.T("下载列表"), 44f);
        downloadList.Click += (s, e) => DownloadCenterActivity.Start(this);
        var downloadListGlass = GlassSurfaces.Wrap(this, downloadList, 22f, 0.055f, 1.04f);

        // 说明从裸文字改成一条低对比信息卡，横屏左栏也不会显得空。
        var noteCard = new LinearLayout(this);
        noteCard.Orientation = Orientation.Horizontal;
        noteCard.SetGravity(GravityFlags.CenterVertical);
        noteCard.SetPadding(UiKit.Dp(this, 11), UiKit.Dp(this, 9),
            UiKit.Dp(this, 11), UiKit.Dp(this, 9));
        noteCard.Background = UiKit.RoundRect(this, UiKit.SurfaceBlue, 14f, UiKit.Stroke, 1f);

        var noteIcon = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_info, 24f, false);
        noteCard.AddView(noteIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 24), UiKit.Dp(this, 24)));

        var note = UiKit.Text(this,
            LanguageManager.T("只支持 Nexus Mods 上的星露谷物语模组；尾号就是模组链接最后面的数字。浏览、前置检测和翻译不需要登录；下载会直接打开内置浏览器，登录 N 网账号后即可下载，填了可用的 API Key 则优先走直链。"),
            10.5f, UiKit.TextMuted);
        note.SetLineSpacing(0f, 1.25f);
        var noteLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        noteLp.LeftMargin = UiKit.Dp(this, 8);
        noteCard.AddView(note, noteLp);
        var noteGlass = GlassSurfaces.Wrap(this, noteCard, 14f, 0.055f, 1.04f);

        if (landscape)
        {
            var body = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            body.SetGravity(GravityFlags.Top);
            page.AddView(body, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(left, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 0.82f));
            left.AddView(intro, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var noteWrapLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            noteWrapLp.TopMargin = UiKit.Dp(this, 14);
            left.AddView(noteGlass, noteWrapLp);

            var listLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            listLp.TopMargin = UiKit.Dp(this, 12);
            left.AddView(downloadListGlass, listLp);

            var gap = new Space(this);
            body.AddView(gap, new LinearLayout.LayoutParams(UiKit.Dp(this, 18), 1));

            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.AddView(right, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WrapContent, 1.18f));
            var ghRightLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            ghRightLp.BottomMargin = UiKit.Dp(this, 12);
            right.AddView(BuildGitHubEntryCard(), ghRightLp);
            right.AddView(cardPanel, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            page.AddView(intro);
            page.AddView(UiKit.Spacer(this, 12));

            var ghLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            ghLp.BottomMargin = UiKit.Dp(this, 12);
            page.AddView(BuildGitHubEntryCard(), ghLp);

            var cardLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            cardLp.BottomMargin = UiKit.Dp(this, 12);
            page.AddView(cardPanel, cardLp);

            var downloadListLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            downloadListLp.BottomMargin = UiKit.Dp(this, 10);
            page.AddView(downloadListGlass, downloadListLp);

            var noteWrap = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            page.AddView(noteGlass, noteWrap);
        }
    }

    View BuildGitHubEntryCard()
    {
        var panel = GlassSurfaces.Card(this, 20f, 14, 12, out var inner);
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(UiKit.LineIconBadge(this, Resource.Drawable.ic_github, 34f, true),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 34), UiKit.Dp(this, 34)));

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var colLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 10);
        colLp.RightMargin = UiKit.Dp(this, 8);
        row.AddView(col, colLp);

        var title = UiKit.Text(this, LanguageManager.T("GitHub 下载模组"), 14f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        col.AddView(title);

        var sub = UiKit.Text(this, LanguageManager.T("SpaceCore 适配版下载 · 浏览 GitHub 模组"),
            10.5f, UiKit.TextGray);
        sub.SetSingleLine(true);
        sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        sub.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        col.AddView(sub);

        row.AddView(UiKit.LineIcon(this, Resource.Drawable.ic_action_chevron, 20f, UiKit.TextMuted),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 20), UiKit.Dp(this, 20)));
        inner.AddView(row);

        inner.Clickable = true;
        inner.Focusable = true;
        inner.Background = UiKit.Ripple(this, Color.Transparent, 16f, UiKit.AccentGhost);
        inner.Click += (s, e) => UiKit.PushActivity(this, typeof(GitHubModDownloadActivity));
        return panel;
    }

    void UpdateFloatingLabel(bool animate)
    {
        if (idInput == null || floatingLabel == null)
            return;

        var up = idInput.HasFocus || !string.IsNullOrEmpty(idInput.Text);
        if (up == floatingLabelUp)
        {
            floatingLabel.SetTextColor(up ? UiKit.AccentDeep : UiKit.TextMuted);
            return;
        }

        floatingLabelUp = up;
        floatingLabel.Animate().Cancel();
        var targetY = up ? 0f : floatingLabelRestY;
        var targetScale = up ? 0.76f : 1f;
        floatingLabel.SetTextColor(up ? UiKit.AccentDeep : UiKit.TextMuted);

        if (animate)
        {
            floatingLabel.Animate()
                .TranslationY(targetY)
                .ScaleX(targetScale)
                .ScaleY(targetScale)
                .SetDuration(150)
                .Start();
        }
        else
        {
            floatingLabel.TranslationY = targetY;
            floatingLabel.ScaleX = targetScale;
            floatingLabel.ScaleY = targetScale;
        }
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

        var titleCol = new LinearLayout(this);
        titleCol.Orientation = Orientation.Vertical;
        var titleLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 11);
        header.AddView(titleCol, titleLp);

        titleCol.AddView(UiKit.Text(this, LanguageManager.T("下载模组"), 19f, UiKit.TextMain, true));
        var sub = UiKit.Text(this, "NEXUS MODS · STARDEW VALLEY", 9f, UiKit.TextMuted, true);
        sub.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        titleCol.AddView(sub);
        return header;
    }

    void OpenNexusLogin()
    {
        try
        {
            var url = "https://users.nexusmods.com/auth/sign_in?redirect_url=" +
                Android.Net.Uri.Encode("https://www.nexusmods.com/stardewvalley");
            var intent = new Intent(this, typeof(ModBrowserActivity));
            intent.PutExtra(ModBrowserActivity.ExtraUrl, url);
            intent.PutExtra(ModBrowserActivity.ExtraTitle, LanguageManager.T("登录 Nexus Mods"));
            UiKit.PushActivity(this, intent);
            Toast.MakeText(this, LanguageManager.T("已打开内置浏览器，登录完成后返回本页。"),
                ToastLength.Long).Show();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, LanguageManager.T("无法打开内置浏览器：") + ex.Message, ToastLength.Long).Show();
        }
    }

    async Task LoadApiKeyAsync()
    {
        try
        {
            var key = NexusApiClient.NormalizeApiKey(await NexusApiKeyStore.GetAsync());
            RunOnUiThread(() =>
            {
                if (IsFinishing || apiKeyInput == null) return;
                if (string.IsNullOrWhiteSpace(apiKeyInput.Text) &&
                    !string.IsNullOrWhiteSpace(key))
                {
                    apiKeyDraft = key;
                    apiKeyInput.Text = key;
                }
                UpdateApiKeyStatus();
            });

            // 有 Key 但还没验证过（例如上次网络没通）时，进页面自动再验一次，不打扰用户。
            if (!string.IsNullOrWhiteSpace(key) && !NexusApiKeyStore.IsVerified && !apiKeyCheckedOnce)
            {
                apiKeyCheckedOnce = true;
                await VerifyApiKeyAsync(key, false);
            }
        }
        catch (Exception) { }
    }

    void OpenApiKeyDialog()
    {
        var dialog = new NexusApiKeyDialog(this, NexusApiKeyStore.CachedKey, key =>
        {
            var normalized = NexusApiClient.NormalizeApiKey(key);
            if (normalized.Length == 0)
            {
                UpdateApiKeyStatus();
                return;
            }
            _ = VerifyApiKeyAsync(normalized, true);
        });
        dialog.Show();
        dialog.ConfigureWindow();
    }

    void PasteApiKey()
    {
        try
        {
            var manager = (Android.Content.ClipboardManager?)GetSystemService(ClipboardService);
            var clip = manager?.PrimaryClip;
            if (clip != null && clip.ItemCount > 0)
            {
                var text = clip.GetItemAt(0)?.Text;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var clean = NexusApiClient.NormalizeApiKey(text);
                    apiKeyInput.Text = clean;
                    apiKeyInput.SetSelection(clean.Length);
                    apiKeyDraft = clean;
                    UpdateApiKeyStatus();
                    return;
                }
            }
            Toast.MakeText(this, LanguageManager.T("剪贴板里没有可用的 API Key。"),
                ToastLength.Short).Show();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, LanguageManager.T("读取剪贴板失败：{0}", ex.Message),
                ToastLength.Short).Show();
        }
    }

    async void SaveAndVerifyApiKey()
    {
        var key = NexusApiClient.NormalizeApiKey(apiKeyInput?.Text);
        if (key.Length < 8)
        {
            Toast.MakeText(this, LanguageManager.T("请输入有效的 Nexus API Key。"),
                ToastLength.Long).Show();
            if (apiKeyInput != null) apiKeyInput.RequestFocus();
            return;
        }

        // 清洗后的 Key 回填输入框，让用户看到实际保存的内容，避免隐藏字符反复出错。
        if (apiKeyInput != null && !string.Equals(apiKeyInput.Text, key, StringComparison.Ordinal))
        {
            apiKeyInput.Text = key;
            apiKeyInput.SetSelection(key.Length);
        }
        apiKeyDraft = key;

        apiKeyCheckedOnce = true;
        await VerifyApiKeyAsync(key, true);
    }

    async Task VerifyApiKeyAsync(string key, bool showToast)
    {
        apiKeyChecking = true;
        UpdateApiKeyStatus();
        try
        {
            var normalized = NexusApiClient.NormalizeApiKey(key);

            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var api = new NexusApiClient(http, new NexusApiOptions { ApiKey = normalized });
            var result = await api.ValidateKeyAsync(normalized);

            // 重复粘贴/被截断的 Key 在这里会被自动纠正成真正可用的那条。
            var effectiveKey = result.Valid && !string.IsNullOrWhiteSpace(result.UsedKey)
                ? result.UsedKey : normalized;
            await NexusApiKeyStore.SaveAsync(effectiveKey);
            NexusApiKeyStore.SaveStatus(result);

            var repaired = result.Valid && !string.Equals(effectiveKey, normalized, StringComparison.Ordinal);
            RunOnUiThread(() =>
            {
                if (IsFinishing || apiKeyInput == null) return;
                if (!string.Equals(apiKeyInput.Text, effectiveKey, StringComparison.Ordinal))
                {
                    apiKeyInput.Text = effectiveKey;
                    apiKeyInput.SetSelection(effectiveKey.Length);
                    apiKeyDraft = effectiveKey;
                }
            });

            RunOnUiThread(() =>
            {
                if (IsFinishing) return;
                apiKeyChecking = false;
                UpdateApiKeyStatus();
                if (!showToast) return;
                string message;
                if (result.Valid && repaired)
                    message = LanguageManager.T("已自动修正 Key（{0} 位），验证通过，下载将使用 API 直链。", effectiveKey.Length);
                else if (result.Valid && result.Premium)
                    message = LanguageManager.T("API Key 可用（Premium），下载将使用 API 直链。");
                else if (result.Valid)
                    message = LanguageManager.T("API Key 有效，但免费账号的 API 直链会被 Nexus 拒绝，下载仍走内置浏览器。");
                else if (result.NetworkError)
                    message = LanguageManager.T("没能连上 Nexus API（{0}）。Key 已保存，下载时会先尝试直链，失败自动回退内置浏览器。", result.Message);
                else
                    message = LanguageManager.T("API Key 被 Nexus 拒绝：{0}", result.Message);
                Toast.MakeText(this, message, ToastLength.Long).Show();
            });
        }
        catch (Exception ex)
        {
            apiKeyChecking = false;
            RunOnUiThread(() =>
            {
                if (IsFinishing) return;
                UpdateApiKeyStatus();
                if (showToast)
                    Toast.MakeText(this, LanguageManager.T("API Key 验证失败：{0}", ex.Message),
                        ToastLength.Long).Show();
            });
        }
    }

    void ClearApiKey()
    {
        NexusApiKeyStore.Clear();
        apiKeyDraft = "";
        if (apiKeyInput != null) apiKeyInput.Text = "";
        UpdateApiKeyStatus();
        Toast.MakeText(this, LanguageManager.T("已清除 API Key，下载恢复走内置浏览器。"),
            ToastLength.Short).Show();
    }

    void UpdateApiKeyStatus()
    {
        var key = NexusApiClient.NormalizeApiKey(NexusApiKeyStore.CachedKey);

        string state;
        Color color;
        if (apiKeyChecking)
        {
            state = LanguageManager.T("验证中…");
            color = UiKit.TextMuted;
        }
        else if (key.Length == 0)
        {
            state = LanguageManager.T("未设置");
            color = UiKit.TextMuted;
        }
        else if (NexusApiKeyStore.IsVerified)
        {
            state = NexusApiKeyStore.IsPremium
                ? LanguageManager.T("可用 · Premium")
                : LanguageManager.T("可用 · 免费账号");
            color = UiKit.AccentDeep;
        }
        else if (NexusApiKeyStore.LastNetworkError)
        {
            state = LanguageManager.T("网络未连通");
            color = UiKit.Danger;
        }
        else
        {
            state = LanguageManager.T("已保存 · 未验证");
            color = UiKit.TextMuted;
        }

        if (apiKeyButton != null)
        {
            apiKeyButton.Text = LanguageManager.T("Nexus API Key（可选） · {0}", state);
            apiKeyButton.SetTextColor(color);
        }

        RefreshDownloadModeUi();
    }

    void UpdatePreview()
    {
        if (urlPreview == null)
            return;
        var id = ExtractModId(idInput?.Text);
        urlPreview.Text = id == null
            ? "https://www.nexusmods.com/stardewvalley/mods/"
            : BuildUrl(id);
    }

    // ------------------------------------------------------------------ 下载方式

    void SelectDownloadMode(NexusDownloadMode mode)
    {
        if (mode == NexusDownloadMode.Api && !NexusDownloadSettings.ApiReady)
        {
            Toast.MakeText(this,
                LanguageManager.T("需要先在上方验证可用的 Premium API Key，才能用直链下载。"),
                ToastLength.Long).Show();
            return;
        }
        NexusDownloadSettings.Mode = mode;
        RefreshDownloadModeUi();
    }

    void RefreshDownloadModeUi()
    {
        var mode = NexusDownloadSettings.Mode;
        var ready = NexusDownloadSettings.ApiReady;

        // 只有 Key 被清除时才回退；验证状态可能是网络失败留下的旧缓存，交给下载时再判定。
        if (mode == NexusDownloadMode.Api &&
            string.IsNullOrWhiteSpace(NexusApiKeyStore.CachedKey))
        {
            mode = NexusDownloadMode.Browser;
            NexusDownloadSettings.Mode = mode;
        }

        if (modeBrowserButton != null)
            StyleModeButton(modeBrowserButton, mode == NexusDownloadMode.Browser, true);
        if (modeApiButton != null)
            StyleModeButton(modeApiButton, mode == NexusDownloadMode.Api, ready);

        if (threadValue != null)
            threadValue.Text = LanguageManager.T("{0} 线程", NexusDownloadSettings.Threads);

        if (downloadButton != null)
            downloadButton.Text = LanguageManager.T("打开模组详情");
    }

    void StyleModeButton(TextView view, bool selected, bool enabled)
    {
        view.Background = selected
            ? UiKit.RoundRect(this, UiKit.Accent, 12f)
            : UiKit.FieldBackground(this, 12f);
        view.SetTextColor(selected ? Android.Graphics.Color.White : UiKit.TextMain);
        view.Alpha = enabled ? 1f : 0.45f;
    }

    void OpenDetail()
    {
        var id = ExtractModId(idInput?.Text);
        if (id == null)
        {
            errorView.Text = LanguageManager.T("请输入有效的模组尾号，例如 10118")
                .Replace("10118", "1234");
            errorView.Visibility = ViewStates.Visible;
            idInput.RequestFocus();
            return;
        }

        errorView.Visibility = ViewStates.Gone;
        Preferences.Set(LastIdKey, id);

        var imm = (InputMethodManager)GetSystemService(InputMethodService);
        imm?.HideSoftInputFromWindow(idInput.WindowToken, 0);

        var intent = new Intent(this, typeof(NexusModDetailActivity));
        intent.PutExtra(NexusModDetailActivity.ExtraModId, int.TryParse(id, out var modId) ? modId : 0);
        UiKit.PushActivity(this, intent);
    }

    static string BuildUrl(string id) =>
        "https://www.nexusmods.com/stardewvalley/mods/" + id;

    static string ExtractModId(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        raw = raw.Trim();
        if (Regex.IsMatch(raw, @"^\d{1,9}$"))
            return raw;

        var match = Regex.Match(raw, @"/mods/(\d{1,9})", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    public override void OnBackPressed()
    {
        UiKit.FinishWithTransition(this);
    }
}
