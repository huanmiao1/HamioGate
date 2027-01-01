using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using Org.Json;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Path = System.IO.Path;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     内置浏览器：展示并登录 Nexus Mods，拦截 ZIP 下载后自动导入 Mods。
/// </summary>
[Activity(
    Label = "Nexus 网页",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden,
    Exported = false
)]
public class ModBrowserActivity : AppCompatActivity
{
    public const string ExtraUrl = "hamiogate.extra.mod_url";
    public const string ExtraTitle = "hamiogate.extra.page_title";
    public const string ExtraAutoImport = "hamiogate.extra.auto_import";
    public const string ExtraTranslationMode = "hamiogate.extra.translation_mode";
    public const string ExtraTranslationsJson = "hamiogate.extra.translations_json";

    WebView webView;
    LinearLayout browserPage;
    ProgressBar loadingBar;
    TextView titleView;
    TextView addressView;
    string startUrl;
    string startTitle;
    bool autoImport = true;
    bool translationMode;
    bool translationFinished;
    bool translationScrapeRunning;
    bool translationButtonClicked;
    int translationScrapeAttempt;
    readonly Dictionary<long, NexusDownloadRecord> downloadRecords = new Dictionary<long, NexusDownloadRecord>();
    DownloadCompleteReceiver downloadReceiver;
    bool receiverRegistered;
    bool pageTranslateRunning;
    string lastNexusFileId = "";
    bool nexusLoginPromptShowing;
    string nexusFailureShownFileId = "";
    View pageTranslateButton;
    LinearLayout webTranslateProgressCard;
    TextView webTranslateProgressText;
    ProgressBar webTranslateProgressBar;
    int webTranslateShownPercent = -1;
    const int RequestPickInstall = 2401;
    const int RequestPickSave = 2402;
    PendingDownload pendingDownload;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);

        startUrl = Intent?.GetStringExtra(ExtraUrl);
        startTitle = Intent?.GetStringExtra(ExtraTitle);
        autoImport = Intent?.GetBooleanExtra(ExtraAutoImport, true) ?? true;
        translationMode = Intent?.GetBooleanExtra(ExtraTranslationMode, false) ?? false;
        if (translationMode) autoImport = false;
        if (string.IsNullOrWhiteSpace(startUrl) ||
            !startUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            Finish();
            return;
        }

        SetupWindow();
        BuildScreen();
        if (!translationMode) RegisterDownloadReceiver();
        LoadPage();
    }

    void SetupWindow()
    {
        // 状态栏留给浏览器顶栏；底部导航栏保持透明，让 WebView 内容真正铺到底。
        Window.SetStatusBarColor(Color.White);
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

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);

        // 不重建页面和 WebView，只重新计算系统栏边距；网页保持当前内容和滚动位置。
        SetupWindow();
        browserPage?.SetPadding(0, UiKit.IsLandscape(this) ? 0 : UiKit.StatusBarHeight(this), 0, 0);

        if (webTranslateProgressCard != null)
        {
            var lp = webTranslateProgressCard.LayoutParameters as FrameLayout.LayoutParams;
            if (lp != null)
            {
                lp.BottomMargin = UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 14);
                webTranslateProgressCard.LayoutParameters = lp;
            }
        }
    }

    View BuildTopAction(int iconRes, float iconSizeDp, float hitSizeDp,
        string description, Action onClick)
    {
        // 直接用 ImageView 承接点击，避免外层容器 + 子图标时触摸被某一层吞掉。
        // 不画圆形底色，只保留图标本身，视觉上和右侧胶囊保持一致。
        var holder = UiKit.LineIcon(this, iconRes, iconSizeDp, UiKit.TextGray);
        var padding = Math.Max(2, (int)((hitSizeDp - iconSizeDp) / 2f));
        holder.SetPadding(UiKit.Dp(this, padding), UiKit.Dp(this, padding),
            UiKit.Dp(this, padding), UiKit.Dp(this, padding));
        holder.ContentDescription = description;
        holder.Focusable = true;
        holder.Clickable = true;
        holder.Background = UiKit.Ripple(this, Color.Transparent, 100f,
            Color.Argb(20, 0, 0, 0));
        holder.LayoutParameters = new LinearLayout.LayoutParams(
            UiKit.Dp(this, (int)hitSizeDp), UiKit.Dp(this, (int)hitSizeDp));
        if (onClick != null)
            holder.Click += (s, e) => onClick();
        return holder;
    }

    void BuildScreen()
    {
        var root = new FrameLayout(this);
        // 浏览器内不再透出主题背景图；上下系统栏和 WebView 统一白底，视觉上铺满整屏。
        root.SetBackgroundColor(Color.White);

        var page = new LinearLayout(this);
        page.Orientation = Orientation.Vertical;
        page.SetBackgroundColor(Color.White);
        // 底部不再留导航栏白边，WebView 高度直接铺到屏幕底边。
        page.SetPadding(0, UiKit.IsLandscape(this) ? 0 : UiKit.StatusBarHeight(this), 0, 0);
        browserPage = page;

        var topBar = new LinearLayout(this);
        topBar.Orientation = Orientation.Horizontal;
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.SetPadding(UiKit.Dp(this, 10), 0, UiKit.Dp(this, 10), 0);
        topBar.SetBackgroundColor(UiKit.Surface);

        var back = BuildTopAction(Resource.Drawable.ic_action_back, 22f, 40f,
            LanguageManager.T("返回"), () =>
            {
                if (webView != null && webView.CanGoBack())
                    webView.GoBack();
                else
                    UiKit.FinishWithTransition(this);
            });
        topBar.AddView(back, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 40), UiKit.Dp(this, 40)));

        var titleCol = new LinearLayout(this);
        titleCol.Orientation = Orientation.Vertical;
        var titleLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 8);
        topBar.AddView(titleCol, titleLp);

        var initialTitle = string.IsNullOrWhiteSpace(startTitle)
            ? LanguageManager.T("正在加载 Nexus 页面…")
            : startTitle;
        titleView = UiKit.Text(this, initialTitle, 14f, UiKit.TextMain, true);
        titleView.SetSingleLine(true);
        titleView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        titleCol.AddView(titleView);

        addressView = UiKit.Text(this, "nexusmods.com", 9.5f, UiKit.TextMuted);
        addressView.SetSingleLine(true);
        addressView.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
        addressView.SetPadding(0, UiKit.Dp(this, 2), 0, 0);
        titleCol.AddView(addressView);

        // 右侧工具区：四个轻量图标放进一个细边框胶囊，避免四个大号圆形色块抢视线。
        var tools = new LinearLayout(this);
        tools.Orientation = Orientation.Horizontal;
        tools.SetGravity(GravityFlags.CenterVertical);
        tools.Background = UiKit.RoundRect(this, UiKit.Surface, 20f, UiKit.Stroke, 1f);
        tools.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 2),
            UiKit.Dp(this, 2), UiKit.Dp(this, 2));

        void AddTool(View action)
        {
            if (tools.ChildCount > 0)
            {
                var divider = new View(this);
                divider.SetBackgroundColor(UiKit.Stroke);
                tools.AddView(divider, new LinearLayout.LayoutParams(
                    UiKit.Dp(this, 1), UiKit.Dp(this, 18)));
            }
            tools.AddView(action, new LinearLayout.LayoutParams(
                UiKit.Dp(this, 34), UiKit.Dp(this, 34)));
        }

        var refresh = BuildTopAction(Resource.Drawable.ic_nexus_refresh, 19f, 34f,
            LanguageManager.T("刷新"), () =>
            {
                if (translationMode)
                {
                    translationFinished = false;
                    translationScrapeAttempt = 0;
                }
                webView?.Reload();
            });
        AddTool(refresh);

        if (!translationMode)
        {
            pageTranslateButton = BuildTopAction(
                Resource.Drawable.ic_nexus_translate, 19f, 34f,
                LanguageManager.T("翻译网页"), () => StartPageTranslation());
            AddTool(pageTranslateButton);
        }

        var downloads = BuildTopAction(Resource.Drawable.ic_nexus_download, 19f, 34f,
            LanguageManager.T("下载列表"), () => DownloadCenterActivity.Start(this));
        AddTool(downloads);

        View more = null;
        more = BuildTopAction(Resource.Drawable.ic_more_horizontal, 19f, 34f,
            LanguageManager.T("更多"), null);
        more.Click += (s, e) => ShowBrowserMenu(more);
        AddTool(more);

        topBar.AddView(tools, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 38)));

        page.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 50)));

        loadingBar = new ProgressBar(this, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal);
        loadingBar.Indeterminate = true;
        loadingBar.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        loadingBar.Visibility = ViewStates.Gone;
        page.AddView(loadingBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 2)));

        var chromeDivider = new View(this);
        chromeDivider.SetBackgroundColor(Color.Argb(210, 229, 240, 250));
        page.AddView(chromeDivider, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 1));

        webView = new WebView(this);
        webView.SetBackgroundColor(Color.White);
        var webLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f);
        page.AddView(webView, webLp);

        // 网页翻译进度浮层：不占正文高度，翻译时从底部轻轻浮起。
        var progressCard = new LinearLayout(this);
        progressCard.Orientation = Orientation.Vertical;
        progressCard.SetPadding(UiKit.Dp(this, 14), UiKit.Dp(this, 10),
            UiKit.Dp(this, 14), UiKit.Dp(this, 10));
        progressCard.Background = UiKit.RoundRect(this, UiKit.Surface, 18f,
            UiKit.Stroke, 1f);
        progressCard.Elevation = UiKit.Dp(this, 7);
        progressCard.Visibility = ViewStates.Gone;

        var progressRow = new LinearLayout(this);
        progressRow.Orientation = Orientation.Horizontal;
        progressRow.SetGravity(GravityFlags.CenterVertical);

        var progressDot = new View(this);
        progressDot.Background = UiKit.RoundRect(this, UiKit.Accent, 3f);
        progressRow.AddView(progressDot, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 6), UiKit.Dp(this, 6)));

        webTranslateProgressText = UiKit.Text(this, "", 11.5f, UiKit.TextMain, true);
        var progressTextLp = new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f);
        progressTextLp.LeftMargin = UiKit.Dp(this, 8);
        progressRow.AddView(webTranslateProgressText, progressTextLp);
        progressCard.AddView(progressRow);

        webTranslateProgressBar = new ProgressBar(this, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal);
        webTranslateProgressBar.Indeterminate = false;
        webTranslateProgressBar.Max = 100;
        webTranslateProgressBar.Progress = 0;
        webTranslateProgressBar.ProgressTintList =
            Android.Content.Res.ColorStateList.ValueOf(UiKit.AccentDeep);
        webTranslateProgressBar.ProgressBackgroundTintList =
            Android.Content.Res.ColorStateList.ValueOf(UiKit.Stroke);
        var barLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 5));
        barLp.TopMargin = UiKit.Dp(this, 8);
        progressCard.AddView(webTranslateProgressBar, barLp);

        webTranslateProgressCard = progressCard;
        var progressCardLp = new FrameLayout.LayoutParams(
            UiKit.Dp(this, 210), ViewGroup.LayoutParams.WrapContent);
        progressCardLp.Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal;
        progressCardLp.BottomMargin = UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 14);

        var settings = webView.Settings;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.DatabaseEnabled = true;
        settings.SetSupportZoom(true);
        settings.BuiltInZoomControls = false;
        settings.DisplayZoomControls = false;
        settings.LoadWithOverviewMode = true;
        settings.UseWideViewPort = true;
        // 使用完整的移动 Chrome UA，避免 Nexus 的 Cloudflare 把 WebView 的 wv 标记当成机器人
        settings.UserAgentString =
            "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";
        settings.MediaPlaybackRequiresUserGesture = true;
        settings.TextZoom = 100;
        settings.SetSupportMultipleWindows(false);

        CookieManager.Instance.SetAcceptCookie(true);
        CookieManager.Instance.SetAcceptThirdPartyCookies(webView, true);

        webView.SetWebViewClient(new BrowserClient(this));
        webView.SetWebChromeClient(new BrowserChrome(this));
        webView.SetDownloadListener(new BrowserDownload(this));
        webView.AddJavascriptInterface(new NexusDownloadBridge(this), "HamioGate");

        root.AddView(page, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        // 必须最后加浮层，否则会被后添加的 WebView 页面盖住。
        root.AddView(progressCard, progressCardLp);
        SetContentView(UiKit.Constrain(this, root));
    }

    void LoadPage()
    {
        loadingBar.Visibility = ViewStates.Visible;
        addressView.Text = startUrl;
        var url = startUrl;
        // 所有入口统一兜底：未登录时直接打开 Nexus file_id 页会看到
        // “Something went wrong”，先走登录页并带回原地址。
        if (!string.IsNullOrWhiteSpace(url) &&
            url.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase) &&
            url.Contains("file_id=", StringComparison.OrdinalIgnoreCase) &&
            !url.Contains("users.nexusmods.com/auth/sign_in",
                StringComparison.OrdinalIgnoreCase) &&
            !HasNexusSessionCookie())
        {
            url = "https://users.nexusmods.com/auth/sign_in?redirect_url=" +
                  Android.Net.Uri.Encode(url);
        }
        webView.LoadUrl(url);
    }

    static bool HasNexusSessionCookie()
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

    internal bool NeedsNexusLogin(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!url.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase)) return false;
        if (url.Contains("users.nexusmods.com/auth/sign_in",
                StringComparison.OrdinalIgnoreCase)) return false;
        if (!url.Contains("file_id=", StringComparison.OrdinalIgnoreCase)) return false;
        return !HasNexusSessionCookie();
    }

    internal string NexusLoginUrl(string url)
        => "https://users.nexusmods.com/auth/sign_in?redirect_url=" +
           Android.Net.Uri.Encode(url);

    internal string CurrentUrl => webView?.Url ?? startUrl;

    void RegisterDownloadReceiver()
    {
        if (receiverRegistered) return;
        try
        {
            downloadReceiver = new DownloadCompleteReceiver(this);
            var filter = new IntentFilter(DownloadManager.ActionDownloadComplete);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
                RegisterReceiver(downloadReceiver, filter, ReceiverFlags.NotExported);
            else
                RegisterReceiver(downloadReceiver, filter);
            receiverRegistered = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("register download receiver failed: " + ex);
        }
    }

    void UnregisterDownloadReceiver()
    {
        if (!receiverRegistered || downloadReceiver == null) return;
        try { UnregisterReceiver(downloadReceiver); }
        catch (Exception) { }
        downloadReceiver = null;
        receiverRegistered = false;
    }

    internal void TrackDownload(long id, NexusDownloadRecord record)
    {
        if (id >= 0 && record != null) downloadRecords[id] = record;
    }

    internal void OnDownloadComplete(long id)
    {
        var record = downloadRecords.TryGetValue(id, out var known)
            ? known
            : NexusDownloadStore.FindByManagerId(id);
        downloadRecords.Remove(id);
        if (record == null)
        {
            RunOnUiThread(() => Toast.MakeText(this,
                LanguageManager.T("下载完成，但找不到对应记录。"), ToastLength.Short).Show());
            return;
        }

        var manager = (DownloadManager)GetSystemService(DownloadService);
        string localUri = "";
        try
        {
            localUri = manager.GetUriForDownloadedFile(id)?.ToString() ?? "";
        }
        catch (Exception ex)
        {
            Console.WriteLine("query download failed: " + ex);
        }

        if (string.IsNullOrWhiteSpace(localUri))
        {
            record.Status = NexusDownloadStatus.Failed;
            record.Error = LanguageManager.T("下载完成的文件无法读取，请重试或检查存储权限。");
            NexusDownloadStore.Update(record);
            RunOnUiThread(() => Toast.MakeText(this, record.Error,
                ToastLength.Long).Show());
            return;
        }

        record.LocalUri = localUri;
        record.Status = NexusDownloadStatus.Completed;
        record.Progress = 100;
        record.Error = "";
        NexusDownloadStore.Update(record);

        RunOnUiThread(() =>
        {
            Toast.MakeText(this, LanguageManager.T("下载完成：{0}", record.FileName),
                ToastLength.Short).Show();
            if (!string.IsNullOrWhiteSpace(record.InstallTargetPath) ||
                !string.IsNullOrWhiteSpace(record.SaveUri))
            {
                _ = DownloadActions.FinalizeAfterDownloadAsync(this, record);
            }
            else if (record.InstallAfterDownload)
            {
                if (DownloadActions.IsZip(record))
                    DownloadActions.OpenInstallTarget(this, record);
                else
                    Toast.MakeText(this, LanguageManager.T("这个文件不是 ZIP，只能保存到手机。"),
                        ToastLength.Long).Show();
            }
            else if (record.SaveAfterDownload)
            {
                DownloadActions.SaveToPhone(this, record);
            }
        });
    }

    async Task ImportDownloadedZipAsync(string localUri, string title)
    {
        string cachePath = null;
        try
        {
            var uri = Android.Net.Uri.Parse(localUri);
            var safeName = string.IsNullOrWhiteSpace(title) ? "nexus-download.zip" : title;
            foreach (var c in Path.GetInvalidFileNameChars())
                safeName = safeName.Replace(c, '_');
            if (!safeName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                safeName += ".zip";
            cachePath = Path.Combine(CacheDir.AbsolutePath,
                "nexus_" + DateTime.Now.ToString("yyyyMMddHHmmss") + "_" + safeName);

            if (uri.Scheme != null && uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(uri.Path, cachePath, true);
            }
            else
            {
                using var input = ContentResolver.OpenInputStream(uri);
                if (input == null) throw new IOException("无法读取下载文件。");
                using var output = File.Create(cachePath);
                await input.CopyToAsync(output);
            }

            var tcs = new TaskCompletionSource<string>();
            await Task.Run(() => ModInstaller.ImportZipFile(cachePath,
                message => tcs.TrySetResult(message),
                error => tcs.TrySetException(new Exception(error))));
            var result = await tcs.Task;
            RunOnUiThread(() =>
            {
                if (!IsFinishing)
                    Toast.MakeText(this, result + "，返回详情页后会自动刷新。",
                        ToastLength.Long).Show();
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                if (!IsFinishing)
                    Toast.MakeText(this, LanguageManager.T("自动导入失败：{0}", ex.Message),
                        ToastLength.Long).Show();
            });
        }
        finally
        {
            try { if (!string.IsNullOrWhiteSpace(cachePath) && File.Exists(cachePath)) File.Delete(cachePath); }
            catch (Exception) { }
        }
    }

    internal void OnPageStarted(string url)
    {
        RunOnUiThread(() =>
        {
            if (IsFinishing)
                return;
            loadingBar.Visibility = ViewStates.Visible;
            addressView.Text = url;
            if (translationMode)
            {
                translationFinished = false;
                translationScrapeRunning = false;
                translationScrapeAttempt = 0;
                translationButtonClicked = false;
            }
        });
    }

    internal void OnPageFinished(string url, string title)
    {
        RunOnUiThread(() =>
        {
            if (IsFinishing)
                return;
            loadingBar.Visibility = ViewStates.Gone;

            if (IsChallengePage(url, title))
            {
                titleView.Text = LanguageManager.T("请完成人机验证");
                addressView.Text = LanguageManager.T("验证完成后会自动进入模组页");
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(title))
                    titleView.Text = title;
                if (!string.IsNullOrWhiteSpace(url))
                    addressView.Text = url;
            }

            try { CookieManager.Instance.Flush(); } catch { }

            if (translationMode && !IsChallengePage(url, title))
            {
                titleView.Text = LanguageManager.T("正在读取翻译列表…");
                _ = ScrapeTranslationsAsync();
            }
            else if (!translationMode && !IsChallengePage(url, title))
            {
                TryResolveNexusDownload(url, false);
            }
        });
    }

    internal void OnPageTitle(string title)
    {
        RunOnUiThread(() =>
        {
            if (IsFinishing || string.IsNullOrWhiteSpace(title))
                return;
            titleView.Text = title;
        });
    }

    async Task ScrapeTranslationsAsync()
    {
        if (!translationMode || translationFinished || translationScrapeRunning) return;
        translationScrapeRunning = true;
        try
        {
            await Task.Delay(700);
            if (IsFinishing || webView == null) return;
            RunOnUiThread(() =>
            {
                if (IsFinishing || webView == null) return;
                webView.EvaluateJavascript(TranslationTableJs, new TranslationCallback(this));
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine("scrape translations failed: " + ex);
            translationScrapeRunning = false;
        }
    }

    internal void OnTranslationJsResult(string raw)
    {
        translationScrapeRunning = false;
        if (translationFinished || !translationMode) return;

        var json = DecodeJsString(raw);
        var rows = NexusCommunityTranslationParser.Parse(json);
        if (rows.Count > 0)
        {
            translationFinished = true;
            RunOnUiThread(() =>
            {
                if (IsFinishing) return;
                titleView.Text = LanguageManager.T("已读取 {0} 个社区翻译", rows.Count);
                var data = new Intent();
                data.PutExtra(ExtraTranslationsJson, json);
                SetResult(Result.Ok, data);
                Finish();
            });
            return;
        }

        translationScrapeAttempt++;
        if (translationScrapeAttempt < 5)
        {
            if (!translationButtonClicked)
            {
                translationButtonClicked = true;
                RunOnUiThread(() =>
                {
                    if (IsFinishing || webView == null) return;
                    webView.EvaluateJavascript(OpenTranslationsJs, null);
                });
            }
            _ = RetryScrapeAsync();
            return;
        }

        RunOnUiThread(() =>
        {
            if (IsFinishing) return;
            titleView.Text = LanguageManager.T("没有找到翻译列表");
            Toast.MakeText(this,
                LanguageManager.T("请先完成人机验证；页面加载后仍没有表格时，点右上角刷新重试。"),
                ToastLength.Long).Show();
        });
    }

    async Task RetryScrapeAsync()
    {
        try
        {
            await Task.Delay(1600);
            if (IsFinishing || webView == null || translationFinished) return;
            translationScrapeRunning = true;
            RunOnUiThread(() =>
            {
                if (IsFinishing || webView == null) return;
                webView.EvaluateJavascript(TranslationTableJs, new TranslationCallback(this));
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine("retry scrape translations failed: " + ex);
            translationScrapeRunning = false;
        }
    }

    internal static string DecodeJsString(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "null") return "";
        try
        {
            var token = new JSONTokener(value).NextValue();
            if (token is Java.Lang.String text) return text.ToString();
            return token?.ToString() ?? "";
        }
        catch
        {
            return value.Trim().Trim('"');
        }
    }

    internal static bool IsChallengePage(string url, string title)
    {
        if (!string.IsNullOrEmpty(url) &&
            url.Contains("__cf_chl", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.IsNullOrEmpty(title))
            return false;
        return title.IndexOf("Just a moment", StringComparison.OrdinalIgnoreCase) >= 0 ||
               title.IndexOf("Attention Required", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal bool TryHandleDirectArchive(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host ?? "";
        var ext = Path.GetExtension(uri.AbsolutePath) ?? "";
        var isCdn = host.EndsWith("nexus-cdn.com", StringComparison.OrdinalIgnoreCase) ||
                    host.EndsWith("filedelivery.nexusmods.com", StringComparison.OrdinalIgnoreCase);
        var isArchive = ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".7z", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".rar", StringComparison.OrdinalIgnoreCase);
        if (!isCdn && !isArchive) return false;

        var mime = ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            ? "application/zip" : "application/octet-stream";
        _ = PromptDirectArchiveAsync(url, ext, mime);
        return true;
    }

    async Task PromptDirectArchiveAsync(string url, string ext, string mime)
    {
        Toast.MakeText(this, LanguageManager.T("正在准备下载…"), ToastLength.Short).Show();
        string preferredName = "";
        string disposition = "";
        long length = -1;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(9) };
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            var ua = webView?.Settings?.UserAgentString;
            if (!string.IsNullOrWhiteSpace(ua))
                request.Headers.TryAddWithoutValidation("User-Agent", ua);
            if (Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var referer))
                request.Headers.Referrer = referer;

            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var cd = response.Content.Headers.ContentDisposition;
                disposition = cd?.ToString() ?? "";
                preferredName = CleanDownloadName(cd?.FileNameStar ?? cd?.FileName ?? "");
                length = response.Content.Headers.ContentLength ?? -1;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("probe download name failed: " + ex.Message);
        }

        RunOnUiThread(() =>
        {
            if (IsFinishing || IsDestroyed) return;
            PromptDownload(url, webView?.Settings?.UserAgentString ?? "", disposition,
                mime, length, ext.Equals(".zip", StringComparison.OrdinalIgnoreCase),
                preferredName);
        });
    }

    static string CleanDownloadName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        value = value.Trim().Trim('"');
        if (value.StartsWith("UTF-8''", StringComparison.OrdinalIgnoreCase))
            value = value.Substring(7);
        try { value = Uri.UnescapeDataString(value); } catch { }
        return value.Trim();
    }

    static bool LooksOpaqueDownloadName(string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name ?? "");
        if (string.IsNullOrWhiteSpace(stem)) return true;
        if (Regex.IsMatch(stem,
                @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$"))
            return true;
        return stem.Length >= 28 &&
               Regex.IsMatch(stem, @"^[0-9a-fA-F-]+$");
    }

    internal void PromptDownload(string url, string userAgent, string contentDisposition,
        string mimetype, long contentLength, bool forceZip = false,
        string preferredName = "")
    {
        try
        {
            var originalName = URLUtil.GuessFileName(url, contentDisposition, mimetype);
            if (!string.IsNullOrWhiteSpace(preferredName))
                originalName = preferredName;
            var ext = Path.GetExtension(originalName);
            var lowerMime = (mimetype ?? "").ToLowerInvariant();
            var isZip = forceZip ||
                        ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
                        lowerMime.Contains("zip") ||
                        (url.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase) &&
                         string.IsNullOrWhiteSpace(ext));
            if (ext.Equals(".7z", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".rar", StringComparison.OrdinalIgnoreCase))
                isZip = false;
            if (string.IsNullOrWhiteSpace(ext) && isZip)
                originalName += ".zip";
            if (string.IsNullOrWhiteSpace(originalName) ||
                originalName.Equals("download", StringComparison.OrdinalIgnoreCase) ||
                LooksOpaqueDownloadName(originalName))
            {
                var pageName = SafeFileName(titleView?.Text ?? startTitle ?? "", "");
                pageName = Path.GetFileNameWithoutExtension(pageName);
                originalName = !string.IsNullOrWhiteSpace(pageName)
                    ? pageName + (isZip ? ".zip" : ext)
                    : (isZip ? "nexus-mod.zip" : "nexus-download");
            }
            originalName = SafeFileName(originalName, isZip ? "nexus-mod.zip" : "nexus-download");

            var pending = new PendingDownload
            {
                Url = url,
                UserAgent = userAgent,
                Mimetype = mimetype,
                OriginalName = originalName,
                IsZip = isZip,
                ContentLength = contentLength,
                Referer = CurrentUrl,
                PageTitle = startTitle ?? ""
            };
            ShowDownloadMethodDialog(pending);
        }
        catch (Exception ex)
        {
            Console.WriteLine("prompt download failed: " + ex);
            Toast.MakeText(this, LanguageManager.T("无法识别下载文件：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    void ShowDownloadMethodDialog(PendingDownload pending)
    {
        // 下载前先按文件名/页面标题识别翻译包：语言词命中时直接进入翻译专用界面，
        // 不再显示普通“下载并安装到 Mods”。识别错了可在两个界面之间手动切换。
        var marker = pending.IsZip
            ? TranslationPack.MatchLanguageMarker(pending.OriginalName, pending.PageTitle)
            : "";
        if (!string.IsNullOrWhiteSpace(marker))
        {
            ShowTranslationDownloadDialog(pending, marker);
            return;
        }
        ShowStandardDownloadDialog(pending);
    }

    void ShowStandardDownloadDialog(PendingDownload pending)
        => ShowUnifiedDownloadDialog(pending, false, "");

    void ShowTranslationDownloadDialog(PendingDownload pending, string marker)
        => ShowUnifiedDownloadDialog(pending, true, marker);

    void ShowUnifiedDownloadDialog(PendingDownload pending, bool translation, string marker)
    {
        var dialog = new HamioDialog(this);
        dialog.SetTitle(LanguageManager.T(translation
            ? "这是翻译模组" : "选择下载方式"));

        var lines = new List<string>();
        if (translation && !string.IsNullOrWhiteSpace(marker))
            lines.Add(LanguageManager.T("检测到语言标识：{0}", marker));
        lines.Add(pending.OriginalName);
        var details = new List<string>();
        var size = FormatSize(pending.ContentLength);
        if (!string.IsNullOrWhiteSpace(size)) details.Add(size);
        details.Add(LanguageManager.T("{0} 线程", NexusDownloadSettings.Threads));
        if (details.Count > 0) lines.Add(string.Join(" · ", details));
        dialog.SetMessage(string.Join("\n", lines));

        var options = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var primary = UiKit.PrimaryButton(this, LanguageManager.T("下载"), 48f);
        primary.Click += (s, e) =>
        {
            dialog.Dismiss();
            if (translation || pending.IsZip)
                BeginInstallDestination(pending, translation);
            else
                BeginSaveDestination(pending);
        };
        options.AddView(primary);

        if (pending.IsZip)
        {
            var save = UiKit.OutlinedButton(this,
                LanguageManager.T("下载到手机其他位置"), 46f);
            var saveLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 46));
            saveLp.TopMargin = UiKit.Dp(this, 8);
            save.Click += (s, e) =>
            {
                dialog.Dismiss();
                BeginSaveDestination(pending);
            };
            options.AddView(save, saveLp);
        }

        var links = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        links.SetGravity(GravityFlags.Center);
        if (translation)
        {
            var normal = UiKit.TextButton(this, LanguageManager.T("这不是翻译模组"),
                UiKit.TextMuted);
            normal.Click += (s, e) =>
            {
                dialog.Dismiss();
                ShowStandardDownloadDialog(pending);
            };
            links.AddView(normal, new LinearLayout.LayoutParams(0, UiKit.Dp(this, 38), 1f));
        }
        else if (pending.IsZip)
        {
            var translate = UiKit.TextButton(this, LanguageManager.T("这是翻译模组"),
                UiKit.TextMuted);
            translate.Click += (s, e) =>
            {
                dialog.Dismiss();
                ShowTranslationDownloadDialog(pending, "");
            };
            links.AddView(translate, new LinearLayout.LayoutParams(0, UiKit.Dp(this, 38), 1f));
        }
        var cancel = UiKit.TextButton(this, LanguageManager.T("取消"), UiKit.TextMuted);
        cancel.Click += (s, e) => dialog.Dismiss();
        links.AddView(cancel, new LinearLayout.LayoutParams(0, UiKit.Dp(this, 38), 1f));

        var linksLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        linksLp.TopMargin = UiKit.Dp(this, 4);
        options.AddView(links, linksLp);

        dialog.SetCustomView(options);
        dialog.Show();
    }

    static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        if (bytes < 1024L * 1024L)
            return (bytes / 1024d).ToString("0.0") + " KB";
        return (bytes / 1024d / 1024d).ToString("0.0") + " MB";
    }

    LinearLayout DownloadOptionCard(string title, string subtitle, int iconRes,
        Action action)
    {
        var card = UiKit.Card(this, 14f);
        card.SetPadding(UiKit.Dp(this, 13), UiKit.Dp(this, 11),
            UiKit.Dp(this, 13), UiKit.Dp(this, 11));
        card.Clickable = true;
        card.Focusable = true;
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(UiKit.LineIconBadge(this, iconRes, 32f, false),
            new LinearLayout.LayoutParams(UiKit.Dp(this, 32), UiKit.Dp(this, 32)));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleView = UiKit.Text(this, title, 13f, UiKit.TextMain, true);
        col.AddView(titleView);
        var subView = UiKit.Text(this, subtitle, 10f, UiKit.TextMuted);
        subView.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        col.AddView(subView);
        var colLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 9);
        row.AddView(col, colLp);
        row.AddView(UiKit.LineIcon(this, Resource.Drawable.ic_action_chevron, 20f,
            UiKit.TextMuted), new LinearLayout.LayoutParams(
            UiKit.Dp(this, 20), UiKit.Dp(this, 20)));
        card.AddView(row, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        card.Click += (s, e) => action();
        return card;
    }

    LinearLayout.LayoutParams OptionLp()
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = UiKit.Dp(this, 7);
        return lp;
    }

    void BeginInstallDestination(PendingDownload pending, bool translationMode)
    {
        pendingDownload = pending;
        var intent = new Intent(this, typeof(ModInstallTargetActivity));
        intent.PutExtra(ModInstallTargetActivity.ExtraPickOnly, true);
        intent.PutExtra(ModInstallTargetActivity.ExtraTitle, pending.OriginalName);
        intent.PutExtra(ModInstallTargetActivity.ExtraSourceName, pending.OriginalName);
        intent.PutExtra(ModInstallTargetActivity.ExtraInstallMode,
            translationMode ? ModInstallTargetActivity.ModeTranslation
                : ModInstallTargetActivity.ModeNormal);
        try
        {
            StartActivityForResult(intent, RequestPickInstall);
        }
        catch (Exception ex)
        {
            pendingDownload = null;
            Toast.MakeText(this, LanguageManager.T("无法选择安装位置：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    void BeginSaveDestination(PendingDownload pending)
    {
        pendingDownload = pending;
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.SetType(pending.IsZip ? "application/zip" : "application/octet-stream");
        intent.PutExtra(Intent.ExtraTitle, pending.OriginalName);
        try
        {
            StartActivityForResult(intent, RequestPickSave);
        }
        catch (Exception ex)
        {
            pendingDownload = null;
            Toast.MakeText(this, LanguageManager.T("无法选择保存位置：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == RequestPickInstall)
        {
            var pending = pendingDownload;
            pendingDownload = null;
            if (resultCode == Result.Ok && pending != null && data != null)
            {
                var target = data.GetStringExtra(ModInstallTargetActivity.ExtraTargetPath);
                var translation = data.GetBooleanExtra(
                    ModInstallTargetActivity.ExtraTranslationTarget, false);
                if (!string.IsNullOrWhiteSpace(target))
                    StartDownload(pending, target, "", translation);
            }
            return;
        }
        if (requestCode == RequestPickSave)
        {
            var pending = pendingDownload;
            pendingDownload = null;
            if (resultCode == Result.Ok && pending != null && data?.Data != null)
                StartDownload(pending, "", data.Data.ToString());
        }
    }

    void StartDownload(PendingDownload pending, string installTarget, string saveUri,
        bool translationTarget = false)
    {
        try
        {
            var baseName = Path.GetFileNameWithoutExtension(pending.OriginalName);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "nexus-mod";
            var ext = Path.GetExtension(pending.OriginalName);
            // Nexus 直链经常是 download.php 之类的地址，真正的 ZIP 扩展名不会出现
            // 在 URL 里。交给安装流程的文件名必须补成 .zip，否则解压服务会拒绝。
            if (pending.IsZip && !ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                ext = ".zip";
            var fileName = SafeFileName(
                baseName + "-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ext,
                pending.IsZip ? "nexus-mod.zip" : "nexus-download");
            var ua = !string.IsNullOrWhiteSpace(pending.UserAgent)
                ? pending.UserAgent
                : webView?.Settings?.UserAgentString;
            var cookie = CookieManager.Instance.GetCookie(pending.Url);
            // 直链可能跳到 nexus-cdn 等不同域名，那里通常没有登录 Cookie；
            // 再补一份 Nexus 主站 Cookie，避免下载器拿到 403 的直链。
            if (string.IsNullOrWhiteSpace(cookie) &&
                (pending.Url.IndexOf("nexusmods.com", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 pending.Url.IndexOf("nexus-cdn.com", StringComparison.OrdinalIgnoreCase) >= 0))
                cookie = CookieManager.Instance.GetCookie("https://www.nexusmods.com");
            var record = NexusDownloadStore.Add(
                string.IsNullOrWhiteSpace(startTitle) ? fileName : startTitle,
                fileName, pending.Url, -1, pending.IsZip,
                !string.IsNullOrWhiteSpace(installTarget),
                !string.IsNullOrWhiteSpace(saveUri),
                installTarget, saveUri, pending.OriginalName, ua, cookie, pending.Referer,
                translationTarget);
            if (!NexusDownloadEngine.Start(this, record))
                throw new IOException("下载任务没有启动。");

            Toast.MakeText(this,
                translationTarget
                    ? LanguageManager.T("已开始下载，完成后自动覆盖到所选 Mod 文件夹。")
                    : !string.IsNullOrWhiteSpace(installTarget)
                        ? LanguageManager.T("已开始下载，完成后自动安装到所选位置。")
                        : LanguageManager.T("已开始下载，完成后自动保存到所选位置。"),
                ToastLength.Long).Show();
        }
        catch (Exception ex)
        {
            Console.WriteLine("start download failed: " + ex);
            Toast.MakeText(this, LanguageManager.T("开始下载失败：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    static string SafeFileName(string name, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(name) ? fallback : name;
        foreach (var c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        value = value.Trim().TrimStart('.');
        return value.Length == 0 ? fallback : value;
    }

    void TryResolveNexusDownload(string url, bool force)
    {
        if (webView == null || string.IsNullOrWhiteSpace(url)) return;
        var match = Regex.Match(url, @"[?&]file_id=(\d+)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            if (force)
                Toast.MakeText(this, LanguageManager.T("当前页面没有 file_id，无法获取下载直链。"),
                    ToastLength.Long).Show();
            return;
        }
        var fileId = match.Groups[1].Value;
        if (!force && lastNexusFileId == fileId) return;
        lastNexusFileId = fileId;
        if (force) nexusFailureShownFileId = "";

        // 下载管理页里验证过 API Key 时，先走 Nexus API 直链；
        // 失败（免费账号 403、Key 失效、文件不允许 API 下载）再回退到网页流程。
        var modMatch = Regex.Match(url, @"nexusmods\.com/([^/?#]+)/mods/(\d+)",
            RegexOptions.IgnoreCase);
        // 免费账号即使 Key 正确也会被 403 拒绝，直接走网页下载，少一次无效请求。
        if (modMatch.Success && NexusDownloadSettings.Mode == NexusDownloadMode.Api &&
            NexusApiKeyStore.CanUseApiDownload)
        {
            var domain = modMatch.Groups[1].Value;
            var modId = modMatch.Groups[2].Value;
            _ = TryApiDownloadAsync(domain, modId, fileId);
            return;
        }

        webView.PostDelayed(() =>
        {
            if (IsFinishing || webView == null || translationMode) return;
            webView.EvaluateJavascript(BuildNexusDownloadJs(fileId), null);
        }, force ? 100 : 900);
    }

    async Task TryApiDownloadAsync(string domain, string modIdText, string fileIdText)
    {
        try
        {
            if (!int.TryParse(modIdText, out var modId) ||
                !long.TryParse(fileIdText, out var fileId))
                return;

            var key = await NexusApiKeyStore.GetAsync();
            if (string.IsNullOrWhiteSpace(key))
                return;

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            var api = new NexusApiClient(http, new NexusApiOptions { ApiKey = key });
            var link = await api.GetDownloadUrlAsync(
                string.IsNullOrWhiteSpace(domain) ? "stardewvalley" : domain, modId, fileId);
            if (string.IsNullOrWhiteSpace(link))
                return;

            RunOnUiThread(() =>
            {
                if (IsFinishing) return;
                lastNexusFileId = fileIdText;
                Toast.MakeText(this, LanguageManager.T("已通过 API Key 获取直链，开始下载。"),
                    ToastLength.Short).Show();
                PromptDownload(link, webView?.Settings?.UserAgentString, "", "", -1, true);
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine("api download link failed: " + ex.Message);
            RunOnUiThread(() =>
            {
                if (IsFinishing || webView == null || translationMode) return;
                // API 直链不可用时不要中断，直接回退到网页下载。
                webView.EvaluateJavascript(BuildNexusDownloadJs(fileIdText), null);
            });
        }
    }

    internal void OnNexusDownloadUrl(string payload)
    {
        RunOnUiThread(() =>
        {
            if (IsFinishing) return;
            string url = "";
            string message = "";
            var loginRequired = false;
            try
            {
                using var doc = JsonDocument.Parse(payload ?? "{}");
                var root = doc.RootElement;
                if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True &&
                    root.TryGetProperty("url", out var u))
                    url = u.GetString() ?? "";
                if (root.TryGetProperty("message", out var m))
                    message = m.GetString() ?? "";
                if (root.TryGetProperty("login", out var l) &&
                    l.ValueKind == JsonValueKind.True)
                    loginRequired = true;
            }
            catch { }

            if (string.IsNullOrWhiteSpace(url))
            {
                if (loginRequired)
                    ShowNexusLoginRequired();
                else
                    ShowNexusDownloadFailed(message);
                return;
            }

            nexusFailureShownFileId = "";
            var name = "nexus-mod.zip";
            // 从 file_id 生成的是 Nexus 文件页的直链，通常是 ZIP；具体扩展名在
            // 下载完成后再校验一次，避免把 7z/RAR 当成可安装 ZIP。
            PromptDownload(url, webView?.Settings?.UserAgentString, "", "", -1, true);
        });
    }

    void ShowNexusLoginRequired()
    {
        if (nexusLoginPromptShowing || IsFinishing) return;
        nexusLoginPromptShowing = true;
        var dialog = new HamioDialog(this);
        dialog.SetTitle(LanguageManager.T("需要登录 Nexus Mods"));
        dialog.SetMessage(LanguageManager.T(
            "Nexus 下载文件需要先登录账号。登录完成后会自动回到当前文件页并继续获取下载链接。"));
        dialog.AddButton(LanguageManager.T("去登录"), UiKit.AccentDeep, true,
            (sender, args) => OpenNexusLoginForCurrentPage());
        dialog.AddButton(LanguageManager.T("取消"), UiKit.TextMuted, false,
            (sender, args) => { });
        dialog.DismissEvent += (sender, args) => nexusLoginPromptShowing = false;
        dialog.Show();
    }

    void ShowNexusDownloadFailed(string message)
    {
        if (nexusFailureShownFileId == lastNexusFileId || IsFinishing)
            return;
        nexusFailureShownFileId = lastNexusFileId;

        var detail = string.IsNullOrWhiteSpace(message)
            ? LanguageManager.T("Nexus 没有返回下载链接。")
            : message;
        var dialog = new HamioDialog(this);
        dialog.SetTitle(LanguageManager.T("下载链接获取失败"));
        dialog.SetMessage(LanguageManager.T(
            "可能是未登录、Nexus 风控或文件页暂时异常。\n\n{0}", detail));
        dialog.AddButton(LanguageManager.T("重试"), UiKit.AccentDeep, true,
            (sender, args) => TryResolveNexusDownload(CurrentUrl, true));
        dialog.AddButton(LanguageManager.T("去登录"), UiKit.TextMuted, false,
            (sender, args) => OpenNexusLoginForCurrentPage());
        dialog.AddButton(LanguageManager.T("取消"), UiKit.TextMuted, false,
            (sender, args) => { });
        dialog.Show();
    }

    void OpenNexusLoginForCurrentPage()
    {
        if (webView == null || IsFinishing) return;
        try
        {
            var redirect = CurrentUrl;
            var loginUrl = "https://users.nexusmods.com/auth/sign_in?redirect_url=" +
                Android.Net.Uri.Encode(redirect);
            // 回到同一个 file_id 页面时也必须重新尝试获取直链。
            lastNexusFileId = "";
            nexusFailureShownFileId = "";
            webView.LoadUrl(loginUrl);
            Toast.MakeText(this,
                LanguageManager.T("请登录 Nexus Mods，登录完成后会自动继续。"),
                ToastLength.Long).Show();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this,
                LanguageManager.T("无法打开登录页：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    void ShowWebTranslationProgress(int percent)
    {
        RunOnUiThread(() =>
        {
            try
            {
                if (webTranslateProgressCard == null || webTranslateProgressText == null)
                    return;
                if (!pageTranslateRunning && percent < 100) return;
                var pct = Math.Min(100, Math.Max(0, percent));
                if (pct <= webTranslateShownPercent && webTranslateProgressCard.Visibility == ViewStates.Visible)
                    return;
                webTranslateShownPercent = pct;
                if (webTranslateProgressCard.Visibility != ViewStates.Visible)
                {
                    webTranslateProgressCard.Visibility = ViewStates.Visible;
                    webTranslateProgressCard.Alpha = 0f;
                    webTranslateProgressCard.Animate()
                        .Alpha(1f)
                        .SetDuration(160)
                        .Start();
                }
                webTranslateProgressText.Text = LanguageManager.T("网页翻译 {0}%", pct);
                if (webTranslateProgressBar != null)
                    webTranslateProgressBar.Progress = pct;
            }
            catch { }
        });
    }

    void HideWebTranslationProgress()
    {
        RunOnUiThread(() =>
        {
            try
            {
                if (webTranslateProgressCard == null) return;
                webTranslateProgressCard.Animate().Cancel();
                webTranslateProgressCard.Visibility = ViewStates.Gone;
                webTranslateProgressCard.Alpha = 1f;
                webTranslateShownPercent = -1;
            }
            catch { }
        });
    }

    void StartPageTranslation()
    {
        if (pageTranslateRunning || webView == null || translationMode) return;
        if (!NexusMachineTranslator.CanTranslateTo(LanguageManager.CurrentCode))
        {
            Toast.MakeText(this, LanguageManager.T("当前界面是 English，网页内容通常已经是英文。"),
                ToastLength.Long).Show();
            return;
        }

        pageTranslateRunning = true;
        if (pageTranslateButton != null) pageTranslateButton.Alpha = 0.45f;
        webTranslateShownPercent = -1;
        ShowWebTranslationProgress(0);
        Toast.MakeText(this, LanguageManager.T("正在翻译网页…"), ToastLength.Short).Show();
        webView.EvaluateJavascript(CollectPageTextJs, new PageTextCallback(this));
    }

    internal void OnPageTextCollected(string raw)
    {
        if (!pageTranslateRunning) return;
        try
        {
            var json = DecodeJsString(raw);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            var nodes = root.TryGetProperty("nodes", out var arr) && arr.ValueKind == JsonValueKind.Array
                ? arr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                : new List<string>();
            if (nodes.Count == 0)
            {
                FinishPageTranslation(false, LanguageManager.T("当前网页没有可翻译的正文。"));
                return;
            }
            _ = TranslatePageAsync(title, nodes);
        }
        catch (Exception ex)
        {
            FinishPageTranslation(false, LanguageManager.T("读取网页正文失败：{0}", ex.Message));
        }
    }

    async Task TranslatePageAsync(string title, List<string> nodes)
    {
        try
        {
            var code = LanguageManager.CurrentCode;
            var translated = await NexusMachineTranslator.TranslateManyAsync(nodes, code,
                (done, total) => ShowWebTranslationProgress(
                    total > 0 ? Math.Min(90, done * 90 / total) : 90));
            ShowWebTranslationProgress(90);

            var translatedTitle = title;
            if (!string.IsNullOrWhiteSpace(title))
            {
                try
                {
                    translatedTitle = (await NexusMachineTranslator.TranslateAsync(
                        title, code,
                        (done, total) => ShowWebTranslationProgress(
                            90 + (total > 0 ? Math.Min(10, done * 10 / total) : 10)),
                        default)).Text;
                }
                catch { }
            }
            ShowWebTranslationProgress(100);

            var changed = 0;
            for (var i = 0; i < nodes.Count && i < translated.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(translated[i]) &&
                    !string.Equals(translated[i].Trim(), nodes[i].Trim(),
                        StringComparison.OrdinalIgnoreCase))
                    changed++;
            }
            if (changed == 0)
            {
                FinishPageTranslation(false, LanguageManager.T("网页翻译失败，请稍后重试。"));
                return;
            }

            var payload = JsonSerializer.Serialize(new
            {
                title = translatedTitle,
                texts = translated
            });
            var js = ApplyPageTranslationJs.Replace("__HAMIO_PAYLOAD__", payload);
            RunOnUiThread(() =>
            {
                if (webView != null)
                    webView.EvaluateJavascript(js, null);
                FinishPageTranslation(true, null);
            });
        }
        catch (Exception ex)
        {
            FinishPageTranslation(false, LanguageManager.T("网页翻译失败：{0}", ex.Message));
        }
    }

    void FinishPageTranslation(bool success, string message)
    {
        pageTranslateRunning = false;
        if (pageTranslateButton != null) pageTranslateButton.Alpha = 1f;
        if (success)
        {
            ShowWebTranslationProgress(100);
            var card = webTranslateProgressCard;
            if (card != null)
                card.PostDelayed(HideWebTranslationProgress, 280);
        }
        else
        {
            HideWebTranslationProgress();
        }
        if (!string.IsNullOrWhiteSpace(message))
            Toast.MakeText(this, message, ToastLength.Long).Show();
        else if (success)
            Toast.MakeText(this, LanguageManager.T("网页翻译完成"), ToastLength.Short).Show();
    }

    static string BuildNexusDownloadJs(string fileId)
    {
        var js = """
        (function(){
            var fid='__HAMIO_FILE_ID__';
            var lastMessage='';
            var loginHint=false;
            var gidEl=document.querySelector('[data-gameid]');
            var gameId=(gidEl && gidEl.dataset && gidEl.dataset.gameid)?gidEl.dataset.gameid:'1303';
            function decode(u){
                if(!u) return '';
                return String(u).replace(/&amp;/g,'&').replace(/&quot;/g,'"').replace(/&#39;/g,"'");
            }
            function visible(el){
                try{
                    var r=el.getBoundingClientRect();
                    if(!r || r.width<=0 || r.height<=0) return false;
                    var s=getComputedStyle(el);
                    return s.display!=='none' && s.visibility!=='hidden' && s.opacity!=='0';
                }catch(e){ return false; }
            }
            function hasLoginLink(){
                var links=document.querySelectorAll('a[href]');
                for(var i=0;i<links.length;i++){
                    var href=links[i].href||'';
                    if((href.indexOf('users.nexusmods.com/auth/sign_in')>=0 ||
                        href.indexOf('/users/login')>=0 ||
                        href.indexOf('/auth/sign_in')>=0 ||
                        href.indexOf('sign_in')>=0) && visible(links[i]))
                        return true;
                }
                return false;
            }
            function extractUrl(text){
                if(!text) return '';
                var data=null;
                try{data=JSON.parse(text);}catch(e){}
                if(typeof data==='string'){
                    if(data.indexOf('http')===0) return decode(data);
                }else if(data){
                    var keys=['url','URL','uri','Uri','download_url','downloadUrl'];
                    for(var i=0;i<keys.length;i++){
                        if(data[keys[i]]) return decode(data[keys[i]]);
                    }
                    if(data.data && typeof data.data==='object'){
                        for(var j=0;j<keys.length;j++){
                            if(data.data[keys[j]]) return decode(data.data[keys[j]]);
                        }
                    }
                }
                var m=text.match(/data-download-url=["']([^"']+)["']/i);
                if(m) return decode(m[1]);
                return '';
            }
            async function post(field, multipart){
                try{
                    var body;
                    var headers={
                        'X-Requested-With':'XMLHttpRequest',
                        'Accept':'application/json, text/plain, */*'
                    };
                    if(multipart){
                        body=new FormData();
                        body.append(field,fid);
                        body.append('game_id',gameId);
                    }else{
                        body=field+'='+encodeURIComponent(fid)+'&game_id='+encodeURIComponent(gameId);
                        headers['Content-Type']='application/x-www-form-urlencoded; charset=UTF-8';
                    }
                    var r=await fetch('https://www.nexusmods.com/Core/Libs/Common/Managers/Downloads?GenerateDownloadUrl',{
                        method:'POST', credentials:'include', headers:headers, body:body
                    });
                    var text=await r.text();
                    var u=extractUrl(text);
                    if(u) return u;
                    if(r.status===401 || r.status===403 || r.status===429) loginHint=true;
                    var data=null;
                    try{data=JSON.parse(text);}catch(e){}
                    lastMessage=(data&&(data.message||data.error))||('HTTP '+r.status);
                    return '';
                }catch(e){
                    lastMessage=String(e);
                    return '';
                }
            }
            async function pageFallback(){
                try{
                    var target=location.href;
                    target += (target.indexOf('?')>=0?'&':'?') + 'nmm=1';
                    var r=await fetch(target,{credentials:'include'});
                    var html=await r.text();
                    var m=html.match(/data-download-url=["']([^"']+)["']/i) ||
                            html.match(/(?:download_url|downloadUrl)["']?\s*[:=]\s*["']([^"']+)["']/i);
                    if(m) return decode(m[1]);
                    if(!r.ok && !lastMessage) lastMessage='HTTP '+r.status;
                }catch(e){
                    if(!lastMessage) lastMessage=String(e);
                }
                return '';
            }
            (async function(){
                // Nexus 下载必须先登录。页面还显示 Sign in 时直接提示，不再让文件页
                // 自己弹出 “download link could not be retrieved” 的死胡同。
                if(hasLoginLink()){
                    HamioGate.onNexusDownloadUrl(JSON.stringify({
                        ok:false,url:'',login:true,message:'需要登录 Nexus Mods'
                    }));
                    return;
                }
                // 新版网页使用 fid + multipart FormData；旧版/部分接口认 file_id。
                var u=await post('fid',true);
                if(!u) u=await post('fid',false);
                if(!u) u=await post('file_id',true);
                if(!u) u=await post('file_id',false);
                if(!u) u=await pageFallback();
                if(u && u.indexOf('//')===0) u='https:'+u;
                else if(u && u.charAt(0)==='/') u=location.origin+u;
                var login=hasLoginLink();
                HamioGate.onNexusDownloadUrl(JSON.stringify({
                    ok:!!u,
                    url:u||'',
                    login:login||loginHint,
                    message:u?'':((login||loginHint)
                        ?'需要登录 Nexus Mods'
                        :(lastMessage||'Nexus 没有返回下载直链'))
                }));
            })();
        })();
        """;
        return js.Replace("__HAMIO_FILE_ID__", fileId);
    }

    const string CollectPageTextJs = @"(function(){
        window.__hamioTextNodes=[];
        var out=[];
        var totalChars=0;
        var maxNodes=360;
        var maxChars=32000;
        function walk(node){
            if(!node || out.length>=maxNodes || totalChars>=maxChars) return;
            if(node.nodeType===3){
                var t=(node.nodeValue||'').trim();
                // 过滤纯数字/符号，保留真正的文案；上限提高，避免只翻页面最前面一小段。
                if(t.length>=2 && t.length<=600 && /[A-Za-zÀ-ɏ一-鿿぀-ヿ가-힯]/.test(t)){
                    if(totalChars+t.length<=maxChars){
                        window.__hamioTextNodes.push(node);
                        out.push(t);
                        totalChars+=t.length;
                    }
                }
                return;
            }
            if(node.nodeType!==1) return;
            var tag=(node.tagName||'').toUpperCase();
            // SELECT/OPTION 也要遍历，否则 “Viewing: Files” 这类下拉选项永远不翻。
            if(/^(SCRIPT|STYLE|NOSCRIPT|CODE|PRE|TEXTAREA|INPUT|SVG)$/.test(tag)) return;
            try{
                var s=getComputedStyle(node);
                if(s.display==='none'||s.visibility==='hidden'||s.opacity==='0') return;
            }catch(e){}
            for(var c=node.firstChild;c;c=c.nextSibling) walk(c);
        }
        walk(document.body);
        return JSON.stringify({title:document.title||'',nodes:out});
    })();";

    const string ApplyPageTranslationJs = @"(function(){
        var p=__HAMIO_PAYLOAD__;
        var nodes=window.__hamioTextNodes||[];
        for(var i=0;i<p.texts.length && i<nodes.length;i++){
            var n=nodes[i];
            if(!n) continue;
            var raw=n.nodeValue||'';
            var trimmed=raw.trim();
            if(trimmed) n.nodeValue=raw.replace(trimmed,p.texts[i]);
        }
        if(p.title) document.title=p.title;
        return true;
    })();";

    void ShowBrowserMenu(View anchor)
    {
        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.Background = UiKit.RoundRect(this, UiKit.Surface, 16f, UiKit.Stroke, 1f);
        content.SetPadding(UiKit.Dp(this, 4), UiKit.Dp(this, 6),
            UiKit.Dp(this, 4), UiKit.Dp(this, 6));

        var width = UiKit.Dp(this, 238);
        PopupWindow popup = null;

        void AddDivider()
        {
            var line = new View(this);
            line.SetBackgroundColor(UiKit.Stroke);
            var lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 1));
            lp.LeftMargin = UiKit.Dp(this, 10);
            lp.RightMargin = UiKit.Dp(this, 10);
            content.AddView(line, lp);
        }

        void AddItem(string text, Action action, bool divider)
        {
            if (divider) AddDivider();
            var item = UiKit.Text(this, text, 12.8f, UiKit.TextMain);
            item.Gravity = GravityFlags.CenterVertical;
            item.SetPadding(UiKit.Dp(this, 14), 0, UiKit.Dp(this, 14), 0);
            item.SetSingleLine(true);
            item.Focusable = true;
            item.Clickable = true;
            item.Click += (s, e) =>
            {
                popup?.Dismiss();
                action();
            };
            content.AddView(item, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 46)));
        }

        AddItem(LanguageManager.T("在系统浏览器打开"), () =>
        {
            var url = webView?.Url ?? startUrl;
            try
            {
                StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url)));
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "打开系统浏览器失败");
            }
        }, false);

        AddItem(LanguageManager.T("复制模组链接"), () =>
        {
            var url = webView?.Url ?? startUrl;
            var clipboard = (ClipboardManager)GetSystemService(ClipboardService);
            if (clipboard != null)
                clipboard.PrimaryClip = ClipData.NewPlainText("mod_url", url);
            Toast.MakeText(this, LanguageManager.T("模组链接已复制"), ToastLength.Short).Show();
        }, true);

        if (!translationMode)
        {
            AddItem(LanguageManager.T("翻译当前网页"), () => StartPageTranslation(), true);
            AddItem(LanguageManager.T("重新获取 Nexus 下载直链"), () =>
            {
                var url = webView?.Url ?? startUrl;
                TryResolveNexusDownload(url, true);
            }, true);
        }

        popup = new PopupWindow(content, width, ViewGroup.LayoutParams.WrapContent, true);
        popup.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        popup.OutsideTouchable = true;
        popup.Focusable = true;
        popup.Elevation = UiKit.Dp(this, 8);
        popup.ShowAsDropDown(anchor, -width + anchor.Width, UiKit.Dp(this, 6));
    }

    public override void OnBackPressed()
    {
        if (webView != null && webView.CanGoBack())
        {
            webView.GoBack();
            return;
        }
        UiKit.FinishWithTransition(this);
    }

    protected override void OnDestroy()
    {
        UnregisterDownloadReceiver();
        if (webView != null)
        {
            webView.StopLoading();
            webView.SetWebChromeClient(null);
            webView.SetWebViewClient(null);
            webView.LoadUrl("about:blank");
            webView.Destroy();
            webView = null;
        }
        base.OnDestroy();
    }

    sealed class PendingDownload
    {
        public string Url { get; set; } = "";
        public string UserAgent { get; set; } = "";
        public string Mimetype { get; set; } = "";
        public string OriginalName { get; set; } = "";
        public string Referer { get; set; } = "";
        public string PageTitle { get; set; } = "";
        public bool IsZip { get; set; }
        public long ContentLength { get; set; }
    }

    sealed class DownloadCompleteReceiver : BroadcastReceiver
    {
        readonly ModBrowserActivity owner;
        public DownloadCompleteReceiver(ModBrowserActivity owner) => this.owner = owner;

        public override void OnReceive(Context context, Intent intent)
        {
            if (intent?.Action != DownloadManager.ActionDownloadComplete) return;
            var id = intent.GetLongExtra(DownloadManager.ExtraDownloadId, -1);
            if (id >= 0) owner.OnDownloadComplete(id);
        }
    }

    sealed class TranslationCallback : Java.Lang.Object, IValueCallback
    {
        readonly ModBrowserActivity owner;
        public TranslationCallback(ModBrowserActivity owner) => this.owner = owner;

        public void OnReceiveValue(Java.Lang.Object value)
        {
            owner.OnTranslationJsResult(value?.ToString());
        }
    }

    sealed class PageTextCallback : Java.Lang.Object, IValueCallback
    {
        readonly ModBrowserActivity owner;
        public PageTextCallback(ModBrowserActivity owner) => this.owner = owner;

        public void OnReceiveValue(Java.Lang.Object value)
        {
            owner.OnPageTextCollected(value?.ToString());
        }
    }

    sealed class NexusDownloadBridge : Java.Lang.Object
    {
        readonly ModBrowserActivity owner;
        public NexusDownloadBridge(ModBrowserActivity owner) => this.owner = owner;

        [Android.Webkit.JavascriptInterface]
        public void onNexusDownloadUrl(string payload)
        {
            owner.RunOnUiThread(() => owner.OnNexusDownloadUrl(payload));
        }
    }

    sealed class BrowserClient : WebViewClient
    {
        readonly ModBrowserActivity owner;
        public BrowserClient(ModBrowserActivity owner) => this.owner = owner;

        public override void OnPageStarted(WebView view, string url, Bitmap favicon)
        {
            base.OnPageStarted(view, url, favicon);
            owner.OnPageStarted(url);
        }

        public override void OnPageFinished(WebView view, string url)
        {
            base.OnPageFinished(view, url);
            owner.OnPageFinished(url, view.Title);
        }

        public override bool ShouldOverrideUrlLoading(WebView view, IWebResourceRequest request)
            => ShouldOverrideUrlLoading(view, request?.Url?.ToString());

        public override bool ShouldOverrideUrlLoading(WebView view, string url)
        {
            if (owner.TryHandleDirectArchive(url)) return true;
            if (owner.NeedsNexusLogin(url))
            {
                view.LoadUrl(owner.NexusLoginUrl(url));
                return true;
            }
            if (url != null &&
                (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                return false;

            try
            {
                owner.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url)));
            }
            catch
            {
                // 非网页协议无法打开时保持当前页面
            }
            return true;
        }
    }

    sealed class BrowserDownload : Java.Lang.Object, IDownloadListener
    {
        readonly ModBrowserActivity owner;
        public BrowserDownload(ModBrowserActivity owner) => this.owner = owner;

        public void OnDownloadStart(string url, string userAgent, string contentDisposition,
            string mimetype, long contentLength)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Toast.MakeText(owner, LanguageManager.T("该下载链接无法直接保存"),
                    ToastLength.Long).Show();
                return;
            }
            owner.PromptDownload(url, userAgent, contentDisposition, mimetype, contentLength);
        }
    }

    sealed class BrowserChrome : WebChromeClient
    {
        readonly ModBrowserActivity owner;
        public BrowserChrome(ModBrowserActivity owner) => this.owner = owner;

        public override void OnReceivedTitle(WebView view, string title)
        {
            base.OnReceivedTitle(view, title);
            owner.OnPageTitle(title);
        }
    }

    internal const string OpenTranslationsJs = @"(function(){
        function visible(el){
            if(!el || !el.getBoundingClientRect) return false;
            var r=el.getBoundingClientRect();
            if(r.width<=0 || r.height<=0) return false;
            var s=getComputedStyle(el);
            return s.display!=='none' && s.visibility!=='hidden';
        }
        var best=null, bestScore=0;
        var nodes=document.querySelectorAll('a,button,input[type=""button""],[role=""button""],li');
        for(var i=0;i<nodes.length;i++){
            var el=nodes[i];
            if(!visible(el)) continue;
            var text=(el.innerText||el.textContent||el.value||el.getAttribute('aria-label')||el.getAttribute('title')||'').replace(/\s+/g,' ').trim();
            if(!text || text.length>55) continue;
            var low=text.toLowerCase();
            var href=(el.getAttribute('href')||'').toLowerCase();
            var score=0;
            if(href.indexOf('tab=translations')>=0) score+=14;
            if(el.tagName==='BUTTON') score+=5;
            if(low==='translations'||low==='translation'||low==='翻译'||low==='翻訳'||low==='번역'||low==='traducciones') score+=10;
            else if(low.indexOf('translations')===0||low.indexOf('translation')===0||
                    low.indexOf('翻译')===0||low.indexOf('翻訳')===0||low.indexOf('번역')===0||
                    low.indexOf('traducciones')===0) score+=7;
            else if(low.indexOf('translation')>0||low.indexOf('翻译')>0||low.indexOf('翻訳')>0) score+=2;
            if(href.indexOf('/search')>=0||href.indexOf('/tags/')>=0) score-=12;
            if(score>bestScore){bestScore=score;best=el;}
        }
        if(best){best.click();return 'clicked';}
        return 'notfound';
    })();";

    internal const string TranslationTableJs = @"(function(){
        function txt(el){return el && el.innerText ? el.innerText.replace(/\s+/g,' ').trim() : '';}
        var currentMatch = location.pathname.match(/\/mods\/(\d+)/);
        var currentId = currentMatch ? currentMatch[1] : '';
        function isModUrl(href){
            return /\/mods\/\d+(?:[/?#]|$)/i.test(href || '');
        }
        function rowData(row){
            var cells = row.querySelectorAll('td');
            if(cells.length < 2) return null;
            var first = txt(cells[0]);
            if(!first) return null;

            var lang = first;
            var author = '';
            var am = first.match(/(?:Author|作者)\s*[:\-]\s*/i);
            if(am){
                lang = first.substring(0, am.index).trim();
                author = first.substring(am.index + am[0].length).trim();
            }
            if(!lang || lang.length > 60) return null;

            if(!author){
                for(var c=1;c<cells.length;c++){
                    var ct = txt(cells[c]);
                    var m = ct.match(/Author\s*[:\-]\s*(.*)$/i);
                    if(m){ author = m[1].trim(); break; }
                }
            }

            // 真正的翻译 Mod 名称在 Language 后面的单元格里。
            // 不能拿第一列的 Language 链接当名称，否则列表会显示成 French / German。
            var name = '', url = '', nameCell = null, bestLen = 0;
            for(var c=1;c<cells.length;c++){
                var cellText = txt(cells[c]);
                if(!cellText || /^Author\s*[:\-]/i.test(cellText)) continue;
                if(cellText.length > bestLen){
                    bestLen = cellText.length;
                    nameCell = cells[c];
                }
            }
            if(nameCell){
                name = txt(nameCell);
                var anchors = nameCell.querySelectorAll('a[href*=""/mods/""]');
                for(var i=0;i<anchors.length;i++){
                    var href = anchors[i].href || '';
                    var at = txt(anchors[i]);
                    if(isModUrl(href) && at &&
                       (!currentId || href.indexOf('/mods/' + currentId) < 0)){
                        url = href;
                        name = at;
                    }
                }
            }
            if(!name) name = txt(cells[cells.length-1]);
            if(url && !isModUrl(url)) url = '';

            // 有些翻译表格把链接放在别的单元格，或只给名称不给链接；整行再找一次真正的 Mod 链接。
            if(!url){
                var rowLinks = row.querySelectorAll('a[href]');
                for(var rl=0;rl<rowLinks.length;rl++){
                    var rh = rowLinks[rl].href || '';
                    if(!isModUrl(rh)) continue;
                    if(currentId && rh.indexOf('/mods/' + currentId) >= 0) continue;
                    url = rh;
                    if(!name) name = txt(rowLinks[rl]);
                    break;
                }
            }
            if(!name && !url) return null;
            if(!url && name){
                var game = (location.pathname.split('/')[1] || 'stardewvalley');
                url = 'https://www.nexusmods.com/' + game +
                      '/search?keyword=' + encodeURIComponent(name);
            }
            return {language:lang, author:author, name:name, url:url};
        }
        var out = [];
        var tables = document.querySelectorAll('table');
        for(var ti=0;ti<tables.length;ti++){
            var table = tables[ti];
            var head = txt(table).toLowerCase();
            if(head.indexOf('translation') < 0 && head.indexOf('language') < 0) continue;
            var rows = table.querySelectorAll('tr');
            for(var ri=0;ri<rows.length;ri++){
                var data = rowData(rows[ri]);
                if(data) out.push(data);
            }
        }
        if(!out.length){
            var links = document.querySelectorAll('a[href*=""/mods/""]');
            for(var li=0;li<links.length;li++){
                var tr = links[li].closest ? links[li].closest('tr') : null;
                if(!tr) continue;
                var data2 = rowData(tr);
                if(data2) out.push(data2);
            }
        }
        return JSON.stringify(out);
    })();";

}
