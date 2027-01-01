using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 从 GitHub Releases 拉取模组可下载版本（默认用于 NRT 的 SpaceCore 安卓适配包）。
/// 优先走 Releases HTML 页面 + expanded_assets 片段（不依赖 api.github.com 限额，静态链接直接可下），
/// 失败时回退 GitHub API。解析方法均为纯 C#，便于桌面环境直接单测。
/// </summary>
internal static class GitHubModReleaseService
{
    public const string DefaultOwner = "NRTnarathip";
    public const string DefaultRepo = "StardewValleyMods-Android";
    public const string DefaultReleasesUrl =
        "https://github.com/NRTnarathip/StardewValleyMods-Android/releases";
    public const string DefaultBrowseUrl = "https://github.com/topics/stardew-valley";
    public const string BrowserUa =
        "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36";
    const string ApiUa = "HamioGate-Android";
    const int MaxHtmlPages = 5;
    const int MaxRepoPages = 3;
    const int MaxAssetPrefetch = 12;
    static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(3);

    internal sealed class SpaceCoreAsset
    {
        public string Name = "";
        public string Url = "";
        public long Size;
        public string SizeText = "";
        public string Digest = "";

        public SpaceCoreAsset Clone() => new SpaceCoreAsset
        {
            Name = Name, Url = Url, Size = Size, SizeText = SizeText, Digest = Digest
        };
    }

    internal sealed class SpaceCoreRelease
    {
        public string Tag = "";
        public string Title = "";
        public string HtmlUrl = "";
        public bool Prerelease;
        public string PublishedDate = "";
        public bool AssetsLoaded;
        public List<SpaceCoreAsset> ZipAssets = new List<SpaceCoreAsset>();

        public SpaceCoreAsset PrimaryZip
        {
            get
            {
                if (ZipAssets == null || ZipAssets.Count == 0) return null;
                var preferred = ZipAssets.FirstOrDefault(a =>
                    a.Name.StartsWith("SpaceCore", StringComparison.OrdinalIgnoreCase));
                return preferred ?? ZipAssets[0];
            }
        }

        public SpaceCoreRelease Clone() => new SpaceCoreRelease
        {
            Tag = Tag,
            Title = Title,
            HtmlUrl = HtmlUrl,
            Prerelease = Prerelease,
            PublishedDate = PublishedDate,
            AssetsLoaded = AssetsLoaded,
            ZipAssets = (ZipAssets ?? new List<SpaceCoreAsset>()).Select(a => a.Clone()).ToList()
        };
    }

    /// <summary>GitHub 仓库搜索结果里的一项（也用作「下载更多」的仓库条目）。</summary>
    internal sealed class GitHubRepo
    {
        public string Owner = "";
        public string Name = "";
        public string Description = "";
        public string Language = "";
        public int Stars;
        public string UpdatedDate = "";
        public string DisplayTitle = "";

        public string FullName => string.IsNullOrEmpty(Owner) ? Name : Owner + "/" + Name;
        public string Key => FullName.ToLowerInvariant();

        public GitHubRepo Clone() => new GitHubRepo
        {
            Owner = Owner,
            Name = Name,
            Description = Description,
            Language = Language,
            Stars = Stars,
            UpdatedDate = UpdatedDate,
            DisplayTitle = DisplayTitle
        };
    }

    internal sealed class GitHubRepoSearchPage
    {
        public List<GitHubRepo> Repos = new List<GitHubRepo>();
        public int TotalCount;
        public int Page = 1;
        public int PageCount = 1;
    }

    internal sealed class GitHubCuratedMod
    {
        public string Owner = "";
        public string Repo = "";
        public string Title = "";
        public string Subtitle = "";
    }

    /// <summary>「下载更多」默认列出的安卓适配模组仓库（均有带 ZIP 静态直链的 Releases）。</summary>
    public static readonly GitHubCuratedMod[] CuratedAndroidMods =
    {
        new GitHubCuratedMod
        {
            Owner = DefaultOwner, Repo = "ImproveGame",
            Title = "ImproveGame", Subtitle = "NRTnarathip/ImproveGame"
        },
        new GitHubCuratedMod
        {
            Owner = DefaultOwner, Repo = "Sunberry-Village-Android",
            Title = "Sunberry Village", Subtitle = "NRTnarathip/Sunberry-Village-Android"
        },
        new GitHubCuratedMod
        {
            Owner = DefaultOwner, Repo = "SDV-Mods",
            Title = "CJB Item Spawner", Subtitle = "NRTnarathip/SDV-Mods"
        },
        new GitHubCuratedMod
        {
            Owner = DefaultOwner, Repo = "zombifier-StardewMods",
            Title = "Extra Machine Config", Subtitle = "NRTnarathip/zombifier-StardewMods"
        }
    };

    static readonly object CacheSync = new();
    static List<SpaceCoreRelease> cachedList;
    static DateTime cachedAtUtc = DateTime.MinValue;
    static readonly SemaphoreSlim FetchLock = new SemaphoreSlim(1, 1);
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            UseCookies = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
    }

    public static string EncodeTagPath(string tag)
    {
        // 优先使用 %2F 编码形式（GitHub releases/tag、download、expanded_assets 均支持）
        return Uri.EscapeDataString(tag ?? "");
    }

    public static string BuildReleasesPageUrl(string owner, string repo)
        => $"https://github.com/{owner}/{repo}/releases";

    public static string BuildTagUrl(string owner, string repo, string tag)
        => $"https://github.com/{owner}/{repo}/releases/tag/{EncodeTagPath(tag)}";

    // ------------------------------------------------------------------ 匹配规则

    public static bool IsSpaceCoreRelease(string tag, string title)
    {
        string t = (tag ?? "").Trim();
        string n = (title ?? "").Trim();
        if (HasSpaceCorePrefix(t))
        {
            string rest = t.Substring("SpaceCore".Length);
            if (rest.StartsWith("/", StringComparison.Ordinal) ||
                rest.StartsWith("-", StringComparison.Ordinal) ||
                rest.StartsWith("_", StringComparison.Ordinal))
                return true;
        }
        if (n.StartsWith("SpaceCore", StringComparison.OrdinalIgnoreCase))
        {
            if (n.Length == "SpaceCore".Length) return true;
            char c = n["SpaceCore".Length];
            if (char.IsWhiteSpace(c) || char.IsDigit(c) || c == '-' || c == '_' || c == '.')
                return true;
        }
        return false;
    }

    static bool HasSpaceCorePrefix(string t)
        => t.StartsWith("SpaceCore", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ HTML 解析

    public static List<SpaceCoreRelease> ParseReleasesFromHtml(string html, string owner, string repo)
    {
        return ParseAllReleasesFromHtml(html, owner, repo)
            .Where(r => IsSpaceCoreRelease(r.Tag, r.Title))
            .ToList();
    }

    /// <summary>解析任意仓库的 Releases 页面（不做 SpaceCore 过滤）。</summary>
    public static List<SpaceCoreRelease> ParseAllReleasesFromHtml(string html, string owner, string repo)
    {
        var list = new List<SpaceCoreRelease>();
        if (string.IsNullOrEmpty(html)) return list;

        var chunks = html.Split(new[] { "<section id=\"release-" }, StringSplitOptions.None);
        for (int i = 1; i < chunks.Length; i++)
        {
            var chunk = "<section id=\"release-" + chunks[i];

            string tag = "";
            var tagMatch = Regex.Match(chunk,
                "href=[\"']/?" + Regex.Escape(owner) + "/" + Regex.Escape(repo) + "/releases/tag/([^\"'?#]+)",
                RegexOptions.IgnoreCase);
            if (tagMatch.Success)
                tag = Uri.UnescapeDataString(WebUtility.HtmlDecode(tagMatch.Groups[1].Value)).Trim();
            if (string.IsNullOrEmpty(tag))
            {
                int quote = chunk.IndexOf('"');
                if (quote > "<section id=\"release-".Length)
                    tag = Uri.UnescapeDataString(chunk.Substring("<section id=\"release-".Length,
                        quote - "<section id=\"release-".Length)).Trim();
            }
            if (string.IsNullOrEmpty(tag)) continue;

            string title = "";
            var h2 = Regex.Match(chunk, "<h2[^>]*>(.*?)</h2>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (h2.Success) title = CleanHtmlText(h2.Groups[1].Value);
            if (string.IsNullOrEmpty(title)) title = tag;

            bool prerelease = Regex.IsMatch(chunk, "Label--warning[^>]*>\\s*Pre-release", RegexOptions.IgnoreCase)
                || chunk.IndexOf(">Pre-release</span>", StringComparison.OrdinalIgnoreCase) >= 0
                || chunk.IndexOf(">Pre-release<", StringComparison.OrdinalIgnoreCase) >= 0;

            string date = "";
            var dt = Regex.Match(chunk, "<relative-time[^>]*datetime=[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase);
            if (dt.Success) date = FormatIsoDate(dt.Groups[1].Value);

            var item = new SpaceCoreRelease
            {
                Tag = tag,
                Title = title,
                HtmlUrl = BuildTagUrl(owner, repo, tag),
                Prerelease = prerelease,
                PublishedDate = date
            };
            AppendZipAssetsFromScope(chunk, owner, repo, item.ZipAssets);
            item.AssetsLoaded = item.ZipAssets.Count > 0;
            list.Add(item);
        }
        return DedupeByTag(list);
    }

    public static void FillAssetsFromExpandedFragment(string fragmentHtml, string owner, string repo,
        SpaceCoreRelease release)
    {
        if (string.IsNullOrEmpty(fragmentHtml) || release == null) return;
        AppendZipAssetsFromScope(fragmentHtml, owner, repo, release.ZipAssets);
        release.AssetsLoaded = true;
    }

    static void AppendZipAssetsFromScope(string scope, string owner, string repo, List<SpaceCoreAsset> target)
    {
        if (string.IsNullOrEmpty(scope) || target == null) return;
        var matches = Regex.Matches(scope,
            "href=[\"']/?" + Regex.Escape(owner) + "/" + Regex.Escape(repo) + "/releases/download/([^\"'\\s?#]+)[\"']",
            RegexOptions.IgnoreCase);
        foreach (Match m in matches)
        {
            string path = WebUtility.HtmlDecode(m.Groups[1].Value);
            // 文件名取最后一段，兼容标签里带 / 编码为 %2F 或未编码两种写法
            int lastSlash = path.LastIndexOf('/');
            if (lastSlash <= 0 || lastSlash >= path.Length - 1) continue;
            string tagPart = path.Substring(0, lastSlash);
            string rawFileName = path.Substring(lastSlash + 1);
            if (rawFileName.Contains("/")) continue;

            string fileName = Uri.UnescapeDataString(rawFileName);
            if (string.IsNullOrWhiteSpace(fileName) ||
                !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            if (target.Any(a => string.Equals(a.Name, fileName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(a.Url, BuildAssetUrl(owner, repo, tagPart, fileName), StringComparison.OrdinalIgnoreCase)))
                continue;

            string url = BuildAssetUrl(owner, repo, tagPart, fileName);

            string sizeText = "";
            long size = 0;
            string digest = "";
            int liStart = scope.LastIndexOf("<li", m.Index, StringComparison.OrdinalIgnoreCase);
            int liEnd = scope.IndexOf("</li>", m.Index, StringComparison.OrdinalIgnoreCase);
            if (liStart >= 0 && liEnd > liStart)
            {
                string row = scope.Substring(liStart, liEnd - liStart);
                var sm = Regex.Match(row,
                    ">\\s*(\\d+(?:\\.\\d+)?\\s*(?:B|KB|MB|GB|TB|KiB|MiB|GiB))\\s*<",
                    RegexOptions.IgnoreCase);
                if (sm.Success)
                {
                    sizeText = WebUtility.HtmlDecode(sm.Groups[1].Value).Trim();
                    size = ParseSizeBytes(sizeText);
                }
                var dm = Regex.Match(row, "sha256:([0-9a-fA-F]{64})");
                if (dm.Success) digest = "sha256:" + dm.Groups[1].Value.ToLowerInvariant();
            }

            target.Add(new SpaceCoreAsset
            {
                Name = fileName,
                Url = url,
                Size = size,
                SizeText = sizeText,
                Digest = digest
            });
        }
    }

    static string BuildAssetUrl(string owner, string repo, string tagPart, string fileName)
    {
        string encodedTag = tagPart.Contains("%")
            ? tagPart
            : string.Join("/", tagPart.Split('/').Select(Uri.EscapeDataString));
        string encodedName = Uri.EscapeDataString(Uri.UnescapeDataString(fileName));
        return $"https://github.com/{owner}/{repo}/releases/download/{encodedTag}/{encodedName}";
    }

    public static string FindNextPageUrl(string html, string owner, string repo)
    {
        if (string.IsNullOrEmpty(html)) return null;
        // GitHub 分页链接带 rel="next"（或带 after= 游标），属性顺序两种都兼容
        var linkMatches = Regex.Matches(html, "<a\\b[^>]*>", RegexOptions.IgnoreCase);
        foreach (Match tagMatch in linkMatches)
        {
            string openTag = tagMatch.Value;
            bool isNext = Regex.IsMatch(openTag, "rel=[\"'][^\"']*\\bnext\\b[^\"']*[\"']", RegexOptions.IgnoreCase);
            string href = ExtractAttr(openTag, "href");
            if (string.IsNullOrWhiteSpace(href)) continue;
            href = WebUtility.HtmlDecode(href);
            bool isReleasesLink = href.Contains("/" + owner + "/" + repo + "/releases?", StringComparison.OrdinalIgnoreCase) ||
                                  href.Contains("github.com/" + owner + "/" + repo + "/releases?", StringComparison.OrdinalIgnoreCase);
            if (!isReleasesLink) continue;
            if (!isNext && href.IndexOf("after=", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (!isNext && href.IndexOf("before=", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (isNext || href.IndexOf("after=", StringComparison.OrdinalIgnoreCase) >= 0)
                return href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? href : "https://github.com" + (href.StartsWith("/") ? "" : "/") + href;
        }
        return null;
    }

    static string ExtractAttr(string openTag, string name)
    {
        var m = Regex.Match(openTag, name + "=[\"']([^\"']*)[\"']", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }

    // ------------------------------------------------------------------ API JSON 解析

    public static List<SpaceCoreRelease> ParseReleasesFromApiJson(string json, string owner, string repo)
    {
        return ParseAllReleasesFromApiJson(json, owner, repo)
            .Where(r => IsSpaceCoreRelease(r.Tag, r.Title))
            .ToList();
    }

    /// <summary>解析任意仓库的 GitHub API releases JSON（不做 SpaceCore 过滤）。</summary>
    public static List<SpaceCoreRelease> ParseAllReleasesFromApiJson(string json, string owner, string repo)
    {
        var list = new List<SpaceCoreRelease>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (item.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            string tag = GetStr(item, "tag_name").Trim();
            string name = GetStr(item, "name").Trim();
            string title = string.IsNullOrEmpty(name) ? tag : name;
            if (string.IsNullOrEmpty(tag)) continue;

            var rel = new SpaceCoreRelease
            {
                Tag = tag,
                Title = title,
                HtmlUrl = GetStr(item, "html_url").Trim(),
                Prerelease = item.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True,
                PublishedDate = FormatIsoDate(GetStr(item, "published_at")),
                AssetsLoaded = true
            };
            if (string.IsNullOrEmpty(rel.HtmlUrl)) rel.HtmlUrl = BuildTagUrl(owner, repo, tag);
            if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    string fileName = GetStr(a, "name").Trim();
                    string url = GetStr(a, "browser_download_url").Trim();
                    if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(url) ||
                        !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    long size = GetLong(a, "size");
                    string sizeText = size > 0 ? FormatBytes(size) : "";
                    rel.ZipAssets.Add(new SpaceCoreAsset
                    {
                        Name = fileName,
                        Url = url,
                        Size = size,
                        SizeText = sizeText,
                        Digest = GetStr(a, "digest").Trim()
                    });
                }
            }
            list.Add(rel);
        }
        return DedupeByTag(list);
    }

    static string GetStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static long GetLong(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : 0L;

    // ------------------------------------------------------------------ 网络拉取

    public static async Task<List<SpaceCoreRelease>> FetchSpaceCoreReleasesAsync(
        bool forceRefresh = false, Action<int, int> onAssetProgress = null, CancellationToken ct = default)
    {
        await FetchLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh)
            {
                lock (CacheSync)
                {
                    if (cachedList != null && cachedList.Count > 0 &&
                        (DateTime.UtcNow - cachedAtUtc) < CacheTtl)
                        return CloneList(cachedList);
                }
            }

            List<SpaceCoreRelease> result;
            try
            {
                result = await FetchFromHtmlAsync(onAssetProgress, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception htmlError)
            {
                try
                {
                    result = await FetchFromApiAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception apiError)
                {
                    throw new IOException(
                        "网页：" + htmlError.Message + "；接口：" + apiError.Message);
                }
            }

            result = DedupeByTag(result).Where(r => IsSpaceCoreRelease(r.Tag, r.Title)).ToList();
            if (result.Count > 0)
            {
                lock (CacheSync)
                {
                    cachedList = CloneList(result);
                    cachedAtUtc = DateTime.UtcNow;
                }
            }
            return CloneList(result);
        }
        finally
        {
            FetchLock.Release();
        }
    }

    static async Task<List<SpaceCoreRelease>> FetchFromHtmlAsync(Action<int, int> onAssetProgress, CancellationToken ct)
    {
        string pageUrl = DefaultReleasesUrl;
        var visitedUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<SpaceCoreRelease>();

        for (int page = 1; page <= MaxHtmlPages && !string.IsNullOrEmpty(pageUrl); page++)
        {
            if (!visitedUrls.Add(pageUrl)) break;
            string html = await GetStringAsync(pageUrl, BrowserUa, "text/html,application/xhtml+xml", null, ct)
                .ConfigureAwait(false);
            foreach (var item in ParseReleasesFromHtml(html, DefaultOwner, DefaultRepo))
                all.Add(item);
            pageUrl = FindNextPageUrl(html, DefaultOwner, DefaultRepo);
        }

        all = DedupeByTag(all);
        if (all.Count == 0)
            throw new IOException("Releases 页面未解析到 SpaceCore 标签");

        await LoadAssetsBatchAsync(DefaultOwner, DefaultRepo, all, onAssetProgress, ct).ConfigureAwait(false);
        return all;
    }

    static async Task LoadAssetsBatchAsync(string owner, string repo, List<SpaceCoreRelease> all,
        Action<int, int> onAssetProgress, CancellationToken ct, int maxPrefetch = MaxAssetPrefetch)
    {
        var pending = new List<SpaceCoreRelease>();
        int queued = 0;
        foreach (var item in all)
        {
            if (item.ZipAssets.Count > 0)
            {
                item.AssetsLoaded = true;
                continue;
            }
            if (queued >= maxPrefetch) continue;
            queued++;
            pending.Add(item);
        }
        int total = pending.Count;
        int done = 0;
        onAssetProgress?.Invoke(0, total);
        if (total == 0) return;
        using var gate = new SemaphoreSlim(4, 4);
        var tasks = pending.Select(async item =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await LoadReleaseFragmentAssetsAsync(owner, repo, item, ct).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
                int nowDone = Interlocked.Increment(ref done);
                onAssetProgress?.Invoke(nowDone, total);
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>单个版本补拉 expanded_assets（列表里懒加载失败时用户点卡片重试用）。</summary>
    public static async Task<bool> FetchAssetsForReleaseAsync(SpaceCoreRelease release, CancellationToken ct = default)
    {
        if (release == null) return false;
        await LoadReleaseFragmentAssetsAsync(DefaultOwner, DefaultRepo, release, ct).ConfigureAwait(false);
        if (release.ZipAssets.Count > 0)
        {
            lock (CacheSync)
            {
                if (cachedList != null)
                {
                    int idx = cachedList.FindIndex(c => string.Equals(c.Tag, release.Tag, StringComparison.Ordinal));
                    if (idx >= 0) cachedList[idx] = release.Clone();
                }
            }
            return true;
        }
        return release.AssetsLoaded;
    }

    static async Task LoadReleaseFragmentAssetsAsync(string owner, string repo, SpaceCoreRelease item,
        CancellationToken ct)
    {
        string encodedTag = EncodeTagPath(item.Tag);
        string slashTag = string.Join("/", item.Tag.Split('/').Select(Uri.EscapeDataString));
        string releasesUrl = BuildReleasesPageUrl(owner, repo);
        string[] candidateUrls =
        {
            $"https://github.com/{owner}/{repo}/releases/expanded_assets/{encodedTag}",
            $"https://github.com/{owner}/{repo}/releases/expanded_assets/{slashTag}"
        };

        for (int attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            bool gotHtml = false;
            foreach (var url in candidateUrls)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.TryAddWithoutValidation("User-Agent", BrowserUa);
                    req.Headers.TryAddWithoutValidation("Accept", "text/html,*/*");
                    req.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
                    req.Headers.TryAddWithoutValidation("Referer", releasesUrl);
                    using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) continue;
                    string frag = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    FillAssetsFromExpandedFragment(frag, owner, repo, item);
                    gotHtml = true;
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Console.WriteLine("expanded_assets err: " + ex.Message);
                }
            }
            if (gotHtml) return;
            if (attempt == 0) await Task.Delay(500, ct).ConfigureAwait(false);
        }
        item.AssetsLoaded = false;
    }

    static async Task<List<SpaceCoreRelease>> FetchFromApiAsync(CancellationToken ct)
    {
        var all = new List<SpaceCoreRelease>();
        for (int page = 1; page <= 3; page++)
        {
            string url = $"https://api.github.com/repos/{DefaultOwner}/{DefaultRepo}/releases?per_page=100&page={page}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", ApiUa);
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                if (page == 1) throw new IOException("HTTP " + (int)resp.StatusCode);
                break;
            }
            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            int count = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
            all.AddRange(ParseReleasesFromApiJson(json, DefaultOwner, DefaultRepo));
            if (count < 100) break;
        }
        var dedup = DedupeByTag(all).Where(r => r.ZipAssets.Count > 0).ToList();
        if (dedup.Count == 0) throw new IOException("API 未返回 SpaceCore ZIP 版本");
        return dedup;
    }

    // ------------------------------------------------------------------ 任意仓库 Releases（「下载更多」）

    static readonly object RepoCacheSync = new();
    static readonly Dictionary<string, List<SpaceCoreRelease>> RepoReleaseCache =
        new Dictionary<string, List<SpaceCoreRelease>>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, DateTime> RepoReleaseCachedAtUtc =
        new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 抓取任意 GitHub 仓库的 Releases（不限于 SpaceCore），只保留 .zip 静态下载附件。
    /// 仓库没有任何 Release 时返回空列表；网络失败抛异常。
    /// </summary>
    public static async Task<List<SpaceCoreRelease>> FetchReleasesForRepoAsync(
        string owner, string repo, bool forceRefresh = false,
        Action<int, int> onAssetProgress = null, CancellationToken ct = default)
    {
        owner = (owner ?? "").Trim();
        repo = (repo ?? "").Trim();
        if (owner.Length == 0 || repo.Length == 0) throw new IOException("仓库名为空");
        if (owner.IndexOf('/') >= 0 || repo.IndexOf('/') >= 0) throw new IOException("仓库名不合法");
        string key = owner + "/" + repo;

        await FetchLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh)
            {
                lock (RepoCacheSync)
                {
                    if (RepoReleaseCache.TryGetValue(key, out var cached) && cached != null &&
                        RepoReleaseCachedAtUtc.TryGetValue(key, out var at) &&
                        (DateTime.UtcNow - at) < CacheTtl)
                        return CloneList(cached);
                }
            }

            var result = await FetchRepoFromHtmlAsync(owner, repo, onAssetProgress, ct).ConfigureAwait(false);
            result = DedupeByTag(result);
            if (result.Count > 0)
            {
                lock (RepoCacheSync)
                {
                    RepoReleaseCache[key] = CloneList(result);
                    RepoReleaseCachedAtUtc[key] = DateTime.UtcNow;
                }
            }
            return CloneList(result);
        }
        finally
        {
            FetchLock.Release();
        }
    }

    static async Task<List<SpaceCoreRelease>> FetchRepoFromHtmlAsync(string owner, string repo,
        Action<int, int> onAssetProgress, CancellationToken ct)
    {
        string pageUrl = BuildReleasesPageUrl(owner, repo);
        var visitedUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<SpaceCoreRelease>();

        for (int page = 1; page <= MaxRepoPages && !string.IsNullOrEmpty(pageUrl); page++)
        {
            if (!visitedUrls.Add(pageUrl)) break;
            string html = await GetStringAsync(pageUrl, BrowserUa, "text/html,application/xhtml+xml", null, ct)
                .ConfigureAwait(false);
            all.AddRange(ParseAllReleasesFromHtml(html, owner, repo));
            pageUrl = FindNextPageUrl(html, owner, repo);
        }

        all = DedupeByTag(all);
        if (all.Count == 0) return all;
        await LoadAssetsBatchAsync(owner, repo, all, onAssetProgress, ct).ConfigureAwait(false);
        return all;
    }

    /// <summary>单个版本补拉 expanded_assets（任意仓库）。</summary>
    public static async Task<bool> FetchAssetsForRepoReleaseAsync(string owner, string repo,
        SpaceCoreRelease release, CancellationToken ct = default)
    {
        if (release == null) return false;
        owner = (owner ?? "").Trim();
        repo = (repo ?? "").Trim();
        if (owner.Length == 0 || repo.Length == 0) return false;
        await LoadReleaseFragmentAssetsAsync(owner, repo, release, ct).ConfigureAwait(false);
        if (release.ZipAssets.Count > 0)
        {
            string key = owner + "/" + repo;
            lock (RepoCacheSync)
            {
                if (RepoReleaseCache.TryGetValue(key, out var list) && list != null)
                {
                    int idx = list.FindIndex(c => string.Equals(c.Tag, release.Tag, StringComparison.Ordinal));
                    if (idx >= 0) list[idx] = release.Clone();
                }
            }
            return true;
        }
        return release.AssetsLoaded;
    }

    // ------------------------------------------------------------------ GitHub 仓库搜索（HTML 内嵌 JSON）

    /// <summary>把用户输入整理成仓库搜索词：空则返回空；未提及 Stardew 时自动补上 stardew valley。</summary>
    public static string NormalizeSearchQuery(string raw)
    {
        string q = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(q)) return "";
        if (q.IndexOf("stardew", StringComparison.OrdinalIgnoreCase) < 0 &&
            q.IndexOf("星露谷", StringComparison.Ordinal) < 0)
            q += " stardew valley";
        return q;
    }

    public static string BuildSearchUrl(string query, int page)
    {
        string url = "https://github.com/search?q=" + Uri.EscapeDataString(query ?? "") + "&type=repositories";
        if (page > 1) url += "&p=" + page;
        return url;
    }

    public static async Task<GitHubRepoSearchPage> SearchReposAsync(string rawQuery, int page = 1,
        CancellationToken ct = default)
    {
        string query = NormalizeSearchQuery(rawQuery);
        if (string.IsNullOrEmpty(query)) throw new ArgumentException("搜索关键词为空");
        string url = BuildSearchUrl(query, Math.Max(1, page));
        string html = await GetStringAsync(url, BrowserUa, "text/html,application/xhtml+xml", null, ct)
            .ConfigureAwait(false);
        return ParseSearchReposFromHtml(html);
    }

    /// <summary>解析 GitHub 仓库搜索页（react-app.embeddedData 里的 blackbirdSearchRoute）。</summary>
    public static GitHubRepoSearchPage ParseSearchReposFromHtml(string html)
    {
        var page = new GitHubRepoSearchPage();
        if (string.IsNullOrEmpty(html)) return page;
        var script = Regex.Match(html,
            "<script[^>]*data-target=[\"']react-app\\.embeddedData[\"'][^>]*>(.*?)</script>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!script.Success) throw new FormatException("未找到 GitHub 搜索结果数据");
        string json = WebUtility.HtmlDecode(script.Groups[1].Value.Trim());
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("payload", out var payload) ||
            payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty("blackbirdSearchRoute", out var route) ||
            route.ValueKind != JsonValueKind.Object)
            throw new FormatException("GitHub 搜索结果格式已变化");

        page.TotalCount = (int)Math.Max(0, GetLong(route, "result_count"));
        page.Page = (int)Math.Max(1, GetLong(route, "page"));
        page.PageCount = (int)Math.Max(1, GetLong(route, "page_count"));
        if (page.PageCount < page.Page) page.PageCount = page.Page;

        if (!route.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return page;
        foreach (var r in results.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object) continue;
            string owner = "";
            string name = "";
            string updated = "";
            if (r.TryGetProperty("repo", out var repoEl) && repoEl.ValueKind == JsonValueKind.Object &&
                repoEl.TryGetProperty("repository", out var repository) &&
                repository.ValueKind == JsonValueKind.Object)
            {
                owner = GetStr(repository, "owner_login").Trim();
                name = GetStr(repository, "name").Trim();
                updated = FormatIsoDate(GetStr(repository, "updated_at"));
            }
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(name))
            {
                string hl = CleanHtmlText(GetStr(r, "hl_name"));
                int slash = hl.IndexOf('/');
                if (slash > 0)
                {
                    owner = hl.Substring(0, slash).Trim();
                    name = hl.Substring(slash + 1).Trim();
                }
            }
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(name)) continue;
            page.Repos.Add(new GitHubRepo
            {
                Owner = owner,
                Name = name,
                Description = CleanHtmlText(GetStr(r, "hl_trunc_description")),
                Language = GetStr(r, "language").Trim(),
                Stars = (int)Math.Max(0, GetLong(r, "followers")),
                UpdatedDate = updated
            });
        }
        return page;
    }

    static async Task<string> GetStringAsync(string url, string ua, string accept, string referer, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ua);
        req.Headers.TryAddWithoutValidation("Accept", accept);
        req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
        if (!string.IsNullOrEmpty(referer)) req.Headers.TryAddWithoutValidation("Referer", referer);
        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new IOException("HTTP " + (int)resp.StatusCode);
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ Topic 专题仓库（不筛安卓适配）

    public const string DefaultTopic = "stardew-valley";
    static readonly Dictionary<string, GitHubRepoSearchPage> TopicPageCache =
        new Dictionary<string, GitHubRepoSearchPage>(StringComparer.Ordinal);
    static readonly Dictionary<string, DateTime> TopicPageCachedAt =
        new Dictionary<string, DateTime>(StringComparer.Ordinal);

    public static string BuildTopicUrl(int page)
    {
        string baseUrl = "https://github.com/topics/" + DefaultTopic;
        return page > 1 ? baseUrl + "?page=" + page.ToString(CultureInfo.InvariantCulture) : baseUrl;
    }

    public static async Task<GitHubRepoSearchPage> FetchTopicReposAsync(int page = 1,
        bool forceRefresh = false, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        string key = page.ToString(CultureInfo.InvariantCulture);
        if (!forceRefresh)
        {
            lock (RepoCacheSync)
            {
                if (TopicPageCache.TryGetValue(key, out var cached) && cached != null &&
                    TopicPageCachedAt.TryGetValue(key, out var at) &&
                    (DateTime.UtcNow - at) < CacheTtl)
                    return CloneRepoPage(cached);
            }
        }

        string html = await GetStringAsync(BuildTopicUrl(page), BrowserUa,
            "text/html,application/xhtml+xml", DefaultBrowseUrl, ct).ConfigureAwait(false);
        var result = ParseTopicReposFromHtml(html, page);
        lock (RepoCacheSync)
        {
            TopicPageCache[key] = CloneRepoPage(result);
            TopicPageCachedAt[key] = DateTime.UtcNow;
        }
        return result;
    }

    /// <summary>解析 github.com/topics/stardew-valley 页面（经典 HTML，20 条/页，不按安卓适配过滤）。</summary>
    public static GitHubRepoSearchPage ParseTopicReposFromHtml(string html, int page = 1)
    {
        var result = new GitHubRepoSearchPage { Page = Math.Max(1, page) };
        if (string.IsNullOrEmpty(html)) return result;

        var totalMatch = Regex.Match(html,
            "Here\\s+are\\s+([0-9,]+)\\s+public\\s+repositories",
            RegexOptions.IgnoreCase);
        if (totalMatch.Success && TryParseCount(totalMatch.Groups[1].Value, out int total))
            result.TotalCount = total;

        var articles = Regex.Matches(html, "<article\\b[^>]*>(.*?)</article>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match art in articles)
        {
            string scope = art.Value;
            var h3 = Regex.Match(scope, "<h3\\b[^>]*>(.*?)</h3>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (!h3.Success) continue;
            var repoLink = Regex.Match(h3.Groups[1].Value,
                "href=[\"']/?([^\"'/?#\\s]+)/([^\"'/?#\\s]+)[\"']",
                RegexOptions.IgnoreCase);
            if (!repoLink.Success) continue;

            string owner = WebUtility.HtmlDecode(Uri.UnescapeDataString(repoLink.Groups[1].Value)).Trim();
            string name = WebUtility.HtmlDecode(Uri.UnescapeDataString(repoLink.Groups[2].Value)).Trim();
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(name)) continue;
            if (string.Equals(owner, "topics", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(owner, "sponsors", StringComparison.OrdinalIgnoreCase)) continue;

            string description = "";
            var p = Regex.Match(scope, "<p\\b[^>]*>(.*?)</p>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (p.Success) description = CleanHtmlText(p.Groups[1].Value);

            int stars = 0;
            var counterTag = Regex.Match(scope, "<span\\b[^>]*id=[\"']repo-stars-counter-star[\"'][^>]*>",
                RegexOptions.IgnoreCase);
            if (counterTag.Success)
            {
                string titleAttr = ExtractAttr(counterTag.Value, "title");
                if (!string.IsNullOrWhiteSpace(titleAttr))
                    int.TryParse(titleAttr.Replace(",", "").Trim(), out stars);
            }
            if (stars == 0)
            {
                var starSpan = Regex.Match(scope,
                    "<span[^>]*class=[\"'][^\"']*Counter[^\"']*[\"'][^>]*>(.*?)</span>",
                    RegexOptions.Singleline | RegexOptions.IgnoreCase);
                if (starSpan.Success)
                    stars = ParseShortNumber(CleanHtmlText(starSpan.Groups[1].Value));
            }

            string updated = "";
            var dt = Regex.Match(scope, "<relative-time[^>]*datetime=[\"']([^\"']+)[\"']",
                RegexOptions.IgnoreCase);
            if (dt.Success) updated = FormatIsoDate(dt.Groups[1].Value);

            string lang = "";
            var langM = Regex.Match(scope,
                "<span[^>]*itemprop=[\"']programmingLanguage[\"'][^>]*>(.*?)</span>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (langM.Success) lang = CleanHtmlText(langM.Groups[1].Value);

            var item = new GitHubRepo
            {
                Owner = owner,
                Name = name,
                Description = description,
                Language = lang,
                Stars = stars,
                UpdatedDate = updated
            };
            if (seen.Add(item.Key)) result.Repos.Add(item);
        }

        if (result.TotalCount > 0)
        {
            result.PageCount = (int)Math.Max(1, Math.Ceiling(result.TotalCount / 20.0));
            if (result.PageCount < result.Page) result.PageCount = result.Page;
        }
        else
        {
            // 总数没解析出来时，看页面是否带下一页表单
            bool hasNext = Regex.IsMatch(html,
                "<input[^>]*name=[\"']page[\"'][^>]*value=[\"']" + (result.Page + 1) + "[\"']",
                RegexOptions.IgnoreCase)
                || Regex.IsMatch(html,
                    "<input[^>]*value=[\"']" + (result.Page + 1) + "[\"'][^>]*name=[\"']page[\"']",
                    RegexOptions.IgnoreCase);
            result.PageCount = hasNext ? result.Page + 1 : result.Page;
        }
        return result;
    }

    static bool TryParseCount(string raw, out int value)
        => int.TryParse((raw ?? "").Replace(",", "").Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out value);

    static int ParseShortNumber(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        string s = raw.Trim().Replace(",", "");
        double mult = 1;
        if (s.EndsWith("k", StringComparison.OrdinalIgnoreCase))
        {
            mult = 1000; s = s.Substring(0, s.Length - 1);
        }
        else if (s.EndsWith("m", StringComparison.OrdinalIgnoreCase))
        {
            mult = 1000000; s = s.Substring(0, s.Length - 1);
        }
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return (int)(v * mult);
        return 0;
    }

    static GitHubRepoSearchPage CloneRepoPage(GitHubRepoSearchPage source) => new GitHubRepoSearchPage
    {
        TotalCount = source.TotalCount,
        Page = source.Page,
        PageCount = source.PageCount,
        Repos = source.Repos.Select(r => r.Clone()).ToList()
    };

    // ------------------------------------------------------------------ 仓库宣传图（自定义社交预览 + README 横幅）

    static readonly TimeSpan PromoCacheTtl = TimeSpan.FromMinutes(20);
    static readonly object PromoSync = new();
    static readonly Dictionary<string, string> PromoUrlCache =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, DateTime> PromoUrlCachedAt =
        new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Task<string>> PromoInFlight =
        new Dictionary<string, Task<string>>(StringComparer.OrdinalIgnoreCase);

    public static bool TryGetCachedPromoImageUrl(string owner, string repo, out string url)
    {
        url = "";
        string key = ((owner ?? "") + "/" + (repo ?? "")).Trim().ToLowerInvariant();
        if (key == "/") return false;
        lock (PromoSync)
        {
            if (PromoUrlCache.TryGetValue(key, out var cached) && cached != null &&
                PromoUrlCachedAt.TryGetValue(key, out var at) &&
                (DateTime.UtcNow - at) < PromoCacheTtl)
            {
                url = cached;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 找出仓库可用的宣传图 URL：优先作者上传的自定义 Social Preview（repository-images），
    /// 否则取 README 里的横幅/封面图（跳过徽章、SVG、头像、过期的私有链接）。没有则返回空字符串。
    /// </summary>
    public static async Task<string> GetPromoImageUrlAsync(string owner, string repo,
        bool forceRefresh = false, CancellationToken ct = default)
    {
        owner = (owner ?? "").Trim();
        repo = (repo ?? "").Trim();
        if (owner.Length == 0 || repo.Length == 0) return "";
        string key = owner + "/" + repo;

        Task<string> task;
        lock (PromoSync)
        {
            if (!forceRefresh &&
                PromoUrlCache.TryGetValue(key, out var cached) && cached != null &&
                PromoUrlCachedAt.TryGetValue(key, out var at) &&
                (DateTime.UtcNow - at) < PromoCacheTtl)
                return cached;

            if (!PromoInFlight.TryGetValue(key, out task))
            {
                // 共享任务不随单个调用方取消而中断；各调用方用 WaitAsync(ct) 控制自己的等待。
                task = ResolvePromoImageUrlInternalAsync(owner, repo, key);
                PromoInFlight[key] = task;
            }
        }

        try
        {
            return await task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            lock (PromoSync)
            {
                if (PromoInFlight.TryGetValue(key, out var cur) && ReferenceEquals(cur, task))
                    PromoInFlight.Remove(key);
            }
        }
    }

    static readonly SemaphoreSlim PromoFetchLock = new SemaphoreSlim(4, 4);

    static async Task<string> ResolvePromoImageUrlInternalAsync(string owner, string repo, string key)
    {
        await PromoFetchLock.WaitAsync().ConfigureAwait(false);
        try
        {
            string url = "";
            try
            {
                string html = await GetStringAsync("https://github.com/" + owner + "/" + repo,
                    BrowserUa, "text/html,application/xhtml+xml", "https://github.com/", CancellationToken.None)
                    .ConfigureAwait(false);
                url = ExtractPromoImageUrlFromRepoHtml(html, owner, repo) ?? "";
            }
            catch (Exception ex)
            {
                // 网络失败不写负缓存，下次还能重试
                Console.WriteLine("Promo image lookup failed for " + key + ": " + ex.Message);
                return "";
            }

            lock (PromoSync)
            {
                PromoUrlCache[key] = url;
                PromoUrlCachedAt[key] = DateTime.UtcNow;
            }
            return url;
        }
        finally
        {
            PromoFetchLock.Release();
        }
    }

    static readonly string[] PromoBadUrlParts =
    {
        "shields.io", "img.shields", "/badge", "badge.svg", "travis-ci", "circleci",
        "codecov", "coveralls", "sonarcloud", "workflows/", "fury.io", "codacy",
        "codeclimate", "appveyor", "forthebadge.com", "skillicons.dev", "visitor-badge",
        "hits.seeyoufarm", "komarev.com", "github-readme-stats", "github-profile-trophy",
        "profile-summary-cards", "repobeats", "starchart", "contributors-img",
        "avatars.githubusercontent.com", "gravatar.com", "github.githubassets.com/assets/",
        "camo.githubusercontent.com" // 单独通过 data-canonical-src 判断后不会命中，仅占位不用
    };

    public static string ExtractPromoImageUrlFromRepoHtml(string html, string owner, string repo)
    {
        if (string.IsNullOrEmpty(html)) return "";

        // 1) 作者自定义的 Social Preview 图（真实上传的宣传图）
        foreach (Match meta in Regex.Matches(html, "<meta\\b[^>]*>", RegexOptions.IgnoreCase))
        {
            string prop = ExtractAttr(meta.Value, "property");
            if (string.IsNullOrEmpty(prop)) prop = ExtractAttr(meta.Value, "name");
            if (!string.Equals(prop, "og:image", StringComparison.OrdinalIgnoreCase)) continue;
            string content = WebUtility.HtmlDecode(ExtractAttr(meta.Value, "content")).Trim();
            if (Uri.TryCreate(content, UriKind.Absolute, out var uri) &&
                string.Equals(uri.Host, "repository-images.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                return content;
        }

        // 2) README 里的横幅/封面图
        string scope = "";
        var articleOpen = Regex.Match(html, "<article\\b[^>]*class=[\"'][^\"']*markdown-body[^\"']*[\"'][^>]*>",
            RegexOptions.IgnoreCase);
        if (articleOpen.Success)
        {
            int start = articleOpen.Index;
            int len = Math.Min(html.Length - start, 500000);
            scope = html.Substring(start, len);
            int close = scope.IndexOf("</article>", StringComparison.OrdinalIgnoreCase);
            if (close > 0) scope = scope.Substring(0, close);
        }
        else
        {
            int idx = html.IndexOf("markdown-body", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) idx = html.IndexOf("id=\"readme\"", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
                scope = html.Substring(idx, Math.Min(html.Length - idx, 250000));
        }
        if (scope.Length == 0) return "";

        string bestUrl = "";
        int bestScore = -1;
        int count = 0;
        foreach (Match img in Regex.Matches(scope, "<img\\b[^>]*>", RegexOptions.IgnoreCase))
        {
            if (++count > 60) break;
            string tag = img.Value;
            string src = WebUtility.HtmlDecode(ExtractAttr(tag, "src")).Trim();
            if (string.IsNullOrEmpty(src)) src = WebUtility.HtmlDecode(ExtractAttr(tag, "data-src")).Trim();
            string canonical = WebUtility.HtmlDecode(ExtractAttr(tag, "data-canonical-src")).Trim();
            string alt = WebUtility.HtmlDecode(ExtractAttr(tag, "alt")).Trim();
            string widthAttr = ExtractAttr(tag, "width");
            if (string.IsNullOrEmpty(src) || src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                continue;

            string realExternal = canonical;
            string decodedCamo = DecodeCamoHexUrl(src);
            string filterBlob = (src + " " + realExternal + " " + decodedCamo).ToLowerInvariant();

            // SVG 无法被 BitmapFactory 解码，且徽章/头像/动态统计卡片不应当宣传图
            if (IsSvgLike(src) || IsSvgLike(canonical) || IsSvgLike(decodedCamo)) continue;
            bool bad = false;
            foreach (string part in PromoBadUrlParts)
            {
                if (part == "camo.githubusercontent.com") continue;
                if (filterBlob.Contains(part, StringComparison.OrdinalIgnoreCase))
                {
                    bad = true;
                    break;
                }
            }
            if (bad) continue;

            string finalUrl = src;
            if (src.Contains("private-user-images.githubusercontent.com", StringComparison.OrdinalIgnoreCase) &&
                src.Contains("jwt=", StringComparison.OrdinalIgnoreCase))
            {
                // 带时效 JWT 的私有图床链接会过期；用公开 user-attachments 地址代替，否则跳过
                if (canonical.StartsWith("https://github.com/user-attachments/", StringComparison.OrdinalIgnoreCase))
                    finalUrl = canonical;
                else
                    continue;
            }

            // 过小的内联小图标跳过
            var wm = Regex.Match(widthAttr ?? "", "^\\s*(\\d+)");
            if (wm.Success && int.TryParse(wm.Groups[1].Value, out int wPx) && wPx > 0 && wPx < 60)
                continue;

            string lowerBlob = (finalUrl + " " + alt).ToLowerInvariant();
            if (lowerBlob.Contains("avatar") || lowerBlob.Contains("profile-pic")) continue;

            string resolved = ResolveReadmeImageUrl(finalUrl, owner, repo);
            if (string.IsNullOrEmpty(resolved)) continue;

            int score = 50;
            if (lowerBlob.Contains("banner") || lowerBlob.Contains("cover") ||
                lowerBlob.Contains("header")) score = 100;
            else if (lowerBlob.Contains("promo") || lowerBlob.Contains("preview") ||
                     lowerBlob.Contains("screenshot")) score = 80;
            else if (lowerBlob.Contains("logo") || lowerBlob.Contains("icon")) score = 25;

            if (score > bestScore)
            {
                bestScore = score;
                bestUrl = resolved;
            }
        }
        return bestUrl;
    }

    static string DecodeCamoHexUrl(string url)
    {
        if (string.IsNullOrEmpty(url) ||
            !url.Contains("camo.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
            return "";
        int q = url.IndexOfAny(new[] { '?', '#' });
        string path = q >= 0 ? url.Substring(0, q) : url;
        int slash = path.LastIndexOf('/');
        if (slash < 0 || slash >= path.Length - 1) return "";
        string hex = path.Substring(slash + 1);
        if (hex.Length < 8 || hex.Length % 2 != 0 || hex.Length > 16384) return "";
        try
        {
            byte[] bytes = Convert.FromHexString(hex);
            return Encoding.UTF8.GetString(bytes);
        }
        catch { return ""; }
    }

    static bool IsSvgLike(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        string u = url.Trim();
        int q = u.IndexOfAny(new[] { '?', '#' });
        if (q >= 0) u = u.Substring(0, q);
        return u.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
    }

    static string ResolveReadmeImageUrl(string url, string owner, string repo)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        url = url.Trim();
        if (url.StartsWith("//", StringComparison.Ordinal)) return "https:" + url;
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return url;
        if (url.StartsWith("/", StringComparison.Ordinal))
            return "https://github.com" + url;
        if (!url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(repo))
            return "https://raw.githubusercontent.com/" + owner + "/" + repo + "/HEAD/" +
                   url.TrimStart('.', '/');
        return "";
    }

    // ------------------------------------------------------------------ 工具

    static List<SpaceCoreRelease> DedupeByTag(IEnumerable<SpaceCoreRelease> source)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SpaceCoreRelease>();
        foreach (var item in source)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Tag)) continue;
            if (!seen.Add(item.Tag)) continue;
            result.Add(item);
        }
        return result;
    }

    static List<SpaceCoreRelease> CloneList(IEnumerable<SpaceCoreRelease> source)
        => source.Select(x => x.Clone()).ToList();

    static string CleanHtmlText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string noTag = Regex.Replace(raw, "<[^>]+>", " ");
        string decoded = WebUtility.HtmlDecode(noTag);
        return Regex.Replace(decoded, "\\s+", " ").Trim();
    }

    static string FormatIsoDate(string iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return "";
        string s = iso.Trim();
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
            return dto.ToLocalTime().ToString("yyyy-MM-dd");
        int t = s.IndexOf('T');
        return t > 0 ? s.Substring(0, t) : s;
    }

    static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "";
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024L * 1024L)
            return (bytes / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        return (bytes / 1024d / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
    }

    static long ParseSizeBytes(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var m = Regex.Match(text.Trim(), "^(\\d+(?:\\.\\d+)?)\\s*(B|KB|MB|GB|TB|KiB|MiB|GiB)$",
            RegexOptions.IgnoreCase);
        if (!m.Success) return 0;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            return 0;
        double mult = m.Groups[2].Value.ToUpperInvariant() switch
        {
            "B" => 1d,
            "KB" or "KIB" => 1024d,
            "MB" or "MIB" => 1024d * 1024d,
            "GB" or "GIB" => 1024d * 1024d * 1024d,
            "TB" => 1024d * 1024d * 1024d * 1024d,
            _ => 1d
        };
        return (long)(num * mult);
    }
}
