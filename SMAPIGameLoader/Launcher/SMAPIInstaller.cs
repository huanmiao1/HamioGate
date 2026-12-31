using Android.App;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Game;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// SMAPI 内核锁定安装器：内核永久锁死为内置 NRT 4.5.2.6。
/// - 回退上一次内核、从手机导入 SMAPI 包功能已彻底删除（无按钮、无对应执行方法）。
/// - 每次启动强制检查版本与纯净度；自动清理旧版 4.3.2.5 与小林哥 4.5.2 留下的
///   smapi-internal DLL、根目录旧依赖、SmapiBackups 备份包、各版本目录里的 smapi.zip 残留。
/// </summary>
internal static class SMAPIInstaller
{
    public const string RecommendedAssetName = "SMAPI-Android-4.5.2.6.zip";
    public const string RecommendedVersion = "4.5.2.6";
    public const string BuiltInAssetName = RecommendedAssetName;
    public const string BuiltInVersion = RecommendedVersion;

    public const string GithubOwner = "NRTnarathip";
    public const string GithubRepoName = "SMAPI-Android";
    public const string StardewModdingAPIFileName = "StardewModdingAPI.dll";

    // 旧 SMAPI 放在根目录、NRT 4.5.2.6 根目录不再使用的依赖 DLL（均不属于游戏本体 DLL）。
    static readonly string[] ObsoleteRootSmapIDlls =
    {
        "VdfConverter.dll", "System.CodeDom.dll", "System.Management.dll"
    };

    public static string GetInstallFilePath =>
        Path.Combine(GameAssemblyManager.AssembliesDirPath, StardewModdingAPIFileName);

    public static bool IsInstalled => File.Exists(GetInstallFilePath);

    public static event Action CoreChanged;

    static string verifiedStamp;
    static long builtInDllLength = -1;
    static string capStamp;
    static bool capOffUi;

    public static void OnClickSwitchSMAPI(object sender, EventArgs eventArgs)
    {
        try { ShowLockedInfoDialog(); }
        catch (Exception ex) { ErrorDialogTool.Show(ex, "打开内核信息失败"); }
    }

    /// <summary>只读锁定信息弹窗：没有任何切换、回退、导入按钮。</summary>
    public static void ShowLockedInfoDialog()
    {
        var activity = ActivityTool.CurrentActivity;
        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        root.SetPadding(UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 2), 0);

        var card = UiKit.Card(activity, 16f);
        card.SetPadding(UiKit.Dp(activity, 16), UiKit.Dp(activity, 14),
            UiKit.Dp(activity, 16), UiKit.Dp(activity, 14));
        card.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 16f, UiKit.Stroke, 1f);

        var title = UiKit.Text(activity, "NRT 官方内核 · SMAPI " + BuiltInVersion, 15f, UiKit.TextMain, true);
        card.AddView(title);
        var sub = UiKit.Text(activity,
            "状态：已锁定（不可切换 / 回退 / 导入其他内核）" +
            "\n运行模式：" + (SupportsOffUiThreadRender() ? "独立游戏线程" : "安卓 UI 线程") +
            "\n特性：模组重写缓存、后台音效解码、音乐流式播放",
            12f, UiKit.TextGray);
        sub.SetLineSpacing(0f, 1.3f);
        sub.SetPadding(0, UiKit.Dp(activity, 8), 0, 0);
        card.AddView(sub);
        root.AddView(card);

        new HamioDialog.Builder(activity)
            .SetTitle("SMAPI 内核已锁定")
            .SetView(root)
            .SetPositiveButton("关闭", (s, e) => { })
            .Create().Show();
    }

    public static Version GetCurrentVersion()
    {
        try
        {
            if (!IsInstalled) return null;
            using var stream = File.OpenRead(GetInstallFilePath);
            var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(stream);
            var constantsType = assembly.MainModule.Types.FirstOrDefault(
                t => t.FullName == "StardewModdingAPI.EarlyConstants");
            string version = constantsType?.Fields.FirstOrDefault(p => p.Name == "RawApiVersionForAndroid")
                ?.Constant as string;
            if (Version.TryParse(version, out var parsed)) return parsed;
            return new Version(0, 0, 0, 0);
        }
        catch
        {
            return new Version(0, 0, 0, 0);
        }
    }

    public static long GetBuildCode()
    {
        try
        {
            if (!IsInstalled) return 0;
            using var stream = File.OpenRead(GetInstallFilePath);
            var assembly = Mono.Cecil.AssemblyDefinition.ReadAssembly(stream);
            var nrtBuild = assembly.MainModule.Types.FirstOrDefault(
                t => t.FullName == "StardewModdingAPI.Android.AndroidBuildInfo");
            var ts = nrtBuild?.Fields.FirstOrDefault(p => p.Name == "BuildTimestamp")?.Constant;
            return ts is long l ? l : (ts != null ? Convert.ToInt64(ts) : 0);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>锁定 NRT 内核使用 GameThreadAffinity 独立游戏线程体系。</summary>
    public static bool SupportsOffUiThreadRender()
    {
        try
        {
            if (!IsInstalled) return false;
            var info = new FileInfo(GetInstallFilePath);
            var stamp = info.LastWriteTimeUtc.Ticks + ":" + info.Length;
            if (string.Equals(stamp, capStamp, StringComparison.Ordinal)) return capOffUi;

            using var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(GetInstallFilePath);
            var types = asm.MainModule.Types;
            bool ok = types.Any(t => t.FullName == "StardewModdingAPI.Android.Threading.GameThreadAffinity") &&
                      types.Any(t => t.FullName == "StardewModdingAPI.Android.Threading.MainThreadDispatcher");
            capStamp = stamp;
            capOffUi = ok;
            return ok;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>NRT 4.5.2.6 自带游戏内 LoadingOverlay，不使用外层原生进度面板。</summary>
    public static bool HasStartupProgressApi() => false;

    public static bool ValidateSmapiZip(string zipPath) => IsValidSmapiZip(zipPath);

    /// <summary>兼容旧调用：任何旧代码请求安装非 NRT 4.5.2.6 的包都会被拦截并恢复内置包。</summary>
    public static void InstallSMAPIFromZipFile(string zipPath)
    {
        try
        {
            var activity = ActivityTool.CurrentActivity;
            string ver = ReadZipVersionString(zipPath);
            if (ver != BuiltInVersion)
            {
                Console.WriteLine("[HamioGate] SMAPI locked: ignored non-" + BuiltInVersion + " zip (" + ver + ")");
                EnforceLockedCore(activity, true);
                ToastNotifyTool.Notify("SMAPI 内核已锁定为 " + BuiltInVersion);
                return;
            }
            InstallFromZipInternal(zipPath);
            CoreChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Console.WriteLine("InstallSMAPIFromZipFile locked handler failed: " + ex);
        }
    }

    public static void EnsureRecommendedCoreOnce(Activity activity) => EnforceLockedCore(activity, true);

    /// <summary>轻量复查：文件指纹没变时零开销跳过；变了立刻重新执行锁死与清残留。</summary>
    public static void QuickVerifyLockedCore(Activity activity)
    {
        try
        {
            if (!IsInstalled || string.IsNullOrEmpty(verifiedStamp))
            {
                EnforceLockedCore(activity, false);
                return;
            }
            var info = new FileInfo(GetInstallFilePath);
            var stamp = info.LastWriteTimeUtc.Ticks + ":" + info.Length;
            if (!string.Equals(stamp, verifiedStamp, StringComparison.Ordinal))
                EnforceLockedCore(activity, true);
        }
        catch
        {
        }
    }

    public static void EnforceLockedCore(Activity activity) => EnforceLockedCore(activity, false);

    /// <summary>
    /// 每次启动执行：
    /// 1) 删除旧内核的一切外部残留（SmapiBackups 备份、版本目录内 smapi.zip、临时目录等）；
    /// 2) 清除 smapi-internal 下不属于 NRT 4.5.2.6 的所有残留 DLL/配置文件；
    /// 3) 若版本不是 NRT 4.5.2.6 或核心文件不一致/清出了残留，从 APK 内置包完整重装 NRT 4.5.2.6。
    /// </summary>
    public static void EnforceLockedCore(Activity activity, bool forceCheck)
    {
        if (activity == null) return;
        bool repaired = false;
        try
        {
            CleanExternalResidue(out bool foundExternalResidue);

            bool healthyBefore = IsLockedCoreHealthy();
            bool removedInternalFiles = false;
            if (healthyBefore)
            {
                WipeSmapiInternalNonWhitelisted(out int removed);
                removedInternalFiles = removed > 0;
            }

            bool needInstall = forceCheck || !healthyBefore || removedInternalFiles;
            if (needInstall)
            {
                string tempZip = Path.Combine(FileTool.ExternalFilesDir,
                    ".smapi-lock-tmp-" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    using (var asset = activity.Assets.Open(BuiltInAssetName))
                    using (var fs = File.Create(tempZip))
                        asset.CopyTo(fs);
                    InstallFromZipInternal(tempZip);
                    repaired = true;
                    Console.WriteLine("[HamioGate] locked SMAPI " + BuiltInVersion + " enforced");
                }
                finally
                {
                    try { File.Delete(tempZip); } catch { }
                }
            }

            // 重装后再扫一次目录残留，确保磁盘干净。
            CleanExternalResidue(out _);
        }
        catch (Exception ex)
        {
            Console.WriteLine("EnforceLockedCore failed: " + ex);
        }

        try
        {
            if (IsInstalled)
            {
                var info = new FileInfo(GetInstallFilePath);
                verifiedStamp = info.LastWriteTimeUtc.Ticks + ":" + info.Length;
            }
        }
        catch { }

        if (repaired)
        {
            try { CoreChanged?.Invoke(); } catch { }
        }
    }

    static bool IsLockedCoreHealthy()
    {
        try
        {
            if (!IsInstalled) return false;
            var current = GetCurrentVersion();
            if (current == null || current.ToString() != BuiltInVersion) return false;

            var activity = ActivityTool.CurrentActivity;
            long expected = GetBuiltInDllLength(activity);
            long actual = new FileInfo(GetInstallFilePath).Length;
            if (expected > 0 && actual != expected) return false;

            var internalDir = Path.Combine(GameAssemblyManager.AssembliesDirPath, "smapi-internal");
            if (Directory.Exists(internalDir) &&
                Directory.EnumerateFiles(internalDir, "*.dll", SearchOption.AllDirectories).Any())
                return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    static long GetBuiltInDllLength(Activity activity)
    {
        if (builtInDllLength > 0) return builtInDllLength;
        if (activity == null) return -1;
        try
        {
            string tmp = Path.Combine(activity.CacheDir.AbsolutePath, "smapi-ver-len.zip");
            using (var asset = activity.Assets.Open(BuiltInAssetName))
            using (var fs = File.Create(tmp))
                asset.CopyTo(fs);
            using (var zip = ZipFile.OpenRead(tmp))
            {
                var e = FindDllEntry(zip);
                if (e != null) builtInDllLength = e.Length;
            }
            try { File.Delete(tmp); } catch { }
            return builtInDllLength;
        }
        catch
        {
            return -1;
        }
    }

    static void CleanExternalResidue(out bool removedSomething)
    {
        removedSomething = false;
        string filesDir = FileTool.ExternalFilesDir;
        try
        {
            string backupDir = Path.Combine(filesDir, "SmapiBackups");
            if (Directory.Exists(backupDir))
            {
                try { Directory.Delete(backupDir, true); removedSomething = true; } catch { }
            }

            string activeArchive = Path.Combine(filesDir, ".smapi-active.zip");
            if (File.Exists(activeArchive))
            {
                try { File.Delete(activeArchive); removedSomething = true; } catch { }
            }

            foreach (var pattern in new[] { ".hg-core-staging-*", ".hg-old-internal-*", ".hg-core-stage-*", ".hg-old-int-*" })
            {
                foreach (var d in Directory.EnumerateDirectories(filesDir, pattern, SearchOption.TopDirectoryOnly).ToList())
                {
                    try { Directory.Delete(d, true); removedSomething = true; } catch { }
                }
            }
            foreach (var f in Directory.EnumerateFiles(filesDir, ".smapi-auto-*.zip", SearchOption.TopDirectoryOnly).ToList())
            {
                try { File.Delete(f); removedSomething = true; } catch { }
            }

            bool profilesDirty = false;
            foreach (var profile in VersionManager.Profiles)
            {
                if (profile == null) continue;
                string zip = profile.SmapiZipPath;
                if (File.Exists(zip))
                {
                    try { File.Delete(zip); removedSomething = true; } catch { }
                }
                string smapiFolder = Path.GetDirectoryName(zip);
                if (Directory.Exists(smapiFolder) &&
                    !Directory.EnumerateFileSystemEntries(smapiFolder).Any())
                {
                    try { Directory.Delete(smapiFolder); } catch { }
                }
                if (!string.Equals(profile.SmapiVersion, BuiltInVersion, StringComparison.Ordinal))
                {
                    profile.SmapiVersion = BuiltInVersion;
                    profilesDirty = true;
                }
            }
            if (profilesDirty)
            {
                try { VersionManager.SaveProfilesSafe(); } catch { }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("CleanExternalResidue error: " + ex.Message);
        }
    }

    static bool WipeSmapiInternalNonWhitelisted(out int removedFiles)
    {
        removedFiles = 0;
        try
        {
            string internalDir = Path.Combine(GameAssemblyManager.AssembliesDirPath, "smapi-internal");
            if (!Directory.Exists(internalDir)) return false;
            var allowRoot = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "config.json", "blacklist.json", "metadata.json", "config.user.json"
            };
            foreach (var file in Directory.EnumerateFiles(internalDir, "*", SearchOption.AllDirectories).ToList())
            {
                string rel = Path.GetRelativePath(internalDir, file).Replace('\\', '/');
                bool allowed = rel.StartsWith("i18n/", StringComparison.OrdinalIgnoreCase)
                    ? rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    : allowRoot.Contains(rel);
                if (!allowed)
                {
                    try { File.Delete(file); removedFiles++; } catch { }
                }
            }
            if (removedFiles > 0)
            {
                foreach (var dir in Directory.EnumerateDirectories(internalDir, "*", SearchOption.AllDirectories)
                    .OrderByDescending(d => d.Length).ToList())
                {
                    if (Path.GetFileName(dir).Equals("i18n", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                    {
                        try { Directory.Delete(dir); } catch { }
                    }
                }
            }
        }
        catch { }
        return removedFiles > 0;
    }

    static void InstallFromZipInternal(string smapiZipFilePath)
    {
        if (!IsValidSmapiZip(smapiZipFilePath))
            throw new Exception("内置 SMAPI Android 包无效");

        string stardewDir = GameAssemblyManager.AssembliesDirPath;
        Directory.CreateDirectory(stardewDir);
        string filesDir = FileTool.ExternalFilesDir;
        string staging = Path.Combine(filesDir, ".hg-core-stage-" + Guid.NewGuid().ToString("N"));
        string oldInternalBackup = null;

        try
        {
            Directory.CreateDirectory(staging);
            using (var zip = ZipFile.OpenRead(smapiZipFilePath))
            {
                var dllEntry = FindDllEntry(zip);
                if (dllEntry == null) throw new Exception("zip 内缺少 StardewModdingAPI.dll");
                string normalizedDll = dllEntry.FullName.Replace('\\', '/');
                int slash = normalizedDll.LastIndexOf('/');
                string prefix = slash < 0 ? "" : normalizedDll.Substring(0, slash + 1);

                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.FullName) ||
                        entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                        continue;
                    var normalized = entry.FullName.Replace('\\', '/');
                    if (!normalized.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var rel = normalized.Substring(prefix.Length);
                    var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0 || parts.Any(p => p == ".." || p.Contains(":")))
                        throw new Exception("压缩包包含非法路径");

                    var dest = Path.Combine(staging, string.Join(Path.DirectorySeparatorChar.ToString(), parts));
                    var rootFull = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                    if (!Path.GetFullPath(dest).StartsWith(rootFull, StringComparison.Ordinal))
                        throw new Exception("压缩包路径越界");
                    ZipFileTool.Extract(entry, dest);
                }
            }

            string stagingInternal = Path.Combine(staging, "smapi-internal");
            Directory.CreateDirectory(stagingInternal);

            string oldInternal = Path.Combine(stardewDir, "smapi-internal");
            string oldUserCfg = Path.Combine(oldInternal, "config.user.json");
            if (File.Exists(oldUserCfg))
                File.Copy(oldUserCfg, Path.Combine(stagingInternal, "config.user.json"), true);

            string stagingDotSmapi = Path.Combine(staging, ".smapi");
            if (Directory.Exists(stagingDotSmapi))
            {
                MergeSmapiDotDirectory(stagingDotSmapi, Path.Combine(filesDir, ".smapi"));
                Directory.Delete(stagingDotSmapi, true);
            }

            if (Directory.Exists(oldInternal))
            {
                oldInternalBackup = Path.Combine(filesDir,
                    ".hg-old-int-" + Guid.NewGuid().ToString("N"));
                Directory.Move(oldInternal, oldInternalBackup);
            }

            try
            {
                Directory.Move(stagingInternal, oldInternal);

                foreach (var obsolete in ObsoleteRootSmapIDlls)
                {
                    string p = Path.Combine(stardewDir, obsolete);
                    if (File.Exists(p)) try { File.Delete(p); } catch { }
                }

                foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.TopDirectoryOnly))
                {
                    string target = Path.Combine(stardewDir, Path.GetFileName(file));
                    File.Copy(file, target, true);
                }
            }
            catch
            {
                if (!Directory.Exists(oldInternal) && oldInternalBackup != null && Directory.Exists(oldInternalBackup))
                {
                    Directory.Move(oldInternalBackup, oldInternal);
                    oldInternalBackup = null;
                }
                throw;
            }
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            try { if (oldInternalBackup != null && Directory.Exists(oldInternalBackup)) Directory.Delete(oldInternalBackup, true); } catch { }
        }

        try
        {
            var state = GameCloner.GetClonerState();
            state.LastLauncherBuildCode = 0;
            state.SaveToFile();
        }
        catch { }

        capStamp = null;
        FileTool.ClearCache();
    }

    static void MergeSmapiDotDirectory(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(srcDir, file);
            string target = Path.Combine(dstDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target));

            if (string.Equals(rel.Replace('\\', '/'), "settings.json", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(target))
            {
                try
                {
                    var template = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file));
                    var existing = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(target));
                    var merged = new Newtonsoft.Json.Linq.JObject();
                    foreach (var prop in template.Properties())
                    {
                        var oldProp = existing.Property(prop.Name);
                        if (oldProp?.Value != null && oldProp.Value.Type == prop.Value.Type)
                            merged[prop.Name] = oldProp.Value.DeepClone();
                        else
                            merged[prop.Name] = prop.Value.DeepClone();
                    }
                    File.WriteAllText(target, merged.ToString());
                    continue;
                }
                catch { }
            }
            File.Copy(file, target, true);
        }
    }

    static bool IsValidSmapiZip(string zipPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) return false;
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = FindDllEntry(zip);
            if (entry == null) return false;
            using var es = entry.Open();
            using var ms = new MemoryStream();
            es.CopyTo(ms);
            ms.Position = 0;
            using var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(ms);
            return asm.MainModule.Types.Any(t => t.FullName == "StardewModdingAPI.Android.AndroidBuildInfo" ||
                                                t.FullName == "StardewModdingAPI.Mobile.SMAPIAndroidBuild");
        }
        catch
        {
            return false;
        }
    }

    static string ReadZipVersionString(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = FindDllEntry(zip);
            if (entry == null) return null;
            using var es = entry.Open();
            using var ms = new MemoryStream();
            es.CopyTo(ms);
            ms.Position = 0;
            using var asm = Mono.Cecil.AssemblyDefinition.ReadAssembly(ms);
            var field = asm.MainModule.Types.FirstOrDefault(t => t.FullName == "StardewModdingAPI.EarlyConstants")
                ?.Fields.FirstOrDefault(p => p.Name == "RawApiVersionForAndroid");
            return field?.Constant as string;
        }
        catch
        {
            return null;
        }
    }

    static ZipArchiveEntry FindDllEntry(ZipArchive zip)
        => zip.Entries
            .Where(e => Path.GetFileName(e.FullName.Replace('\\', '/'))
                .Equals(StardewModdingAPIFileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName.Count(c => c == '/' || c == '\\'))
            .FirstOrDefault();
}
