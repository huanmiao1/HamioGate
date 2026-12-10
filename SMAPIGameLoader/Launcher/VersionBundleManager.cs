using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Launcher;

internal sealed class BundleModItem
{
    public string Name;
    public string Version;
    public string RelPath;
    public string Dir;
    public bool Enabled;
}

internal sealed class BundleSaveItem
{
    public string Name;
    public string Dir;
    public DateTime Modified;
    public long Size;
    public int Files;
}

internal sealed class BundleManifest
{
    public string Format { get; set; } = "HamioGate.VersionBundle";
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; }
    public long CreatedAt { get; set; }
    public string SmapiVersion { get; set; }
    public string SmapiEntry { get; set; } = VersionBundleManager.SmapiEntryName;
    public List<string> Mods { get; set; } = new List<string>();
    public List<string> Saves { get; set; } = new List<string>();
}

internal sealed class BundleInspection
{
    public BundleManifest Manifest;
    public int ModCount;
    public int SaveCount;
    public string SmapiVersion;
}

/// <summary>
///     版本整合包：当前版本的所选 Mods + Saves + 当前 SMAPI 包。
///     导入时解压成一个全新的版本，并切换过去。
/// </summary>
internal static class VersionBundleManager
{
    public const string ManifestEntryName = "hamiogate.json";
    public const string SmapiEntryName = "SMAPI/SMAPI.zip";

    public static List<BundleModItem> ScanMods(VersionProfile profile)
    {
        var result = new List<BundleModItem>();
        var root = GetModsRoot(profile);
        if (root == null || !Directory.Exists(root))
            return result;

        ScanModsRecursive(root, root, false, result);

        // 按当前版本的 .mod-order.txt 还原实际加载顺序
        var ordered = new List<BundleModItem>();
        try
        {
            var orderFile = Path.Combine(root, ".mod-order.txt");
            if (File.Exists(orderFile))
            {
                foreach (var rel in File.ReadAllLines(orderFile).Where(x => !string.IsNullOrWhiteSpace(x)))
                {
                    var hit = result.FirstOrDefault(m => m.RelPath == rel);
                    if (hit != null && !ordered.Contains(hit))
                        ordered.Add(hit);
                }
            }
        }
        catch
        {
            // ignore order failures
        }

        foreach (var item in result.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!ordered.Contains(item))
                ordered.Add(item);
        }
        return ordered;
    }

    public static List<BundleSaveItem> ScanSaves(VersionProfile profile)
    {
        var result = new List<BundleSaveItem>();
        var root = GetSavesRoot(profile);
        if (root == null || !Directory.Exists(root))
            return result;

        foreach (var dir in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith("."))
                continue;

            long size = 0;
            int files = 0;
            DateTime modified = Directory.GetLastWriteTime(dir);
            try
            {
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    size += new FileInfo(file).Length;
                    files++;
                    var t = File.GetLastWriteTime(file);
                    if (t > modified)
                        modified = t;
                }
            }
            catch
            {
                // ignore partial permission errors
            }

            result.Add(new BundleSaveItem
            {
                Name = name,
                Dir = dir,
                Modified = modified,
                Size = size,
                Files = files,
            });
        }

        result.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        return result;
    }

    public static string CreateExportArchive(Activity activity, VersionProfile profile,
        string bundleName, IList<BundleModItem> mods, IList<BundleSaveItem> saves,
        out string fileName)
    {
        var zipPath = Path.Combine(Application.Context.CacheDir.AbsolutePath,
            "bundle-export-" + Guid.NewGuid().ToString("N") + ".zip");
        SmapiSource smapi = null;

        var safeName = SafeFileName(bundleName);
        if (safeName.Length == 0)
            safeName = SafeFileName(profile.Name + "-整合包");
        if (!safeName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            safeName += ".zip";
        fileName = safeName;

        try
        {
            smapi = ResolveSmapi(activity, profile);

            var manifest = new BundleManifest
            {
                Name = string.IsNullOrWhiteSpace(bundleName) ? profile.Name : bundleName.Trim(),
                CreatedAt = DateTimeOffset.Now.ToUnixTimeSeconds(),
                SmapiVersion = smapi.Version,
            };

            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var mod in mods ?? Array.Empty<BundleModItem>())
                {
                    if (!Directory.Exists(mod.Dir))
                        continue;
                    manifest.Mods.Add(mod.RelPath);
                    AddDirectory(zip, mod.Dir, "Mods/" + mod.RelPath);
                }

                foreach (var save in saves ?? Array.Empty<BundleSaveItem>())
                {
                    if (!Directory.Exists(save.Dir))
                        continue;
                    manifest.Saves.Add(save.Name);
                    AddDirectory(zip, save.Dir, "Saves/" + save.Name);
                }

                AddTextEntry(zip, ManifestEntryName,
                    JsonConvert.SerializeObject(manifest, Formatting.Indented));
                AddFile(zip, smapi.ZipPath, SmapiEntryName);
            }

            return zipPath;
        }
        catch
        {
            try
            {
                if (File.Exists(zipPath))
                    File.Delete(zipPath);
            }
            catch { }
            throw;
        }
        finally
        {
            try
            {
                if (smapi?.IsTemp == true && File.Exists(smapi.ZipPath))
                    File.Delete(smapi.ZipPath);
            }
            catch
            {
                // ignore
            }

        }
    }

    public static BundleInspection Inspect(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var manifestEntry = zip.GetEntry(ManifestEntryName);
        if (manifestEntry == null)
            throw new Exception("不是 HamioGate 整合包：缺少 " + ManifestEntryName);

        BundleManifest manifest;
        using (var reader = new StreamReader(manifestEntry.Open()))
        {
            manifest = JsonConvert.DeserializeObject<BundleManifest>(reader.ReadToEnd());
        }

        if (manifest == null)
            throw new Exception("整合包清单无法解析");
        if (!string.Equals(manifest.Format, "HamioGate.VersionBundle", StringComparison.Ordinal))
            throw new Exception("不是 HamioGate 整合包");
        if (manifest.FormatVersion < 1 || manifest.FormatVersion > 1)
            throw new Exception("整合包格式版本不受支持：" + manifest.FormatVersion);

        var smapiEntry = zip.GetEntry(SmapiEntryName);
        if (smapiEntry == null)
            throw new Exception("整合包缺少 SMAPI 包，无法还原导出时的 SMAPI 版本");

        manifest.Mods ??= new List<string>();
        manifest.Saves ??= new List<string>();

        return new BundleInspection
        {
            Manifest = manifest,
            ModCount = manifest.Mods.Count,
            SaveCount = manifest.Saves.Count,
            SmapiVersion = string.IsNullOrWhiteSpace(manifest.SmapiVersion)
                ? "未知"
                : manifest.SmapiVersion,
        };
    }

    public static VersionProfile Import(Activity activity, string zipPath, string requestedName)
    {
        var staging = Path.Combine(Application.Context.CacheDir.AbsolutePath,
            "bundle-import-" + Guid.NewGuid().ToString("N"));
        var stagingMods = Path.Combine(staging, "Mods");
        var stagingSaves = Path.Combine(staging, "Saves");
        Directory.CreateDirectory(stagingMods);
        Directory.CreateDirectory(stagingSaves);

        try
        {
            BundleManifest manifest;
            var stagingSmapi = Path.Combine(staging, "smapi.zip");

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var manifestEntry = zip.GetEntry(ManifestEntryName);
                if (manifestEntry == null)
                    throw new Exception("不是 HamioGate 整合包：缺少 " + ManifestEntryName);

                using (var reader = new StreamReader(manifestEntry.Open()))
                {
                    manifest = JsonConvert.DeserializeObject<BundleManifest>(reader.ReadToEnd());
                }

                if (manifest == null)
                    throw new Exception("整合包清单无法解析");
                if (!string.Equals(manifest.Format, "HamioGate.VersionBundle", StringComparison.Ordinal))
                    throw new Exception("不是 HamioGate 整合包");

                manifest.Mods ??= new List<string>();
                manifest.Saves ??= new List<string>();

                var smapiEntry = zip.GetEntry(SmapiEntryName);
                if (smapiEntry == null)
                    throw new Exception("整合包缺少 SMAPI 包，无法还原导出时的 SMAPI 版本");
                ZipFileTool.Extract(smapiEntry, stagingSmapi);

                if (!SMAPIInstaller.ValidateSmapiZip(stagingSmapi))
                    throw new Exception("整合包里的 SMAPI 包无效");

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
                        throw new Exception("整合包包含非法路径，已停止导入");

                    var dest = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    EnsureInside(root, dest);
                    ZipFileTool.Extract(entry, dest);
                }
            }

            var profile = VersionManager.Create(requestedName);
            CopyDirectory(stagingMods, profile.ModsDir);
            CopyDirectory(stagingSaves, profile.SavesDir);

            Directory.CreateDirectory(Path.GetDirectoryName(profile.SmapiZipPath));
            File.Copy(stagingSmapi, profile.SmapiZipPath, true);
            profile.SmapiVersion = manifest.SmapiVersion;
            WriteModOrder(profile.ModsDir, manifest.Mods);
            VersionManager.SetSmapiBundle(profile, manifest.SmapiVersion, stagingSmapi);

            // 导入后直接成为当前版本
            VersionManager.SwitchTo(profile);
            return profile;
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
                // ignore
            }
        }
    }

    static void ScanModsRecursive(string root, string dir, bool parentDisabled,
        List<BundleModItem> result)
    {
        if (!Directory.Exists(dir))
            return;

        var manifestPath = Path.Combine(dir, "manifest.json");
        if (File.Exists(manifestPath) && dir != root)
        {
            string name = Path.GetFileName(dir);
            string version = "-";
            try
            {
                var manifest = JObject.Parse(File.ReadAllText(manifestPath));
                name = manifest["Name"]?.ToString() ?? name;
                version = manifest["Version"]?.ToString() ?? "-";
            }
            catch
            {
                // ignore broken manifest
            }

            var rel = Path.GetRelativePath(root, dir).Replace('\\', '/');
            bool enabled = !parentDisabled &&
                !Path.GetFileName(dir).StartsWith(".") &&
                !Path.GetFileName(dir).EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

            result.Add(new BundleModItem
            {
                Name = name,
                Version = version,
                RelPath = rel,
                Dir = dir,
                Enabled = enabled,
            });
            return;
        }

        foreach (var child in Directory.GetDirectories(dir))
        {
            var childName = Path.GetFileName(child);
            if (childName.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                childName.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))
                continue;

            var disabled = parentDisabled ||
                childName.StartsWith(".") ||
                childName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            ScanModsRecursive(root, child, disabled, result);
        }
    }

    static string GetModsRoot(VersionProfile profile)
    {
        if (profile == null)
            return null;
        return VersionManager.IsActive(profile) ? VersionManager.LiveModsDir : profile.ModsDir;
    }

    static string GetSavesRoot(VersionProfile profile)
    {
        if (profile == null)
            return null;
        return VersionManager.IsActive(profile) ? VersionManager.LiveSavesDir : profile.SavesDir;
    }

    sealed class SmapiSource
    {
        public string ZipPath;
        public string Version;
        public bool IsTemp;
    }

    static SmapiSource ResolveSmapi(Activity activity, VersionProfile profile)
    {
        var activeZip = SMAPIInstaller.GetActiveBundleZipPath();
        if (activeZip != null && SMAPIInstaller.ValidateSmapiZip(activeZip))
        {
            var current = SMAPIInstaller.GetCurrentVersion()?.ToString();
            if (string.IsNullOrWhiteSpace(current) || current.StartsWith("0.0.0"))
                current = profile?.SmapiVersion;
            if (string.IsNullOrWhiteSpace(current))
                current = SMAPIInstaller.BuiltInVersion;

            return new SmapiSource { ZipPath = activeZip, Version = current };
        }

        if (profile != null && !VersionManager.IsActive(profile) &&
            File.Exists(profile.SmapiZipPath) &&
            SMAPIInstaller.ValidateSmapiZip(profile.SmapiZipPath))
        {
            return new SmapiSource
            {
                ZipPath = profile.SmapiZipPath,
                Version = string.IsNullOrWhiteSpace(profile.SmapiVersion)
                    ? SMAPIInstaller.BuiltInVersion
                    : profile.SmapiVersion,
            };
        }

        // 老数据没有归档包时，如果当前安装的就是内置版本，直接取 APK 内置 zip
        var installedVersion = SMAPIInstaller.GetCurrentVersion()?.ToString();
        if (!SMAPIInstaller.IsInstalled || string.IsNullOrWhiteSpace(installedVersion) ||
            installedVersion == SMAPIInstaller.BuiltInVersion)
        {
            var temp = Path.Combine(Application.Context.CacheDir.AbsolutePath,
                "bundle-smapi-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using var asset = activity.Assets.Open(SMAPIInstaller.BuiltInAssetName);
                using var output = File.Create(temp);
                asset.CopyTo(output);
            }
            catch (Exception ex)
            {
                throw new Exception("无法读取内置 4.3.2.5 内核包，请重启应用后再导出", ex);
            }

            if (!SMAPIInstaller.ValidateSmapiZip(temp))
            {
                try { File.Delete(temp); } catch { }
                throw new Exception("内置 SMAPI 包校验失败，请重新安装 SMAPI 后再导出");
            }

            return new SmapiSource
            {
                ZipPath = temp,
                Version = SMAPIInstaller.BuiltInVersion,
                IsTemp = true,
            };
        }

        throw new Exception("当前内核包没有归档，请重启应用重新安装内置 4.3.2.5 后再导出");
    }

    static void AddDirectory(ZipArchive zip, string sourceDir, string entryPrefix)
    {
        var fullSource = Path.GetFullPath(sourceDir);
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(fullSource, file).Replace('\\', '/');
            AddFile(zip, file, entryPrefix + "/" + rel);
        }

        // 保留空目录
        foreach (var dir in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(fullSource, dir).Replace('\\', '/');
            zip.CreateEntry(entryPrefix + "/" + rel + "/", CompressionLevel.NoCompression);
        }
    }

    static void AddFile(ZipArchive zip, string file, string entryName)
    {
        var entry = zip.CreateEntry(entryName.Replace('\\', '/'), CompressionLevel.Optimal);
        using var output = entry.Open();
        using var input = File.OpenRead(file);
        input.CopyTo(output);
    }

    static void AddTextEntry(ZipArchive zip, string entryName, string text)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(text);
    }

    static void CopyDirectory(string source, string destination)
    {
        if (!Directory.Exists(source))
            return;

        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, dir);
            Directory.CreateDirectory(Path.Combine(destination, rel));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var dest = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(file, dest, true);
        }
    }

    static void WriteModOrder(string modsDir, List<string> mods)
    {
        try
        {
            var order = mods.Where(IsSafeRelativePath).Distinct().ToList();
            if (order.Count == 0)
                return;
            File.WriteAllLines(Path.Combine(modsDir, ".mod-order.txt"), order);
        }
        catch
        {
            // ignore order failures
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
            throw new Exception("整合包包含非法路径，已停止导入");
    }

    static string SafeFileName(string name)
    {
        name = (name ?? string.Empty).Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Replace('/', '_').Replace('\\', '_');
        if (name.Length > 80)
            name = name.Substring(0, 80);
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - 4);
        return name;
    }

}
