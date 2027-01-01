using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 模组 ZIP 解包与落位规划（纯 .NET，可在桌面 .NET 直接做单测）。
/// 解决四类痛点：
/// 1. 外层套目录/多层嵌套 zip 的整合包导入后识别不出或套娃目录；
/// 2. 更新模组时生成 "Name (2)" 导致同 UniqueID 双份冲突（改为原位替换并清理旧副本）；
/// 3. 更新时覆盖用户 config.json（改为保留用户原配置）；
/// 4. 目标在 Mods 子目录导致跨目录慢速复制（调用方把 staging 放在同一卷即可原子 Move）。
/// </summary>
internal static class ModPackagePlanner
{
    public const int MaxEntriesPerArchive = 50000;
    public const long MaxUncompressedBytesPerArchive = 6L * 1024 * 1024 * 1024;

    internal sealed class PlacedUnit
    {
        public string Dir;
        public string Name;
        public string UniqueID;
        public bool ReplacedExisting;
        public bool PreservedConfig;
        public int RemovedDuplicateCopies;
        public bool WasDisabled;
    }

    internal sealed class BatchPlaceSummary
    {
        public readonly List<PlacedUnit> Units = new();
        public int TotalCount => Units.Count;
        public int UpdatedCount => Units.Count(u => u.ReplacedExisting);
        public int PreservedConfigCount => Units.Count(u => u.PreservedConfig);
        public int RemovedDuplicates => Units.Sum(u => u.RemovedDuplicateCopies);
        public string WrapperDir; // 多模组包统一套的外层包壳目录（仅本批次有新模组落进包壳时非空）
    }

    public static void ExtractZipSafe(string zipPath, string destDir, CancellationToken ct = default)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(zipPath);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException("ZIP 文件损坏或不完整（可能未下载完），请重新下载后再安装。", ex);
        }

        using (zip)
        {
            if (zip.Entries.Count > MaxEntriesPerArchive)
                throw new InvalidDataException("压缩包文件数量过多，疑似异常压缩包，已停止安装。");

            long total = 0;
            foreach (var e in zip.Entries)
            {
                total += e.Length;
                if (total > MaxUncompressedBytesPerArchive)
                    throw new InvalidDataException("压缩包解压后体积超过安全上限，已停止安装。");
            }

            var rootFull = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar);
            Directory.CreateDirectory(rootFull);

            foreach (var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var normalized = (entry.FullName ?? "").Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(normalized) || normalized.EndsWith("/", StringComparison.Ordinal))
                    continue;

                if (normalized.StartsWith("/", StringComparison.Ordinal) ||
                    normalized.Contains(":"))
                    throw new InvalidDataException("压缩包包含非法绝对路径，已停止安装。");

                var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0 || parts.Any(p => p == ".."))
                    throw new InvalidDataException("压缩包包含越界路径（..），已停止安装。");

                var rel = string.Join(Path.DirectorySeparatorChar.ToString(), parts);
                var full = Path.GetFullPath(Path.Combine(rootFull, rel));
                if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("压缩包包含越界路径，已停止安装。");

                Directory.CreateDirectory(Path.GetDirectoryName(full));
                entry.ExtractToFile(full, true);
            }
        }
    }

    /// <summary>
    /// 只展开“位于非模组目录中、且内部含 manifest.json”的内层 zip。
    /// 绝不碰模组文件夹内部的资源 zip（例如音效包、配置包），避免破坏模组结构。
    /// </summary>
    public static int ExpandNestedModZips(string stagingDir, CancellationToken ct = default)
    {
        int unpacked = 0;
        for (int round = 0; round < 3; round++)
        {
            ct.ThrowIfCancellationRequested();
            var dirsToInspect = new Queue<string>();
            dirsToInspect.Enqueue(stagingDir);
            var visited = new List<string>();

            while (dirsToInspect.Count > 0)
            {
                var dir = dirsToInspect.Dequeue();
                visited.Add(dir);
                // 有 manifest.json 的目录本身是模组根，不再向内找内层 zip
                if (File.Exists(Path.Combine(dir, "manifest.json")))
                    continue;

                foreach (var sub in Directory.GetDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                        continue;
                    dirsToInspect.Enqueue(sub);
                }
            }

            int unpackedThisRound = 0;
            foreach (var dir in visited)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var zipFile in Directory.GetFiles(dir, "*.zip", SearchOption.TopDirectoryOnly)
                             .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!ZipHasManifest(zipFile))
                        continue;

                    var baseName = SafeFileName(Path.GetFileNameWithoutExtension(zipFile));
                    string dest;
                    int suffix = 1;
                    do
                    {
                        dest = Path.Combine(dir, suffix == 1 ? baseName : baseName + "-" + suffix);
                        suffix++;
                    } while (Directory.Exists(dest) || File.Exists(dest));

                    try
                    {
                        Directory.CreateDirectory(dest);
                        ExtractZipSafe(zipFile, dest, ct);
                        File.Delete(zipFile);
                        unpacked++;
                        unpackedThisRound++;
                    }
                    catch
                    {
                        try { if (Directory.Exists(dest)) Directory.Delete(dest, true); } catch { }
                        // 单个内层包异常时保留原 zip，让后续 manifest 检查给出明确报错。
                    }
                }
            }

            if (unpackedThisRound == 0)
                break;
        }
        return unpacked;
    }

    static bool ZipHasManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var e in zip.Entries)
            {
                var n = (e.FullName ?? "").Replace('\\', '/');
                if (n.Contains("/__MACOSX/", StringComparison.OrdinalIgnoreCase)) continue;
                if (n.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetFileName(n), "manifest.json", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
        }
        return false;
    }

    /// <summary>
    /// 找出独立可安装的模组根目录：外层 manifest 目录内的嵌套 manifest 不再单独拆出来
    /// （与 SMAPI 扫描规则一致）；外层包装目录下的多个兄弟模组会各自独立安装。
    /// </summary>
    public static List<string> CollectInstallableUnits(string stagingDir)
    {
        var manifestDirs = Directory.EnumerateFiles(stagingDir, "manifest.json",
                SearchOption.AllDirectories)
            .Where(p =>
            {
                var rel = Path.GetRelativePath(stagingDir, p).Replace('\\', '/');
                return !rel.Contains("__MACOSX/", StringComparison.OrdinalIgnoreCase) &&
                       !rel.Contains(".git/", StringComparison.OrdinalIgnoreCase);
            })
            .Select(p => Path.GetFullPath(Path.GetDirectoryName(p)))
            .OrderBy(p => p.Length)
            .ToList();

        var units = new List<string>();
        foreach (var dir in manifestDirs)
        {
            bool insideExisting = units.Any(parent =>
                dir.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            if (!insideExisting)
                units.Add(dir);
        }

        units.Sort(StringComparer.OrdinalIgnoreCase);
        return units;
    }

    public static BatchPlaceSummary PlaceUnits(
        List<string> units, string stagingDir, string targetRoot, string searchRoot,
        string fallbackName, string backupRoot, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(searchRoot)) searchRoot = targetRoot;
        Directory.CreateDirectory(targetRoot);
        Directory.CreateDirectory(searchRoot);

        // 多模组包（一个 ZIP 里有多个独立模组，如 SVE 内含 Code/CP/FTM 三个模组文件夹）：
        // 给这批新装的模组统一套一个外层文件夹（模组列表里显示为一个合集），
        // 不再把里面 N 个模组文件夹直接散落到 targetRoot（尤其 Mods 根目录）。
        // 单个模组包不额外套壳，避免多套一层目录。已存在的同 UniqueID 模组仍在原位更新。
        string newUnitRoot = targetRoot;
        if (units.Count > 1)
        {
            string wrapperName = ResolvePackWrapperName(stagingDir, fallbackName, units);
            newUnitRoot = Path.Combine(targetRoot, wrapperName);
            // 同名路径若已经是“单个 Mod 文件夹”（含 manifest.json），不能往里塞其他模组
            // （SMAPI 与本启动器都不会扫模组目录内部的嵌套模组），改用不冲突的目录名。
            if (File.Exists(Path.Combine(newUnitRoot, "manifest.json")))
                newUnitRoot = UniqueDirectory(newUnitRoot);
        }

        // 一次性建立已安装模组 UniqueID -> 目录列表索引，整个批次共用，避免每装一个重扫全库。
        var installedRecords = ScanExistingMods(searchRoot);

        var summary = new BatchPlaceSummary();
        int index = 0;
        foreach (var unitDir in units)
        {
            ct.ThrowIfCancellationRequested();
            index++;
            if (!Directory.Exists(unitDir)) continue;

            string uniqueId = ReadManifestField(Path.Combine(unitDir, "manifest.json"), "UniqueID");
            string manifestName = ReadManifestField(Path.Combine(unitDir, "manifest.json"), "Name");

            string cleanUnitName = SafeFileName(Path.GetFileName(unitDir));
            bool unitIsStagingRoot = string.Equals(
                Path.GetFullPath(unitDir).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(stagingDir).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.Ordinal);
            string baseName = unitIsStagingRoot
                ? (!string.IsNullOrWhiteSpace(fallbackName) ? fallbackName :
                   !string.IsNullOrWhiteSpace(manifestName) ? manifestName : cleanUnitName)
                : cleanUnitName;
            baseName = SafeFileName(baseName);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Mod-" + index;

            var placed = new PlacedUnit
            {
                Name = manifestName ?? baseName,
                UniqueID = uniqueId
            };

            List<ExistingMod> matches = new();
            if (!string.IsNullOrWhiteSpace(uniqueId))
            {
                matches = installedRecords.Where(m =>
                    string.Equals(m.UniqueID, uniqueId, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (matches.Count > 0)
            {
                // 选一个原位目标：优先名字不带 " (2)" 自动后缀的目录、其次启用中的副本、其次层级更浅的目录。
                var orderedMatches = matches
                    .OrderBy(m => HasAutoNumberSuffix(Path.GetFileName(m.Dir)) ? 1 : 0)
                    .ThenBy(m => m.Enabled ? 0 : 1)
                    .ThenBy(m => Path.GetRelativePath(searchRoot, m.Dir).Length)
                    .ToList();
                var primary = orderedMatches[0];
                string primaryDir = primary.Dir;
                if (!IsInsideRoot(primaryDir, searchRoot))
                    throw new InvalidDataException("已存在模组路径不在搜索目录内，已停止覆盖。");

                // 跨所有旧副本找第一份合法 config.json（避免主副本配置损坏时丢掉另一份的好配置）。
                string userConfig = orderedMatches
                    .Select(m => ReadValidJsonIfPresent(Path.Combine(m.Dir, "config.json")))
                    .FirstOrDefault(text => text != null);
                if (userConfig != null)
                {
                    File.WriteAllText(Path.Combine(unitDir, "config.json"), userConfig);
                    placed.PreservedConfig = true;
                }

                // 所有旧副本都处于禁用状态时替换后保持禁用；只要有一份是启用的就保持启用。
                bool wasDisabled = matches.All(m => !m.Enabled ||
                    IsDisabledWithin(m.Dir, searchRoot));
                placed.WasDisabled = wasDisabled;
                string targetLeafName = Path.GetFileName(primaryDir);
                if (wasDisabled)
                    targetLeafName = CleanDisabledPrefix(targetLeafName);
                string finalTargetDir = Path.Combine(
                    Path.GetDirectoryName(primaryDir), targetLeafName);
                if (wasDisabled && !IsDisabledLeaf(targetLeafName))
                    finalTargetDir = Path.Combine(
                        Path.GetDirectoryName(primaryDir), "." + targetLeafName);

                // 备份并移走所有同 UniqueID 的旧副本（顺带清理历史遗留的 "Name (2)" 双份冲突）。
                var movedBackups = new List<(string BackupDir, string OriginalDir)>();
                try
                {
                    int bIndex = 0;
                    foreach (var m in matches)
                    {
                        if (!Directory.Exists(m.Dir)) continue;
                        bIndex++;
                        var rel = Path.GetRelativePath(searchRoot, m.Dir);
                        var backupPath = Path.Combine(backupRoot, bIndex + "_" + SafeFileName(rel));
                        int guard = 1;
                        while (Directory.Exists(backupPath))
                        {
                            guard++;
                            backupPath = Path.Combine(backupRoot,
                                bIndex + "_" + guard + "_" + SafeFileName(rel));
                        }
                        MoveDirectory(m.Dir, backupPath, ct);
                        movedBackups.Add((backupPath, m.Dir));
                    }

                    if (Directory.Exists(finalTargetDir))
                        Directory.Delete(finalTargetDir, true);

                    MoveDirectory(unitDir, finalTargetDir, ct);
                }
                catch
                {
                    // 落位失败时把备份还原回去，绝不让用户旧模组凭空消失。
                    foreach (var (backupDir, originalDir) in movedBackups.AsEnumerable().Reverse())
                    {
                        try
                        {
                            if (Directory.Exists(backupDir) && !Directory.Exists(originalDir))
                                MoveDirectory(backupDir, originalDir, CancellationToken.None);
                        }
                        catch { }
                    }
                    throw;
                }

                placed.Dir = finalTargetDir;
                placed.ReplacedExisting = true;
                placed.RemovedDuplicateCopies = Math.Max(0, matches.Count - 1);

                // 更新本批次索引，后续同 UniqueID 的新包会命中刚落位的新目录。
                installedRecords.RemoveAll(m => matches.Any(x => x.Dir == m.Dir));
                installedRecords.Add(new ExistingMod
                {
                    Dir = finalTargetDir,
                    UniqueID = uniqueId,
                    Enabled = !wasDisabled && !IsDisabledLeaf(targetLeafName)
                });
            }
            else
            {
                string placeRoot = newUnitRoot;
                if (!string.Equals(Path.GetFullPath(placeRoot), Path.GetFullPath(targetRoot),
                        StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(placeRoot);
                    summary.WrapperDir = placeRoot;
                }
                string target = UniqueDirectory(Path.Combine(placeRoot, baseName));
                MoveDirectory(unitDir, target, ct);
                placed.Dir = target;
                installedRecords.Add(new ExistingMod
                {
                    Dir = target,
                    UniqueID = uniqueId ?? "",
                    Enabled = true
                });
            }

            summary.Units.Add(placed);
        }

        return summary;
    }

    static string ResolvePackWrapperName(string stagingDir, string fallbackName, List<string> units)
    {
        string name = SafeFileName((fallbackName ?? "").Trim());
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            name = SafeFileName(name.Substring(0, name.Length - 4));
        // 外层文件夹名字不能以 . 开头（模组管理会把 . 开头目录当作禁用文件夹）
        name = (name ?? "").TrimStart('.', ' ').Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = SafeFileName(FindCommonOuterFolderName(stagingDir, units)).TrimStart('.', ' ').Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "模组合集";
        if (name.Length > 90) name = name.Substring(0, 90).TrimEnd(' ', '.');
        return name;
    }

    static string FindCommonOuterFolderName(string stagingDir, List<string> units)
    {
        try
        {
            string stagingFull = Path.GetFullPath(stagingDir).TrimEnd(Path.DirectorySeparatorChar);
            string firstTop = null;
            foreach (var u in units)
            {
                string rel = Path.GetRelativePath(stagingFull, Path.GetFullPath(u));
                var parts = rel.Split(Path.DirectorySeparatorChar);
                if (parts.Length < 2) return "";
                if (firstTop == null) firstTop = parts[0];
                else if (!string.Equals(firstTop, parts[0], StringComparison.Ordinal)) return "";
            }
            if (string.IsNullOrWhiteSpace(firstTop)) return "";
            var topDir = Path.Combine(stagingFull, firstTop);
            if (File.Exists(Path.Combine(topDir, "manifest.json"))) return "";
            return firstTop;
        }
        catch { return ""; }
    }

    static List<ExistingMod> ScanExistingMods(string root)
    {
        var list = new List<ExistingMod>();
        if (!Directory.Exists(root)) return list;

        void Walk(string dir, bool parentDisabled, bool isRoot)
        {
            string leaf = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
            bool disabled = parentDisabled || (!isRoot && IsDisabledLeaf(leaf));
            var mf = Path.Combine(dir, "manifest.json");
            if (File.Exists(mf))
            {
                list.Add(new ExistingMod
                {
                    Dir = dir,
                    UniqueID = ReadManifestField(mf, "UniqueID") ?? "",
                    Enabled = !disabled
                });
                return; // SMAPI 规则：模组目录内部不再向内寻找其他模组
            }

            if (!isRoot && (string.Equals(leaf, ".git", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(leaf, "__MACOSX", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith(".hg-", StringComparison.OrdinalIgnoreCase)))
                return;

            foreach (var sub in Directory.GetDirectories(dir))
                Walk(sub, disabled, false);
        }

        Walk(root, false, true);
        return list;
    }

    sealed class ExistingMod
    {
        public string Dir;
        public string UniqueID;
        public bool Enabled;
    }

    internal static void MoveDirectory(string source, string target, CancellationToken ct)
    {
        try
        {
            Directory.Move(source, target);
            return;
        }
        catch (IOException)
        {
            // 跨卷回退复制
        }
        catch (UnauthorizedAccessException)
        {
            // 回退复制
        }

        CopyDirectory(source, target, ct);
        try { Directory.Delete(source, true); } catch { }
    }

    static void CopyDirectory(string source, string target, CancellationToken ct)
    {
        var sourceRoot = Path.GetFullPath(source);
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(sourceRoot, dir)));
        }
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var dest = Path.Combine(target, Path.GetRelativePath(sourceRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(file, dest, true);
        }
    }

    static string ReadValidJsonIfPresent(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) return null;
            JToken.Parse(text);
            return text;
        }
        catch
        {
            return null;
        }
    }

    static string ReadManifestField(string path, string field)
    {
        try
        {
            var obj = JObject.Parse(File.ReadAllText(path));
            return obj[field]?.ToString()?.Trim();
        }
        catch
        {
            return null;
        }
    }

    static bool IsDisabledLeaf(string name)
        => name.StartsWith(".", StringComparison.Ordinal) ||
           name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

    static bool HasAutoNumberSuffix(string leafName)
    {
        if (string.IsNullOrEmpty(leafName)) return false;
        var trimmed = leafName.TrimEnd(')');
        int open = trimmed.LastIndexOf(" (", StringComparison.Ordinal);
        if (open < 0 || !trimmed.EndsWith(")", StringComparison.Ordinal)) return false;
        var digits = trimmed.Substring(open + 2, trimmed.Length - open - 3);
        return digits.Length > 0 && digits.All(char.IsDigit);
    }

    static string CleanDisabledPrefix(string name)
    {
        if (name.StartsWith(".", StringComparison.Ordinal)) name = name.Substring(1);
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - ".disabled".Length);
        return name;
    }

    static bool IsDisabledWithin(string dir, string root)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var cur = Path.GetFullPath(dir);
        while (cur.Length >= rootFull.Length &&
               cur.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            var leaf = Path.GetFileName(cur);
            if (IsDisabledLeaf(leaf) && cur.Length > rootFull.Length)
                return true;
            var parent = Directory.GetParent(cur)?.FullName;
            if (parent == null || string.Equals(parent, cur, StringComparison.Ordinal))
                break;
            cur = parent;
        }
        return false;
    }

    static bool IsInsideRoot(string dir, string root)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) +
                       Path.DirectorySeparatorChar;
        return Path.GetFullPath(dir).StartsWith(rootFull, StringComparison.Ordinal);
    }

    static string UniqueDirectory(string desired)
    {
        if (!Directory.Exists(desired) && !File.Exists(desired)) return desired;
        for (int i = 2; i < 1000; i++)
        {
            var candidate = desired + " (" + i + ")";
            if (!Directory.Exists(candidate) && !File.Exists(candidate)) return candidate;
        }
        return desired + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
    }

    static string SafeFileName(string name)
    {
        var value = (name ?? "").Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        value = value.Replace('/', '_').Replace('\\', '_');
        if (string.IsNullOrWhiteSpace(value)) return "";
        return value.Length > 90 ? value.Substring(0, 90) : value;
    }
}
