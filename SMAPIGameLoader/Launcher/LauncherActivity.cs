using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.AppCompat.App;
using SMAPIGameLoader.Game;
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
    ScreenOrientation = ScreenOrientation.Unspecified, // 跟随系统「自动旋转/方向锁定」设置，与其余页面一致
    // 深色模式、字体缩放、分屏、旋转都自己扛，不重建 Activity：少一次整页重排和闪白。
    ConfigurationChanges = Android.Content.PM.ConfigChanges.Orientation | Android.Content.PM.ConfigChanges.ScreenSize | Android.Content.PM.ConfigChanges.ScreenLayout
        | Android.Content.PM.ConfigChanges.UiMode | Android.Content.PM.ConfigChanges.SmallestScreenSize | Android.Content.PM.ConfigChanges.Density | Android.Content.PM.ConfigChanges.Keyboard | Android.Content.PM.ConfigChanges.KeyboardHidden
)]
public class LauncherActivity : AppCompatActivity
{
    public static LauncherActivity Instance { get; private set; }

    private static bool IsDeviceSupport => IntPtr.Size == 8;

    FrameLayout pageHost;
    MiuNavBar topNav;
    FrameLayout rootShell;
    LauncherPage launcherPage;
    ModManagerPage modManagerPage;
    SaveManagerPage saveManagerPage;
    View currentPage;
    int currentIndex = -1;
    int pageTransitionId;
    bool lastLandscape;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Instance = this;
        try
        {
            OnCreateInternal(savedInstanceState);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("HamioGate", "Fatal OnCreate exception: " + ex);
            try { SlicerMotion.CloseStackImmediate(); SlicerMotion.CloseSheet(); } catch { }
            ShowStartupErrorPage(ex);
        }
    }

    void OnCreateInternal(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Platform.Init(this, savedInstanceState);
        ActivityTool.Init(this);
        // 语言必须在构建任何页面之前确定，所有 UiKit 文本会按当前语言翻译
        LanguageManager.Initialize(this);
        // 主题在构建任何页面之前应用，保证背景、按钮和图标使用同一套配色
        ThemeManager.ApplySaved(this);
        UiKit.ApplyFrostPalette();
        // 横屏沉浸：状态栏隐藏，顶部下滑才临时出现；竖屏保持常驻。
        UiKit.ApplyStatusBarVisibility(this);
        VersionManager.Changed += OnVersionsChanged;
        VersionManager.EnsureInitialized();
        PerfSettings.Load(this);
        FpsSettings.Load(this);
        // SMAPI 4.5.2.6 内核已锁死：清理旧内核备份/导入残留并确保内置内核完好。
        SMAPIInstaller.EnforceLockedCore(this);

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
        UiKit.ApplyFrostPalette();
        UiKit.ApplyStatusBarVisibility(this);
        Window.SetBackgroundDrawable(new FrostWallpaperDrawable(this, false));
        if (rootShell != null) rootShell.Background = new FrostWallpaperDrawable(this, false);
        SMAPIInstaller.QuickVerifyLockedCore(this);
        launcherPage?.OnShown();
        // 从「安装未知应用」授权页返回时自动继续安装更新包
        try { UpdateManager.OnHostResume(this); }
        catch (Exception ex) { Console.WriteLine("update resume err: " + ex); }
        try { AnnouncementManager.OnHostResume(this); }
        catch (Exception ex) { Console.WriteLine("announcement resume err: " + ex); }
    }

    void ContinueStartup()
    {
        if (IsFinishing)
            return;

        //ready
        var root = BuildShell();
        SetupWhiteTheme();
        SplashOverlay.ShowOnce(this, root, () =>
        {
            // 开屏动画结束后检查并弹出服务器公告
            try { AnnouncementManager.ShowAfterSplash(this); }
            catch (Exception ex) { Console.WriteLine("announcement start err: " + ex); }
        });

        //run utils scripts
        ProcessAdbExtras();
    }

    FrameLayout BuildShell()
    {
        bool landscape = UiKit.IsLandscape(this);
        lastLandscape = landscape;
        UiKit.ApplyFrostPalette();
        try { SMAPIGameLoader.Ai.AiConfigStore.EnsureInit(); } catch { }

        var root = new FrameLayout(this);
        root.Background = new FrostWallpaperDrawable(this, false);
        rootShell = root;

        pageHost = new FrameLayout(this);
        pageHost.SetBackgroundColor(Color.Transparent);
        int navBarInset = UiKit.NavigationBarHeight(this);
        if (landscape)
        {
            // 横屏左侧 76dp 胶囊栏 leftMargin=20 -> 右缘 96dp，内容从 112dp 起，互不遮挡。
            // 上下 padding 必须为 0：横屏已隐藏系统状态栏/导航条，pageHost 上下 padding 会把子页面的
            // ScrollView/ListView 限制在屏幕内部的 padding 盒里，在顶部 6dp、底部 navBarInset 处硬切，
            // 形成“看不见的遮挡”。顶部/底部安全间距由各页面可滚动内容自己的 padding 承担。
            pageHost.SetPadding(UiKit.Dp(this, 112), 0, UiKit.Dp(this, 14), 0);
        }
        else
        {
            // 竖屏：pageHost 铺满全屏，不在上下留 padding。
            // pageHost 的 padding 会连带 clipToPadding 把滚动内容在状态栏下沿 / 胶囊导航上方硬切出一条
            // “看不见的遮挡”；状态栏与底部胶囊导航的安全间距改由各页面在可滚动内容里自己留，
            // 内容即可穿过透明状态栏与悬浮导航条下方滚动。
            pageHost.SetPadding(0, 0, 0, 0);
        }
        root.AddView(pageHost, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        SlicerMotion.BaseContentView = pageHost;

        currentPage = null;
        currentIndex = -1;
        launcherPage = null;
        modManagerPage = null;
        saveManagerPage = null;
        EnsurePage(0);

        // MiuShell 胶囊导航：竖屏底部居中、横屏左侧悬浮
        topNav = new MiuNavBar(this, 0);
        topNav.TabRequested += index => SwitchPage(index, true);

        int screenW = Resources.DisplayMetrics.WidthPixels;
        int screenH = Resources.DisplayMetrics.HeightPixels;
        if (landscape)
        {
            int navH = Math.Max(UiKit.Dp(this, 232),
                Math.Min(UiKit.Dp(this, 340), (int)(screenH * 0.78f)));
            var navLp = new FrameLayout.LayoutParams(UiKit.Dp(this, 76), navH);
            navLp.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
            navLp.LeftMargin = UiKit.Dp(this, 20);
            root.AddView(topNav, navLp);
        }
        else
        {
            int navW = Math.Min(screenW - UiKit.Dp(this, 48), UiKit.Dp(this, 420));
            var navLp = new FrameLayout.LayoutParams(navW, UiKit.Dp(this, 68));
            navLp.Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal;
            navLp.BottomMargin = navBarInset + UiKit.Dp(this, 14);
            root.AddView(topNav, navLp);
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

    /// <summary>页面懒加载：第一次切到某一页时才构建它的 View 树并做一次初始化扫描。</summary>
    View EnsurePage(int index)
    {
        if (index == 1)
        {
            if (modManagerPage == null)
            {
                modManagerPage = new ModManagerPage(this);
                AddPage(modManagerPage);
            }
            return modManagerPage;
        }

        if (index == 2)
        {
            if (saveManagerPage == null)
            {
                saveManagerPage = new SaveManagerPage(this);
                AddPage(saveManagerPage);
            }
            return saveManagerPage;
        }

        if (launcherPage == null)
        {
            launcherPage = new LauncherPage(this);
            AddPage(launcherPage);
            launcherPage.OnShown();
        }
        return launcherPage;
    }

    public void SwitchToTab(int index) => SwitchPage(index, true);

    void SwitchPage(int index, bool animate)
    {
        if (index == currentIndex)
            return;

        View target;
        try
        {
            target = EnsurePage(index);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("HamioGate", "EnsurePage(" + index + ") failed: " + ex);
            index = 0;
            target = launcherPage ?? EnsurePage(0);
        }
        View previous = currentPage;
        var transitionId = ++pageTransitionId;
        var ease = new PathInterpolator(0.22f, 1f, 0.36f, 1f);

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

        topNav?.SetSelected(index, animate);

        currentPage = target;
        currentIndex = index;
        target.Visibility = ViewStates.Visible;
        target.BringToFront();
        topNav?.BringToFront();
        target.Animate().Cancel();

        if (animate)
        {
            if (previous != null)
            {
                previous.Animate().Cancel();
                previous.Animate()
                    .Alpha(0f)
                    .SetDuration(170)
                    .SetInterpolator(ease)
                    .Start();
                previous.PostDelayed(() =>
                {
                    if (transitionId != pageTransitionId || previous == currentPage) return;
                    previous.Visibility = ViewStates.Gone;
                    previous.Alpha = 1f;
                    previous.ScaleX = 1f;
                    previous.ScaleY = 1f;
                    previous.TranslationX = 0f;
                    previous.TranslationY = 0f;
                }, 190);
            }

            target.Alpha = 0f;
            target.ScaleX = 0.992f;
            target.ScaleY = 0.992f;
            target.TranslationX = 0f;
            target.TranslationY = 0f;
            target.Animate()
                .Alpha(1f)
                .ScaleX(1f)
                .ScaleY(1f)
                .SetDuration(240)
                .SetInterpolator(ease)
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

        if (index == 1) modManagerPage?.OnShown();
        else if (index == 2) saveManagerPage?.OnShown();
        else launcherPage?.OnShown();
    }


    void ShowStartupErrorPage(Exception ex)
    {
        string detail = ex.GetType().FullName + ": " + ex.Message + "\n\n" + ex.StackTrace;
        try
        {
            var dir = GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir.AbsolutePath;
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "hamio_startup_error.log"), detail);
        }
        catch { }

        var rootView = new FrameLayout(this);
        rootView.SetBackgroundColor(Color.Rgb(250, 253, 255));
        rootView.SetPadding(UiKit.Dp(this, 24), UiKit.StatusBarHeight(this) + UiKit.Dp(this, 32), UiKit.Dp(this, 24), UiKit.Dp(this, 24));

        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var title = UiKit.Text(this, "界面加载遇到问题（未闪退保护）", 18f, Color.Rgb(20, 22, 26), true);
        box.AddView(title);

        var tip = UiKit.Text(this, "点下方按钮复制错误详情发给我，可以直接定位修复。", 13f, Color.Rgb(100, 116, 139), false);
        tip.SetPadding(0, UiKit.Dp(this, 10), 0, UiKit.Dp(this, 14));
        box.AddView(tip);

        var copyBtn = UiKit.PrimaryButton(this, "复制错误详情", 48f);
        copyBtn.Gravity = GravityFlags.Center;
        copyBtn.Click += (s, e) =>
        {
            try
            {
                var cm = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
                cm.PrimaryClip = Android.Content.ClipData.NewPlainText("HamioGate Error", detail);
                Toast.MakeText(this, "已复制错误详情", ToastLength.Short)?.Show();
            }
            catch { }
        };
        box.AddView(copyBtn);

        var backBtn = UiKit.Text(this, "返回主菜单重试", 14f, UiKit.Accent, true);
        backBtn.Gravity = GravityFlags.Center;
        backBtn.SetPadding(0, UiKit.Dp(this, 18), 0, UiKit.Dp(this, 10));
        backBtn.Clickable = true;
        backBtn.Click += (s, e) =>
        {
            try { Recreate(); } catch { Finish(); }
        };
        box.AddView(backBtn);

        var scroll = new ScrollView(this);
        var errTv = UiKit.Text(this, detail, 11f, Color.Rgb(90, 100, 116), false);
        errTv.SetTextIsSelectable(true);
        scroll.AddView(errTv);
        var slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);
        slp.TopMargin = UiKit.Dp(this, 10);
        box.AddView(scroll, slp);

        rootView.AddView(box, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        try { SetContentView(rootView); } catch { }
    }

    private void SetupWhiteTheme()
    {
        Window.SetStatusBarColor(Color.Transparent);
        Window.SetNavigationBarColor(UiKit.IsLandscape(this) ? Color.Transparent : UiKit.Bg);
        AndroidX.Core.View.WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var insets = AndroidX.Core.View.WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (insets != null)
        {
            insets.AppearanceLightStatusBars = true;
            insets.AppearanceLightNavigationBars = true;
        }
        Window.SetBackgroundDrawable(new FrostWallpaperDrawable(this, false));
        UiKit.ApplyStatusBarVisibility(this);
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        bool nowLandscape = UiKit.IsLandscape(this);
        if (nowLandscape != lastLandscape && rootShell != null)
        {
            SlicerMotion.CloseStackImmediate();
            SlicerMotion.CloseSheet();
            BuildShell();
            SetupWhiteTheme();
        }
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
        if (SlicerMotion.HandleActiveBack()) return;
        if (currentIndex == 0 && launcherPage != null && launcherPage.CollapseQuickGridIfOpen()) return;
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
        SlicerMotion.ResetHomeTransforms();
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
