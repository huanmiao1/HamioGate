using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Net.Http;
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// HarvestGate 社区（https://huanmiao.my-place.us/）。
/// 走系统 WebView：网页端已适配手机、帖子详情支持嵌套评论，原生重写反而会丢功能。
/// 登录态由 WebView 的 Cookie / DOM Storage 持久化（应用私有目录，不落明文密码），
/// 因此杀掉进程重开仍在登录状态；应用层不保存任何账号密码。
/// </summary>
[Activity(
    Label = "HarvestGate 社区",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden,
    Exported = false
)]
public class CommunityActivity : AppCompatActivity
{
    public const string HomeUrl = "https://huanmiao.my-place.us/";
    const string HomeHost = "huanmiao.my-place.us";
    const string PrefLastUrl = "hamiogate.community.last_url";
    const int RequestFile = 7101;

    PullWebView webView;
    LinearLayout root;
    FrameLayout contentHost;
    ProgressBar progress;
    TextView titleView;
    LinearLayout errorView;
    TextView errorText;
    IValueCallback pendingFileCallback;
    bool pageFailed;
    string currentUrl = HomeUrl;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ThemeManager.ApplySaved(this);
        if (UiKit.IsLandscape(this))
        {
            Window.SetStatusBarColor(Color.Transparent);
            WindowCompat.SetDecorFitsSystemWindows(Window, false);
        }
        UiKit.ApplyStatusBarVisibility(this);
        BuildUi();
        RestoreUrl();
    }

    void BuildUi()
    {
        root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetBackgroundColor(UiKit.Bg);
        SetContentView(root);

        // 顶栏
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        // Android 15 对 targetSdk 35 强制 edge-to-edge，社区页之前没有吃状态栏高度，
        // 顶栏返回键会压到时间和信号上；旧系统内容本来就在状态栏下方，不能重复加。
        // 横屏状态栏隐藏；竖屏 Android 15 才需要额外避让。
        var statusInset = !UiKit.IsLandscape(this) && (int)Build.VERSION.SdkInt >= 35
            ? Math.Max(UiKit.StatusBarHeight(this), Dp(24))
            : 0;
        bar.SetPadding(Dp(8), statusInset + Dp(2), Dp(8), Dp(2));
        bar.SetBackgroundColor(UiKit.Bg);
        root.AddView(bar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var back = new ImageView(this);
        back.SetImageResource(Resource.Drawable.ic_action_back);
        back.SetColorFilter(UiKit.TextMain, PorterDuff.Mode.SrcIn);
        back.SetPadding(Dp(10), Dp(10), Dp(10), Dp(10));
        back.Clickable = true;
        back.Click += (s, e) => GoBackOrFinish();
        bar.AddView(back, new LinearLayout.LayoutParams(Dp(38), Dp(38)));

        titleView = NexusStyle.Text(this, "HarvestGate 社区", 15f, UiKit.TextMain, true);
        titleView.SetSingleLine(true);
        titleView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var titleLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = Dp(4);
        bar.AddView(titleView, titleLp);

        var refresh = new ImageView(this);
        refresh.SetImageResource(Resource.Drawable.ic_nexus_refresh);
        refresh.SetColorFilter(UiKit.Accent, PorterDuff.Mode.SrcIn);
        refresh.SetPadding(Dp(10), Dp(10), Dp(10), Dp(10));
        refresh.Clickable = true;
        refresh.Click += (s, e) => Reload();
        bar.AddView(refresh, new LinearLayout.LayoutParams(Dp(38), Dp(38)));

        // 进度条
        progress = new ProgressBar(this, null, Android.Resource.Attribute.ProgressBarStyleHorizontal);
        progress.Max = 100;
        progress.Visibility = ViewStates.Gone;
        progress.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(UiKit.Accent);
        root.AddView(progress, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(2)));

        contentHost = new FrameLayout(this);
        root.AddView(contentHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        webView = new PullWebView(this) { OnPullRefresh = Reload };
        webView.SetBackgroundColor(UiKit.Bg);
        webView.OverScrollMode = OverScrollMode.Never;
        webView.VerticalScrollBarEnabled = false;

        var settings = webView.Settings;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.DatabaseEnabled = true;
        settings.SetSupportZoom(false);
        settings.BuiltInZoomControls = false;
        settings.DisplayZoomControls = false;
        settings.LoadWithOverviewMode = true;
        settings.UseWideViewPort = true;
        settings.SetSupportMultipleWindows(false);
        settings.MixedContentMode = MixedContentHandling.NeverAllow;
        settings.CacheMode = CacheModes.Default;
        settings.MediaPlaybackRequiresUserGesture = true;
        settings.UserAgentString = settings.UserAgentString + " HamioGate";

        var cookie = CookieManager.Instance;
        cookie.SetAcceptCookie(true);
        cookie.SetAcceptThirdPartyCookies(webView, true);

        webView.SetWebViewClient(new CommunityClient(this));
        webView.SetWebChromeClient(new CommunityChrome(this));

        contentHost.AddView(webView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 断网 / 超时 / HTTP 错误的兜底层
        errorView = new LinearLayout(this) { Orientation = Orientation.Vertical };
        errorView.SetGravity(GravityFlags.Center);
        errorView.SetPadding(Dp(32), Dp(32), Dp(32), Dp(32));
        errorView.SetBackgroundColor(UiKit.Bg);
        errorView.Visibility = ViewStates.Gone;

        errorText = NexusStyle.Text(this, "", 12f, UiKit.TextGray);
        errorText.Gravity = GravityFlags.Center;
        errorText.SetLineSpacing(0f, 1.4f);
        errorView.AddView(errorText);

        var retry = NexusStyle.GreenButton(this, "重新加载", 44f);
        retry.Click += (s, e) => Reload();
        var retryLp = new LinearLayout.LayoutParams(Dp(180), Dp(44));
        retryLp.TopMargin = Dp(16);
        errorView.AddView(retry, retryLp);
        contentHost.AddView(errorView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    void RestoreUrl()
    {
        string last = null;
        try { last = GetSharedPreferences("hamiogate", FileCreationMode.Private)?.GetString(PrefLastUrl, null); }
        catch { }
        Load(last ?? HomeUrl);
    }

    void Load(string url)
    {
        pageFailed = false;
        errorView.Visibility = ViewStates.Gone;
        webView.Visibility = ViewStates.Visible;
        webView.LoadUrl(Normalize(url));
    }

    void Reload()
    {
        if (pageFailed)
            Load(string.IsNullOrWhiteSpace(currentUrl) ? HomeUrl : currentUrl);
        else
            webView.Reload();
    }

    static string Normalize(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return HomeUrl;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return "https://" + url.Substring(7);
        if (!url.Contains("://")) return HomeUrl;
        return url;
    }

    void ShowError(string message)
    {
        pageFailed = true;
        errorText.Text = message;
        errorView.Visibility = ViewStates.Visible;
        webView.Visibility = ViewStates.Invisible;
        progress.Visibility = ViewStates.Gone;
    }

    void GoBackOrFinish()
    {
        // 社区顶栏的返回键是“退出社区”，不再回退 WebView 历史。
        // 这样在帖子/搜索/个人页里点返回，都直接回到 HamioGate 主界面。
        UiKit.FinishWithTransition(this);
    }

    public override void OnBackPressed()
    {
        // 系统返回键也遵循同一规则，避免退回到社区里的上一个页面。
        UiKit.FinishWithTransition(this);
    }

    protected override void OnPause()
    {
        base.OnPause();
        try { CookieManager.Instance.Flush(); } catch { }
        try
        {
            GetSharedPreferences("hamiogate", FileCreationMode.Private)
                .Edit().PutString(PrefLastUrl, currentUrl).Apply();
        }
        catch { }
    }

    protected override void OnResume()
    {
        base.OnResume();
        UiKit.ApplyStatusBarVisibility(this);
        try { CookieManager.Instance.Flush(); } catch { }
    }

    protected override void OnDestroy()
    {
        try
        {
            if (webView != null)
            {
                contentHost.RemoveView(webView);
                webView.StopLoading();
                webView.SetWebChromeClient(null);
                webView.SetWebViewClient(null);
                webView.Destroy();
                webView = null;
            }
        }
        catch { }
        base.OnDestroy();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        if (requestCode == RequestFile)
        {
            if (pendingFileCallback != null)
            {
                Java.Lang.Object[] results = null;
                if (resultCode == Result.Ok && data != null)
                {
                    if (data.ClipData != null && data.ClipData.ItemCount > 0)
                    {
                        var items = new List<Java.Lang.Object>();
                        for (var i = 0; i < data.ClipData.ItemCount; i++)
                        {
                            var uri = data.ClipData.GetItemAt(i)?.Uri;
                            if (uri != null) items.Add(uri);
                        }
                        results = items.ToArray();
                    }
                    else if (data.Data != null)
                    {
                        results = new Java.Lang.Object[] { data.Data };
                    }
                }
                pendingFileCallback.OnReceiveValue(results);
                pendingFileCallback = null;
            }
            return;
        }
        base.OnActivityResult(requestCode, resultCode, data);
    }

    int Dp(int value) => UiKit.Dp(this, value);

    sealed class CommunityClient : WebViewClient
    {
        readonly CommunityActivity host;

        public CommunityClient(CommunityActivity host) => this.host = host;

        public override bool ShouldOverrideUrlLoading(WebView view, IWebResourceRequest request)
        {
            var url = request?.Url?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(url)) return false;

            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                view.LoadUrl("https://" + url.Substring(7));
                return true;
            }

            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                var uri = Android.Net.Uri.Parse(url);
                if (string.Equals(uri?.Host ?? "", HomeHost, StringComparison.OrdinalIgnoreCase))
                    return false;

                OpenExternal(url);
                return true;
            }

            // mailto / tel / 其他 scheme 交给系统
            try
            {
                var intent = Intent.ParseUri(url, IntentUriType.None);
                intent.AddFlags(ActivityFlags.NewTask);
                host.StartActivity(intent);
            }
            catch { }
            return true;
        }

        void OpenExternal(string url)
        {
            try
            {
                var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(url));
                intent.AddFlags(ActivityFlags.NewTask);
                host.StartActivity(intent);
            }
            catch { }
        }

        public override void OnPageStarted(WebView view, string url, Bitmap favicon)
        {
            base.OnPageStarted(view, url, favicon);
            host.currentUrl = url;
            host.progress.Visibility = ViewStates.Visible;
        }

        public override void OnPageFinished(WebView view, string url)
        {
            base.OnPageFinished(view, url);
            host.progress.Visibility = ViewStates.Gone;
            host.currentUrl = url;
            try { CookieManager.Instance.Flush(); } catch { }
            if (view.Title is string title && !string.IsNullOrWhiteSpace(title))
                host.titleView.Text = title;
        }

        public override void OnReceivedError(WebView view, IWebResourceRequest request, WebResourceError error)
        {
            base.OnReceivedError(view, request, error);
            if (request?.IsForMainFrame == true)
            {
                host.ShowError("连不上社区（" + (error?.DescriptionFormatted?.ToString() ?? "网络错误") +
                               "）。\n检查网络后点“重新加载”。");
            }
        }

        public override void OnReceivedHttpError(WebView view, IWebResourceRequest request, WebResourceResponse errorResponse)
        {
            base.OnReceivedHttpError(view, request, errorResponse);
            if (request?.IsForMainFrame != true) return;

            var code = errorResponse?.StatusCode ?? 0;
            if (code == 401)
                host.ShowError("登录已过期（401）。\n点“重新加载”回到社区首页重新登录。");
            else if (code == 403)
                host.ShowError("没有权限访问（403）。\n可能是账号被限制，或该页面需要更高权限。");
            else if (code == 429)
                host.ShowError("操作太频繁（429）。\n等几分钟再点“重新加载”。");
        }
    }

    sealed class CommunityChrome : WebChromeClient
    {
        readonly CommunityActivity host;

        public CommunityChrome(CommunityActivity host) => this.host = host;

        public override void OnProgressChanged(WebView view, int newProgress)
        {
            base.OnProgressChanged(view, newProgress);
            host.progress.Progress = newProgress;
            host.progress.Visibility = newProgress >= 100 ? ViewStates.Gone : ViewStates.Visible;
        }

        public override bool OnShowFileChooser(WebView webView, IValueCallback filePathCallback,
            FileChooserParams fileChooserParams)
        {
            host.pendingFileCallback = filePathCallback;
            try
            {
                var intent = fileChooserParams?.CreateIntent();
                if (intent == null)
                {
                    intent = new Intent(Intent.ActionGetContent);
                    intent.AddCategory(Intent.CategoryOpenable);
                    intent.SetType("*/*");
                }
                host.StartActivityForResult(intent, RequestFile);
                return true;
            }
            catch
            {
                host.pendingFileCallback = null;
                return false;
            }
        }
    }

    /// <summary>无第三方依赖的下拉刷新：只在页面已在顶部且手指下拉超过阈值时触发。</summary>
    sealed class PullWebView : WebView
    {
        public Action OnPullRefresh;
        float downY;
        bool tracking;

        public PullWebView(Context context) : base(context) { }

        public override bool OnTouchEvent(MotionEvent e)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    downY = e.RawY;
                    tracking = ScrollY == 0;
                    break;
                case MotionEventActions.Up:
                    if (tracking && ScrollY == 0 && e.RawY - downY > 180)
                        OnPullRefresh?.Invoke();
                    tracking = false;
                    break;
                case MotionEventActions.Cancel:
                    tracking = false;
                    break;
            }
            return base.OnTouchEvent(e);
        }
    }
}
