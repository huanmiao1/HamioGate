using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using StardewValley.Network;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Xamarin.Essentials;
using Android.App;
using Android.Views;
using Android.Widget;

namespace SMAPIGameLoader.Launcher;

internal static class SMAPIInstaller
{
    public const string BuiltInAssetName = "SMAPI-4.3.2.5.zip";
    public const string BuiltInVersion = "4.3.2.5";
    public const string GithubOwner = "NRTnarathip";

    /// <summary>最近一次安装的完整 SMAPI 包，导出整合包时使用。</summary>
    public static string ActiveBundleZipPath =>
        Path.Combine(FileTool.ExternalFilesDir, ".smapi-active.zip");

    public static string GetActiveBundleZipPath()
    {
        try
        {
            return File.Exists(ActiveBundleZipPath) ? ActiveBundleZipPath : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool ValidateSmapiZip(string zipPath) => IsValidSMAPIZip(zipPath);
    public const string GithubRepoName = "SMAPI-Android-1.6";
    public static long GetBuildCode()
    {
        try
        {
            if (IsInstalled is false)
            {
                return 0;
            }

            using var stream = File.OpenRead(GetInstallFilePath);
            var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(stream);
            var SMAPIAndroidBuild = assembly.MainModule.Types.Single(t => t.FullName == "StardewModdingAPI.Mobile.SMAPIAndroidBuild");
            string buildString = SMAPIAndroidBuild.Fields.Single(p => p.Name == "BuildCode").Constant as string;
            return long.Parse(buildString);
        }
        catch (Exception ex)
        {
            //ErrorDialogTool.Show(ex);
            return 0;
        }
    }

    public static Version GetCurrentVersion()
    {
        try
        {
            if (IsInstalled is false)
            {
                return null;
            }

            using var stream = File.OpenRead(GetInstallFilePath);
            var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(stream);
            var constantsType = assembly.MainModule.Types.Single(t => t.FullName == "StardewModdingAPI.EarlyConstants");
            var RawApiVersionForAndroidField = constantsType.Fields.Single(p => p.Name == "RawApiVersionForAndroid");
            string version = RawApiVersionForAndroidField.Constant as string;
            return new Version(version);
        }
        catch
        {
            return new Version(0, 0, 0, 0);
        }
    }


#if false
    public static async void OnClickInstallSMAPIOnline()
    {
        try
        {
            TaskTool.Run(ActivityTool.CurrentActivity, async () =>
            {
                try
                {
                    TaskTool.SetTitle(LanguageManager.T("正在安装 SMAPI"));
                    var github = new GitHubClient(new ProductHeaderValue("SMPAI-Installer"));
                    TaskTool.NewLine("正在获取 SMAPI 版本…");
                    var releases = await github.Repository.Release.GetAll(GithubOwner, GithubRepoName);
                    TaskTool.NewLine("找到 " + releases.Count + " 个版本");
                    var latestRelease = releases.FirstOrDefault();
                    if (latestRelease is null)
                    {
                        ErrorDialogTool.Show(new Exception("Failed install SMAPI, not found any release file"));
                        return;
                    }

                    var smapiAssetFile = latestRelease.Assets.FirstOrDefault(
                         asset => asset.Name.StartsWith("SMAPI-")
                         && asset.Name.EndsWith(".zip"));

                    if (smapiAssetFile != null)
                    {
                        TaskTool.NewLine("最新 SMAPI：" + smapiAssetFile.Name);
                        var smapiZipFilePath = Path.Combine(FileTool.ExternalFilesDir, smapiAssetFile.Name);
                        TaskTool.NewLine("正在下载并安装…");
                        TaskTool.NewLine($"安装包大小：{FileTool.ConvertBytesToMB(smapiAssetFile.Size):F2} MB");

                        using (var netClient = new HttpClient())
                        {
                            Console.WriteLine($"Retrieving {smapiAssetFile.Name}");
                            var fileData = await netClient.GetByteArrayAsync(smapiAssetFile.BrowserDownloadUrl);
                            File.WriteAllBytes(smapiZipFilePath, fileData);
                            Console.WriteLine("done save zip file at: " + smapiZipFilePath + ", file size: " + fileData.Length);
                        }

                        InstallSMAPIFromZipFile(smapiZipFilePath);

                        TaskTool.NewLine("SMAPI 安装完成：" + smapiAssetFile.Name);
                        DialogTool.Show("SMAPI 安装完成",
                            $"done install zip: {smapiAssetFile.Name}." +
                            $"\nyou can close this");
                    }
                    else
                    {
                        TaskTool.NewLine("未找到可用的 SMAPI");
                    }

                    await Task.Delay(1000);
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex);
                    Console.WriteLine("error try to install SMAPI Zip: " + ex);
                }
            });
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex);
            Console.WriteLine("error try to install SMAPI Zip: " + ex);
        }
    }
#endif

    public static Action OnInstalledSMAPI;

    public static void OnClickSwitchSMAPI(object sender, EventArgs eventArgs)
    {
        try
        {
            ShowSwitchDialog();
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "切换 SMAPI 包失败");
        }
    }

    static void ShowSwitchDialog()
    {
        var activity = ActivityTool.CurrentActivity;
        var current = GetCurrentVersion();

        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        root.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 4), UiKit.Dp(activity, 20), 0);

        var currentLabel = UiKit.Text(activity,
            current == null ? "当前未安装 SMAPI" : "当前版本：" + current,
            12.5f, UiKit.TextGray);
        currentLabel.SetPadding(0, 0, 0, UiKit.Dp(activity, 10));
        root.AddView(currentLabel);

        var actions = new List<Action>();
        var cards = new List<View>();

        // 自动扫描 APK 内置的 SMAPI-*.zip，以后加包只需放进 Assets
        var builtIns = GetBuiltInBundles(activity);
        foreach (var bundle in builtIns)
        {
            var card = BuildOptionCard(activity,
                bundle.DisplayName,
                "已内置在安装包中，点击直接安装");
            var assetName = bundle.AssetName;
            var version = bundle.Version;
            actions.Add(() => InstallBuiltInSMAPI(assetName, version));
            cards.Add(card);
            root.AddView(card, CardLayoutParams(activity));
        }

        var localCard = BuildOptionCard(activity,
            "从手机导入 SMAPI 包",
            "选择手机存储中的 SMAPI Android .zip");
        actions.Add(InstallFromPickedFile);
        cards.Add(localCard);
        root.AddView(localCard, CardLayoutParams(activity));

        var scroll = new ScrollView(activity);
        scroll.VerticalScrollBarEnabled = false;
        scroll.AddView(root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        var builder = new HamioDialog.Builder(activity);
        builder.SetTitle(LanguageManager.T("切换 SMAPI 包"));
        builder.SetView(scroll);
        builder.SetNegativeButton(LanguageManager.T("取消"), (s, e) => { });
        var dialog = builder.Create();

        for (int i = 0; i < cards.Count; i++)
        {
            var action = actions[i];
            cards[i].Click += (s, e) =>
            {
                dialog.Dismiss();
                action();
            };
        }

        dialog.Show();
    }

    sealed class BuiltInBundle
    {
        public string AssetName;
        public string Version;
        public string DisplayName;
    }

    static List<BuiltInBundle> GetBuiltInBundles(Activity activity)
    {
        var result = new List<BuiltInBundle>();
        try
        {
            var names = activity.Assets.List("") ?? Array.Empty<string>();
            foreach (var name in names)
            {
                if (!name.StartsWith("SMAPI-", StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    continue;

                var version = name.Substring("SMAPI-".Length,
                    name.Length - "SMAPI-".Length - ".zip".Length);
                result.Add(new BuiltInBundle
                {
                    AssetName = name,
                    Version = version,
                    DisplayName = LanguageManager.T("内置包 SMAPI {0}", version),
                });
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("scan built-in SMAPI error: " + ex);
        }

        if (result.Count == 0)
        {
            result.Add(new BuiltInBundle
            {
                AssetName = BuiltInAssetName,
                Version = BuiltInVersion,
                DisplayName = LanguageManager.T("内置包 SMAPI {0}", BuiltInVersion),
            });
        }

        result.Sort((a, b) => string.Compare(b.Version, a.Version, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    static View BuildOptionCard(Activity activity, string title, string subtitle)
    {
        var card = UiKit.Card(activity, 16f);
        card.Clickable = true;
        card.Focusable = true;

        var row = new LinearLayout(activity);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);

        var texts = new LinearLayout(activity);
        texts.Orientation = Orientation.Vertical;

        var titleView = UiKit.Text(activity, title, 15f, UiKit.TextMain, true);
        texts.AddView(titleView);

        var subView = UiKit.Text(activity, subtitle, 12f, UiKit.TextGray);
        subView.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        texts.AddView(subView);

        row.AddView(texts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var arrow = UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
            18f, UiKit.Accent);
        row.AddView(arrow, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 18), UiKit.Dp(activity, 18)));

        card.AddView(row);
        return card;
    }

    static LinearLayout.LayoutParams CardLayoutParams(Activity activity)
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = UiKit.Dp(activity, 9);
        return lp;
    }

    static void InstallBuiltInSMAPI(string assetName, string version)
    {
        var activity = ActivityTool.CurrentActivity;
        TaskTool.Run(activity, async () =>
        {
            try
            {
                var tempZip = Path.Combine(FileTool.ExternalFilesDir, "install-" + assetName);
                using (var asset = activity.Assets.Open(assetName))
                using (var fs = File.Create(tempZip))
                {
                    await asset.CopyToAsync(fs).ConfigureAwait(false);
                }

                if (!IsValidSMAPIZip(tempZip))
                    throw new Exception("内置包不是有效的 SMAPI Android 包");

                InstallSMAPIFromZipFile(tempZip);

                try { File.Delete(tempZip); } catch { }

                TaskTool.RunMainThread(() =>
                    DialogTool.Show("切换成功", $"已安装内置 SMAPI {version}"));
                OnInstalledSMAPI?.Invoke();
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "内置 SMAPI 安装失败");
            }
        });
    }

    static async void InstallFromPickedFile()
    {
        var pick = await FilePickerTool.PickZipFile(title: "选择 SMAPI Android 包 (.zip)");
        if (pick == null)
            return;

        if (!IsValidSMAPIZip(pick.FullPath))
        {
            DialogTool.Show("SMAPI 包无效",
                "所选文件不是有效的 SMAPI Android 包，请选择包含 StardewModdingAPI.dll 的 zip");
            return;
        }

        TaskTool.Run(ActivityTool.CurrentActivity, () =>
        {
            try
            {
                InstallSMAPIFromZipFile(pick.FullPath);
                TaskTool.RunMainThread(() =>
                    DialogTool.Show("切换成功", "已安装：" + pick.FileName));
                OnInstalledSMAPI?.Invoke();
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "SMAPI 包安装失败");
            }
            return Task.CompletedTask;
        });
    }

    static bool IsValidSMAPIZip(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var dllEntry = zip.Entries.FirstOrDefault(entry =>
                Path.GetFileName(entry.FullName)
                    .Equals(StardewModdingAPIFileName, StringComparison.OrdinalIgnoreCase));

            if (dllEntry == null)
                return false;

            // 只接受 Android 版 SMAPI：程序集里必须存在 SMAPIAndroidBuild
            using var entryStream = dllEntry.Open();
            using var ms = new MemoryStream();
            entryStream.CopyTo(ms);
            ms.Position = 0;

            using var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(ms);
            return assembly.MainModule.Types.Any(t =>
                t.FullName == "StardewModdingAPI.Mobile.SMAPIAndroidBuild");
        }
        catch
        {
            return false;
        }
    }

    public static void InstallSMAPIFromZipFile(string smapiZipFilePath)
    {
        var stardewDir = GameAssemblyManager.AssembliesDirPath;
        Directory.CreateDirectory(stardewDir);

        var entries = new List<ZipArchiveEntry>();
        using (var zip = ZipFile.OpenRead(smapiZipFilePath))
        {
            entries.AddRange(zip.Entries);

            // 先清理同名旧文件，避免旧版本 DLL 残留
            var leafNames = new HashSet<string>(
                entries.Select(e => Path.GetFileName(e.FullName)).Where(n => !string.IsNullOrEmpty(n)),
                StringComparer.OrdinalIgnoreCase);

            foreach (var existing in Directory.GetFiles(stardewDir, "*", SearchOption.AllDirectories))
            {
                if (leafNames.Contains(Path.GetFileName(existing)))
                {
                    try { File.Delete(existing); } catch { }
                }
            }

            foreach (var entry in entries)
            {
                if (entry.FullName.EndsWith("/"))
                    continue;

                var parts = entry.FullName.Replace('\\', '/')
                    .Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                    continue;

                var rel = parts.Length == 1
                    ? parts[0]
                    : string.Join(Path.DirectorySeparatorChar, parts.Skip(1));
                var destPath = Path.Combine(stardewDir, rel);

                var rootFull = Path.GetFullPath(stardewDir) + Path.DirectorySeparatorChar;
                var destFull = Path.GetFullPath(destPath);
                if (!destFull.StartsWith(rootFull, StringComparison.Ordinal))
                    throw new Exception("压缩包包含非法路径，已停止安装");

                ZipFileTool.Extract(entry, destPath);
            }
        }

        // 保留一份完整包，后续导出整合包时才能还原当前 SMAPI 版本
        try
        {
            if (!string.Equals(Path.GetFullPath(smapiZipFilePath),
                    Path.GetFullPath(ActiveBundleZipPath), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(smapiZipFilePath, ActiveBundleZipPath, true);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("archive active SMAPI failed: " + ex);
        }

        FileTool.ClearCache();
    }
    public const string StardewModdingAPIFileName = "StardewModdingAPI.dll";
    public static string GetInstallFilePath => Path.Combine(GameAssemblyManager.AssembliesDirPath, StardewModdingAPIFileName);
    public static bool IsInstalled => File.Exists(GetInstallFilePath);
}
