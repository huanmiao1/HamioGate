using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

public sealed class ModZipImportResult
{
    public int Count { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<string> Targets { get; init; } = Array.Empty<string>();
}

/// <summary>
/// 把 ZIP 安装到用户选择的 Mods 合集/文件夹。只支持 ZIP，不含 7z/RAR。
/// 先在临时目录解压并检查 manifest.json，再移动，不会把半成品留在 Mods。
/// </summary>
public static class ModZipImportService
{
    public static Task<ModZipImportResult> ImportAsync(string zipPath, string targetRoot,
        CancellationToken ct = default, string modName = "", string parentModId = "",
        string parentModName = "", bool translationTarget = false)
        => Task.Run(() => Import(zipPath, targetRoot, ct, modName, parentModId, parentModName,
            translationTarget), ct);

    /// <summary>用户已经明确选了“要汉化的 Mod 文件夹”，直接按原路径覆盖。</summary>
    public static Task<ModZipImportResult> ImportTranslationAsync(string zipPath,
        string targetModDir, string targetName = "", CancellationToken ct = default)
        => Task.Run(() => MergeTranslation(zipPath, targetModDir, targetName), ct);

    static ModZipImportResult Import(string zipPath, string targetRoot, CancellationToken ct,
        string modName = "", string parentModId = "", string parentModName = "",
        bool translationTarget = false)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            throw new IOException("ZIP 文件不存在。");
        if (!zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("当前只支持 ZIP 安装。");
        if (string.IsNullOrWhiteSpace(targetRoot))
            throw new IOException("没有选择安装目录。");

        Directory.CreateDirectory(targetRoot);
        if (translationTarget)
            return MergeTranslation(zipPath, targetRoot, modName);

        // 先判断是不是“纯翻译包”：只有 i18n/*.json，没有代码/内容文件。
        // 是的话不新建 Mod 文件夹，直接合并进已安装的原 Mod。
        var roots = new List<string> { targetRoot, VersionManager.LiveModsDir };
        try
        {
            foreach (var profile in VersionManager.Profiles)
                if (!string.IsNullOrWhiteSpace(profile?.ModsDir)) roots.Add(profile.ModsDir);
        }
        catch { }

        var detection = TranslationPack.Detect(zipPath, roots.Distinct().ToList(),
            modName, Path.GetFileName(zipPath), parentModId, parentModName);
        if (detection.IsTranslation)
        {
            // 下载前用户可能已经进到了某个 Mod 文件夹，这时以用户选择为准。
            var target = TranslationPack.LooksLikeModFolder(targetRoot)
                ? targetRoot
                : detection.TargetPath;
            if (string.IsNullOrWhiteSpace(target))
            {
                // 只是名字像翻译、包里没有 i18n，也没匹配到目标：按普通 Mod 安装，
                // 避免把 “Chinese New Year” 这类正常 Mod 误判成翻译包。
                if (detection.LanguageFiles.Count == 0)
                    goto normalInstall;
                throw new InvalidDataException(
                    "这是翻译包，但没有自动匹配到对应的原 Mod。" +
                    "请在下载中心点“安装”，进入要汉化的 Mod 文件夹后再确认覆盖。");
            }

            var name = TranslationPack.LooksLikeModFolder(targetRoot)
                ? Path.GetFileName(targetRoot)
                : detection.TargetName;
            return MergeTranslation(zipPath, target, name);
        }

    normalInstall:
        // staging 放在 ExternalFilesDir 下（与 Mods 同一存储卷），落位时 Directory.Move 直接原子改名，
        // 不再跨 /data 与 /sdcard 复制几百 MB，也不会再抛 Cross-device link。
        var staging = Path.Combine(FileTool.ExternalFilesDir, ".hg-staging",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ModPackagePlanner.ExtractZipSafe(zipPath, staging, ct);
            ModPackagePlanner.ExpandNestedModZips(staging, ct);

            var units = ModPackagePlanner.CollectInstallableUnits(staging);
            if (units.Count == 0)
                throw new InvalidDataException(
                    "ZIP 内没有找到 manifest.json（含内层 ZIP 检查），不能作为 SMAPI 模组包安装。");

            string fallbackName = Path.GetFileNameWithoutExtension(zipPath);
            if (!string.IsNullOrWhiteSpace(modName) &&
                !modName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                fallbackName = modName;

            // 判断用户是否安装到当前激活的 Mods 库；是则在整个 Mods 库范围查重 UniqueID。
            string searchRoot = targetRoot;
            try
            {
                var liveRoot = Path.GetFullPath(VersionManager.LiveModsDir)
                    .TrimEnd(Path.DirectorySeparatorChar);
                var targetFull = Path.GetFullPath(targetRoot)
                    .TrimEnd(Path.DirectorySeparatorChar);
                if (string.Equals(targetFull, liveRoot, StringComparison.OrdinalIgnoreCase) ||
                    targetFull.StartsWith(liveRoot + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    searchRoot = VersionManager.LiveModsDir;
            }
            catch { }

            var backupRoot = Path.Combine(FileTool.ExternalFilesDir, ".hg-mod-backups",
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 4));

            var summary = ModPackagePlanner.PlaceUnits(units, staging, targetRoot,
                searchRoot, fallbackName, backupRoot, ct);

            var targets = summary.Units.Select(u => u.Dir).ToList();
            var sb = new System.Text.StringBuilder();
            if (summary.UpdatedCount > 0 && summary.Units.Count > summary.UpdatedCount)
            {
                sb.Append("完成：更新 ").Append(summary.UpdatedCount).Append(" 个，新增 ")
                  .Append(summary.Units.Count - summary.UpdatedCount).Append(" 个模组。");
            }
            else if (summary.UpdatedCount > 0)
            {
                sb.Append("已原位更新 ").Append(summary.UpdatedCount)
                  .Append(" 个模组（未产生重复副本）。");
            }
            else
            {
                sb.Append("已安装 ").Append(summary.Units.Count).Append(" 个模组：");
                sb.Append(string.Join("、", summary.Units.Take(8).Select(u =>
                    string.IsNullOrWhiteSpace(u.Name) ? Path.GetFileName(u.Dir) : u.Name)));
                if (summary.Units.Count > 8) sb.Append(" 等");
            }

            if (summary.PreservedConfigCount > 0)
                sb.Append("\n已保留 ").Append(summary.PreservedConfigCount).Append(" 个模组原有的 config.json 配置。");
            if (summary.RemovedDuplicates > 0)
                sb.Append("\n已清理 ").Append(summary.RemovedDuplicates).Append(" 份旧重复副本（避免同 UniqueID 冲突）。");
            if (summary.UpdatedCount > 0)
                sb.Append("\n旧版本已备份到外部私有目录 .hg-mod-backups（不在 Mods 内，不影响加载）。");
            if (!string.IsNullOrWhiteSpace(summary.WrapperDir))
                sb.Append("\n压缩包含多个模组，已统一放进外层文件夹「")
                  .Append(Path.GetFileName(summary.WrapperDir))
                  .Append("」，在模组列表里会显示为一个合集，可整体开关。");

            // 体检功能已按用户要求移除，不再追加体检提示。

            FileTool.ClearCache();
            return new ModZipImportResult
            {
                Count = summary.Units.Count,
                Targets = targets,
                Message = sb.ToString()
            };
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
        }
    }

    static ModZipImportResult MergeTranslation(string zipPath, string targetPath,
        string targetName = "")
    {
        if (string.IsNullOrWhiteSpace(targetPath) || !Directory.Exists(targetPath))
            throw new DirectoryNotFoundException("要覆盖的 Mod 文件夹不存在。");

        var merge = TranslationPack.Merge(zipPath, targetPath, targetName);
        var name = string.IsNullOrWhiteSpace(targetName)
            ? Path.GetFileName(targetPath) : targetName;
        var message = "已把翻译合并到 " + name + "（" + merge.Files.Count + " 个文件）";
        if (merge.Folders.Count > 0)
            message += "，涉及 " + string.Join("、", merge.Folders.Take(8)) +
                       (merge.Folders.Count > 8 ? " 等文件夹" : " 文件夹");
        if (merge.BackedUp.Count > 0)
            message += "；同名覆盖前备份了 " + merge.BackedUp.Count + " 个旧文件到 " +
                       ".hg-translation-backups/" + Path.GetFileName(merge.BackupDir);
        if (merge.Skipped.Count > 0)
            message += "；跳过 " + merge.Skipped.Count + " 个非翻译文件（如原 Mod 的 manifest.json）";
        return new ModZipImportResult
        {
            Count = 0,
            Targets = new[] { targetPath },
            Message = message
        };
    }

    static void MoveDirectory(string source, string target, CancellationToken ct)
    {
        try
        {
            Directory.Move(source, target);
            return;
        }
        catch (IOException ex)
        {
            // Android 临时目录和应用外部 Mods 目录经常不在同一个文件系统，
            // Directory.Move 会抛出 "Cross-device link"。改为复制后删除源目录。
            Console.WriteLine("directory move fallback: " + ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.WriteLine("directory move fallback: " + ex.Message);
        }

        try
        {
            CopyDirectory(source, target, ct);
        }
        catch
        {
            try { if (Directory.Exists(target)) Directory.Delete(target, true); } catch { }
            throw;
        }
        Directory.Delete(source, true);
    }

    static void CopyDirectory(string source, string target, CancellationToken ct)
    {
        var sourceRoot = Path.GetFullPath(source);
        Directory.CreateDirectory(target);

        // 保留空目录结构，再逐个复制文件。
        foreach (var dir in Directory.EnumerateDirectories(source, "*",
            SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(sourceRoot, dir);
            Directory.CreateDirectory(Path.Combine(target, rel));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*",
            SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(sourceRoot, file);
            var destination = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
        }
    }

    static string ReadName(string manifestPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (doc.RootElement.TryGetProperty("Name", out var name) &&
                name.ValueKind == JsonValueKind.String)
                return name.GetString() ?? "";
        }
        catch { }
        return "";
    }

    static string SafeName(string name)
    {
        var value = (name ?? "").Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(value)) value = "Mod";
        return value.Length > 90 ? value.Substring(0, 90) : value;
    }

    static string UniqueDirectory(string desired)
    {
        if (!Directory.Exists(desired) && !File.Exists(desired)) return desired;
        for (var i = 2; i < 1000; i++)
        {
            var candidate = desired + " (" + i + ")";
            if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;
        }
        return desired + " (" + Guid.NewGuid().ToString("N").Substring(0, 6) + ")";
    }

    static bool SamePath(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);
}
