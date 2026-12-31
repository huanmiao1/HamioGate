using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Activity = Android.App.Activity;
using Path = System.IO.Path;
using OperationCanceledException = System.OperationCanceledException;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// HamioGate 更新与公告服务：
///  - 服务器配置（my-place.us/api.php）：默认 Releases 地址 + 开屏公告；
///  - 检查更新：手动输入 GitHub Releases 总地址，自动识别最新正式版与测试版；
///  - 下载安装：复用 NexusMultiPartDownloader 多线程分段下载 → SHA-256 校验 → 系统安装器覆盖安装。
/// </summary>
internal static class UpdateManager
{
    public const string ServerBase = "http://huanmiaoruanjiangengxin.my-place.us";
    public const string ConfigUrl = ServerBase + "/api.php";

    const string PrefsName = "hamiogate_update";
    const string KeyReleaseUrl = "release_url";
    const string KeyDontShowId = "announcement_dont_show_id";
    const string KeyServerReleaseUrl = "server_release_url";
    const string KeyByetCookie = "byet_test_cookie";
    const string UserAgent = "HamioGate-Android";
    const string BrowserUa = "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36";

    static HttpClient serverHttp;
    static readonly SemaphoreSlim configLock = new SemaphoreSlim(1, 1);
    static string cachedByetCookie = null;
    static DateTime lastConfigOkUtc = DateTime.MinValue;
    static RemoteConfig lastConfigCache = null;
    public static string LastConfigError { get; private set; } = "";

    // ------------------------------------------------------------------ 模型

    internal sealed class RemoteAnnouncement
    {
        public string Id = "";
        public bool Enabled;
        public string Title = "";
        public string Content = "";
        public bool Closable = true;
        public bool DontShowAgain = true;
        public string PublishedAt = "";
    }

    internal sealed class RemoteConfig
    {
        public string ReleaseUrl = "";
        public RemoteAnnouncement Announcement = new RemoteAnnouncement();
    }

    internal sealed class ReleaseAsset
    {
        public string Name = "";
        public string Url = "";
        public long Size;
        public string Digest = "";
    }

    internal sealed class ReleaseInfo
    {
        public string Tag = "";
        public string Name = "";
        public string Body = "";
        public string HtmlUrl = "";
        public bool Prerelease;
        public List<ReleaseAsset> Assets = new List<ReleaseAsset>();
        public string VersionText => string.IsNullOrWhiteSpace(Tag) ? Name : Tag;
        public ReleaseAsset Apk
        {
            get
            {
                var list = Assets.Where(a => !string.IsNullOrEmpty(a.Name) &&
                    a.Name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(a.Url)).ToList();
                if (list.Count == 0) return null;
                var preferred = list.FirstOrDefault(a => a.Name.IndexOf("hamiogate", StringComparison.OrdinalIgnoreCase) >= 0);
                return preferred ?? list[0];
            }
        }
    }

    internal sealed class ReleasesResult
    {
        public ReleaseInfo LatestStable;
        public ReleaseInfo LatestPrerelease;
    }

    // ------------------------------------------------------------------ 设置存取

    static ISharedPreferences GetPrefs(Context ctx)
    {
        var app = ctx?.ApplicationContext ?? Application.Context;
        return app.GetSharedPreferences(PrefsName, FileCreationMode.Private);
    }

    public static string GetSavedReleaseUrl(Context ctx)
    {
        try { return GetPrefs(ctx)?.GetString(KeyReleaseUrl, "") ?? ""; } catch { return ""; }
    }

    public static void SaveReleaseUrl(Context ctx, string url)
    {
        try { GetPrefs(ctx)?.Edit()?.PutString(KeyReleaseUrl, (url ?? "").Trim())?.Apply(); } catch { }
    }

    public static string GetCachedServerReleaseUrl(Context ctx)
    {
        try { return GetPrefs(ctx)?.GetString(KeyServerReleaseUrl, "") ?? ""; } catch { return ""; }
    }

    /// <summary>Releases 地址完全由服务器控制台统一配置，App 端不提供手动输入。</summary>
    public static string GetEffectiveReleaseUrl(Context ctx)
    {
        return GetCachedServerReleaseUrl(ctx);
    }

    public static string GetDontShowId(Context ctx)
    {
        try { return GetPrefs(ctx)?.GetString(KeyDontShowId, "") ?? ""; } catch { return ""; }
    }

    public static void SetDontShowId(Context ctx, string id)
    {
        try { GetPrefs(ctx)?.Edit()?.PutString(KeyDontShowId, id ?? "")?.Apply(); } catch { }
    }

    public static string CurrentVersionName(Context ctx)
    {
        try
        {
            var v = Xamarin.Essentials.AppInfo.VersionString;
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        catch { }
        return "1.3.1-beta.1";
    }

    // ------------------------------------------------------------------ 服务器配置 / 公告

    static HttpClient CreateShortClient()
    {
        return new HttpClient(new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(15) };
    }

    static HttpClient GetServerClient()
    {
        if (serverHttp == null)
        {
            var handler = new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = true
            };
            serverHttp = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        }
        return serverHttp;
    }

    static byte[] HexToBytes(string hex)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return new byte[0];
        var bytes = new byte[hex.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return bytes;
    }

    static string BytesToHex(byte[] bytes)
    {
        var sb = new System.Text.StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    /// <summary>
    /// my-place.us（ByetHost）对非浏览器请求会返回 aes.js 慢速 AES 验证页来种 __test Cookie。
    /// 这里按它自身 JS 的规则解密出 __test 值并带 Cookie 重试，App 无需 WebView 即可拿到真实 JSON。
    /// </summary>
    static bool TrySolveByetChallenge(string html, out string cookieValue)
    {
        cookieValue = null;
        if (string.IsNullOrEmpty(html)) return false;
        if (html.IndexOf("toNumbers(", StringComparison.Ordinal) < 0) return false;
        try
        {
            var matches = Regex.Matches(html, "toNumbers\\(\\s*[\"']([0-9a-fA-F]+)[\"']\\s*\\)");
            if (matches.Count < 3) return false;
            string keyHex = matches[0].Groups[1].Value;
            string ivHex = matches[1].Groups[1].Value;
            string cHex = matches[2].Groups[1].Value;
            var key = HexToBytes(keyHex);
            var iv = HexToBytes(ivHex);
            var cipher = HexToBytes(cHex);
            if (key.Length != 16 || iv.Length != 16 || cipher.Length == 0 || cipher.Length % 16 != 0)
                return false;

            byte[] raw;
            using (var aes = Aes.Create())
            {
                aes.KeySize = 128;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;
                aes.Key = key;
                aes.IV = iv;
                using var dec = aes.CreateDecryptor();
                raw = dec.TransformFinalBlock(cipher, 0, cipher.Length);
            }

            if (raw.Length > 0)
            {
                int pad = raw[raw.Length - 1];
                if (pad >= 1 && pad <= 16 && pad <= raw.Length)
                {
                    bool ok = true;
                    for (int i = raw.Length - pad; i < raw.Length; i++)
                        if (raw[i] != pad) { ok = false; break; }
                    if (ok) Array.Resize(ref raw, raw.Length - pad);
                }
            }
            cookieValue = BytesToHex(raw);
            return cookieValue.Length > 0;
        }
        catch { return false; }
    }

    public static async Task<RemoteConfig> FetchRemoteConfigAsync(CancellationToken ct = default, bool forceRefresh = false)
    {
        await configLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // 4 秒内的重复并发请求直接复用结果，避免开屏/OnResume/关于页同时连打（手动强制刷新除外）
            if (!forceRefresh && lastConfigCache != null && (DateTime.UtcNow - lastConfigOkUtc).TotalSeconds < 4)
                return lastConfigCache;

            if (cachedByetCookie == null)
            {
                try { cachedByetCookie = GetPrefs(Application.Context)?.GetString(KeyByetCookie, "") ?? ""; }
                catch { cachedByetCookie = ""; }
            }

            var http = GetServerClient();
            string lastError = "未知错误";

            for (int attempt = 0; attempt < 4; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                string url = ConfigUrl + (ConfigUrl.Contains("?") ? "&" : "?") + "t=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", BrowserUa);
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
                req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
                req.Headers.TryAddWithoutValidation("Connection", "keep-alive");
                if (!string.IsNullOrEmpty(cachedByetCookie))
                    req.Headers.TryAddWithoutValidation("Cookie", "__test=" + cachedByetCookie);
                if (attempt > 0)
                    req.Headers.TryAddWithoutValidation("Referer", ServerBase + "/");

                using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    lastError = "HTTP " + (int)resp.StatusCode;
                    await Task.Delay(600, ct).ConfigureAwait(false);
                    continue;
                }

                string trimmed = (body ?? "").TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                if (trimmed.StartsWith("{"))
                {
                    var cfg = ParseRemoteConfig(trimmed);
                    lastConfigOkUtc = DateTime.UtcNow;
                    lastConfigCache = cfg;
                    LastConfigError = "";
                    try
                    {
                        GetPrefs(Application.Context)?.Edit()
                            ?.PutString(KeyServerReleaseUrl, cfg.ReleaseUrl ?? "")
                            ?.PutString(KeyByetCookie, cachedByetCookie ?? "")
                            ?.Apply();
                    }
                    catch { }
                    return cfg;
                }

                if (TrySolveByetChallenge(body, out var newCookie) &&
                    !string.Equals(newCookie, cachedByetCookie, StringComparison.Ordinal))
                {
                    cachedByetCookie = newCookie;
                    try { GetPrefs(Application.Context)?.Edit()?.PutString(KeyByetCookie, newCookie)?.Apply(); } catch { }
                    continue;
                }

                lastError = LanguageManager.T("服务器未返回 JSON（可能被防护页拦截）");
                // 若缓存 Cookie 失效但本次解密值相同，清掉缓存重新算一轮
                if (!string.IsNullOrEmpty(cachedByetCookie))
                {
                    cachedByetCookie = "";
                    try { GetPrefs(Application.Context)?.Edit()?.PutString(KeyByetCookie, "")?.Apply(); } catch { }
                    continue;
                }
                break;
            }

            LastConfigError = lastError;
            throw new IOException(lastError);
        }
        catch (Exception ex)
        {
            LastConfigError = ex.Message;
            throw;
        }
        finally
        {
            configLock.Release();
        }
    }

    static RemoteConfig ParseRemoteConfig(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new IOException(LanguageManager.T("配置获取失败"));
        var cfg = new RemoteConfig();
        cfg.ReleaseUrl = GetString(root, "releaseUrl").Trim();
        if (root.TryGetProperty("announcement", out var a) && a.ValueKind == JsonValueKind.Object)
        {
            cfg.Announcement.Id = GetString(a, "id").Trim();
            cfg.Announcement.Enabled = GetBool(a, "enabled");
            cfg.Announcement.Title = GetString(a, "title");
            cfg.Announcement.Content = GetString(a, "content");
            cfg.Announcement.Closable = !a.TryGetProperty("closable", out _) || GetBool(a, "closable");
            cfg.Announcement.DontShowAgain = !a.TryGetProperty("dontShowAgain", out _) || GetBool(a, "dontShowAgain");
            cfg.Announcement.PublishedAt = GetString(a, "publishedAt");
        }
        return cfg;
    }

    // ------------------------------------------------------------------ Releases 地址解析

    public static bool TryParseReleasesUrl(string input, out string owner, out string repo)
    {
        owner = ""; repo = "";
        var s = (input ?? "").Trim();
        if (s.Length == 0) return false;
        if (!s.Contains("://")) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return false;
        var host = (uri.Host ?? "").ToLowerInvariant();
        if (host != "github.com" && host != "www.github.com") return false;
        var parts = uri.AbsolutePath.Trim('/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        owner = parts[0];
        repo = parts[1];
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            repo = repo.Substring(0, repo.Length - 4);
        return owner.Length > 0 && repo.Length > 0;
    }

    // ------------------------------------------------------------------ 拉取 Releases（API 优先，HTML 兜底）

    public static async Task<ReleasesResult> FetchReleasesAsync(string owner, string repo, CancellationToken ct = default)
    {
        Exception apiError = null;
        try
        {
            return await FetchReleasesFromApiAsync(owner, repo, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { apiError = ex; }

        try
        {
            return await FetchReleasesFromHtmlAsync(owner, repo, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception htmlError)
        {
            throw new IOException((apiError != null ? ("API " + apiError.Message + "；") : "") + htmlError.Message);
        }
    }

    static async Task<ReleasesResult> FetchReleasesFromApiAsync(string owner, string repo, CancellationToken ct)
    {
        using var http = CreateShortClient();
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases?per_page=30";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new IOException("GitHub API HTTP " + (int)resp.StatusCode);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new IOException("GitHub API 返回异常");
        var result = new ReleasesResult();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (GetBool(item, "draft")) continue;
            var info = new ReleaseInfo
            {
                Tag = GetString(item, "tag_name").Trim(),
                Name = GetString(item, "name").Trim(),
                Body = GetString(item, "body"),
                HtmlUrl = GetString(item, "html_url").Trim(),
                Prerelease = GetBool(item, "prerelease")
            };
            if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    info.Assets.Add(new ReleaseAsset
                    {
                        Name = GetString(a, "name").Trim(),
                        Url = GetString(a, "browser_download_url").Trim(),
                        Size = GetLong(a, "size"),
                        Digest = GetString(a, "digest").Trim()
                    });
                }
            }
            if (string.IsNullOrEmpty(info.VersionText)) continue;
            if (!info.Prerelease) result.LatestStable ??= info;
            else result.LatestPrerelease ??= info;
            if (result.LatestStable != null && result.LatestPrerelease != null) break;
        }
        return result;
    }

    static async Task<ReleasesResult> FetchReleasesFromHtmlAsync(string owner, string repo, CancellationToken ct)
    {
        using var http = CreateShortClient();
        const string htmlUa = "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36";
        var url = $"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", htmlUa);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
        using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new IOException("HTTP " + (int)resp.StatusCode);
        var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        // 先解析主页面（若内联含资产链接则一并解析）
        var list = ParseReleasesHtmlList(html, owner, repo);
        var result = new ReleasesResult();
        foreach (var info in list)
        {
            if (!info.Prerelease) result.LatestStable ??= info;
            else result.LatestPrerelease ??= info;
            if (result.LatestStable != null && result.LatestPrerelease != null) break;
        }

        // GitHub Releases 页面默认懒加载资产列表（include-fragment -> expanded_assets/<tag>），需单独拉取
        var targets = new List<ReleaseInfo>();
        if (result.LatestStable != null) targets.Add(result.LatestStable);
        if (result.LatestPrerelease != null) targets.Add(result.LatestPrerelease);
        foreach (var t in targets)
        {
            if (t.Assets.Count > 0) continue;
            try
            {
                string fragUrl = $"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/expanded_assets/{Uri.EscapeDataString(t.Tag)}";
                using var areq = new HttpRequestMessage(HttpMethod.Get, fragUrl);
                areq.Headers.TryAddWithoutValidation("User-Agent", htmlUa);
                areq.Headers.TryAddWithoutValidation("Accept", "text/html,*/*");
                areq.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
                using var aresp = await http.SendAsync(areq, ct).ConfigureAwait(false);
                if (!aresp.IsSuccessStatusCode) continue;
                string frag = await aresp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                ParseAssetLinksInto(frag, owner, repo, t);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Console.WriteLine("expanded_assets fetch err: " + ex.Message); }
        }

        return result;
    }

    internal static ReleasesResult ParseReleasesHtml(string html, string owner, string repo)
    {
        var result = new ReleasesResult();
        foreach (var info in ParseReleasesHtmlList(html, owner, repo))
        {
            if (!info.Prerelease) result.LatestStable ??= info;
            else result.LatestPrerelease ??= info;
            if (result.LatestStable != null && result.LatestPrerelease != null) break;
        }
        return result;
    }

    static List<ReleaseInfo> ParseReleasesHtmlList(string html, string owner, string repo)
    {
        var list = new List<ReleaseInfo>();
        if (string.IsNullOrEmpty(html)) return list;

        var chunks = html.Split(new[] { "<section id=\"release-" }, StringSplitOptions.None);
        for (int i = 1; i < chunks.Length; i++)
        {
            var chunk = "<section id=\"release-" + chunks[i];

            var tagMatch = Regex.Match(chunk,
                "href=[\"']/?" + Regex.Escape(owner) + "/" + Regex.Escape(repo) + "/releases/tag/([^\"'?#]+)",
                RegexOptions.IgnoreCase);
            if (!tagMatch.Success) continue;
            string tag = Uri.UnescapeDataString(tagMatch.Groups[1].Value);

            bool prerelease = Regex.IsMatch(chunk, "Label--warning[^>]*>\\s*Pre-release", RegexOptions.IgnoreCase)
                              || chunk.IndexOf(">Pre-release</span>", StringComparison.OrdinalIgnoreCase) >= 0;

            var info = new ReleaseInfo
            {
                Tag = tag,
                Name = tag,
                Prerelease = prerelease,
                HtmlUrl = $"https://github.com/{owner}/{repo}/releases/tag/{tag}"
            };

            // 更新日志：取 markdown-body 容器，遇到 Box-footer 截止
            int bodyStart = chunk.IndexOf("class=\"markdown-body", StringComparison.OrdinalIgnoreCase);
            if (bodyStart >= 0)
            {
                int gt = chunk.IndexOf('>', bodyStart);
                if (gt > 0)
                {
                    int bodyEnd = chunk.IndexOf("Box-footer", gt, StringComparison.OrdinalIgnoreCase);
                    if (bodyEnd < 0) bodyEnd = Math.Min(chunk.Length, gt + 4000);
                    if (bodyEnd > gt) info.Body = StripHtml(chunk.Substring(gt + 1, bodyEnd - gt - 1));
                }
            }

            ParseAssetLinksInto(chunk, owner, repo, info);
            list.Add(info);
        }
        return list;
    }

    static void ParseAssetLinksInto(string fragmentHtml, string owner, string repo, ReleaseInfo info)
    {
        if (string.IsNullOrEmpty(fragmentHtml) || info == null) return;
        var matches = Regex.Matches(fragmentHtml,
            "href=[\"']/?" + Regex.Escape(owner) + "/" + Regex.Escape(repo) + "/releases/download/([^\"'\\s]+)[\"']",
            RegexOptions.IgnoreCase);
        foreach (Match m in matches)
        {
            string path = WebUtility.HtmlDecode(m.Groups[1].Value);
            int slash = path.IndexOf('/');
            if (slash <= 0 || slash >= path.Length - 1) continue;
            string tagPart = path.Substring(0, slash);
            string fileName = path.Substring(slash + 1);
            if (fileName.Contains("/")) continue;
            fileName = Uri.UnescapeDataString(fileName);
            if (!fileName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) continue;
            if (info.Assets.Any(a => string.Equals(a.Name, fileName, StringComparison.OrdinalIgnoreCase))) continue;
            string encodedTag = tagPart.Contains("%") ? tagPart : Uri.EscapeDataString(tagPart);
            info.Assets.Add(new ReleaseAsset
            {
                Name = fileName,
                Url = $"https://github.com/{owner}/{repo}/releases/download/{encodedTag}/{Uri.EscapeDataString(fileName)}"
            });
        }
    }

    static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        string s = Regex.Replace(html, "(?i)<br\\s*/?>", "\n");
        s = Regex.Replace(s, "(?i)</(p|div|li|h[1-6]|tr)>", "\n");
        s = Regex.Replace(s, "(?i)<li[^>]*>", "• ");
        s = Regex.Replace(s, "<[^>]+>", "");
        s = WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, "[ \\t]+\\n", "\n");
        s = Regex.Replace(s, "\\n{3,}", "\n\n");
        return s.Trim();
    }

    // ------------------------------------------------------------------ 版本比较

    static void SplitVersion(string input, out List<int> core, out List<object> preTokens)
    {
        core = new List<int>();
        preTokens = new List<object>();
        string s = (input ?? "").Trim();
        if (s.Length == 0) return;

        // 先取第一个形如 1.2.3 的数字段，避免 tag 里带的其它数字干扰（如 v1.2.0-beta.1 -> 1.2.0）
        var m = Regex.Match(s, @"\d+(\.\d+){0,4}");
        string coreStr = m.Success ? m.Value : "";
        string preStr = "";
        if (m.Success)
        {
            string rest = s.Substring(m.Index + m.Length);
            int dash = rest.IndexOf('-');
            if (dash >= 0)
            {
                preStr = rest.Substring(dash + 1);
                int plus = preStr.IndexOf('+');
                if (plus >= 0) preStr = preStr.Substring(0, plus);
            }
        }

        foreach (var part in coreStr.Split('.'))
        {
            if (int.TryParse(part, out var n)) core.Add(n);
        }
        if (core.Count == 0) core.Add(0);

        // 预发布标签切分：字母/数字分段（beta.2 -> [beta, 2]，beta2 -> [beta, 2]，rc1 -> [rc, 1]）
        if (!string.IsNullOrEmpty(preStr))
        {
            foreach (Match t in Regex.Matches(preStr.ToLowerInvariant(), @"[a-z]+|\d+"))
            {
                string v = t.Value;
                if (int.TryParse(v, out var num)) preTokens.Add(num);
                else preTokens.Add(v);
            }
        }
    }

    /// <summary>语义化版本比较：支持 v 前缀与 -beta/-rc/-alpha 等预发布后缀（正式版高于同号测试版）。</summary>
    public static int CompareVersions(string a, string b)
    {
        SplitVersion(a, out var ca, out var pa);
        SplitVersion(b, out var cb, out var pb);

        int n = Math.Max(ca.Count, cb.Count);
        for (int i = 0; i < n; i++)
        {
            int x = i < ca.Count ? ca[i] : 0;
            int y = i < cb.Count ? cb[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }

        bool aPre = pa.Count > 0;
        bool bPre = pb.Count > 0;
        if (!aPre && !bPre) return 0;
        if (!aPre && bPre) return 1;   // 1.3.0 > 1.3.0-beta.1
        if (aPre && !bPre) return -1;  // 1.3.0-beta.1 < 1.3.0

        int m = Math.Max(pa.Count, pb.Count);
        for (int i = 0; i < m; i++)
        {
            if (i >= pa.Count) return -1; // beta.2 < beta.2.1（段多者更大）
            if (i >= pb.Count) return 1;
            object xa = pa[i], yb = pb[i];
            bool an = xa is int, bn = yb is int;
            if (an && bn)
            {
                int xi = (int)xa, yi = (int)yb;
                if (xi != yi) return xi < yi ? -1 : 1;
            }
            else if (an && !bn) return -1; // 数字段优先级低于字母段（semver 规则）
            else if (!an && bn) return 1;
            else
            {
                int c = string.CompareOrdinal((string)xa, (string)yb);
                if (c != 0) return c < 0 ? -1 : 1;
            }
        }
        return 0;
    }

    /// <summary>只有测试版比最新正式版更新时才展示测试版；若正式版已更新（或同版本已转正），不再显示测试版。</summary>
    public static bool ShouldShowPrerelease(ReleaseInfo stable, ReleaseInfo prerelease)
    {
        if (prerelease == null) return false;
        if (stable == null) return true;
        return CompareVersions(prerelease.VersionText, stable.VersionText) > 0;
    }

    // ------------------------------------------------------------------ 下载并安装

    static string UpdatesDir
    {
        get
        {
            var ctx = Application.Context;
            string baseDir = null;
            try { baseDir = ctx.GetExternalFilesDir("updates")?.AbsolutePath; } catch { }
            if (string.IsNullOrEmpty(baseDir))
            {
                var root = ctx.FilesDir?.AbsolutePath ?? ctx.CacheDir?.AbsolutePath ?? "";
                baseDir = Path.Combine(root, "updates");
            }
            return baseDir;
        }
    }

    static string SafeFileToken(string s)
    {
        var chars = (s ?? "").Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_' ? c : '_').ToArray();
        return new string(chars);
    }

    static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.00") + " GB";
        if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0.0") + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
        return bytes + " B";
    }

    static void TryDelete(string path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }

    static string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        var hash = sha.ComputeHash(fs);
        var sb = new System.Text.StringBuilder(hash.Length * 2);
        foreach (var b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    static string pendingApkPath = null;

    public static void StartDownloadAndInstall(Activity activity, ReleaseInfo release)
    {
        if (activity == null || activity.IsFinishing || release == null) return;
        var asset = release.Apk;
        if (asset == null || string.IsNullOrWhiteSpace(asset.Url))
        {
            Toast.MakeText(activity, LanguageManager.T("该版本未上传 APK 安装包"), ToastLength.Short)?.Show();
            return;
        }

        string dir;
        try { dir = UpdatesDir; Directory.CreateDirectory(dir); }
        catch (Exception ex) { ErrorDialogTool.Show(ex, LanguageManager.T("下载失败")); return; }

        string finalPath = Path.Combine(dir, "HamioGate_" + SafeFileToken(release.VersionText) + ".apk");

        // 已经完整下过 → 直接进入安装
        try
        {
            if (File.Exists(finalPath) && new FileInfo(finalPath).Length > 0)
            {
                InstallApk(activity, finalPath);
                return;
            }
        }
        catch { }

        // 清理旧版本更新包（保留当前目标与它的临时文件）
        try
        {
            foreach (var f in Directory.GetFiles(dir, "HamioGate_*.apk"))
            {
                if (!string.Equals(f, finalPath, StringComparison.OrdinalIgnoreCase)) TryDelete(f);
            }
        }
        catch { }

        bool land = UiKit.IsLandscape(activity);
        var card = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        card.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 18), UiKit.Dp(activity, 20), UiKit.Dp(activity, 16));
        card.Background = UiKit.RoundRect(activity, Color.Rgb(250, 253, 255), 22f, UiKit.Stroke);
        card.Elevation = UiKit.Dp(activity, 10);

        card.AddView(FrostKit.Text(activity, LanguageManager.T("正在下载 {0}", release.VersionText), 15f, FrostKit.Ink, true));
        var subLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        subLp.TopMargin = UiKit.Dp(activity, 3);
        card.AddView(FrostKit.Text(activity, LanguageManager.T("多线程加速下载 · 下载完成后自动校验并安装"), 10.5f, FrostKit.InkSub), subLp);

        var bar = new ProgressBar(activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 100 };
        bar.ProgressTintList = ColorStateList.ValueOf(UiKit.Accent);
        var barLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 8));
        barLp.TopMargin = UiKit.Dp(activity, 14);
        card.AddView(bar, barLp);

        var status = FrostKit.Text(activity, LanguageManager.T("正在连接下载地址…"), 11.5f, FrostKit.InkSub);
        var stLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        stLp.TopMargin = UiKit.Dp(activity, 8);
        card.AddView(status, stLp);

        var btnRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        btnRow.SetGravity(GravityFlags.End);
        var cancelBtn = FrostKit.PillButton(activity, "取消", false, 36f, 12f);
        cancelBtn.Gravity = GravityFlags.Center;
        var cLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 92), UiKit.Dp(activity, 36));
        btnRow.AddView(cancelBtn, cLp);
        var brLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        brLp.TopMargin = UiKit.Dp(activity, 14);
        card.AddView(btnRow, brLp);

        var frame = new FrameLayout(activity);
        frame.SetPadding(UiKit.Dp(activity, land ? 44 : 26), UiKit.Dp(activity, 24),
            UiKit.Dp(activity, land ? 44 : 26), UiKit.Dp(activity, 24));
        int maxW = land ? UiKit.Dp(activity, 460) : ViewGroup.LayoutParams.MatchParent;
        frame.AddView(card, new FrameLayout.LayoutParams(maxW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        frame.Click += (s, e) => { };

        var dlg = new Dialog(activity, Android.Resource.Style.ThemeTranslucentNoTitleBar);
        dlg.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dlg.Window?.SetDimAmount(0.32f);
        dlg.Window?.AddFlags(WindowManagerFlags.DimBehind);
        dlg.SetCancelable(false);
        dlg.SetContentView(frame);
        dlg.Show();
        dlg.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        UiKit.AnimateDialogIn(card);

        var cts = new CancellationTokenSource();
        cancelBtn.Click += (s, e) => { try { cts.Cancel(); } catch { } try { dlg.Dismiss(); } catch { } };

        long downloaded = 0;
        long total = 0;
        long lastTick = 0;

        void RefreshProgress(string textOverride = null)
        {
            long done = Interlocked.Read(ref downloaded);
            long tot = Interlocked.Read(ref total);
            int pct = tot > 0 ? (int)Math.Min(100, done * 100 / tot) : 0;
            activity.RunOnUiThread(() =>
            {
                try
                {
                    if (activity.IsFinishing) return;
                    bar.Progress = pct;
                    status.Text = textOverride ?? LanguageManager.T("已下载 {0} / {1} · {2}%",
                        FormatSize(done), FormatSize(tot), pct);
                }
                catch { }
            });
        }

        void ThrottledRefresh()
        {
            long now = Stopwatch.GetTimestamp();
            long last = Interlocked.Read(ref lastTick);
            if (now - last < Stopwatch.Frequency / 8) return; // 约 125ms 一次
            if (Interlocked.CompareExchange(ref lastTick, now, last) != last) return;
            RefreshProgress();
        }

        Task.Run(async () =>
        {
            string error = null;
            bool canceled = false;
            try
            {
                using var http = new HttpClient(new HttpClientHandler()) { Timeout = Timeout.InfiniteTimeSpan };
                var headers = new Dictionary<string, string>
                {
                    ["User-Agent"] = UserAgent,
                    ["Accept-Encoding"] = "identity"
                };

                // 1) 探测大小（Range: bytes=0-0）
                long probed = 0; bool ranged = false;
                using (var probeReq = new HttpRequestMessage(HttpMethod.Get, asset.Url))
                {
                    NexusMultiPartDownloader.ApplyHeaders(probeReq, headers);
                    probeReq.Headers.TryAddWithoutValidation("Range", "bytes=0-0");
                    using var probeResp = await http.SendAsync(probeReq, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
                    if (probeResp.StatusCode == HttpStatusCode.PartialContent)
                    {
                        probed = probeResp.Content.Headers.ContentRange?.Length ?? 0;
                        ranged = probed > 0;
                    }
                    else if (probeResp.StatusCode == HttpStatusCode.OK)
                    {
                        probed = probeResp.Content.Headers.ContentLength ?? 0;
                    }
                    else
                    {
                        throw new IOException("HTTP " + (int)probeResp.StatusCode);
                    }
                }
                if (probed <= 0) throw new IOException(LanguageManager.T("无法获取安装包大小"));
                Interlocked.Exchange(ref total, probed);
                activity.RunOnUiThread(() => { try { if (!activity.IsFinishing) status.Text = LanguageManager.T("正在启动多线程下载…"); } catch { } });

                string partPath = finalPath + ".part";
                if (ranged && probed >= NexusMultiPartDownloader.MinChunkBytes * 2)
                {
                    await NexusMultiPartDownloader.DownloadAsync(http, asset.Url, headers, partPath, probed, 8,
                        n => { Interlocked.Add(ref downloaded, n); ThrottledRefresh(); },
                        already => { Interlocked.Exchange(ref downloaded, already); ThrottledRefresh(); },
                        cts.Token).ConfigureAwait(false);
                }
                else
                {
                    TryDelete(partPath);
                    await DownloadSingleAsync(http, asset.Url, headers, partPath,
                        n => { Interlocked.Add(ref downloaded, n); ThrottledRefresh(); },
                        cts.Token).ConfigureAwait(false);
                }
                RefreshProgress(LanguageManager.T("正在校验安装包…"));

                // 2) 校验（GitHub 资产 digest 为 sha256:... 时才有）
                if (!string.IsNullOrWhiteSpace(asset.Digest) &&
                    asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    string expected = asset.Digest.Substring(7).Trim();
                    string actual = await Task.Run(() => ComputeSha256(partPath)).ConfigureAwait(false);
                    if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(partPath);
                        TryDelete(partPath + ".seg");
                        throw new IOException(LanguageManager.T("安装包校验失败，请重新下载"));
                    }
                }

                if (File.Exists(finalPath)) File.Delete(finalPath);
                File.Move(partPath, finalPath);
                TryDelete(partPath + ".seg");
            }
            catch (OperationCanceledException) { canceled = true; }
            catch (Exception ex) { error = ex.Message; }

            activity.RunOnUiThread(() =>
            {
                try { dlg.Dismiss(); } catch { }
                if (activity.IsFinishing) return;
                if (canceled)
                {
                    Toast.MakeText(activity, LanguageManager.T("已取消下载"), ToastLength.Short)?.Show();
                    return;
                }
                if (error != null)
                {
                    ShowAlert(activity, LanguageManager.T("下载失败"), error);
                    return;
                }
                InstallApk(activity, finalPath);
            });
        });
    }

    static async Task DownloadSingleAsync(HttpClient http, string url,
        IReadOnlyDictionary<string, string> headers, string partPath,
        Action<long> onProgress, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        NexusMultiPartDownloader.ApplyHeaders(req, headers);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode != HttpStatusCode.OK)
            throw new IOException("HTTP " + (int)resp.StatusCode);
        var media = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (media.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0)
            throw new IOException("服务器返回了网页而不是安装包");
        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read <= 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            onProgress?.Invoke(read);
        }
    }

    // ------------------------------------------------------------------ 安装 APK

    public static void OnHostResume(Activity activity)
    {
        if (activity == null || activity.IsFinishing) return;
        var path = pendingApkPath;
        if (string.IsNullOrEmpty(path)) return;
        if (!File.Exists(path)) { pendingApkPath = null; return; }
        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O &&
                activity.PackageManager != null &&
                !activity.PackageManager.CanRequestPackageInstalls())
                return; // 还没授权，等用户授权返回
        }
        catch { }
        pendingApkPath = null;
        InstallApk(activity, path);
    }

    public static bool InstallApk(Activity activity, string apkPath)
    {
        if (activity == null || activity.IsFinishing) return false;
        try
        {
            if (!File.Exists(apkPath)) return false;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                bool allowed = true;
                try { allowed = activity.PackageManager?.CanRequestPackageInstalls() ?? true; } catch { allowed = true; }
                if (!allowed)
                {
                    pendingApkPath = apkPath;
                    try
                    {
                        var st = new Intent(Settings.ActionManageUnknownAppSources);
                        st.SetData(Android.Net.Uri.Parse("package:" + activity.PackageName));
                        st.AddFlags(ActivityFlags.NewTask);
                        activity.StartActivity(st);
                    }
                    catch { }
                    Toast.MakeText(activity, LanguageManager.T("请先允许 HamioGate 安装未知应用，返回后会自动继续安装"), ToastLength.Long)?.Show();
                    return false;
                }
            }

            var uri = Xamarin.Essentials.FileProvider.GetUriForFile(activity,
                activity.PackageName + ".fileProvider", new Java.IO.File(apkPath));
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            activity.StartActivity(intent);
            return true;
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, LanguageManager.T("无法启动安装"));
            return false;
        }
    }

    // ------------------------------------------------------------------ 简易提示弹窗（MiuShell 风格）

    public static void ShowAlert(Activity activity, string title, string message)
    {
        if (activity == null || activity.IsFinishing) return;
        bool land = UiKit.IsLandscape(activity);
        var card = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        card.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 18), UiKit.Dp(activity, 20), UiKit.Dp(activity, 16));
        card.Background = UiKit.RoundRect(activity, Color.Rgb(250, 253, 255), 22f, UiKit.Stroke);
        card.Elevation = UiKit.Dp(activity, 10);

        card.AddView(FrostKit.Text(activity, title, 15.5f, FrostKit.Ink, true));
        var msg = new TextView(activity);
        msg.Text = message ?? "";
        msg.SetTextSize(Android.Util.ComplexUnitType.Sp, 12.5f);
        msg.SetTextColor(FrostKit.InkSub);
        msg.SetLineSpacing(UiKit.Dp(activity, 2), 1.3f);
        msg.SetTextIsSelectable(true);
        var scroll = new ScrollView(activity) { VerticalScrollBarEnabled = false };
        scroll.AddView(msg, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        int maxMsgH = UiKit.Dp(activity, land ? 140 : 200);
        var scLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, maxMsgH);
        scLp.TopMargin = UiKit.Dp(activity, 10);
        card.AddView(scroll, scLp);

        var btnRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        btnRow.SetGravity(GravityFlags.End);
        var ok = FrostKit.PillButton(activity, "确定", true, 36f, 12.5f);
        var okLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 96), UiKit.Dp(activity, 36));
        btnRow.AddView(ok, okLp);
        var brLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        brLp.TopMargin = UiKit.Dp(activity, 14);
        card.AddView(btnRow, brLp);

        var frame = new FrameLayout(activity);
        frame.SetPadding(UiKit.Dp(activity, land ? 44 : 26), UiKit.Dp(activity, 24),
            UiKit.Dp(activity, land ? 44 : 26), UiKit.Dp(activity, 24));
        int maxW = land ? UiKit.Dp(activity, 460) : ViewGroup.LayoutParams.MatchParent;
        frame.AddView(card, new FrameLayout.LayoutParams(maxW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        frame.Click += (s, e) => { };

        var dlg = new Dialog(activity, Android.Resource.Style.ThemeTranslucentNoTitleBar);
        dlg.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dlg.Window?.SetDimAmount(0.32f);
        dlg.Window?.AddFlags(WindowManagerFlags.DimBehind);
        dlg.SetContentView(frame);
        dlg.Show();
        dlg.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        UiKit.AnimateDialogIn(card);
        ok.Click += (s, e) => { try { dlg.Dismiss(); } catch { } };
    }

    // ------------------------------------------------------------------ JSON 工具

    static string GetString(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString() ?? "";
        return "";
    }

    static bool GetBool(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        return false;
    }

    static long GetLong(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
        return 0;
    }
}
