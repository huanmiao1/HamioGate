using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using HarmonyLib;
using Java.Util;
using Microsoft.Xna.Framework;
using SMAPIGameLoader.Game;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using SMAPIGameLoader.Tool;
using StardewValley;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace SMAPIGameLoader;

[Activity(
    Label = "@string/app_name",
    Icon = "@drawable/icon",
    Theme = "@style/Theme.Splash",
    AlwaysRetainTaskState = true,
    LaunchMode = LaunchMode.SingleInstance,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = (ConfigChanges.Keyboard
        | ConfigChanges.KeyboardHidden | ConfigChanges.Orientation
        | ConfigChanges.ScreenLayout | ConfigChanges.ScreenSize
        | ConfigChanges.UiMode))]
public class SMAPIActivity : AndroidGameActivity
{
    public static SMAPIActivity Instance { get; private set; }
    public bool IsDoingStorageMigration;
    Action _callback;
    bool gameLaunchStarted;
    static bool s_processGameStarted;

    Bundle currentBundle;
    readonly ScreenUnlockCompatibility screenUnlockCompatibility = new ScreenUnlockCompatibility();
    bool droitongCompatibility;
    volatile bool loadingInputBlocked;
    StartupOverlay startupOverlay;

    protected override void OnCreate(Bundle bundle)
    {
        currentBundle = bundle;
        PerfSettings.Load(this);
        FpsSettings.Load(this);

        droitongCompatibility = DroitongCompatibility.DetectAndApply(out var droiReason);
        if (droitongCompatibility)
            Console.WriteLine("[HamioGate] container compatibility: " + droiReason);

        // 独立游戏线程渲染必须在 base.OnCreate 之前设置：GameView 初始化时读取该字段。
        // 只在配套内核（含 BindGameThread + 窗口线程修正）上开启，旧内核保持 UI 线程防崩。
        if (PerfSettings.DedicatedGameThread && SMAPIInstaller.SupportsOffUiThreadRender())
        {
            try
            {
                RenderOnUIThread = false;
                Console.WriteLine("[HamioGate] RenderOnUIThread = false (dedicated game thread)");
            }
            catch (Exception ex)
            {
                Console.WriteLine("[HamioGate] RenderOnUIThread set failed: " + ex.Message);
            }
        }

        base.OnCreate(currentBundle);
        Console.WriteLine("SMAPIActivity.OnCreate()");

        //init sdk
        Instance = this;
        currentBundle = bundle;
        ActivityTool.Init(this);

        // 同一进程已启动过一次 SMAPI（例如退出游戏后 Activity 被系统重建）时不能二次加载 SMAPI。
        if (s_processGameStarted)
        {
            Console.WriteLine("[HamioGate] SMAPI already started in this process, restarting process");
            Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
            return;
        }

        //ready
        LaunchGame();
    }
    public override void OnContentChanged()
    {
        base.OnContentChanged();
        // 游戏内容视图一旦挂上，就在 DecorView 顶部补一层侧滑手势层；
        // 不依赖 SetContentView 的具体调用点，SMAPI 内部换视图也能跟上。
        Window?.DecorView?.Post(() =>
        {
            VirtualControls.Ensure(this);
            InGameDrawer.Ensure(this);
            InGameAiOverlay.Ensure(this);
        });
    }

    public override void OnBackPressed()
    {
        if (InGameAiOverlay.HandleBack())
            return;
        // 抽屉开着时先收抽屉，别直接把游戏退掉。
        if (InGameDrawer.HandleBack())
            return;
        if (startupOverlay != null && startupOverlay.IsShowing)
        {
            try
            {
                var builder = new HamioDialog.Builder(this);
                builder.SetTitle("游戏仍在加载模组");
                builder.SetMessage("模组加载尚未完成，要退出本次启动吗？");
                builder.SetNegativeButton("继续等待", (s, e) => { });
                builder.SetPositiveButton("退出游戏", (s, e) =>
                {
                    startupOverlay?.Hide();
                    base.OnBackPressed();
                });
                builder.Create().Show();
                return;
            }
            catch
            {
            }
        }
        base.OnBackPressed();
    }

    void LaunchGame()
    {
        Console.WriteLine("try launch game");
        try
        {
            //ready to use all assemblies & references
            var harmony = new Harmony("SMAPIGameLoader");
            harmony.PatchAll();
            GameRuntimeOptimizer.Install();
            RenderThreadTool.Apply(harmony);
            Console.WriteLine("harmony.PatchAll()");

            //Prepare Assemblies && fix bug
            GameAssemblyManager.LoadAssembly(GameAssemblyManager.StardewDllName);

            //setup Activity
            Console.WriteLine("try integrate main activity");
            IntegrateStardewMainActivity();

            //ready
            Console.WriteLine("Stardew Activity Ready");
            //fix load lib
            NativeLibManager.Loads();

            Stardew_OnCreate();
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex);
        }
    }
    void IntegrateStardewMainActivity()
    {
        // NRT 2.4.0 重写器保留 MainActivity.instance 原字段（类型仍是 MainActivity），
        // 游戏 IL 里对 MainActivity 的访问已全部改写为 SMAPIActivity.Instance / 成员直调。
        Console.WriteLine("MainActivity.instance is unused; rewritten game IL calls SMAPIActivity.Instance");
        try
        {
            MainActivityPatcher.Apply();
        }
        catch (Exception ex)
        {
            Console.WriteLine("MainActivityPatcher skipped: " + ex.Message);
        }
    }

    //override method
    void Stardew_OnCreate()
    {
        Log.It("MainActivity.OnCreate");
        RequestWindowFeature(WindowFeatures.NoTitle);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
        {
            Window.Attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
        }
        Window.SetFlags(WindowManagerFlags.Fullscreen, WindowManagerFlags.Fullscreen);
        Window.SetFlags(WindowManagerFlags.KeepScreenOn, WindowManagerFlags.KeepScreenOn);
        CheckAppPermissions();
    }

    //Start Instance Game
    void OnCreatePartTwo()
    {
        if (gameLaunchStarted) return;
        gameLaunchStarted = true;
        s_processGameStarted = true;
        Log.It("MainActivity.OnCreatePartTwo");
        SetupDisplaySettings();
        SetPaddingForMenus();

        // 游戏内弹窗也要跟随 HamioGate 当前选择的语言。
        LanguageManager.Initialize(this);

        // 在 SMAPI 开始写日志前启动监听，日志就绪后再解析被跳过的模组。
        ModIssueWatcher.Start(this);

        if (SMAPIInstaller.HasStartupProgressApi())
        {
            startupOverlay = new StartupOverlay(this);
            startupOverlay.Start();
        }

        var err = StartGameWithSMAPI();
        if (err != null)
        {
            startupOverlay?.Hide();
            ModIssueWatcher.Stop();
            ToastNotifyTool.Notify(LanguageManager.T("error try run SMAPI: ") + err.ToString());
            ErrorDialogTool.Show(err);
        }
        else
        {
            // 用户设了锁帧就套到 MonoGame 的游戏循环上；0 表示不干预。
            FrameLimiter.ApplyWhenReady();
        }
    }

    protected override void OnDestroy()
    {
        GameRuntimeOptimizer.PauseOrientation();
        startupOverlay?.Hide();
        ModIssueWatcher.Stop();
        VirtualControls.Detach();
        InGameDrawer.Detach();
        InGameAiOverlay.Detach();
        base.OnDestroy();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        Window?.DecorView?.Post(() =>
            GameRuntimeOptimizer.RefreshOrientationSetting(this));
    }

    /// <summary>0.4.4 系内核通过反射调用这三个宿主方法；方法不存在时它会在每帧重复 GetMethod。</summary>
    public void ReportStartupProgress(string message, int severity, bool ready)
    {
        startupOverlay?.Report(message, severity, ready);
    }

    public void SetLoadingInputBlocked(bool blocked)
    {
        loadingInputBlocked = blocked;
    }

    public void ShowDiskFullDialogue()
    {
        RunOnUiThread(() =>
        {
            try
            {
                if (IsFinishing || IsDestroyed) return;
                new HamioDialog.Builder(this)
                    .SetTitle("存储空间不足")
                    .SetMessage("无法保存游戏，请释放手机存储空间后再重试。")
                    .SetPositiveButton("知道了", (s, e) => { })
                    .Create().Show();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[HamioGate] ShowDiskFullDialogue failed: " + ex.Message);
            }
        });
    }

    public override Intent RegisterReceiver(BroadcastReceiver receiver, IntentFilter filter)
    {
        return base.RegisterReceiver(
            screenUnlockCompatibility.ForRegistration(receiver, true), filter);
    }

    public override void UnregisterReceiver(BroadcastReceiver receiver)
    {
        try
        {
            base.UnregisterReceiver(
                screenUnlockCompatibility.ForUnregistration(receiver));
        }
        catch (Java.Lang.IllegalArgumentException ex) when (
            ex.Message != null &&
            ex.Message.Contains("Receiver not registered"))
        {
            // ColorOS 的 OplusScrollToTopManager 会重复注销内部 receiver，忽略即可，不闪退游戏。
            Console.WriteLine("[HamioGate] ignored duplicate unregister: " + receiver?.Class?.Name);
        }
    }

    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        if (level != TrimMemory.UiHidden)
            ReleaseImagePreparationCache();
    }

    public override void OnLowMemory()
    {
        base.OnLowMemory();
        ReleaseImagePreparationCache();
    }

    static void ReleaseImagePreparationCache()
    {
        try
        {
            AppDomain.CurrentDomain.SetData("SMAPI.ImagePreparationDisabled", true);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(assembly.GetName().Name, "StardewModdingAPI",
                    StringComparison.Ordinal))
                    continue;
                assembly.GetType("StardewModdingAPI.Mobile.MobileImagePreparation")
                    ?.GetMethod("Trim", BindingFlags.Static | BindingFlags.NonPublic)
                    ?.Invoke(null, null);
                break;
            }
        }
        catch
        {
        }
    }

    Game1 _game1 => Game1.game1;
    protected override void OnResume()
    {
        Log.It("MainActivity.OnResume");
        base.OnResume();
        GameRuntimeOptimizer.ResumeOrientation(this);
        var game = _game1;
        if (game != null)
        {
            // 独立渲染线程下游戏状态属于游戏线程，投递回游戏线程执行避免跨线程竞争。
            InvokeOnGameThread(() =>
            {
                try { game.OnAppResume(); }
                catch (Exception ex) { Console.WriteLine("[HamioGate] OnAppResume guard: " + ex.Message); }
            });
        }
        FrameLimiter.Apply();

        RequestedOrientation = ScreenOrientation.SensorLandscape;
        SetImmersive();

        Window?.DecorView?.PostDelayed(() =>
        {
            VirtualControls.Ensure(this);
            InGameDrawer.Ensure(this);
            InGameAiOverlay.Ensure(this);
        }, 1200);
    }
    protected override void OnPause()
    {
        Log.It("MainActivity.OnPause");
        GameRuntimeOptimizer.PauseOrientation();
        base.OnPause();

        var game = _game1;
        if (game != null)
        {
            InvokeOnGameThread(() =>
            {
                try { game.OnAppPause(); }
                catch (Exception ex) { Console.WriteLine("[HamioGate] OnAppPause guard: " + ex.Message); }
            });
            InvokeOnGameThread(() =>
            {
                try { Game1.emergencyBackup(); }
                catch (Exception ex) { Console.WriteLine("[HamioGate] emergencyBackup guard: " + ex.Message); }
            });
        }
    }
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
        {
            RequestedOrientation = ScreenOrientation.SensorLandscape;
            SetImmersive();
        }
    }

    void SetImmersive()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Kitkat)
        {
            Window.DecorView.SystemUiVisibility = (StatusBarVisibility)5894;
        }
    }
    public bool CheckStorageMigration()
    {
        Console.WriteLine("Bypass Farm Migration");
        return false;
    }

    public void LogPermissions()
    {
        Log.It("MainActivity.LogPermissions method PackageManager: , AccessNetworkState:" + PackageManager.CheckPermission("android.permission.ACCESS_NETWORK_STATE", PackageName).ToString() + ", AccessWifiState:" + PackageManager.CheckPermission("android.permission.ACCESS_WIFI_STATE", PackageName).ToString() + ", Internet:" + PackageManager.CheckPermission("android.permission.INTERNET", PackageName).ToString() + ", Vibrate:" + PackageManager.CheckPermission("android.permission.VIBRATE", PackageName));
        if (Build.VERSION.SdkInt >= BuildVersionCodes.M)
        {
            Log.It("MainActivity.LogPermissions: , AccessNetworkState:" + CheckSelfPermission("android.permission.ACCESS_NETWORK_STATE").ToString() + ", AccessWifiState:" + CheckSelfPermission("android.permission.ACCESS_WIFI_STATE").ToString() + ", Internet:" + CheckSelfPermission("android.permission.INTERNET").ToString() + ", Vibrate:" + CheckSelfPermission("android.permission.VIBRATE"));
        }
    }
    public bool HasPermissions
    {
        get
        {
            if (PackageManager.CheckPermission("android.permission.ACCESS_NETWORK_STATE", PackageName) == Permission.Granted
                && PackageManager.CheckPermission("android.permission.ACCESS_WIFI_STATE", PackageName) == Permission.Granted
                && PackageManager.CheckPermission("android.permission.INTERNET", PackageName) == Permission.Granted
                && PackageManager.CheckPermission("android.permission.VIBRATE", PackageName) == Permission.Granted)
            {
                return true;
            }
            return false;
        }
    }

    public void CheckAppPermissions()
    {
        LogPermissions();
        if (HasPermissions)
        {
            Log.It("MainActivity.CheckAppPermissions permissions already granted.");
            OnCreatePartTwo();
        }
        else
        {
            Log.It("MainActivity.CheckAppPermissions PromptForPermissions C");
            PromptForPermissionsWithReasonFirst();
        }
    }
    public static string PermissionMessageA(string languageCode)
    {
        return languageCode switch
        {
            "de" => "Du musst die Erlaubnis zum Lesen/Schreiben auf dem externen Speicher geben, um das Spiel zu speichern und Speicherstände auf andere Plattformen übertragen zu können. Bitte gib diese Genehmigung, um spielen zu können.",
            "es" => "Para guardar la partida y transferir partidas guardadas a y desde otras plataformas, se necesita permiso para leer/escribir en almacenamiento externo. Concede este permiso para poder jugar.",
            "ja" => "外部機器への読み込み/書き出しの許可が、ゲームのセーブデータの保存や他プラットフォームとの双方向のデータ移行実行に必要です。プレイを続けるには許可をしてください。",
            "pt" => "Para salvar o jogo e transferir jogos salvos entre plataformas é necessário permissão para ler/gravar em armazenamento externo. Forneça essa permissão para jogar.",
            "ru" => "Для сохранения игры и переноса сохранений с/на другие платформы нужно разрешение на чтение-запись на внешнюю память. Дайте разрешение, чтобы начать играть.",
            "ko" => "게임을 저장하려면 외부 저장공간에 대한 읽기/쓰기 권한이 필요합니다. 또한 저장 데이터 이전 기능을 허용해 다른 플랫폼에서 게임 진행상황을 가져올 때에도 권한이 필요합니다. 게임을 플레이하려면 권한을 허용해 주십시오.",
            "tr" => "Oyunu kaydetmek ve kayıtları platformlardan platformlara taşımak için harici depolamada okuma/yazma izni gereklidir. Lütfen oynayabilmek için izin verin.",
            "fr" => "Une autorisation de lecture / écriture sur un stockage externe est requise pour sauvegarder le jeu et vous permettre de transférer des sauvegardes vers et depuis d'autres plateformes. Veuillez donner l'autorisation afin de jouer.",
            "hu" => "A játék mentéséhez, és ahhoz, hogy a különböző platformok között hordozhasd a játékmentést, engedélyezned kell a külső tárhely olvasását/írását, Kérjük, a játékhoz engedélyezd ezeket.",
            "it" => "È necessaria l'autorizzazione a leggere/scrivere su un dispositivo di memorizzazione esterno per salvare la partita e per consentire di trasferire i salvataggi da e su altre piattaforme. Concedi l'autorizzazione per giocare.",
            "zh" => "《星露谷物语》请求获得授权用来保存游戏数据以及访问线上功能。",
            _ => "Read/write to external storage permission is required to save the game, and to allow to you transfer saves to and from other platforms. Please give permission in order to play.",
        };
    }
    public static string PermissionMessageB(string languageCode)
    {
        return languageCode switch
        {
            "de" => "Bitte geh in die Handy-Einstellungen > Apps > Stardew Valley > Berechtigungen und aktiviere den Speicher, um das Spiel zu spielen.",
            "es" => "En el teléfono, ve a Ajustes > Aplicaciones > Stardew Valley > Permisos y activa Almacenamiento para jugar al juego.",
            "ja" => "設定 > アプリ > スターデューバレー > 許可の順に開いていき、ストレージを有効にしてからゲームをプレイしましょう。",
            "pt" => "Acesse Configurar > Aplicativos > Stardew Valley > Permissões e ative Armazenamento para jogar.",
            "ru" => "Перейдите в меню Настройки > Приложения > Stardew Valley > Разрешения и дайте доступ к памяти, чтобы начать играть.",
            "ko" => "휴대전화의 설정 > 어플리케이션 > 스타듀 밸리 > 권한 에서 저장공간을 활성화한 뒤 게임을 플레이해 주십시오.",
            "tr" => "Lütfen oyunu oynayabilmek için telefonda Ayarlar > Uygulamalar > Stardew Valley > İzinler ve Depolamayı etkinleştir yapın.",
            "fr" => "Veuillez aller dans les Paramètres du téléphone> Applications> Stardew Valley> Autorisations, puis activez Stockage pour jouer.",
            "hu" => "Lépje be a telefonodon a Beállítások > Alkalmazások > Stardew Valley > Engedélyek menübe, majd engedélyezd a Tárhelyet a játékhoz.",
            "it" => "Nel telefono, vai su Impostazioni > Applicazioni > Stardew Valley > Autorizzazioni e attiva Memoria archiviazione per giocare.",
            "zh" => "可在“设置-权限隐私-按应用管理权限-星露谷物语”进行设置，并打开“电话”、“读取位置信息”、“存储”权限。",
            _ => "Please go into phone Settings > Apps > Stardew Valley > Permissions, and enable Storage to play the game.",
        };

    }
    public static string GetOKString(string languageCode)
    {
        return languageCode switch
        {
            "de" => "OK",
            "es" => "DE ACUERDO",
            "ja" => "OK",
            "pt" => "Está bem",
            "ru" => "Хорошо",
            "ko" => "승인",
            "tr" => "tamam",
            "fr" => "D'accord",
            "hu" => "rendben",
            "it" => "ok",
            "zh" => "好",
            _ => "OK",
        };
    }

    private void PromptForPermissionsWithReasonFirst()
    {
        Log.It("MainActivity.PromptForPermissionsWithReasonFirst...");
        if (!HasPermissions)
        {
            HamioDialog.Builder builder = new HamioDialog.Builder(this);
            string languageCode = Locale.Default.Language.Substring(0, 2);
            builder.SetMessage(PermissionMessageA(languageCode));
            builder.SetCancelable(false);
            builder.SetPositiveButton(GetOKString(languageCode), delegate
            {
                Log.It("MainActivity.PromptForPermissionsWithReasonFirst PromptForPermissions A");
                PromptForPermissions();
            });
            Dialog dialog = builder.Create();
            if (!IsFinishing)
            {
                dialog.Show();
            }
        }
        else
        {
            Log.It("MainActivity.PromptForPermissionsWithReasonFirst PromptForPermissions B");
            PromptForPermissions();
        }
    }
    private string[] requiredPermissions => [
        "android.permission.ACCESS_NETWORK_STATE", "android.permission.ACCESS_WIFI_STATE",
        "android.permission.INTERNET", "android.permission.VIBRATE"
    ];
    private string[] deniedPermissionsArray
    {
        get
        {
            List<string> list = new List<string>();
            string[] array = requiredPermissions;
            for (int i = 0; i < array.Length; i++)
            {
                if (PackageManager.CheckPermission(array[i], PackageName) != 0)
                {
                    list.Add(array[i]);
                }
            }
            return list.ToArray();
        }
    }
    public void PromptForPermissionsIfNecessary(Action callback = null)
    {
        Log.It("SMAPIActivity.PromptForPermissionsIfNecessary");
        if (HasPermissions)
        {
            callback?.Invoke();
            return;
        }

        _callback = callback;
        RunOnUi(PromptForPermissionsWithReasonFirst);
    }

    void ContinueAfterPermissions()
    {
        if (_callback != null)
        {
            var callback = _callback;
            _callback = null;
            InvokeOnGameThread(callback);
        }
        else
        {
            OnCreatePartTwo();
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        Log.It("SMAPIActivity.OnRequestPermissionsResult requestCode:" + requestCode + " len:" + permissions.Length);
        if (permissions == null || permissions.Length == 0)
            return;

        int granted = 0;
        if (requestCode == 0 && grantResults != null)
        {
            foreach (var r in grantResults)
                if (r == Permission.Granted) granted++;
        }

        if (granted == permissions.Length)
        {
            ContinueAfterPermissions();
            return;
        }

        string languageCode = Locale.Default.Language.Substring(0, 2);
        try
        {
            var builder = new HamioDialog.Builder(this);
            builder.SetCancelable(false);
            builder.SetMessage(PermissionMessageB(languageCode));
            builder.SetNegativeButton(GetOKString(languageCode), (s, e) => { });
            builder.SetPositiveButton("设置", (s, e) => OpenAppSettingsOnPhone());
            builder.Create().Show();
        }
        catch
        {
            Finish();
        }
    }

    void OpenAppSettingsOnPhone()
    {
        try
        {
            var intent = new Intent(global::Android.Provider.Settings.ActionApplicationDetailsSettings,
                Android.Net.Uri.Parse("package:" + PackageName));
            StartActivity(intent);
        }
        catch (Exception ex)
        {
            Console.WriteLine("OpenAppSettingsOnPhone failed: " + ex.Message);
        }
    }

    public void PromptForPermissions()
    {
        Log.It("MainActivity.PromptForPermissions requesting permissions...deniedPermissionsArray:" + deniedPermissionsArray.Length);
        string[] array = deniedPermissionsArray;
        if (array.Length != 0)
        {
            RequestPermissions(array, 0);
        }
        else
        {
            ContinueAfterPermissions();
        }
    }

    static string GetSMAPIFilePath => Path.Combine(GameAssemblyManager.AssembliesDirPath, "StardewModdingAPI.dll");
    public Exception StartGameWithSMAPI()
    {
        Exception exOut = null;
        try
        {
            //setup patch game vanilla
            Log.Setup();
            SmapiPerformanceTuner.Apply();

            var smapiFilePath = GetSMAPIFilePath;
            if (File.Exists(smapiFilePath) == false)
            {
                Console.WriteLine("error StardewModdingAPI.dll file not found");
                exOut = new Exception($"Error file: {smapiFilePath} not found");
                return exOut;
            }

            CoreAssemblyBootstrap.Install(GameAssemblyManager.AssembliesDirPath);
            var smapi = Assembly.LoadFrom(smapiFilePath);

            var modsPath = Intent?.GetStringExtra("mods-path");
            if (string.IsNullOrWhiteSpace(modsPath))
                modsPath = ModTool.ModsDir;
            System.Environment.SetEnvironmentVariable("SMAPI_MODS_PATH", modsPath);

            // 拦截 SMAPI TRACE 日志落盘（SMAPI 安卓分支硬编码 developerMode=true）。
            Log.InstallSmapiLogFilter(smapi);

            // 修正 NRT 内核 Program.Main 写死 modsPath 的问题，保住版本档案独立 Mods 目录。
            NrtCoreCompat.Install(smapi, modsPath);

            // NRT 4.5.2.6 自带游戏内 LoadingOverlay；其它内核才用旧 BootLogScreen。
            BootLogScreen.ResetTheme();
            if (smapi.GetType("StardewModdingAPI.Android.UI.LoadingOverlay") == null)
                BootLogScreen.Install(smapi);

            var programType = smapi.GetType("StardewModdingAPI.Program");
            var mainMethod = programType.GetMethod("Main", BindingFlags.Static | BindingFlags.Public);
            var args = new object[] { new[] { "--mods-path", modsPath } };
            mainMethod.Invoke(null, args);
        }
        catch (Exception err)
        {
            Console.WriteLine("failed start SMAPI");
            Console.WriteLine(err);
            exOut = err;
        }
        return exOut;
    }
    public void StartGameVanilla()
    {
        Console.WriteLine("try start game with vanilla");
        try
        {
            //setup game patch
            Log.Setup();

            //ready create instance game
            var gameRunner = new GameRunner();
            GameRunner.instance = gameRunner;
            SetContentView((View)GameRunner.instance.Services.GetService(typeof(View)));
            Console.WriteLine("done set content view");
            Console.WriteLine("try run Game Runner: " + GameRunner.instance);
            GameRunner.instance.Run();
            Console.WriteLine("done GameRunner.Run()");
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }
    }

    public int GetBuild()
    {
        Context context = Application.Context;
        PackageManager packageManager = context.PackageManager;
        PackageInfo packageInfo = packageManager.GetPackageInfo(context.PackageName, (PackageInfoFlags)0);
        return packageInfo.VersionCode;
    }
    public void SetPaddingForMenus()
    {
        Log.It("MainActivity.SetPaddingForMenus build:" + GetBuild());
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P && Window != null && Window.DecorView != null && Window.DecorView.RootWindowInsets != null && Window.DecorView.RootWindowInsets.DisplayCutout != null)
        {
            DisplayCutout displayCutout = Window.DecorView.RootWindowInsets.DisplayCutout;
            Log.It("MainActivity.SetPaddingForMenus DisplayCutout:" + displayCutout);
            if (displayCutout.SafeInsetLeft > 0 || displayCutout.SafeInsetRight > 0)
            {
                int num = Math.Max(displayCutout.SafeInsetLeft, displayCutout.SafeInsetRight);
                Game1.xEdge = Math.Min(90, num);
                Game1.toolbarPaddingX = num;
                Log.It("MainActivity.SetPaddingForMenus CUT OUT toolbarPaddingX:" + Game1.toolbarPaddingX + ", xEdge:" + Game1.xEdge);
                return;
            }
        }
        string manufacturer = Build.Manufacturer;
        string model = Build.Model;
        DisplayMetrics displayMetrics = new DisplayMetrics();
        WindowManager.DefaultDisplay.GetRealMetrics(displayMetrics);
        if (displayMetrics.HeightPixels >= 1920 || displayMetrics.WidthPixels >= 1920)
        {
            Game1.xEdge = 20;
            Game1.toolbarPaddingX = 20;
        }
    }
    static bool IsOnUiThread()
    {
        var looper = Looper.MyLooper();
        return looper != null && looper == Looper.MainLooper;
    }

    void RunOnUi(Action action)
    {
        if (action == null) return;
        if (IsOnUiThread()) action();
        else RunOnUiThread(action);
    }

    static void InvokeOnGameThread(Action callback)
    {
        if (callback == null) return;
        try
        {
            var task = new System.Threading.Tasks.Task(callback);
            var enqueue = FindSmapiType("StardewModdingAPI.Android.Threading.AsyncTaskDispatcher")
                ?.GetMethod("EnqueueMainThread", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new[] { typeof(System.Threading.Tasks.Task), typeof(string) }, null);
            if (enqueue != null)
            {
                enqueue.Invoke(null, new object[] { task, null });
                return;
            }

            var runOnMain = FindSmapiType("StardewModdingAPI.Android.Threading.MainThreadDispatcher")
                ?.GetMethod("RunOnMainThread", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Action), typeof(string) }, null);
            if (runOnMain != null)
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { runOnMain.Invoke(null, new object[] { callback, null }); }
                    catch (Exception ex) { Console.WriteLine("[HamioGate] runOnMain failed: " + ex.Message); }
                });
                return;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] InvokeOnGameThread failed: " + ex.Message);
        }
        try { callback(); } catch (Exception ex) { Console.WriteLine("[HamioGate] fallback callback: " + ex.Message); }
    }

    static Type FindSmapiType(string fullName)
    {
        var type = Type.GetType(fullName + ", StardewModdingAPI", false);
        if (type != null) return type;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            type = assembly.GetType(fullName, false);
            if (type != null) return type;
        }
        return null;
    }

    public static void SetupDisplaySettings()
    {
        var MobileDisplayType = typeof(MainActivity).Assembly.GetType("StardewValley.Mobile.MobileDisplay");
        MobileDisplayType.GetMethod("SetupDisplaySettings", BindingFlags.Static | BindingFlags.Public).Invoke(null, null);
    }
}
