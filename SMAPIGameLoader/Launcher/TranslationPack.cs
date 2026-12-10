using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SMAPIGameLoader.Launcher;

public sealed class TranslationDetection
{
    public bool IsTranslation { get; init; }
    public bool HasCodeOrContent { get; init; }
    public string Reason { get; init; } = "";
    public string TargetPath { get; init; } = "";
    public string TargetName { get; init; } = "";
    public string Wrapper { get; init; } = "";
    public int Score { get; init; }
    public List<string> LanguageFiles { get; init; } = new();
}

public sealed class TranslationMergeResult
{
    public string TargetName { get; init; } = "";
    public string TargetPath { get; init; } = "";
    public string BackupDir { get; init; } = "";
    public List<string> Files { get; init; } = new();
    public List<string> BackedUp { get; init; } = new();
    public List<string> Skipped { get; init; } = new();
    /// <summary>这次实际写入/合并到的顶层文件夹，例如 333、444、555 或 i18n。</summary>
    public List<string> Folders { get; init; } = new();
}

/// <summary>
/// 翻译包识别与合并：ZIP 里只有 i18n 语言 JSON、没有代码/内容文件时，
/// 把它合并进已安装原 Mod 的 i18n 目录，而不是新建一个 Mod 文件夹。
/// 覆盖前把旧文件备份到原 Mod 的 .hg-translation-backups/时间戳。
/// </summary>
public static class TranslationPack
{
    static readonly Regex TranslationWord = new(
        "(?i)(?:translation|translated|localization|localisation|language\\s*pack|translator|multilingual|i18n|" +
        "chinese|english|simplified|traditional|french|german|japanese|korean|spanish|portuguese|italian|russian|polish|" +
        "turkish|dutch|swedish|czech|hungarian|romanian|thai|vietnamese|indonesian|arabic|hindi|ukrainian|danish|" +
        "finnish|norwegian|greek|hebrew|bulgarian|croatian|serbian|slovak|slovenian|lithuanian|latvian|estonian|" +
        "catalan|filipino|tagalog|malay|persian|farsi|urdu|bengali|tamil|telugu|kannada|gujarati|marathi|punjabi|" +
        "swahili|afrikaans|albanian|armenian|azerbaijani|basque|belarusian|bosnian|georgian|kazakh|khmer|kyrgyz|" +
        "macedonian|mongolian|nepali|sinhala|uzbek|welsh|irish|icelandic|luxembourgish|maltese|esperanto|chs|cht|" +
        "zh[-_](?:cn|tw|hans|hant|hk)|汉化|漢化|中文|简体|繁体|翻譯|翻译|语言包|語言包|" +
        "法语|法語|德语|德語|日语|日語|韩语|韓語|西班牙语|葡萄牙语|意大利语|俄语|波兰语|土耳其语|荷兰语|" +
        "瑞典语|捷克语|匈牙利语|罗马尼亚语|泰语|越南语|印尼语|阿拉伯语|印地语|乌克兰语|丹麦语|芬兰语|挪威语|" +
        "希腊语|希伯来语|英语|英語|英文)");
    // 只看名字的语言标识：Chinese / French / German / 汉化 / 中文 …
    // 用于“下载前/手动安装时先判定这是翻译包”，不要求 zip 里一定有 i18n 目录。
    static readonly Regex TranslationMarker = new(@"
        (?:^|[^a-z])(?:translation|translated|localization|localisation|language[\s_-]*pack|translator|multilingual|i18n)(?:$|[^a-z])
        |(?:^|[^a-z])(?:chinese|english|simplified[\s_-]*chinese|traditional[\s_-]*chinese|french|german|japanese|korean|spanish|portuguese|italian|russian|polish|turkish|dutch|swedish|czech|hungarian|romanian|thai|vietnamese|indonesian|arabic|hindi|ukrainian|danish|finnish|norwegian|greek|hebrew|bulgarian|croatian|serbian|slovak|slovenian|lithuanian|latvian|estonian|catalan|filipino|tagalog|malay|persian|farsi|urdu|bengali|tamil|telugu|kannada|gujarati|marathi|punjabi|swahili|afrikaans|albanian|armenian|azerbaijani|basque|belarusian|bosnian|georgian|kazakh|khmer|kyrgyz|macedonian|mongolian|nepali|sinhala|uzbek|welsh|irish|icelandic|luxembourgish|maltese|esperanto|chs|cht)(?:$|[^a-z])
        |汉化|漢化|中文|简体|繁体|翻譯|翻译|语言包|語言包|法语|法語|德语|德語|日语|日語|韩语|韓語|西班牙语|葡萄牙语|意大利语|俄语|波兰语|土耳其语|荷兰语|瑞典语|捷克语|匈牙利语|罗马尼亚语|泰语|越南语|印尼语|阿拉伯语|印地语|乌克兰语|丹麦语|芬兰语|挪威语|希腊语|希伯来语
    ", RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace);

    /// <summary>名字里带语言标识（Chinese/French/German/汉化/中文…）。</summary>
    public static bool LooksLikeTranslationName(params string[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            var name = BaseNameNoExt(value);
            if (name.Length > 0 && TranslationMarker.IsMatch(name)) return true;
        }
        return false;
    }

    /// <summary>返回名字里命中的语言标识，用于下载弹窗提示；没有则返回空串。</summary>
    public static string MatchLanguageMarker(params string[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            var name = BaseNameNoExt(value);
            if (name.Length == 0) continue;
            var match = TranslationMarker.Match(name);
            if (match.Success) return match.Value.Trim(' ', '-', '_', '.', '·');
        }
        return "";
    }

    /// <summary>目标文件夹本身就是一个 Mod（根目录有 manifest.json 或 i18n）。</summary>
    public static bool LooksLikeModFolder(string path)
        => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) &&
           (File.Exists(Path.Combine(path, "manifest.json")) ||
            Directory.Exists(Path.Combine(path, "i18n")));

    /// <summary>给安装选择器用：先按名字判断，再排除带 DLL 的真 Mod。</summary>
    public static bool LooksLikeTranslationArchive(string zipPath, params string[] names)
    {
        var byName = LooksLikeTranslationName(names);
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) return byName;
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) &&
                                                 !e.FullName.EndsWith("/", StringComparison.Ordinal))
                .Select(e => e.FullName.Replace('\\', '/').TrimStart('/'))
                .Where(e => !IsJunk(e)).ToList();
            if (entries.Any(e => e.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                return false;
            if (byName) return true;
            if (!entries.Any(e => e.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                                  EntryLanguagePath(e).Length > 0))
                return false;
            return !HasCodeOrContent(entries, ReadManifest(zip));
        }
        catch
        {
            return byName;
        }
    }

    static readonly Regex InvalidChars = new("[\\[\\](){}（）【】]", RegexOptions.Compiled);
    static readonly Regex Separators = new("[\\s\\-_.·:：/\\\\|,，]+", RegexOptions.Compiled);
    static readonly Dictionary<string, string> LanguageAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-cn"] = "zh", ["zh-tw"] = "zh", ["zh-hans"] = "zh", ["zh-hant"] = "zh", ["zh-hk"] = "zh",
        ["cn"] = "zh", ["chinese"] = "zh", ["simplified"] = "zh", ["traditional"] = "zh",
        ["jp"] = "ja", ["kr"] = "ko", ["br"] = "pt", ["pt-br"] = "pt", ["es-419"] = "es",
        ["fr-fr"] = "fr", ["de-de"] = "de", ["ja-jp"] = "ja", ["ko-kr"] = "ko", ["ru-ru"] = "ru",
        ["it-it"] = "it", ["pl-pl"] = "pl", ["tr-tr"] = "tr", ["nl-nl"] = "nl", ["sv-se"] = "sv",
        ["cs-cz"] = "cs", ["hu-hu"] = "hu", ["ro-ro"] = "ro", ["th-th"] = "th", ["vi-vn"] = "vi",
        ["id-id"] = "id", ["ar-sa"] = "ar", ["hi-in"] = "hi", ["uk-ua"] = "uk", ["da-dk"] = "da",
        ["fi-fi"] = "fi", ["nb-no"] = "nb", ["no-no"] = "no", ["el-gr"] = "el", ["he-il"] = "he",
        ["french"] = "fr", ["francais"] = "fr", ["german"] = "de", ["deutsch"] = "de",
        ["japanese"] = "ja", ["korean"] = "ko", ["spanish"] = "es", ["portuguese"] = "pt",
        ["italian"] = "it", ["russian"] = "ru", ["polish"] = "pl", ["turkish"] = "tr"
    };
    static readonly Dictionary<string, string> TargetAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rsv"] = "ridgeside village",
        ["sve"] = "stardew valley expanded",
        ["sdv"] = "stardew valley",
        ["里奇塞德"] = "ridgeside village",
        ["里奇赛德"] = "ridgeside village",
        ["山脊村"] = "ridgeside village",
        ["星露谷物语扩展"] = "stardew valley expanded",
        ["星露谷扩展"] = "stardew valley expanded"
    };

    public static string NormalizeName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = InvalidChars.Replace(value, " ");
        text = TranslationWord.Replace(text, " ");
        text = Regex.Replace(text, @"(?i)\b(?:for|the|a|an|of|mod|mods|pack|addon|content|localization)\b", " ");
        text = Separators.Replace(text, " ");
        return text.Trim().ToLowerInvariant();
    }

    static string BaseNameNoExt(string value)
    {
        var name = Path.GetFileName(value ?? "");
        foreach (var ext in new[] { ".zip", ".json", ".7z", ".rar" })
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return name[..^ext.Length].Trim();
        return name.Trim();
    }

    static string StripTranslationName(string value) => NormalizeName(BaseNameNoExt(value));

    static string LanguageCodeFromSegment(string segment)
    {
        var basename = (segment ?? "").Replace(".json", "", StringComparison.OrdinalIgnoreCase)
            .Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(basename) || basename == "default") return "";
        if (LanguageAliases.TryGetValue(basename, out var alias)) return alias;
        if (Regex.IsMatch(basename, "^zh[-_].+$")) return "zh";
        if (Regex.IsMatch(basename, "^[a-z]{2,3}(?:[-_][a-z0-9]{2,4})?$"))
            return basename.Split('-', '_')[0];
        return "";
    }

    static string EntryLanguagePath(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var index = Array.FindIndex(segments, s => s.Equals("i18n", StringComparison.OrdinalIgnoreCase));
        return index >= 0 && segments.Length > index + 1
            ? string.Join("/", segments.Skip(index))
            : "";
    }

    static string LanguageTargetRelative(string relative)
    {
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
        if (segments.Length == 1)
        {
            var code = LanguageCodeFromSegment(segments[0]);
            return code.Length == 0 ? "" : $"i18n/{code}.json";
        }
        if (segments.Length > 1)
        {
            var code = LanguageCodeFromSegment(segments[0]);
            return code.Length == 0 ? "" : $"i18n/{code}/{string.Join('/', segments.Skip(1))}";
        }
        return "";
    }

    static bool IsJunk(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 || segments[0] == "__MACOSX" ||
               segments[^1].Equals(".DS_Store", StringComparison.OrdinalIgnoreCase);
    }

    public static TranslationDetection Detect(string zipPath, IEnumerable<string> modsRoots,
        string modName = "", string fileName = "", string parentModId = "", string parentModName = "")
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return new TranslationDetection { Reason = "找不到安装文件" };

        ZipArchive zip;
        try { zip = ZipFile.OpenRead(zipPath); }
        catch { return new TranslationDetection { Reason = "不是有效 zip" }; }

        using (zip)
        {
            var entries = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) &&
                                                 !e.FullName.EndsWith("/", StringComparison.Ordinal))
                .Select(e => e.FullName.Replace('\\', '/').TrimStart('/'))
                .Where(e => !IsJunk(e)).ToList();
            var manifest = ReadManifest(zip);
            var manifestName = manifest.HasValue && manifest.Value.TryGetProperty("Name", out var manifestNameValue)
                ? manifestNameValue.GetString() ?? "" : "";
            // 名字带语言标识（Chinese/French/German/汉化…）的优先当翻译包；
            // 但带 DLL 的仍然是真 Mod，不能按翻译覆盖。
            var nameSaysTranslation = LooksLikeTranslationName(modName, fileName, parentModName, manifestName);
            var hasDll = entries.Any(e => e.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));

            var languageFiles = new List<(string Full, string Rel, string Code, string Dest)>();
            foreach (var entry in entries)
            {
                if (!entry.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                var rel = EntryLanguagePath(entry);
                if (string.IsNullOrEmpty(rel)) continue;
                var code = LanguageCodeFromSegment(rel.Split('/')[0]);
                var dest = LanguageTargetRelative(rel);
                if (code.Length > 0 && dest.Length > 0)
                    languageFiles.Add((entry, rel, code, dest));
                else if (rel.Contains('/'))
                {
                    // i18n/zh/dialogue.json 里 zh 无法识别时也允许按原路径合并。
                    var fallback = "i18n/" + rel;
                    languageFiles.Add((entry, rel, "zh", fallback));
                }
            }
            if (languageFiles.Count == 0 && !nameSaysTranslation)
                return new TranslationDetection { Reason = "没有 i18n 语言文件" };

            var hasCode = HasCodeOrContent(entries, manifest);
            var isTranslation = nameSaysTranslation ? !hasDll : !hasCode;
            var wrapper = FindWrapper(languageFiles.Select(x => x.Full).ToList());
            var roots = languageFiles.Select(x => x.Full)
                .Select(p => { var i = p.IndexOf("/i18n/", StringComparison.OrdinalIgnoreCase); return i > 0 ? p[..i] : ""; })
                .Where(p => p.Length > 0).Distinct().ToList();

            var names = new List<string>();
            var folderKeys = new List<string>();
            void PushName(string value)
            {
                var key = StripTranslationName(value);
                if (key.Length < 2) return;
                names.Add(TargetAliases.TryGetValue(key, out var alias) ? alias : key);
            }
            PushName(modName);
            PushName(parentModName);
            PushName(fileName);
            if (manifest.HasValue && manifest.Value.TryGetProperty("Name", out var mname))
                PushName(mname.GetString() ?? "");
            foreach (var root in roots) PushName(root);
            names = names.Distinct().ToList();
            folderKeys = roots.Select(NormalizeName).Where(k => k.Length > 0).Distinct().ToList();

            var dependencies = ReadDependencies(manifest);
            var candidates = InstalledCandidates(modsRoots);
            InstalledCandidate best = null;
            var bestScore = 0;
            foreach (var target in candidates)
            {
                var score = ScoreTarget(target, names, folderKeys, dependencies, parentModId);
                if (score > bestScore) { best = target; bestScore = score; }
            }

            var targetCandidate = bestScore >= 70 ? best : null;
            if (wrapper != null && wrapper.Value.SubFolders.Count > 1)
            {
                var container = FindContainer(wrapper.Value.Wrapper, candidates, targetCandidate);
                if (container != null) { targetCandidate = container; bestScore = Math.Max(bestScore, 130); }
            }

            return new TranslationDetection
            {
                IsTranslation = isTranslation,
                HasCodeOrContent = hasCode,
                LanguageFiles = languageFiles.Select(x => x.Rel).ToList(),
                Wrapper = wrapper?.Wrapper ?? "",
                TargetPath = targetCandidate?.Path ?? "",
                TargetName = targetCandidate?.Name ?? "",
                Score = bestScore,
                Reason = !isTranslation ? (hasDll ? "带 DLL，按普通 Mod 处理" : "带代码或内容文件，按普通 Mod 处理")
                    : targetCandidate == null ? "没有找到匹配的原 Mod，需要手动选择目标文件夹"
                    : ""
            };
        }
    }

    static JsonElement? ReadManifest(ZipArchive zip)
    {
        var entry = zip.Entries.FirstOrDefault(e =>
            !string.IsNullOrEmpty(e.Name) &&
            (e.FullName.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) ||
             e.FullName.EndsWith("/manifest.json", StringComparison.OrdinalIgnoreCase)));
        if (entry == null) return null;
        try
        {
            using var stream = entry.Open();
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.Clone();
        }
        catch { return null; }
    }

    static List<string> ReadDependencies(JsonElement? manifest)
    {
        var result = new List<string>();
        if (!manifest.HasValue || !manifest.Value.TryGetProperty("Dependencies", out var deps))
            return result;
        if (deps.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in deps.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                    result.Add(item.GetString()!.ToLowerInvariant());
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    foreach (var key in new[] { "UniqueID", "uniqueId", "ModID", "modID" })
                        if (item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                        { result.Add(v.GetString()!.ToLowerInvariant()); break; }
                }
            }
        }
        else if (deps.ValueKind == JsonValueKind.String)
            result.Add(deps.GetString()!.ToLowerInvariant());
        return result;
    }

    static bool HasCodeOrContent(List<string> entries, JsonElement? manifest)
    {
        if (manifest.HasValue &&
            (manifest.Value.TryGetProperty("EntryDll", out _) ||
             manifest.Value.TryGetProperty("ContentPackFor", out _)))
            return true;

        foreach (var entry in entries)
        {
            if (Regex.IsMatch(entry, "\\.(dll|exe|pdb|so|xnb|png|jpg|jpeg|wav|mp3|ogg)$",
                    RegexOptions.IgnoreCase))
                return true;
            var first = entry.Split('/')[0];
            if (first.Equals("content", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("assets", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("data", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("maps", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("characters", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("portraits", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    static (string Wrapper, List<string> SubFolders)? FindWrapper(List<string> paths)
    {
        var tops = paths.Select(p => p.Split('/')[0]).Where(p => p.Length > 0).Distinct().ToList();
        if (tops.Count != 1) return null;
        var wrapper = tops[0];
        if (wrapper.Equals("i18n", StringComparison.OrdinalIgnoreCase)) return null;
        var subs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var index = Array.FindIndex(segments, s => s.Equals("i18n", StringComparison.OrdinalIgnoreCase));
            if (index > 1) subs.Add(segments[1]);
        }
        return (wrapper, subs.ToList());
    }

    sealed class InstalledCandidate
    {
        public string Path = "";
        public string Folder = "";
        public string Name = "";
        public string UniqueId = "";
        public string FolderKey = "";
        public string NameKey = "";
    }

    static List<InstalledCandidate> InstalledCandidates(IEnumerable<string> roots)
    {
        var list = new List<InstalledCandidate>();
        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct())
        {
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> manifests;
            try
            {
                manifests = Directory.EnumerateFiles(root, "manifest.json", SearchOption.AllDirectories)
                    .Take(400).ToList();
            }
            catch { continue; }

            foreach (var manifest in manifests)
            {
                try
                {
                    var dir = Path.GetDirectoryName(manifest)!;
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                    var name = doc.RootElement.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                    var unique = doc.RootElement.TryGetProperty("UniqueID", out var u) ? u.GetString() ?? "" : "";
                    var folder = Path.GetFileName(dir);
                    list.Add(new InstalledCandidate
                    {
                        Path = dir,
                        Folder = folder,
                        Name = name,
                        UniqueId = unique.ToLowerInvariant(),
                        FolderKey = NormalizeName(folder),
                        NameKey = NormalizeName(name)
                    });
                }
                catch { }
            }
        }
        return list;
    }

    static int ScoreTarget(InstalledCandidate target, List<string> names,
        List<string> folderKeys, List<string> dependencies, string parentModId)
    {
        var score = 0;
        if (!string.IsNullOrWhiteSpace(parentModId) && target.UniqueId.Length > 0) score = Math.Max(score, 0);
        if (dependencies.Contains(target.UniqueId) && target.UniqueId.Length > 0) score = Math.Max(score, 130);
        if (folderKeys.Contains(target.FolderKey)) score = Math.Max(score, 120);
        if (folderKeys.Contains(target.NameKey)) score = Math.Max(score, 115);
        foreach (var candidate in names)
        {
            if (candidate.Length == 0) continue;
            if (candidate == target.NameKey) score = Math.Max(score, 110 + candidate.Length);
            else if (candidate == target.FolderKey) score = Math.Max(score, 108 + candidate.Length);
            else if (candidate.Length >= 4 && target.NameKey.Contains(candidate)) score = Math.Max(score, 75 + candidate.Length);
            else if (candidate.Length >= 4 && candidate.Contains(target.NameKey)) score = Math.Max(score, 70 + candidate.Length);
        }
        return score;
    }

    static InstalledCandidate FindContainer(string wrapper, List<InstalledCandidate> candidates,
        InstalledCandidate best)
    {
        var key = NormalizeName(wrapper);
        if (key.Length == 0) return null;
        foreach (var item in candidates)
        {
            var keys = new[] { item.Folder, item.Name }.Select(NormalizeName).ToList();
            if (!keys.Contains(key)) continue;
            if (best == null || IsInside(best.Path, item.Path)) return item;
        }
        if (best != null)
        {
            var parent = Path.GetDirectoryName(best.Path);
            if (!string.IsNullOrEmpty(parent) && NormalizeName(Path.GetFileName(parent)) == key)
                return new InstalledCandidate
                {
                    Path = parent,
                    Folder = Path.GetFileName(parent),
                    Name = Path.GetFileName(parent),
                    FolderKey = key,
                    NameKey = key
                };
        }
        return null;
    }

    static bool IsInside(string child, string parent)
    {
        var rel = Path.GetRelativePath(parent, child);
        return rel == "." || (!rel.StartsWith("..") && !Path.IsPathRooted(rel));
    }

    public static TranslationMergeResult Merge(string zipPath, string targetPath, string targetName = "")
    {
        if (!Directory.Exists(targetPath))
            throw new DirectoryNotFoundException("目标模组目录不存在。");

        using var zip = ZipFile.OpenRead(zipPath);
        var all = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) &&
                                         !e.FullName.EndsWith("/", StringComparison.Ordinal))
            .Select(e => e.FullName.Replace('\\', '/').TrimStart('/'))
            .Where(e => !IsJunk(e)).ToList();

        var wrapper = OverlayRoot(all, targetPath, targetName);
        var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
        var backupDir = Path.Combine(targetPath, ".hg-translation-backups", stamp);
        var written = new List<string>();
        var backedUp = new List<string>();
        var skipped = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasTargetManifest = File.Exists(Path.Combine(targetPath, "manifest.json"));

        foreach (var entry in zip.Entries)
        {
            // 目录条目没有文件可写，直接跳过；否则会被误判成“同名文件夹”。
            if (string.IsNullOrEmpty(entry.Name) ||
                entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
            var segments = entry.FullName.Replace('\\', '/').TrimStart('/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (segments.Count == 0 || IsJunk(string.Join('/', segments))) continue;
            if (!string.IsNullOrEmpty(wrapper) && segments[0] == wrapper)
                segments.RemoveAt(0);
            if (segments.Count == 0) continue;
            // Android 存储上大小写敏感；把首级目录对齐到目标里已有的实际名称，
            // 避免出现 Content 和 content 两个文件夹。
            try
            {
                var actual = Directory.GetDirectories(targetPath)
                    .FirstOrDefault(d => Path.GetFileName(d).Equals(segments[0],
                        StringComparison.OrdinalIgnoreCase));
                if (actual != null) segments[0] = Path.GetFileName(actual);
            }
            catch { }

            var relative = string.Join('/', segments);
            if (!seen.Add(relative)) continue;
            // 翻译包自带的 manifest 是它自己的清单；覆盖原 Mod 的 manifest 会让原 Mod 失效。
            if (hasTargetManifest && relative.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                skipped.Add(relative);
                continue;
            }
            var destination = SafeJoin(targetPath, relative);
            if (Directory.Exists(destination))
            {
                skipped.Add(relative);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (File.Exists(destination))
            {
                var backup = SafeJoin(backupDir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(destination, backup, true);
                backedUp.Add(relative);
            }
            entry.ExtractToFile(destination, true);
            written.Add(relative);
        }

        if (written.Count == 0) throw new InvalidDataException("翻译包里没有可覆盖的文件。");
        var folders = written
            .Select(f => f.Split('/')[0])
            .Where(f => f.Length > 0 && Directory.Exists(Path.Combine(targetPath, f)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new TranslationMergeResult
        {
            TargetPath = targetPath,
            TargetName = targetName,
            BackupDir = backedUp.Count > 0 ? backupDir : "",
            Files = written,
            BackedUp = backedUp,
            Skipped = skipped,
            Folders = folders
        };
    }

    static string OverlayRoot(List<string> entries, string targetPath, string targetName)
    {
        var tops = entries.Select(e => e.Split('/')[0]).Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (tops.Count != 1) return "";
        var top = tops[0];
        if (top.Equals("i18n", StringComparison.OrdinalIgnoreCase)) return "";
        // 顶层文件夹只由语言标识组成（Chinese / 汉化 / Translation…）时也剥掉。
        if (NormalizeName(top).Length == 0) return top;
        // 目标 Mod 自身就叫这个文件夹：说明它是 Mod 根，不要剥。
        var keys = new[] { Path.GetFileName(targetPath), targetName }
            .Select(NormalizeName).Where(k => k.Length > 0).ToList();
        if (keys.Contains(NormalizeName(top))) return top;
        try
        {
            var children = Directory.GetDirectories(targetPath)
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (children.Contains(top)) return ""; // 合并到已有的同名内容目录
            // assets / Content / i18n 这类是 Mod 内容根，不是作者外壳，必须保留。
            if (IsContentRoot(top)) return "";

            // 翻译包外层经常再包一层作者目录（111.zip/222/333、444、555）。
            // 如果 222 下面的首级条目都能在目标 Mod 里找到同名目录，就认定 222 是外壳。
            var second = entries
                .Select(e => e.Split('/'))
                .Where(parts => parts.Length > 1)
                .Select(parts => parts[1])
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (second.Count > 0 && second.All(x => children.Contains(x) || IsContentRoot(x)))
                return top;

            // 已知内容根不能当外壳剥掉；其余单层目录按翻译包外壳处理。
            if (!IsContentRoot(top)) return top;
        }
        catch { }
        return "";
    }

    static bool IsContentRoot(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Equals("i18n", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("assets", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("content", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("data", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("characters", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("dialogue", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("dialogues", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("maps", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("strings", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("code", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("dlls", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("lib", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("config", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("patches", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("editors", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("audio", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("images", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("textures", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("fonts", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("mods", StringComparison.OrdinalIgnoreCase);
    }

    static string SafeJoin(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException("压缩包包含非法路径，已中止。");
        return full;
    }
}
