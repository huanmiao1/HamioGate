using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SMAPIGameLoader.Ai
{
    public sealed class AiModDep
    {
        public string UniqueId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string MinVersion { get; set; } = "";
        public string NexusId { get; set; } = "";
        public bool IsRequired { get; set; } = true;
        public bool InstalledAny { get; set; }
        public bool InstalledEnabled { get; set; }
        public string InstalledVersion { get; set; } = "";
        public string InstalledModName { get; set; } = "";
        public string InstalledModFolder { get; set; } = "";
        public string Note { get; set; } = "";
    }

    public sealed class AiModEntry
    {
        public string Folder { get; set; } = "";   // RelPath (hgmod://folder value)
        public string Dir { get; set; } = "";      // Absolute directory path
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string UniqueId { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public int NexusId { get; set; }
        public List<string> UpdateKeys { get; set; } = new List<string>();
        public bool Enabled { get; set; } = true;
        public string Error { get; set; } = "";     // non-empty when manifest.json cannot be parsed
        public bool Duplicate { get; set; }
        public List<AiModDep> Dependencies { get; set; } = new List<AiModDep>();
        public List<AiModDep> Missing { get; set; } = new List<AiModDep>();
        public List<string> VersionWarnings { get; set; } = new List<string>();

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Folder : Name;
    }

    public sealed class AiModScanResult
    {
        public string ModsDir { get; set; } = "";
        public string ExtraEnvNote { get; set; } = "";
        public bool GameOk { get; set; }
        public List<AiModEntry> Items { get; set; } = new List<AiModEntry>();
        public List<string> Others { get; set; } = new List<string>();
        public int LooseFileCount { get; set; }

        public int EnabledCount => Items.Count(m => m.Enabled && string.IsNullOrEmpty(m.Error));
        public int DisabledCount => Items.Count(m => !m.Enabled && string.IsNullOrEmpty(m.Error));
        public int BrokenCount => Items.Count(m => !string.IsNullOrEmpty(m.Error));

        public AiModEntry FindByToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            string t = token.Trim().TrimEnd('/');
            AiModEntry found = Items.FirstOrDefault(m => string.Equals(m.Folder, t, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
            found = Items.FirstOrDefault(m => string.Equals(new DirectoryInfo(m.Dir).Name, t, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
            found = Items.FirstOrDefault(m => string.Equals(m.UniqueId, t, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
            found = Items.FirstOrDefault(m => string.Equals(m.Name, t, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
            return Items.FirstOrDefault(m =>
                t.Length >= 2 && (m.Folder.EndsWith("/" + t, StringComparison.OrdinalIgnoreCase)
                    || m.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0));
        }
    }

    public sealed class AiLogIssue
    {
        public string Kind { get; set; } = "error"; // skip | error | warn
        public string Mod { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public sealed class AiSmapiLogSummary
    {
        public string Smapi { get; set; } = "";
        public string Game { get; set; } = "";
        public int LoadedTotal { get; set; }
        public int LoadedMods { get; set; }
        public int LoadedPacks { get; set; }
        public int Skipped { get; set; }
        public int TotalLines { get; set; }
        public List<AiLogIssue> Errors { get; set; } = new List<AiLogIssue>();
        public List<AiLogIssue> Warnings { get; set; } = new List<AiLogIssue>();
    }

    public static class AiContextBuilder
    {
        public const string LockedCoreVersion = "4.5.2.6";

        static readonly Dictionary<string, string> DepLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pathoschild.contentpatcher"] = "Content Patcher",
            ["pathoschild.farmtypemanager"] = "Farm Type Manager",
            ["spacechase0.spacecore"] = "SpaceCore",
            ["spacechase0.genericmodconfigmenu"] = "Generic Mod Config Menu",
            ["spacechase0.jsonassets"] = "Json Assets",
            ["spacechase0.mailframeworkmod"] = "Mail Framework Mod",
            ["spacechase0.shoprite"] = "Shop Tile Framework",
        };

        static readonly Dictionary<string, string> DepNexusIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pathoschild.contentpatcher"] = "1915",
            ["spacechase0.spacecore"] = "1348",
            ["spacechase0.genericmodconfigmenu"] = "5098",
            ["pathoschild.farmtypemanager"] = "3237",
            ["spacechase0.jsonassets"] = "1720",
            ["spacechase0.mailframeworkmod"] = "1536",
        };

        static string SafeInline(string value, int max = 90)
        {
            string s = (value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        public static string DependencyDisplayName(string uniqueId, string fallback = "")
        {
            string uid = (uniqueId ?? "").Trim();
            if (uid.Length > 0 && DepLabels.TryGetValue(uid, out var known)) return known;
            if (!string.IsNullOrWhiteSpace(fallback) && !string.Equals(fallback.Trim(), uid, StringComparison.OrdinalIgnoreCase))
                return fallback.Trim();
            if (uid.Length == 0) return "未知前置";
            var parts = uid.Split('.').Where(p => p.Length > 0).ToArray();
            string tail = parts.Length > 0 ? parts[parts.Length - 1] : uid;
            return Regex.Replace(tail, @"([a-z0-9])([A-Z])", "$1 $2");
        }

        static string ExtractNexusFromKeys(IEnumerable<string> keys)
        {
            if (keys == null) return "";
            foreach (var k in keys)
            {
                var m = Regex.Match(k ?? "", @"nexus(?:mods)?\s*:\s*(\d+)", RegexOptions.IgnoreCase);
                if (m.Success) return m.Groups[1].Value;
            }
            return "";
        }

        static string ExtractNexusFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            var m = Regex.Match(url, @"nexusmods\.com/stardewvalley/mods/(\d+)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        static bool IsSkipFolder(string name)
        {
            return string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "__MACOSX", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(".hg-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("hamiogate-", StringComparison.OrdinalIgnoreCase);
        }

        static int CompareVersion(string v1, string v2)
        {
            int[] Parse(string s)
            {
                var nums = new List<int>();
                foreach (var part in Regex.Matches(s ?? "", @"\d+").Cast<Match>().Take(4))
                    nums.Add(int.Parse(part.Value));
                while (nums.Count < 4) nums.Add(0);
                return nums.ToArray();
            }
            if (string.IsNullOrWhiteSpace(v1) || string.IsNullOrWhiteSpace(v2)) return 0;
            var a = Parse(v1);
            var b = Parse(v2);
            for (int i = 0; i < 4; i++)
                if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            return 0;
        }

        public static AiModScanResult ScanMods(string modsDir, string extraEnvNote = "")
        {
            var result = new AiModScanResult { ModsDir = modsDir ?? "", ExtraEnvNote = extraEnvNote ?? "" };
            if (string.IsNullOrWhiteSpace(modsDir)) return result;

            try { result.GameOk = Directory.Exists(modsDir); } catch { result.GameOk = false; }
            if (!result.GameOk) return result;

            var queue = new Queue<(string full, string rel, bool parentDisabled)>();
            try
            {
                foreach (var f in Directory.GetFiles(modsDir)) result.LooseFileCount++;
            }
            catch { }

            try
            {
                foreach (var sub in Directory.GetDirectories(modsDir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    string nm = Path.GetFileName(sub);
                    if (IsSkipFolder(nm)) continue;
                    queue.Enqueue((sub, nm, false));
                }
            }
            catch { }

            int visited = 0;
            while (queue.Count > 0 && visited < 8000)
            {
                var (full, rel, parentDisabled) = queue.Dequeue();
                visited++;
                string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                bool selfDisabled = name.StartsWith(".", StringComparison.Ordinal)
                    || name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                bool disabled = parentDisabled || selfDisabled;

                string manifestPath = Path.Combine(full, "manifest.json");
                bool hasManifest = false;
                try { hasManifest = File.Exists(manifestPath); } catch { }

                if (hasManifest)
                {
                    var entry = new AiModEntry
                    {
                        Folder = rel.Replace('\\', '/'),
                        Dir = full,
                        Enabled = !disabled,
                        Name = name
                    };
                    try
                    {
                        string raw = File.ReadAllText(manifestPath, Encoding.UTF8);
                        var jo = JObject.Parse(raw);
                        string nm = jo.Value<string>("Name");
                        entry.Name = string.IsNullOrWhiteSpace(nm) ? name : nm.Trim();
                        entry.Version = (jo.Value<string>("Version") ?? "?").Trim();
                        if (string.IsNullOrEmpty(entry.Version)) entry.Version = "?";
                        entry.UniqueId = (jo.Value<string>("UniqueID") ?? "").Trim();
                        var authorToken = jo["Author"];
                        if (authorToken != null)
                            entry.Author = authorToken.Type == JTokenType.Array
                                ? string.Join(", ", authorToken.Values<string>().Where(x => !string.IsNullOrWhiteSpace(x)))
                                : (authorToken.Value<string>() ?? "");
                        entry.Description = (jo.Value<string>("Description") ?? "").Trim();

                        var ukeys = new List<string>();
                        if (jo["UpdateKeys"] is JArray ua)
                            foreach (var u in ua) if (u != null && u.Type == JTokenType.String) ukeys.Add(u.Value<string>());
                        else if (jo["UpdateKeys"] != null && jo["UpdateKeys"].Type == JTokenType.String)
                            ukeys.Add(jo["UpdateKeys"].Value<string>());
                        entry.UpdateKeys = ukeys;
                        string nx = ExtractNexusFromKeys(ukeys);
                        int.TryParse(nx, out int nexusId);
                        entry.NexusId = nexusId;

                        if (jo["Dependencies"] is JArray deps)
                        {
                            foreach (var d in deps)
                            {
                                AiModDep dep = null;
                                if (d is JObject dobj)
                                {
                                    string uid = (dobj.Value<string>("UniqueID") ?? "").Trim();
                                    if (string.IsNullOrEmpty(uid)) continue;
                                    bool isReq = true;
                                    var isr = dobj["IsRequired"];
                                    if (isr != null && isr.Type == JTokenType.Boolean) isReq = isr.Value<bool>();
                                    string minV = (dobj.Value<string>("MinimumVersion") ?? "").Trim();
                                    string depNx = ExtractNexusFromKeys(
                                        (dobj["UpdateKeys"] as JArray)?.Values<string>() ?? new List<string>());
                                    if (string.IsNullOrEmpty(depNx)) depNx = ExtractNexusFromUrl(dobj.Value<string>("Url"));
                                    if (string.IsNullOrEmpty(depNx) && DepNexusIds.TryGetValue(uid, out var knownNx)) depNx = knownNx;
                                    dep = new AiModDep
                                    {
                                        UniqueId = uid,
                                        DisplayName = DependencyDisplayName(uid, dobj.Value<string>("Name")),
                                        MinVersion = minV,
                                        IsRequired = isReq,
                                        NexusId = depNx ?? ""
                                    };
                                }
                                else if (d != null && d.Type == JTokenType.String)
                                {
                                    string uid = (d.Value<string>() ?? "").Trim();
                                    if (string.IsNullOrEmpty(uid)) continue;
                                    dep = new AiModDep
                                    {
                                        UniqueId = uid,
                                        DisplayName = DependencyDisplayName(uid),
                                        IsRequired = true,
                                        NexusId = DepNexusIds.TryGetValue(uid, out var k2) ? k2 : ""
                                    };
                                }
                                if (dep != null) entry.Dependencies.Add(dep);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        entry.Error = AiLogic.CleanStr(ex.Message, 120);
                    }
                    result.Items.Add(entry);
                }
                else
                {
                    string[] subs = new string[0];
                    try
                    {
                        subs = Directory.GetDirectories(full)
                            .Where(s => !IsSkipFolder(Path.GetFileName(s)))
                            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                    }
                    catch { }

                    if (subs.Length == 0)
                    {
                        result.Others.Add(rel.Replace('\\', '/'));
                    }
                    else
                    {
                        foreach (var s in subs)
                            queue.Enqueue((s, rel + "/" + Path.GetFileName(s), disabled));
                    }
                }
            }

            // Resolve duplicates & dependency status against scanned set.
            var byUid = new Dictionary<string, List<AiModEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in result.Items)
            {
                if (string.IsNullOrWhiteSpace(m.UniqueId) || !string.IsNullOrEmpty(m.Error)) continue;
                if (!byUid.TryGetValue(m.UniqueId, out var list)) { list = new List<AiModEntry>(); byUid[m.UniqueId] = list; }
                list.Add(m);
            }
            foreach (var kv in byUid)
                if (kv.Value.Count > 1)
                    foreach (var m in kv.Value) m.Duplicate = true;

            foreach (var m in result.Items)
            {
                if (!string.IsNullOrEmpty(m.Error)) continue;
                foreach (var dep in m.Dependencies)
                {
                    if (string.IsNullOrWhiteSpace(dep.UniqueId)) continue;
                    if (string.Equals(dep.UniqueId, "SMAPI", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(dep.UniqueId, "Stardew Valley", StringComparison.OrdinalIgnoreCase)) continue;

                    byUid.TryGetValue(dep.UniqueId, out var matches);
                    matches ??= new List<AiModEntry>();
                    var valid = matches.Where(x => string.IsNullOrEmpty(x.Error)).ToList();
                    var enabledMatches = valid.Where(x => x.Enabled).ToList();
                    dep.InstalledAny = valid.Count > 0;
                    dep.InstalledEnabled = enabledMatches.Count > 0;
                    var rep = enabledMatches.FirstOrDefault() ?? valid.FirstOrDefault();
                    if (rep != null)
                    {
                        dep.InstalledVersion = rep.Version;
                        dep.InstalledModName = rep.Name;
                        dep.InstalledModFolder = rep.Folder;
                    }

                    if (!dep.IsRequired) continue;
                    if (!dep.InstalledAny)
                    {
                        m.Missing.Add(dep);
                    }
                    else if (!dep.InstalledEnabled)
                    {
                        var d2 = new AiModDep
                        {
                            UniqueId = dep.UniqueId,
                            DisplayName = dep.DisplayName,
                            MinVersion = dep.MinVersion,
                            NexusId = dep.NexusId,
                            IsRequired = true,
                            InstalledAny = true,
                            InstalledEnabled = false,
                            Note = "（已安装但被停用）"
                        };
                        m.Missing.Add(d2);
                    }
                    else if (!string.IsNullOrEmpty(dep.MinVersion) && CompareVersion(dep.InstalledVersion, dep.MinVersion) < 0)
                    {
                        m.VersionWarnings.Add($"{dep.DisplayName} 版本过低：{m.Name} 需要 v{dep.MinVersion}+，当前为 v{dep.InstalledVersion}（{(string.IsNullOrEmpty(dep.InstalledModName) ? dep.UniqueId : dep.InstalledModName)}）");
                    }
                }
            }

            return result;
        }

        static string MissingRowKey(AiModDep dep, string name)
        {
            return !string.IsNullOrEmpty(dep.NexusId) ? "nexus:" + dep.NexusId : "name:" + (name ?? dep.UniqueId).ToLowerInvariant();
        }

        public static AiLocalSection BuildMissingSection(AiModScanResult scan)
        {
            var rows = new List<AiLocalMissingRow>();
            var map = new Dictionary<string, AiLocalMissingRow>(StringComparer.Ordinal);

            foreach (var mod in scan.Items)
            {
                if (!mod.Enabled || mod.Missing == null || mod.Missing.Count == 0) continue;
                foreach (var dep in mod.Missing)
                {
                    string nexusId = dep.NexusId ?? "";
                    string uid = (dep.UniqueId ?? "").Trim();
                    string name = !string.IsNullOrEmpty(dep.DisplayName) ? dep.DisplayName
                        : (uid.Length > 0 ? uid : (nexusId.Length > 0 ? "Nexus Mod #" + nexusId : "未知前置"));
                    string key = MissingRowKey(dep, name);
                    if (!map.TryGetValue(key, out var row))
                    {
                        row = new AiLocalMissingRow { Name = name, NexusId = nexusId, UniqueId = uid, MinVersion = dep.MinVersion ?? "", DisabledNote = dep.Note ?? "" };
                        map[key] = row;
                        rows.Add(row);
                    }
                    if (string.IsNullOrEmpty(row.UniqueId) && uid.Length > 0) row.UniqueId = uid;
                    if (string.IsNullOrEmpty(row.MinVersion) && !string.IsNullOrEmpty(dep.MinVersion)) row.MinVersion = dep.MinVersion;
                    if (string.IsNullOrEmpty(row.DisabledNote) && !string.IsNullOrEmpty(dep.Note)) row.DisabledNote = dep.Note;
                    if (!row.Mods.Any(m => m.Folder == mod.Folder))
                        row.Mods.Add(new AiLocalModLink { Folder = mod.Folder, Name = mod.DisplayName, NexusId = mod.NexusId });
                }
            }

            rows = rows.OrderBy(r => r.Name, StringComparer.Create(new System.Globalization.CultureInfo("zh-CN"), false)).ToList();
            return new AiLocalSection
            {
                Type = "missing",
                Available = scan.GameOk && scan.Items.Count > 0,
                MissingRows = rows
            };
        }

        public static AiLocalSection BuildIssuesSection(AiModScanResult scan)
        {
            var sec = new AiLocalSection { Type = "issues", Available = scan.GameOk };
            foreach (var m in scan.Items)
            {
                if (!string.IsNullOrEmpty(m.Error))
                    sec.Broken.Add(new AiLocalIssueRow { Folder = m.Folder, Name = m.DisplayName, Problem = "manifest.json 无法解析：" + m.Error });
                if (m.Duplicate)
                    sec.Dups.Add(new AiLocalIssueRow { Folder = m.Folder, Name = m.DisplayName, Problem = "UniqueID 重复（同一个模组装了多份）" });
            }
            if (scan.Others.Count > 0)
            {
                var names = scan.Others.Take(8).ToList();
                string line = $"有 {scan.Others.Count} 个文件夹没有 manifest.json（无法识别）：{string.Join(", ", names)}{(scan.Others.Count > names.Count ? "…" : "")}";
                sec.ExtraNotes.Add(line);
            }
            if (scan.LooseFileCount > 0)
                sec.ExtraNotes.Add($"Mods 目录根下还有 {scan.LooseFileCount} 个散落文件");

            foreach (var m in scan.Items)
                foreach (var vw in m.VersionWarnings.Take(5))
                    sec.ExtraNotes.Add($"前置版本过低 · {vw}");

            return sec;
        }

        public static AiLocalSection BuildOverviewSection(AiModScanResult scan)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int missingCount = 0;
            foreach (var mod in scan.Items)
            {
                if (!mod.Enabled || mod.Missing == null) continue;
                foreach (var dep in mod.Missing)
                {
                    string key = !string.IsNullOrEmpty(dep.NexusId) ? "nexus:" + dep.NexusId : "uid:" + dep.UniqueId.ToLowerInvariant();
                    if (!seen.Add(key)) continue;
                    missingCount++;
                }
            }
            return new AiLocalSection
            {
                Type = "overview",
                Available = scan.GameOk,
                Total = scan.Items.Count,
                Enabled = scan.EnabledCount,
                Disabled = scan.DisabledCount,
                BrokenCount = scan.BrokenCount,
                MissingCount = missingCount,
            };
        }

        public static AiLocalReport BuildLocalReport(AiModScanResult scan, string text)
        {
            string t = text ?? "";
            var intents = new List<string>();
            var missingRe = new Regex(@"(missing\s*(?:dependenc|prereq|requirement))|((缺|缺少|缺失|少|漏|没装|未安装).{0,10}(前置|依赖|dependenc|prereq|requirement))|((前置|依赖|dependenc|prereq|requirement).{0,10}(缺|少|没装|没有|未安装|哪些|检查|查看|列出|missing))|缺什么", RegexOptions.IgnoreCase);
            if (missingRe.IsMatch(t)) intents.Add("missing");
            var issueRe = new Regex(@"(报错|错误|冲突|重复|坏|异常|无法加载|加载失败|打不开|跳过|error|duplicate|conflict|broken)", RegexOptions.IgnoreCase);
            if (issueRe.IsMatch(t)) intents.Add("issues");
            var overviewRe = new Regex(@"(概览|概况|统计|总结|多少个模组|几个模组|有哪些模组|模组列表|我装了|overview|summary)", RegexOptions.IgnoreCase);
            if (overviewRe.IsMatch(t)) intents.Add("overview");
            if (intents.Count == 0) return null;

            var report = new AiLocalReport();
            foreach (var kind in intents)
            {
                if (kind == "missing") report.Sections.Add(BuildMissingSection(scan));
                else if (kind == "issues") report.Sections.Add(BuildIssuesSection(scan));
                else report.Sections.Add(BuildOverviewSection(scan));
            }
            return report;
        }

        public static string BuildModSnapshot(AiModScanResult scan)
        {
            var lines = new List<string>();
            string env = string.IsNullOrEmpty(scan.ExtraEnvNote)
                ? "Android 星露谷物语，已内置并锁定 SMAPI 内核 NRT 4.5.2.6"
                : scan.ExtraEnvNote;
            string modsDirPart = !string.IsNullOrEmpty(scan.ModsDir) ? $"；模组目录：{scan.ModsDir}" : "";
            lines.Add($"游戏环境：{env}{(scan.GameOk ? "（已读取到模组目录）" : "（模组目录暂不可读）")}{modsDirPart}");
            lines.Add($"统计：共 {scan.Items.Count} 个（启用 {scan.EnabledCount} / 停用 {scan.DisabledCount} / manifest 异常 {scan.BrokenCount}）");

            var enabled = scan.Items.Where(m => m.Enabled && string.IsNullOrEmpty(m.Error)).ToList();
            var disabled = scan.Items.Where(m => !m.Enabled || !string.IsNullOrEmpty(m.Error)).ToList();

            if (scan.Items.Count == 0)
            {
                lines.Add("当前没有扫描到任何模组。");
            }
            else
            {
                lines.Add("");
                lines.Add("[已启用模组] 每行格式：名称 | 版本 | UniqueID | folder=点击链接用的 folder | Nexus | 缺失前置");
                if (enabled.Count > 0)
                {
                    string Fmt(AiModEntry m)
                    {
                        string miss = string.Join("、", m.Missing.Select(d =>
                            d.DisplayName + (!string.IsNullOrEmpty(d.NexusId) ? $"(Nexus {d.NexusId})" : "") + d.Note));
                        string vw = m.VersionWarnings.Count > 0 ? " | 版本异常: " + SafeInline(string.Join("；", m.VersionWarnings), 120) : "";
                        string nx = m.NexusId > 0 ? $"Nexus {m.NexusId}" : "-";
                        return $"- {SafeInline(m.Name, 90)} | v{SafeInline(m.Version, 20)} | {SafeInline(m.UniqueId.Length > 0 ? m.UniqueId : "-", 70)} | folder={m.Folder} | {nx} | 缺前置: {(string.IsNullOrEmpty(miss) ? "无" : miss)}{vw}";
                    }
                    var allLines = enabled.Select(Fmt).ToList();
                    const int limit = 15000;
                    var kept = new List<string>();
                    int acc = 0;
                    foreach (var line in allLines)
                    {
                        if (acc + line.Length > limit) break;
                        kept.Add(line);
                        acc += line.Length + 1;
                    }
                    lines.Add(string.Join("\n", kept));
                    if (kept.Count < allLines.Count)
                        lines.Add($"...（还有 {allLines.Count - kept.Count} 个已启用模组未列出）");
                }
                else
                {
                    lines.Add("（没有已启用的模组）");
                }

                if (disabled.Count > 0)
                {
                    string preview = string.Join("、", disabled.Take(40).Select(m => $"{SafeInline(m.DisplayName, 50)}(folder={m.Folder}){(m.Error.Length > 0 ? "[manifest异常]" : "")}"));
                    lines.Add("");
                    lines.Add($"[已停用/异常模组] {disabled.Count} 个：{preview}{(disabled.Count > 40 ? "…" : "")}");
                }
            }

            var missingSection = BuildMissingSection(scan);
            lines.Add("");
            lines.Add("[本地扫描：缺失前置汇总]");
            if (!scan.GameOk) lines.Add("模组目录暂不可读取，无法扫描。");
            else if (missingSection.MissingRows.Count == 0) lines.Add("没有发现缺失的前置依赖。");
            else
            {
                foreach (var r in missingSection.MissingRows)
                {
                    string nx = r.NexusId.Length > 0 ? $"（Nexus {r.NexusId}）" : "";
                    string uid = r.UniqueId.Length > 0 ? $"（UniqueID {r.UniqueId}）" : "";
                    lines.Add($"- {r.Name}{nx}{uid}{r.DisabledNote} ← 需要它的模组：{string.Join("、", r.Mods.Select(m => $"{m.Name}(folder={m.Folder})"))}");
                }
            }

            var broken = scan.Items.Where(m => m.Error.Length > 0).ToList();
            if (broken.Count > 0)
                lines.Add("");
                lines.Add($"[manifest 异常] {string.Join("、", broken.Take(20).Select(m => $"{SafeInline(m.DisplayName, 40)}(folder={m.Folder}): {SafeInline(m.Error, 60)}"))}");

            var dup = scan.Items.Where(m => m.Duplicate).ToList();
            if (dup.Count > 0)
                lines.Add("");
                lines.Add($"[重复 UniqueID] {string.Join("、", dup.Take(20).Select(m => $"{SafeInline(m.DisplayName, 40)}(folder={m.Folder})"))}");

            var vwAll = scan.Items.Where(m => m.VersionWarnings.Count > 0).ToList();
            if (vwAll.Count > 0)
                lines.Add("");
                lines.Add($"[前置版本过低] {string.Join("；", vwAll.SelectMany(m => m.VersionWarnings).Take(15))}");

            if (scan.Others.Count > 0)
                lines.Add("");
                lines.Add($"[无法识别的文件夹（无 manifest.json）] {scan.Others.Count} 个：{string.Join("、", scan.Others.Take(20))}");

            return string.Join("\n", lines);
        }

        public static string BuildChatSystemPrompt(AiModScanResult scan, string replyLangName)
        {
            string lang = string.IsNullOrWhiteSpace(replyLangName) ? "简体中文" : replyLangName;
            string basePrompt = $@"你是 HamioGate（安卓星露谷物语启动器，内置 SMAPI 模组管理）内置的 AI 助手。用户已安装的模组、版本、UniqueID、缺失前置都由 HamioGate 在本地扫描后提供给你；需要时当前用户消息末尾还会附带联网搜索到的网页资料。请使用{lang}直接、简洁地回答。

规则：
1. 与用户本机已安装模组有关的事实，以“本地模组快照”为准；不要编造版本号、前置或文件。当前运行的是 Android 手机版星露谷物语，SMAPI 内核为 NRT {LockedCoreVersion}，只使用 SMAPI 模组，不支持内容补丁以外的 PC 启动器专用方案；给路径时参考手机目录而不是 Windows 盘符。
2. 本地快照里没有的模组名称、中文俗称、玩法攻略、NPC 喜好、任务等问题，不要直接断言“没有/不存在”：如果当前用户消息末尾附有“联网搜索资料”，优先参考它，并结合你的通用知识回答；如果资料和你的知识都确定不了，再说明不确定并询问线索。
3. 提到任何已安装的模组时，写成 Markdown 链接：[模组显示名](hgmod://folder)。folder 必须原样使用快照里该模组的 folder 值（可以是空格、中文或带斜杠的相对路径，不要 URL 编码）。用户点击后会在 HamioGate 里打开该模组的详情页。
4. 缺失的前置不在已安装列表里，不能作为 hgmod 链接；请给出前置名称、Nexus ID/UniqueID（如果快照里有），并用 hgmod 链接指出是哪些已安装模组需要它。对于未安装的模组或推荐模组：如果 Nexus 编号确切来自联网资料 URL 或你十分确定，可以写成 [模组名](nexus://数字ID)，用户点击会在 HamioGate 内打开 Nexus 模组详情页；不确定数字 ID 时绝对不要编造数字，只写模组名称即可。
5. 使用了联网搜索资料时，在相关结论后用 Markdown 链接 [来源标题](https://...) 标出出处；只能使用资料里给出的 URL，不要编造链接。搜索结果不代表用户本机已经安装。
6. 不要声称你已经安装、删除或修改了任何文件；需要用户动手时给简短步骤（优先提示在 HamioGate 首页「下载模组」或「模组」页操作）。
7. 回答尽量短：先给结论，再列要点。可以用小标题、列表和加粗。";

            return string.Join("\n", new[] { basePrompt, "", "===== 本地模组快照 =====", BuildModSnapshot(scan) });
        }

        public static string BuildSearchContext(AiSearchState search)
        {
            if (search == null) return "";
            if (search.State == "done" && search.Results != null && search.Results.Count > 0)
            {
                var lines = new List<string>
                {
                    "",
                    "",
                    "===== 联网搜索资料（实时检索，可能有不准确或过时的内容，仅作参考） =====",
                    $"搜索词：{search.Query ?? ""}"
                };
                var slice = search.Results.Take(8).ToList();
                for (int i = 0; i < slice.Count; i++)
                {
                    var r = slice[i];
                    string src = string.IsNullOrEmpty(r.Source) ? "" : $"（{r.Source}）";
                    lines.Add($"[{i + 1}] {(string.IsNullOrEmpty(r.Title) ? "(无标题)" : r.Title)}{src}");
                    lines.Add($"URL：{r.Url ?? ""}");
                    lines.Add($"摘要：{(string.IsNullOrEmpty(r.Snippet) ? "（无摘要）" : r.Snippet)}");
                }
                return string.Join("\n", lines);
            }
            if (search.State == "fail")
            {
                return $"\n\n[联网搜索失败] {(string.IsNullOrEmpty(search.Error) ? "没有拿到搜索结果" : search.Error)}。本次不要声称你联网查过，基于本地快照和已有知识回答，并提醒用户信息可能不是最新。";
            }
            return "";
        }

        public static bool ShouldWebSearch(string text)
        {
            string t = (text ?? "").Trim();
            if (string.IsNullOrEmpty(t) || t.Length < 2) return false;
            if (Regex.IsMatch(t, @"^(你好|您好|hi|hello|谢谢|多谢|好的|在吗|嗨)[!！。.~～\s]*$", RegexOptions.IgnoreCase)) return false;
            var localOnly = new Regex(@"((缺|缺少|缺失).{0,8}(前置|依赖)|哪些前置|前置.{0,6}(缺|缺少|缺失)|检查.{0,14}(报错|重复)|(报错|重复).{0,10}(检查|情况)|模组概览|简要概览|当前模组的|现在的模组|我(现在|目前)?(装了|安装了)?哪些模组|有没有(重复|冲突)的?模组|missing\s*(?:dependenc|prereq|requirement)|which\s+(?:dependenc|prereq|requirement)|check\b.{0,24}\b(?:errors?|duplicates?|issues?|broken)\b|(?:mods?|模组)\s*(?:overview|summary|list)\b|(?:my|current|installed)\s+mods\b)", RegexOptions.IgnoreCase);
            var external = new Regex(@"(攻略|怎么玩|怎么安装|如何安装|怎么装|是什么|叫什么|详细介绍|推荐|玩法|喜欢|礼物|生日|赚钱|种植|钓鱼|下矿|任务|剧情|世界神光|下载|前置是什么|\bguide\b|\bhow\s+to\b|\binstall\b|\bwhat\s+(?:is|does)\b|\brecommend|\bgameplay\b|\bgifts?\b|birthday|profit|money|crops?\b|fishing|mining|\bquests?\b|\bstory\b|\bdownloads?\b)", RegexOptions.IgnoreCase);
            if (localOnly.IsMatch(t) && !external.IsMatch(t)) return false;
            return true;
        }

        public static string CompactSmapiLog(string raw, int maxChars = 16000)
        {
            string text = raw ?? "";
            string[] lines = text.Split('\n');
            var important = new List<string>();
            var levelRe = new Regex(@"\[[^\]]*\b(WARN|ERROR|ALERT|FATAL)\b", RegexOptions.IgnoreCase);
            var kwRe = new Regex(@"Skipped\s+\d+\s+mods?|Failed to load|Could not load|because\b|doesn't work|isn't loaded|not compatible|missing", RegexOptions.IgnoreCase);
            foreach (var l in lines)
                if (levelRe.IsMatch(l) || kwRe.IsMatch(l)) important.Add(l.TrimEnd('\r'));

            var head = lines.Take(18).Select(l => l.TrimEnd('\r')).ToList();
            var merged = new List<string>();
            merged.AddRange(head);
            merged.Add("...（中间省略）...");
            merged.AddRange(important.Take(200));
            string output = string.Join("\n", merged);
            if (output.Length > maxChars)
                output = output.Substring(0, maxChars) + $"\n...（日志已截断，共 {lines.Length} 行）";
            return output;
        }

        public static AiSmapiLogSummary ParseSmapiLogLocal(string raw)
        {
            var res = new AiSmapiLogSummary();
            string text = raw ?? "";
            string[] lines = text.Split('\n');
            res.TotalLines = lines.Length;

            var lineRe = new Regex(@"^\[[^\]]*?\b(TRACE|DEBUG|INFO|WARN|ERROR|ALERT|FATAL)\s+([^\]]+?)\]\s*(.*)$", RegexOptions.IgnoreCase);
            var smapiHeaderRe = new Regex(@"^\[[^\]]*\bINFO\s+SMAPI\]\s*SMAPI\s+(\d+\.\d+(?:\.\d+){0,2})", RegexOptions.IgnoreCase);
            var smapiWithGameRe = new Regex(@"SMAPI\s+(\d+\.\d+(?:\.\d+){0,2})\s+with\s+Stardew\s+Valley\s+(?:v)?(\d+\.\d+(?:\.\d+){0,2})", RegexOptions.IgnoreCase);

            var seenErr = new HashSet<string>(StringComparer.Ordinal);
            var seenWarn = new HashSet<string>(StringComparer.Ordinal);
            int skipSection = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i].TrimEnd('\r');
                string trimmedLine = rawLine.Trim();

                if (string.IsNullOrEmpty(res.Smapi) && i < 120)
                {
                    var mh = smapiHeaderRe.Match(trimmedLine);
                    if (mh.Success) res.Smapi = mh.Groups[1].Value;
                }

                string level = "", tag = "", msg = "";
                var m = lineRe.Match(rawLine);
                if (m.Success)
                {
                    level = m.Groups[1].Value.ToUpperInvariant();
                    tag = m.Groups[2].Value.Trim();
                    msg = m.Groups[3].Value.Trim();
                }
                else
                {
                    msg = trimmedLine;
                }

                if (string.IsNullOrEmpty(res.Smapi) || string.IsNullOrEmpty(res.Game))
                {
                    var sw = smapiWithGameRe.Match(msg);
                    if (sw.Success)
                    {
                        if (string.IsNullOrEmpty(res.Smapi)) res.Smapi = sw.Groups[1].Value;
                        if (string.IsNullOrEmpty(res.Game)) res.Game = sw.Groups[2].Value;
                    }
                }
                if (string.IsNullOrEmpty(res.Game) && i < 80)
                {
                    var gm = Regex.Match(msg, @"Stardew\s+Valley(?:\s+version)?\s+v?(\d+\.\d+(?:\.\d+){0,2})", RegexOptions.IgnoreCase);
                    if (gm.Success) res.Game = gm.Groups[1].Value;
                }

                if (m.Success)
                {
                    var cm = Regex.Match(msg, @"Loaded\s+(\d+)\s+mods\b", RegexOptions.IgnoreCase);
                    if (cm.Success) res.LoadedMods = Math.Max(res.LoadedMods, int.Parse(cm.Groups[1].Value));
                    var cpm = Regex.Match(msg, @"Loaded\s+(\d+)\s+content packs?\b", RegexOptions.IgnoreCase);
                    if (cpm.Success) res.LoadedPacks = Math.Max(res.LoadedPacks, int.Parse(cpm.Groups[1].Value));
                    var skm = Regex.Match(msg, @"Skipped\s+(\d+)\s+mods?\b", RegexOptions.IgnoreCase);
                    if (skm.Success) res.Skipped = Math.Max(res.Skipped, int.Parse(skm.Groups[1].Value));

                    bool isSkipHeader = Regex.IsMatch(msg, @"^Skipped\s+\d+\s+mods?|^These mods|^The following mods.*(not|skip|unable|could not)", RegexOptions.IgnoreCase);
                    if (isSkipHeader)
                    {
                        skipSection = 35;
                        continue;
                    }

                    if (skipSection > 0)
                    {
                        skipSection--;
                        if (Regex.IsMatch(msg, @"^\s*[-*]\s+"))
                        {
                            string item = Regex.Replace(msg, @"^\s*[-*]\s+", "").Trim();
                            if (item.Length > 0)
                            {
                                string modName = item;
                                string reason = item;
                                int colon = item.IndexOf(':');
                                if (colon > 0 && colon < 90)
                                {
                                    modName = item.Substring(0, colon).Trim().Trim('\'', '"');
                                    reason = item.Substring(colon + 1).Trim();
                                }
                                if (modName.Length > 60) modName = modName.Substring(0, 60);
                                if (reason.Length > 240) reason = reason.Substring(0, 240);
                                string key = "skip|" + modName.ToLowerInvariant() + "|" + reason.Substring(0, Math.Min(80, reason.Length));
                                if (seenErr.Add(key) && res.Errors.Count < 80)
                                    res.Errors.Add(new AiLogIssue { Kind = "skip", Mod = modName, Message = reason.Length > 0 ? reason : item });
                            }
                            continue;
                        }
                        if (!string.IsNullOrWhiteSpace(msg)) skipSection = 0;
                    }

                    string modTag = tag;
                    if (modTag.Length > 48) modTag = modTag.Substring(0, 48);
                    if (modTag.Length == 0) modTag = "SMAPI";

                    bool isErrLevel = level == "ERROR" || level == "ALERT" || level == "FATAL";
                    bool mentionsSkip = Regex.IsMatch(msg, @"Skipped\s+\d+\s+mods?|cannot be loaded|could not be loaded|will not be loaded|won't be loaded|Failed to load|not compatible with", RegexOptions.IgnoreCase);

                    if (isErrLevel || mentionsSkip)
                    {
                        // Extract explicit mod name from messages like: Mod 'XXX' ... or Skipped mods: 'A', 'B'
                        string resolvedMod = modTag;
                        if (modTag.Equals("SMAPI", StringComparison.OrdinalIgnoreCase))
                        {
                            var q = Regex.Match(msg, @"['“]([^'”\r\n]{2,50})['”]");
                            if (q.Success) resolvedMod = q.Groups[1].Value;
                        }
                        string normMsg = Regex.Replace(msg, @"\s+", " ").Trim();
                        if (normMsg.Length > 300) normMsg = normMsg.Substring(0, 300);
                        if (normMsg.Length == 0) continue;
                        string kind = (!isErrLevel && level == "INFO" && !mentionsSkip) ? "" : (level == "WARN" ? "" : "error");
                        if (Regex.IsMatch(msg, @"Skipped\s+\d+\s+mods?", RegexOptions.IgnoreCase)) kind = "";
                        if (string.IsNullOrEmpty(kind)) continue;
                        string key = kind + "|" + resolvedMod.ToLowerInvariant() + "|" + normMsg.Substring(0, Math.Min(80, normMsg.Length));
                        if (seenErr.Add(key) && res.Errors.Count < 80)
                            res.Errors.Add(new AiLogIssue { Kind = kind, Mod = resolvedMod, Message = normMsg });
                    }
                    else if (level == "WARN" && res.Warnings.Count < 40)
                    {
                        string normMsg = Regex.Replace(msg, @"\s+", " ").Trim();
                        if (normMsg.Length > 260) normMsg = normMsg.Substring(0, 260);
                        string key = modTag.ToLowerInvariant() + "|" + normMsg.Substring(0, Math.Min(80, normMsg.Length));
                        if (normMsg.Length > 0 && seenWarn.Add(key))
                            res.Warnings.Add(new AiLogIssue { Kind = "warn", Mod = modTag, Message = normMsg });
                    }
                }
            }

            // Fallback skipped count when summary header was truncated in file tail.
            if (res.Skipped == 0)
                res.Skipped = Math.Max(res.Skipped, res.Errors.Count(e => e.Kind == "skip"));
            res.LoadedTotal = res.LoadedMods + res.LoadedPacks;
            return res;
        }

        public static string BuildLogUserPrompt(AiSmapiLogSummary parsed, string raw)
        {
            var localParts = new List<string>
            {
                $"SMAPI 版本：{(string.IsNullOrEmpty(parsed.Smapi) ? "未知" : parsed.Smapi)}；游戏版本：{(string.IsNullOrEmpty(parsed.Game) ? "未知" : parsed.Game)}",
                $"加载统计：已加载 {parsed.LoadedTotal}（代码模组 {parsed.LoadedMods} + 内容包 {parsed.LoadedPacks}），跳过 {parsed.Skipped}，报错/跳过记录 {parsed.Errors.Count}，警告 {parsed.Warnings.Count}"
            };
            if (parsed.Errors.Count > 0)
                localParts.Add("错误/跳过记录：\n" + string.Join("\n", parsed.Errors.Take(25).Select(e => $"- [{(e.Kind == "skip" ? "跳过" : "错误")}] {e.Mod}：{e.Message}")));
            else
                localParts.Add("本地规则没有发现明确的加载失败记录。");

            if (parsed.Warnings.Count > 0)
                localParts.Add("警告记录：\n" + string.Join("\n", parsed.Warnings.Take(10).Select(w => $"- {w.Mod}：{w.Message}")));

            string local = string.Join("\n", localParts);
            return $@"请分析下面这份星露谷物语 SMAPI 日志。

【本地规则诊断（HamioGate 本地计算）】
{local}

【精简日志】
{CompactSmapiLog(raw)}

请按以下顺序输出：
1. 最可能的问题原因（按可能性排序，最多 3 条；没有问题就直接说日志正常）
2. 需要处理的模组或缺失前置（已安装模组用 [名称](hgmod://folder) 链接，缺失前置不在已安装列表里不要写成 hgmod 链接）
3. 具体修复步骤（编号列表，结合手机 HamioGate 的操作入口，不要给 Windows 专属步骤）";
        }

        public static string BuildLogSystemPrompt(AiModScanResult scan, string replyLangName)
        {
            string lang = string.IsNullOrWhiteSpace(replyLangName) ? "简体中文" : replyLangName;
            return $@"你是星露谷物语 SMAPI 日志分析助手，负责解读 HamioGate 提供的 SMAPI 日志和模组快照。用{lang}回答，事实优先，不要编造日志里没有的内容。当前为 Android 手机环境，SMAPI 内核锁定 NRT {LockedCoreVersion}。
提到任何已安装的模组时，写成 Markdown 链接 [模组显示名](hgmod://folder)，folder 必须使用下方模组快照里的 folder 值（原样写，不要 URL 编码），用户点击会在 HamioGate 里打开模组详情页。缺失的前置（不在已安装列表里）不要写成 hgmod 链接，直接写名称和 Nexus ID/UniqueID；若你确知缺失前置的 Nexus 编号也可附上 [前置名](nexus://数字ID) 方便用户查看下载。

===== 本地模组快照 =====
{BuildModSnapshot(scan)}";
        }

        public static string BuildExternalLogPrompt(string raw)
        {
            return $"你是星露谷物语 SMAPI 日志分析助手。请找出未加载成功的模组、报错原因、缺失前置和修复步骤。以下是 SMAPI 日志：\n\n{raw}";
        }
    }
}
