using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net;
using SMAPIGameLoader.Nexus;

using SMAPIGameLoader.Launcher;
namespace SMAPIGameLoader.Nexus;

/// <summary>
/// 扫描 HamioGate 的 Mods 目录，读取每个 manifest.json 的 UniqueID / UpdateKeys，
/// 用 Nexus:xxxx 与依赖项做匹配。合集目录也会递归扫描，但只把含 manifest.json 的叶子当作模组。
/// </summary>
public sealed class LocalModIndex
{
    readonly string _modsRoot;
    List<LocalModInfo> _mods = new();

    public LocalModIndex(string modsRoot)
    {
        _modsRoot = modsRoot;
    }

    public string ModsRoot => _modsRoot;
    public IReadOnlyList<LocalModInfo> Mods => _mods;

    public void Refresh()
    {
        var result = new List<LocalModInfo>();
        if (Directory.Exists(_modsRoot))
            ScanDirectory(_modsRoot, result, 0, false);
        _mods = result;
    }

    void ScanDirectory(string dir, List<LocalModInfo> result, int depth, bool parentDisabled)
    {
        if (depth > 6) return;
        try
        {
            var folder = Path.GetFileName(dir);
            var selfDisabled = parentDisabled ||
                folder.StartsWith(".", StringComparison.Ordinal) ||
                folder.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

            var manifest = Directory.EnumerateFiles(dir, "manifest.json", SearchOption.TopDirectoryOnly)
                .FirstOrDefault();
            if (manifest != null)
            {
                var mod = ParseManifest(manifest, !selfDisabled);
                if (mod != null) result.Add(mod);

                // 正常模组不再往资源目录里钻；但 NRT/整合包常见“外层说明 manifest + 内层真实模组”
                // 的结构。只检查浅层确实还有 manifest 的子目录，避免把 textures/assets 当模组。
                foreach (var child in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(child);
                    if (name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("save", StringComparison.OrdinalIgnoreCase)) continue;
                    if (HasNestedManifest(child, 3))
                        ScanDirectory(child, result, depth + 1, selfDisabled);
                }
                return;
            }

            foreach (var child in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(child);
                // .git/__MACOSX 不是模组；其余 .xxx 或 xxx.disabled 目录要继续扫，
                // 否则被禁用的模组会被误判成没安装。
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("save", StringComparison.OrdinalIgnoreCase)) continue;
                ScanDirectory(child, result, depth + 1, selfDisabled);
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    static bool HasNestedManifest(string dir, int depth)
    {
        if (depth < 0) return false;
        try
        {
            if (File.Exists(Path.Combine(dir, "manifest.json"))) return true;
            if (depth == 0) return false;
            foreach (var child in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(child);
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("save", StringComparison.OrdinalIgnoreCase)) continue;
                if (HasNestedManifest(child, depth - 1)) return true;
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        return false;
    }

    static LocalModInfo? ParseManifest(string path, bool enabled)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
            var root = doc.RootElement;
            var uniqueId = GetString(root, "UniqueID", "UniqueId", "uniqueID", "uniqueId", "unique_id");
            var name = GetString(root, "Name", "name");
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
            var version = GetString(root, "Version", "version");
            var info = new LocalModInfo
            {
                DirectoryPath = Path.GetDirectoryName(path) ?? "",
                UniqueId = uniqueId,
                Name = name,
                Version = version,
                Enabled = enabled
            };

            if (root.TryGetProperty("UpdateKeys", out var keys) ||
                root.TryGetProperty("updateKeys", out keys))
            {
                if (keys.ValueKind == JsonValueKind.Array)
                {
                    foreach (var k in keys.EnumerateArray())
                        if (k.ValueKind == JsonValueKind.String)
                            AddUpdateKey(info, k.GetString()!);
                }
                else if (keys.ValueKind == JsonValueKind.String)
                {
                    AddUpdateKey(info, keys.GetString()!);
                }
            }

            return info;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static void AddUpdateKey(LocalModInfo info, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        info.UpdateKeys.Add(key.Trim());
        if (info.NexusId > 0) return;
        var match = Regex.Match(key, @"Nexus\s*:\s*(\d+)", RegexOptions.IgnoreCase);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var id))
            info.NexusId = id;
    }

    static string GetString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!root.TryGetProperty(name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? "";
            if (value.ValueKind == JsonValueKind.Number) return value.ToString();
        }
        return "";
    }

    /// <summary>把 API 依赖列表标记成已安装/缺失。</summary>
    public void ApplyInstalledState(IEnumerable<NexusDependency> dependencies)
    {
        foreach (var dep in dependencies)
        {
            var installed = FindInstalled(dep);
            dep.IsInstalled = installed != null;
            dep.InstalledName = installed?.Name ?? "";
            dep.InstalledVersion = installed?.Version ?? "";
        }
    }

    public LocalModInfo? FindInstalled(NexusDependency dep)
    {
        // SMAPI 是 HamioGate 自带的运行环境，不会出现在 Mods/manifest 扫描结果里。
        // 如果只按本地 Mod 列表判断，#2400（SMAPI - Stardew Modding API）会被误报成缺失。
        if (IsBuiltInSmapi(dep))
            return BuiltInSmapiInfo();

        if (dep.ModId > 0)
        {
            var byNexus = _mods.FirstOrDefault(m => m.NexusId == dep.ModId);
            if (byNexus != null) return byNexus;
            byNexus = _mods.FirstOrDefault(m => m.UpdateKeys.Any(k =>
                NexusKeyMatches(k, dep.ModId)));
            if (byNexus != null) return byNexus;
        }
        if (!string.IsNullOrWhiteSpace(dep.Name))
        {
            var target = Normalize(WebUtility.HtmlDecode(dep.Name));
            if (target.Length == 0) return null;

            // 先精确匹配 Name / UniqueID / 文件夹名；NRT 移植版可能把 Name 写成中文、
            // UniqueID 加 Android 前后缀，所以后面再做一次宽松匹配。
            var byName = _mods.FirstOrDefault(m => Normalize(m.Name) == target);
            if (byName != null) return byName;
            byName = _mods.FirstOrDefault(m => Normalize(m.UniqueId) == target);
            if (byName != null) return byName;
            byName = _mods.FirstOrDefault(m => Normalize(m.FolderName) == target);
            if (byName != null) return byName;

            if (target.Length >= 4)
            {
                byName = _mods.FirstOrDefault(m =>
                    LooseNameMatch(Normalize(m.Name), target) ||
                    LooseNameMatch(Normalize(m.UniqueId), target) ||
                    LooseNameMatch(Normalize(m.FolderName), target));
                if (byName != null) return byName;
            }
        }
        return null;
    }

    static bool NexusKeyMatches(string key, int modId)
    {
        if (string.IsNullOrWhiteSpace(key) || modId <= 0) return false;
        var match = Regex.Match(key, @"Nexus\s*:\s*(\d+)", RegexOptions.IgnoreCase);
        return match.Success && int.TryParse(match.Groups[1].Value, out var id) && id == modId;
    }

    static bool LooseNameMatch(string value, string target)
    {
        if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(target)) return false;
        if (value == target) return true;
        if (value.EndsWith(target, StringComparison.Ordinal) ||
            value.StartsWith(target, StringComparison.Ordinal)) return true;
        // “spacechase0spacecoreandroid”这类中间带版本/平台标识的 UniqueID。
        return target.Length >= 6 && value.Contains(target, StringComparison.Ordinal);
    }

    static bool IsBuiltInSmapi(NexusDependency dep)
    {
        if (dep.ModId == 2400) return true;
        var name = Normalize(dep.Name);
        return name == "smapi" ||
               name == "stardewmoddingapi" ||
               name == "smapistardewmoddingapi";
    }

    static LocalModInfo BuiltInSmapiInfo() => new()
    {
        DirectoryPath = "",
        UniqueId = "Pathoschild.SMAPI",
        Name = "SMAPI - Stardew Modding API",
        Version = SMAPIInstaller.BuiltInVersion,
        NexusId = 2400,
        Enabled = true
    };

    static string Normalize(string value)
        => Regex.Replace(value ?? "", @"[\s\-_\.]+", "").ToLowerInvariant();
}
