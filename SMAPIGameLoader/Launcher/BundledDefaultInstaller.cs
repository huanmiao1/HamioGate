using Android.App;
using Android.Content.Res;
using Android.Views;
using Android.Widget;
using Newtonsoft.Json;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     一次性直装分支：首次启动时把 APK 内置的默认版本整合包解压到默认版本，
///     不影响普通版本的导入/管理逻辑。普通构建不包含 default-version.zip 时不会触发。
/// </summary>
internal static class BundledDefaultInstaller
{
    public const string AssetName = "default-version.zip";
    const string InstalledKey = "hamiogate.direct.defaultbundle.v1";
    const string ManifestEntryName = "hamiogate.json";
    const string SmapiEntryName = "SMAPI/SMAPI.zip";

    static bool installing;

    public static bool IsInstalling => installing;

    public static bool ShouldInstall(Activity activity)
    {
        try
        {
            if (installing || Preferences.Get(InstalledKey, false))
                return false;
            if (!AssetExists(activity, AssetName))
                return false;

            VersionManager.EnsureInitialized();
            var active = VersionManager.Active;
            if (active == null || !active.IsDefault)
                return false;

            // 只处理干干净净的首次安装，避免覆盖用户已经导入的版本/模组
            if (VersionManager.Profiles.Count != 1)
                return false;
            return IsEmptyDir(VersionManager.LiveModsDir) &&
                   IsEmptyDir(VersionManager.LiveSavesDir);
        }
        catch (Exception ex)
        {
            Console.WriteLine("default bundle check failed: " + ex);
            return false;
        }
    }

    public static void InstallWithUi(Activity activity, Action onDone)
    {
        if (installing)
        {
            onDone?.Invoke();
            return;
        }
        installing = true;

        var overlay = BuildOverlay(activity, out var statusView, out var progressBar);
        activity.SetContentView(overlay);
        activity.Window.AddFlags(WindowManagerFlags.KeepScreenOn);

        Task.Run(() =>
        {
            var succeeded = false;
            try
            {
                Install(activity, (percent, message) =>
                {
                    activity.RunOnUiThread(() =>
                    {
                        if (activity.IsFinishing)
                            return;
                        progressBar.Progress = Math.Max(0, Math.Min(100, percent));
                        statusView.Text = message;
                    });
                });

                Preferences.Set(InstalledKey, true);
                succeeded = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine("default bundle install failed: " + ex);
                activity.RunOnUiThread(() =>
                {
                    if (activity.IsFinishing)
                        return;
                    ErrorDialogTool.Show(ex, "默认版本准备失败");
                });
            }
            finally
            {
                installing = false;
                activity.RunOnUiThread(() =>
                {
                    if (activity.IsFinishing)
                        return;
                    activity.Window.ClearFlags(WindowManagerFlags.KeepScreenOn);
                    onDone?.Invoke();
                });
            }

            if (!succeeded)
                Console.WriteLine("default bundle was not applied; keep it retryable on next launch");
        });
    }

    static View BuildOverlay(Activity activity, out TextView statusView, out ProgressBar progressBar)
    {
        var root = new FrameLayout(activity);
        root.Background = UiKit.PageBackground(activity);

        var card = UiKit.Card(activity, 22f);
        card.SetPadding(UiKit.Dp(activity, 22), UiKit.Dp(activity, 20),
            UiKit.Dp(activity, 22), UiKit.Dp(activity, 20));
        card.Orientation = Android.Widget.Orientation.Vertical;

        var overline = UiKit.Text(activity, "HAMIOGATE", 9.5f, UiKit.Accent, true);
        card.AddView(overline);

        var title = UiKit.Text(activity, LanguageManager.T("正在准备默认版本"), 22f, UiKit.TextMain, true);
        title.SetPadding(0, UiKit.Dp(activity, 5), 0, 0);
        card.AddView(title);

        statusView = UiKit.Text(activity, LanguageManager.T("首次启动，正在解压内置整合包…"), 12f, UiKit.TextGray);
        statusView.SetLineSpacing(0f, 1.2f);
        statusView.SetPadding(0, UiKit.Dp(activity, 10), 0, UiKit.Dp(activity, 10));
        card.AddView(statusView);

        progressBar = new ProgressBar(activity, null,
            Android.Resource.Attribute.ProgressBarStyleHorizontal);
        progressBar.Indeterminate = false;
        progressBar.Max = 100;
        progressBar.Progress = 0;
        progressBar.ProgressTintList = ColorStateList.ValueOf(UiKit.Accent);
        progressBar.ProgressBackgroundTintList = ColorStateList.ValueOf(UiKit.Stroke);
        var progressLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 7));
        progressLp.TopMargin = UiKit.Dp(activity, 2);
        card.AddView(progressBar, progressLp);

        var hint = UiKit.Text(activity,
            LanguageManager.T("首次启动需要解压约 350 MB 的整合包，请保持应用在前台。完成后会直接进入默认版本。"),
            10.5f, UiKit.TextMuted);
        hint.SetLineSpacing(0f, 1.2f);
        hint.SetPadding(0, UiKit.Dp(activity, 10), 0, 0);
        card.AddView(hint);

        var cardLp = new FrameLayout.LayoutParams(
            UiKit.Dp(activity, 320), ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Center);
        root.AddView(card, cardLp);
        return root;
    }

    static void Install(Activity activity, Action<int, string> progress)
    {
        var staging = Path.Combine(FileTool.ExternalFilesDir, ".direct-bundle-staging");
        var stagingMods = Path.Combine(staging, "Mods");
        var stagingSaves = Path.Combine(staging, "Saves");
        var stagingSmapi = Path.Combine(staging, "SMAPI.zip");

        if (Directory.Exists(staging))
            Directory.Delete(staging, true);
        Directory.CreateDirectory(stagingMods);
        Directory.CreateDirectory(stagingSaves);

        try
        {
            progress(2, "正在复制内置整合包…");
            var zipPath = Path.Combine(staging, "default-version.zip");
            using (var input = activity.Assets.Open(AssetName))
            using (var output = File.Create(zipPath))
                input.CopyTo(output);

            BundleManifest manifest;
            int dataEntryCount;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var manifestEntry = zip.GetEntry(ManifestEntryName);
                if (manifestEntry == null)
                    throw new Exception("内置整合包缺少 " + ManifestEntryName);
                using (var reader = new StreamReader(manifestEntry.Open()))
                    manifest = JsonConvert.DeserializeObject<BundleManifest>(reader.ReadToEnd());

                if (manifest == null ||
                    !string.Equals(manifest.Format, "HamioGate.VersionBundle", StringComparison.Ordinal))
                    throw new Exception("内置整合包格式无效");
                if (manifest.FormatVersion != 1)
                    throw new Exception("内置整合包版本不受支持：" + manifest.FormatVersion);
                manifest.Mods ??= new List<string>();
                manifest.Saves ??= new List<string>();

                var smapiEntry = zip.GetEntry(SmapiEntryName);
                if (smapiEntry == null)
                    throw new Exception("内置整合包缺少 SMAPI/SMAPI.zip");
                ZipFileTool.Extract(smapiEntry, stagingSmapi);
                if (!SMAPIInstaller.ValidateSmapiZip(stagingSmapi))
                    throw new Exception("内置整合包里的 SMAPI 包无效");

                dataEntryCount = zip.Entries.Count(e =>
                    !e.FullName.EndsWith("/") &&
                    !e.FullName.Replace('\\', '/').TrimStart('/').Equals(ManifestEntryName, StringComparison.OrdinalIgnoreCase) &&
                    !e.FullName.Replace('\\', '/').TrimStart('/').Equals(SmapiEntryName, StringComparison.OrdinalIgnoreCase));

                progress(12, "正在解压模组与存档…");
                var done = 0;
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith("/"))
                        continue;

                    var name = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (name.Equals(ManifestEntryName, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(SmapiEntryName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string prefix;
                    string root;
                    if (name.StartsWith("Mods/", StringComparison.OrdinalIgnoreCase))
                    {
                        prefix = "Mods/";
                        root = stagingMods;
                    }
                    else if (name.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase))
                    {
                        prefix = "Saves/";
                        root = stagingSaves;
                    }
                    else
                    {
                        continue;
                    }

                    var rel = name.Substring(prefix.Length);
                    if (!IsSafeRelativePath(rel))
                        throw new Exception("内置整合包包含非法路径");

                    var dest = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    EnsureInside(root, dest);
                    ZipFileTool.Extract(entry, dest);

                    done++;
                    if (done % 40 == 0 || done == dataEntryCount)
                    {
                        var percent = 12 + (int)(done * 68L / Math.Max(1, dataEntryCount));
                        progress(percent, "正在解压模组与存档 " + done + "/" + dataEntryCount);
                    }
                }
            }

            progress(82, "正在应用默认版本…");
            ReplaceDirectory(stagingMods, VersionManager.LiveModsDir);
            ReplaceDirectory(stagingSaves, VersionManager.LiveSavesDir);
            WriteModOrder(VersionManager.LiveModsDir, manifest.Mods);

            var active = VersionManager.Active;
            if (active == null)
                throw new Exception("默认版本初始化失败");

            progress(90, "正在安装 SMAPI " + manifest.SmapiVersion + "…");
            VersionManager.SetSmapiBundle(active, manifest.SmapiVersion, stagingSmapi);
            SMAPIInstaller.InstallSMAPIFromZipFile(stagingSmapi);
            progress(100, "默认版本准备完成");
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
            catch
            {
                // 下次启动可以重新清理
            }
        }
    }

    static void ReplaceDirectory(string source, string destination)
    {
        if (!Directory.Exists(source))
            throw new Exception("整合包解压结果不完整");
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        if (Directory.Exists(destination))
            Directory.Delete(destination, true);
        Directory.Move(source, destination);
    }

    static void WriteModOrder(string modsDir, List<string> mods)
    {
        try
        {
            var order = mods.Where(IsSafeRelativePath).Distinct().ToList();
            if (order.Count > 0)
                File.WriteAllLines(Path.Combine(modsDir, ".mod-order.txt"), order);
        }
        catch
        {
            // 排序失败不影响模组加载
        }
    }

    static bool IsSafeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        path = path.Replace('\\', '/');
        if (path.StartsWith("/") || path.Contains(":"))
            return false;
        return path.Split('/').All(part => part != ".." && part.Length > 0);
    }

    static void EnsureInside(string root, string path)
    {
        var rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var pathFull = Path.GetFullPath(path);
        if (!pathFull.StartsWith(rootFull, StringComparison.Ordinal))
            throw new Exception("内置整合包包含非法路径");
    }

    static bool IsEmptyDir(string dir)
    {
        try
        {
            return !Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).Any();
        }
        catch
        {
            return false;
        }
    }

    static bool AssetExists(Activity activity, string name)
    {
        try
        {
            using (var stream = activity.Assets.Open(name))
                return stream != null;
        }
        catch
        {
            return false;
        }
    }
}
