using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.AppCompat.App;
using SMAPIGameLoader.Pages;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Launcher;

[Activity(
    Label = "HamioGate",
    MainLauncher = true,
    Theme = "@style/AppTheme",
    AlwaysRetainTaskState = true,
    LaunchMode = LaunchMode.SingleTask,
    ScreenOrientation = ScreenOrientation.FullSensor
)]
public class LauncherActivity : AppCompatActivity
{
    public static LauncherActivity Instance { get; private set; }

    private static bool IsDeviceSupport => IntPtr.Size == 8;

    FrameLayout pageHost;
    SegmentedBar navBar;
    VerticalNavBar navRail;
    LauncherPage launcherPage;
    ModManagerPage modManagerPage;
    SaveManagerPage saveManagerPage;
    View currentPage;
    int currentIndex = -1;
    int pageTransitionId;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Instance = this;
        base.OnCreate(savedInstanceState);

        Platform.Init(this, savedInstanceState);
        ActivityTool.Init(this);
        // 语言必须在构建任何页面之前确定，所有 UiKit 文本会按当前语言翻译
        LanguageManager.Initialize(this);
        // 主题在构建任何页面之前应用，保证背景、按钮和图标使用同一套配色
        ThemeManager.ApplySaved(this);
        // 横屏沉浸：状态栏隐藏，顶部下滑才临时出现；竖屏保持常驻。
        UiKit.ApplyStatusBarVisibility(this);
        VersionManager.Changed += OnVersionsChanged;
        VersionManager.EnsureInitialized();

        //assert
        AssertRequirement();
        if (IsFinishing)
            return;

        // 直装分支：首次启动先把内置整合包落到默认版本，再构建主界面
        if (BundledDefaultInstaller.ShouldInstall(this))
        {
            BundledDefaultInstaller.InstallWithUi(this, ContinueStartup);
            return;
        }

        ContinueStartup();
    }

    protected override void OnResume()
    {
        base.OnResume();
        UiKit.ApplyStatusBarVisibility(this);
    }

    void ContinueStartup()
    {
        if (IsFinishing)
            return;

        //ready
        var root = BuildShell();
        SetupWhiteTheme();
        SplashOverlay.ShowOnce(this, root);

        //run utils scripts
        ProcessAdbExtras();
    }

    FrameLayout BuildShell()
    {
        var landscape = UiKit.IsLandscape(this);
        var root = new FrameLayout(this);
        // 根布局不再单独铺一层图片背景：自定义图片只由 Window 背景层绘制，
        // 根布局和页面层保持透明，彻底避免状态栏区域与内容区各裁一次图。
        root.Background = UiKit.PageBackground(this);

        pageHost = new FrameLayout(this);
        pageHost.SetBackgroundColor(Color.Transparent);
        var navInset = UiKit.NavigationBarHeight(this);
        // 横屏状态栏已经隐藏，不再给页面留 24dp 的状态栏顶距；
        // 否则标题会被白白压低，底部也会把最后一排方卡顶到手势条上。
        var statusInset = landscape ? 0 : UiKit.StatusBarHeight(this);

        if (landscape)
        {
            // 左侧竖向导航 + 右侧内容区；内容左侧避开导航栏
            // 系统栏横屏已隐藏，底部不再额外加安全距；内容铺到底，
            // 由各页面的滚动容器自己控制最后一项的可见位置。
            pageHost.SetPadding(UiKit.Dp(this, 102), statusInset,
                UiKit.Dp(this, 18), UiKit.Dp(this, 4));
        }
        else
        {
            pageHost.SetPadding(0, statusInset, 0, 0);
        }

        // 自定义壁纸时，页头文字和状态栏都直接压在照片上；
        // 在页面层后面垫一道很轻的顶部柔白渐隐，标题和状态栏图标才有稳定对比度。
        if (ThemeManager.HasCustomBackground)
        {
            var headerScrim = new View(this);
            headerScrim.Background = UiKit.HeaderScrim(this, 148f);
            headerScrim.Clickable = false;
            headerScrim.Focusable = false;
            headerScrim.ImportantForAccessibility = ImportantForAccessibility.No;
            root.AddView(headerScrim, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 148)));
        }

        root.AddView(pageHost, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        launcherPage = new LauncherPage(this);
        modManagerPage = new ModManagerPage(this);
        saveManagerPage = new SaveManagerPage(this);

        AddPage(launcherPage);
        AddPage(modManagerPage);
        AddPage(saveManagerPage);

        // 只在启动时预加载一次。切 Tab 时不再重新扫描，避免每次切换都闪一下；
        // 之后由用户点刷新、安装/删除模组或切换 SMAPI 版本触发更新。
        launcherPage.OnShown();
        modManagerPage.OnShown();
        saveManagerPage.OnShown();

        if (landscape)
        {
            navRail = new VerticalNavBar(this, new[] { "启动", "模组", "存档" },
                new[] { Resource.Drawable.ic_nav_launch, Resource.Drawable.ic_nav_mods,
                    Resource.Drawable.ic_nav_saves });
            navRail.Elevation = 0f;
            navRail.Background = null;
            var railShell = new FrameLayout(this);
            railShell.Background = NavGlassBackground(28f);
            railShell.Elevation = UiKit.Dp(this, 8);
            railShell.AddView(navRail, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            var railLp = new FrameLayout.LayoutParams(
                UiKit.Dp(this, 76), ViewGroup.LayoutParams.MatchParent);
            railLp.Gravity = GravityFlags.Left;
            railLp.LeftMargin = UiKit.Dp(this, 12);
            railLp.TopMargin = statusInset + UiKit.Dp(this, 8);
            // 导航栏已隐藏，左侧导轨直接贴到底部，不再留 navInset 空白。
            railLp.BottomMargin = UiKit.Dp(this, 10);
            root.AddView(railShell, railLp);
            navRail.SelectionChanged += index => SwitchPage(index, true);
        }
        else
        {
            navBar = new SegmentedBar(this, new[] { "启动", "模组", "存档" }, 56f, 11f,
                new[] { Resource.Drawable.ic_nav_launch, Resource.Drawable.ic_nav_mods,
                    Resource.Drawable.ic_nav_saves }, true);
            navBar.Elevation = 0f;
            navBar.UseGlass(Color.Argb(246, 255, 255, 255),
                Color.Argb(220, 255, 255, 255));
            var navShell = new FrameLayout(this);
            navShell.Background = NavGlassBackground(28f);
            navShell.Elevation = UiKit.Dp(this, 8);
            navShell.AddView(navBar, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            var navLp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 56));
            navLp.Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal;
            navLp.LeftMargin = UiKit.Dp(this, 16);
            navLp.RightMargin = UiKit.Dp(this, 16);
            navLp.BottomMargin = UiKit.Dp(this, 10) + navInset;
            root.AddView(navShell, navLp);
            navBar.SelectionChanged += index => SwitchPage(index, true);
        }

        SetContentView(root);
        SwitchPage(0, false);
        return root;
    }

    void AddPage(View page)
    {
        page.Visibility = ViewStates.Gone;
        pageHost.AddView(page, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    void SwitchPage(int index, bool animate)
    {
        if (index == currentIndex)
            return;

        View target = index switch
        {
            0 => launcherPage,
            1 => modManagerPage,
            2 => saveManagerPage,
            _ => launcherPage,
        };

        var previous = currentPage;
        var transitionId = ++pageTransitionId;

        // 快速连点导航时，先把不属于本轮起终点的页面彻底隐藏，避免透明页拦截触摸。
        foreach (var page in new View[] { launcherPage, modManagerPage, saveManagerPage })
        {
            if (page == null || page == previous || page == target)
                continue;
            page.Animate().Cancel();
            page.Visibility = ViewStates.Gone;
            page.Alpha = 1f;
            page.TranslationX = 0f;
            page.TranslationY = 0f;
            page.ScaleX = 1f;
            page.ScaleY = 1f;
        }

        if (previous != null)
        {
            previous.Animate().Cancel();
            previous.TranslationX = 0f;
            previous.TranslationY = 0f;
            previous.ScaleX = 1f;
            previous.ScaleY = 1f;
            if (animate)
            {
                // 启动 / 模组 / 存档只做隐现交叉淡入淡出，不再向上浮现。
                previous.Animate()
                    .Alpha(0f)
                    .SetDuration(180)
                    .SetInterpolator(new PathInterpolator(0.4f, 0f, 1f, 1f))
                    .Start();
                previous.PostDelayed(() =>
                {
                    // 快速连点导航时只让本轮真正离开的页面隐藏
                    if (transitionId != pageTransitionId || previous == currentPage)
                        return;
                    previous.Visibility = ViewStates.Gone;
                    previous.Alpha = 1f;
                    previous.TranslationX = 0f;
                    previous.TranslationY = 0f;
                    previous.ScaleX = 1f;
                    previous.ScaleY = 1f;
                }, 200);
            }
            else
            {
                previous.Visibility = ViewStates.Gone;
                previous.Alpha = 1f;
                previous.TranslationX = 0f;
                previous.TranslationY = 0f;
                previous.ScaleX = 1f;
                previous.ScaleY = 1f;
            }
        }

        currentPage = target;
        currentIndex = index;
        navBar?.SetSelected(index, animate);
        navRail?.SetSelected(index);
        target.Visibility = ViewStates.Visible;
        target.Animate().Cancel();
        if (animate)
        {
            target.Alpha = 0f;
            target.TranslationX = 0f;
            target.TranslationY = 0f;
            target.ScaleX = 1f;
            target.ScaleY = 1f;
            target.Animate()
                .Alpha(1f)
                .SetDuration(240)
                .SetInterpolator(new PathInterpolator(0.22f, 1f, 0.36f, 1f))
                .Start();
        }
        else
        {
            target.Alpha = 1f;
            target.TranslationX = 0f;
            target.TranslationY = 0f;
            target.ScaleX = 1f;
            target.ScaleY = 1f;
        }

        // 切页只做视觉过渡，不再自动扫描 Mods/Saves。
        // 用户手动点“刷新”或版本真正切换时再重新读取，避免每次切 Tab 都闪一下加载态。

        // 用户实测：切到“模组/存档”后玻璃偶尔保留上一页的采样结果。
        // 页面落位后主动丢一次底图缓存并重建，所有已挂载的玻璃面板会跟着重建 shader。
        if (animate)
        {
            var refreshId = transitionId;
            target.PostDelayed(() =>
            {
                if (refreshId != pageTransitionId || IsFinishing)
                    return;
                if (!ThemeManager.LiquidGlassEnabled)
                    return;

                LiquidBackdrop.Invalidate();
                LiquidBackdrop.Ensure(this);
                target.Invalidate();
                pageHost?.Invalidate();
            }, 320);
        }
    }

    Android.Graphics.Drawables.Drawable NavGlassBackground(float radiusDp)
    {
        // 导航栏不再使用采样壁纸的 LiquidGlassPanel：它会把底下的列表 UI 整块盖掉。
        // 这里用低透明度白色 + 发丝边，让真正的页面内容直接透出来；关闭玻璃时回到白色胶囊。
        return ThemeManager.LiquidGlassEnabled
            ? UiKit.RoundRect(this, Color.Argb(198, 255, 255, 255), radiusDp,
                Color.Argb(226, 255, 255, 255), 1f)
            : UiKit.RoundRect(this, UiKit.CardBg, radiusDp, UiKit.Stroke, 1f);
    }

    private void SetupWhiteTheme()
    {
        Window.SetStatusBarColor(Color.Transparent);        Window.SetNavigationBarColor(Color.Transparent);
        // 让页面背景延伸到状态栏后面；内容本身仍通过 pageHost 的顶部 padding 避开状态栏
        AndroidX.Core.View.WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var insets = AndroidX.Core.View.WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (insets != null)
        {
            insets.AppearanceLightStatusBars = true;
            insets.AppearanceLightNavigationBars = true;
        }

        // 窗口背景也铺同一张全屏图，防止根布局边界和状态栏区域出现任何接缝。
        Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));
    }

    /// <summary>
    ///     Receive argument launch activity
    /// </summary>
    private void ProcessAdbExtras()
    {
        if (AdbExtraTool.IsClickStartGame(this))
        {
            OnClickStartGame();
        }
    }

    private static bool AssetGameVerify()
    {
        try
        {
            if (StardewApkTool.IsInstalled == false)
            {
                var currentPackage = StardewApkTool.CurrentPackageInfo;
                if (currentPackage != null)
                    switch (currentPackage.PackageName)
                    {
                        case StardewApkTool.GamePlayStorePackageName:
                            ToastNotifyTool.Notify(LanguageManager.T("Please Download Game From Play Store"));
                            break;
                        case StardewApkTool.GameGalaxyStorePackageName:
                            ToastNotifyTool.Notify(LanguageManager.T("Please Download Game From Galaxy Store"));
                            break;
                    }
                else
                    ToastNotifyTool.Notify(LanguageManager.T("Please Download Game From Play Store Or Galaxy Store"));

                return false;
            }
        }
        catch (Exception ex)
        {
            ToastNotifyTool.Notify(LanguageManager.T("err;") + ex);
            return false;
        }

        return true;
    }

    private void AssertRequirement()
    {
        //check if 32bit not support
        if (IsDeviceSupport is false)
        {
            ToastNotifyTool.Notify(LanguageManager.T("Not support on device 32bit"));
            Finish();
            return;
        }

        //Assert Game Requirement
        if (AssetGameVerify() == false)
        {
            Finish();
            return;
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (ThemePickerDialog.HandleActivityResult(requestCode, resultCode, data))
            return;

        if (ExportDestinationTool.HandleActivityResult(this, requestCode, resultCode, data))
            return;

        if (modManagerPage != null)
            modManagerPage.HandleActivityResult(requestCode, (int)resultCode, data);
        if (saveManagerPage != null)
            saveManagerPage.HandleActivityResult(requestCode, (int)resultCode, data);
    }

    public override void OnBackPressed()
    {
        if (BundledDefaultInstaller.IsInstalling)
            return;
        if (currentIndex > 0)
        {
            SwitchPage(0, true);
            return;
        }
        base.OnBackPressed();
    }

    protected override void OnDestroy()
    {
        VersionManager.Changed -= OnVersionsChanged;
        base.OnDestroy();
    }

    void OnVersionsChanged()
    {
        RunOnUiThread(() =>
        {
            if (IsFinishing)
                return;

            launcherPage?.UpdateVersionLabel();
            modManagerPage?.OnVersionChanged();
            saveManagerPage?.OnVersionChanged();
        });
    }

    public void OnClickStartGame()
    {
        Console.WriteLine("On click start game");
        EntryGame.LaunchGameActivity(this);
        Console.WriteLine("done continue UI runner");
    }
}
