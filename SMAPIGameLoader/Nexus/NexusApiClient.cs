using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Nexus;

public sealed class NexusApiOptions
{
    public string ApiKey { get; set; } = "";
    public string ApplicationName { get; set; } = "HamioGate";
    public string ApplicationVersion { get; set; } = "1.1.0";
    public string UserAgent { get; set; } =
        "HamioGate/1.1.0 (Android; +https://github.com/hamiogate)";
    public string ApiBase { get; set; } = "https://api.nexusmods.com";
    public int GameId { get; set; } = 1303; // Stardew Valley
}

/// <summary>
/// Nexus API 客户端。详情页优先走公开 GraphQL（无需 API Key），
/// 下载直链仍走 v1，并需要用户自己的 API Key。
/// </summary>
public sealed class NexusModSearchResult
{
    public int ModId { get; init; }
    public string Name { get; init; } = "";
}

public sealed class NexusApiClient
{
    const int StardewGameId = 1303;
    static readonly ConcurrentDictionary<string, int> GameIdCache = new(StringComparer.OrdinalIgnoreCase);

    readonly HttpClient _http;
    readonly NexusApiOptions _options;

    public HttpClient HttpClient => _http;

    public NexusApiClient(HttpClient http, NexusApiOptions options)
    {
        _http = http;
        _options = options;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        // 存下来的 Key 可能带空格/换行，直接塞进 header 会被 Android 拒绝，统一先清洗。
        var apiKey = NormalizeApiKey(options.ApiKey);
        if (apiKey.Length > 0)
            _http.DefaultRequestHeaders.TryAddWithoutValidation("apikey", apiKey);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Application-Name", options.ApplicationName);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Application-Version", options.ApplicationVersion);
    }

    /// <summary>
    /// 用公开 GraphQL 按名称搜索 Mod，用来把社区翻译列表里的名称解析成 Nexus Mod ID。
    /// </summary>
    public async Task<IReadOnlyList<NexusModSearchResult>> SearchModsByNameAsync(
        string gameDomain, string name, int count = 10, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) return Array.Empty<NexusModSearchResult>();
        const string query = @"query HamioSearchMods($name: String!, $domain: String!) {
  mods(filter: { name: { value: $name, op: WILDCARD }, gameDomainName: { value: $domain, op: EQUALS } }, count: 10) {
    nodes { modId name }
  }
}";
        var json = await PostGraphQlAsync(query,
            new { name = name.Trim(), domain = gameDomain }, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return Array.Empty<NexusModSearchResult>();
        if (!data.TryGetProperty("mods", out var mods) ||
            !mods.TryGetProperty("nodes", out var nodes) ||
            nodes.ValueKind != JsonValueKind.Array)
            return Array.Empty<NexusModSearchResult>();

        var result = new List<NexusModSearchResult>();
        foreach (var node in nodes.EnumerateArray())
        {
            var id = GetInt(node, 0, "modId");
            var title = GetString(node, "name");
            if (id > 0 && !string.IsNullOrWhiteSpace(title))
                result.Add(new NexusModSearchResult { ModId = id, Name = title.Trim() });
            if (result.Count >= Math.Max(1, count)) break;
        }
        return result;
    }

    /// <summary>
    /// 一次公开 GraphQL 请求拿到详情、附件列表和前置依赖。
    /// 这是原生详情页的主数据源，不依赖 API Key。
    /// </summary>
    public async Task<NexusMod> GetDetailAsync(
        string gameDomain, int modId, CancellationToken ct = default)
    {
        var gameId = await ResolveGameIdAsync(gameDomain, ct).ConfigureAwait(false);
        const string query = @"query NexusModDetail($gameId: ID!, $modId: ID!) {
  mod(gameId: $gameId, modId: $modId) {
    modId
    name
    summary
    description
    author
    version
    downloads
    endorsements
    updatedAt
    pictureUrl
    category
    tags { name }
    modRequirements {
      nexusRequirements {
        nodes { modId modName url externalRequirement notes }
      }
    }
  }
  modFiles(gameId: $gameId, modId: $modId) {
    fileId
    name
    version
    category
    sizeInBytes
    size
    primary
    uri
    date
    modId
  }
}";
        var json = await PostGraphQlAsync(query, new { gameId, modId }, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var data = doc.RootElement.GetProperty("data");
        if (!data.TryGetProperty("mod", out var modNode) || modNode.ValueKind != JsonValueKind.Object)
            throw new NexusApiException($"Nexus 没有返回 Mod #{modId} 的详情。");

        var mod = ParseModJson(modNode.GetRawText(), modId, gameDomain);
        if (gameDomain.Equals("stardewvalley", StringComparison.OrdinalIgnoreCase))
            mod.GameName = "Stardew Valley";

        if (data.TryGetProperty("modFiles", out var filesNode) && filesNode.ValueKind == JsonValueKind.Array)
        {
            var wrapped = "{\"files\":" + filesNode.GetRawText() + "}";
            mod.Files.AddRange(ParseFilesJson(wrapped, modId));
        }

        EnsurePrimaryFile(mod);
        return mod;
    }

    /// <summary>兼容旧调用：优先公开详情，失败且配置了 Key 时回退 v1。</summary>
    public async Task<NexusMod> GetModAsync(string gameDomain, int modId, CancellationToken ct = default)
    {
        try
        {
            return await GetDetailAsync(gameDomain, modId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NexusApiException or JsonException or HttpRequestException)
        {
            if (string.IsNullOrWhiteSpace(_options.ApiKey))
                throw;
            var url = $"{_options.ApiBase.TrimEnd('/')}/v1/games/{Uri.EscapeDataString(gameDomain)}/mods/{modId}.json";
            var json = await GetStringAsync(url, ct).ConfigureAwait(false);
            var mod = ParseModJson(json, modId, gameDomain);
            EnsurePrimaryFile(mod);
            return mod;
        }
    }

    public async Task<IReadOnlyList<NexusFile>> GetFilesAsync(
        string gameDomain, int modId, CancellationToken ct = default)
    {
        try
        {
            var gameId = await ResolveGameIdAsync(gameDomain, ct).ConfigureAwait(false);
            const string query = @"query NexusModFiles($gameId: ID!, $modId: ID!) {
  modFiles(gameId: $gameId, modId: $modId) {
    fileId name version category sizeInBytes size primary uri date modId
  }
}";
            var json = await PostGraphQlAsync(query, new { gameId, modId }, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var files = doc.RootElement.GetProperty("data").GetProperty("modFiles");
            if (files.ValueKind == JsonValueKind.Array)
                return ParseFilesJson("{\"files\":" + files.GetRawText() + "}", modId);
            return Array.Empty<NexusFile>();
        }
        catch (Exception ex) when (ex is NexusApiException or JsonException or HttpRequestException or KeyNotFoundException)
        {
            if (string.IsNullOrWhiteSpace(_options.ApiKey))
                throw;
            var url = $"{_options.ApiBase.TrimEnd('/')}/v1/games/{Uri.EscapeDataString(gameDomain)}/mods/{modId}/files.json";
            var json = await GetStringAsync(url, ct).ConfigureAwait(false);
            return ParseFilesJson(json, modId);
        }
    }

    public async Task<IReadOnlyList<NexusDependency>> GetDependenciesAsync(
        string gameDomain, int modId, CancellationToken ct = default)
    {
        try
        {
            var gameId = await ResolveGameIdAsync(gameDomain, ct).ConfigureAwait(false);
            const string query = @"query NexusModRequirements($gameId: ID!, $modId: ID!) {
  mod(gameId: $gameId, modId: $modId) {
    modRequirements {
      nexusRequirements {
        nodes { modId modName url externalRequirement notes }
      }
    }
  }
}";
            var json = await PostGraphQlAsync(query, new { gameId, modId }, ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var nodes = doc.RootElement.GetProperty("data")
                .GetProperty("mod")
                .GetProperty("modRequirements")
                .GetProperty("nexusRequirements")
                .GetProperty("nodes");
            if (nodes.ValueKind == JsonValueKind.Array)
                return ParseDependenciesJson("{\"requirements\":" + nodes.GetRawText() + "}");
            return Array.Empty<NexusDependency>();
        }
        catch (Exception ex) when (ex is NexusApiException or JsonException or HttpRequestException or KeyNotFoundException)
        {
            return Array.Empty<NexusDependency>();
        }
    }

    /// <summary>
    /// 校验 API Key 是否可用（/v1/users/validate.json），同时返回账号名与是否 Premium。
    /// 粘贴进来的 Key 经常带空格、换行或不可见字符，这里先清洗再请求；
    /// header 失败时再用 query 参数重试一次，尽量排除代理吞掉自定义头的情况。
    /// </summary>
    public Task<NexusKeyValidation> ValidateKeyAsync(CancellationToken ct = default)
        => ValidateKeyAsync(_options.ApiKey, ct);

    /// <summary>
    /// 用户粘贴的 Key 经常出问题（重复两次、被截断、带前后缀）。这里按候选逐个试，
    /// 哪个能通过就用哪个，并把实际可用的那条回传（UsedKey）。
    /// </summary>
    public async Task<NexusKeyValidation> ValidateKeyAsync(string rawKey, CancellationToken ct = default)
    {
        var normalized = NormalizeApiKey(rawKey);
        var candidates = BuildKeyCandidates(normalized);
        NexusKeyValidation last = null;
        foreach (var candidate in candidates)
        {
            var result = await ValidateSingleAsync(candidate, ct).ConfigureAwait(false);
            result.TriedCount = candidates.Count;
            if (result.Valid)
            {
                result.UsedKey = candidate;
                return result;
            }
            last = result;
            // 网络不通就不要再换候选了，纯浪费时间。
            if (!result.Rejected) return result;
        }
        return last ?? new NexusKeyValidation { Message = "没有填写 API Key。" };
    }

    async Task<NexusKeyValidation> ValidateSingleAsync(string key, CancellationToken ct)
    {
        if (key.Length == 0)
            return new NexusKeyValidation { Message = "没有填写 API Key。", Rejected = false };

        var lastMessage = "";
        var rejected = false;
        var networkError = false;

        foreach (var useQuery in new[] { false, true })
        {
            try
            {
                var url = $"{_options.ApiBase.TrimEnd('/')}/v1/users/validate.json";
                if (useQuery)
                    url += "?apikey=" + Uri.EscapeDataString(key);

                // 单独建客户端：避免构造时缓存的旧 Key / 非法 header 影响校验。
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", _options.UserAgent);
                http.DefaultRequestHeaders.TryAddWithoutValidation("Application-Name", _options.ApplicationName);
                http.DefaultRequestHeaders.TryAddWithoutValidation("Application-Version", _options.ApplicationVersion);
                http.DefaultRequestHeaders.TryAddWithoutValidation("apikey", key);

                using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var status = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    var premium = false;
                    if (root.TryGetProperty("is_premium", out var premiumNode))
                    {
                        premium = premiumNode.ValueKind == JsonValueKind.True ||
                                  (premiumNode.ValueKind == JsonValueKind.String &&
                                   string.Equals(premiumNode.GetString(), "true",
                                       StringComparison.OrdinalIgnoreCase));
                    }
                    var name = GetString(root, "name");
                    Console.WriteLine($"[NexusApi] validate OK user={name} premium={premium} query={useQuery} keyLen={key.Length}");
                    return new NexusKeyValidation
                    {
                        Valid = true,
                        Premium = premium,
                        UserName = name,
                        Message = "OK"
                    };
                }

                rejected = status == 401 || status == 403;
                lastMessage = DescribeValidateError(status, body);
                Console.WriteLine($"[NexusApi] validate HTTP {status} query={useQuery} keyLen={key.Length} body={TrimForLog(body)}");
                if (!rejected) break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                networkError = true;
                lastMessage = ex.Message;
                Console.WriteLine($"[NexusApi] validate failed query={useQuery} keyLen={key.Length} {ex.GetType().Name}: {ex.Message}");
            }
        }

        return new NexusKeyValidation
        {
            Message = string.IsNullOrWhiteSpace(lastMessage)
                ? "Nexus 没有返回校验结果。" : lastMessage,
            Rejected = rejected,
            NetworkError = networkError && !rejected
        };
    }

    /// <summary>
    /// 去掉粘贴带来的空格、换行、零宽字符、引号和 “apikey:” 前缀，
    /// 只保留 API Key 可能出现的字符。Nexus 的 Key 是大小写敏感的字母数字串。
    /// </summary>
    public static string NormalizeApiKey(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var buffer = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsWhiteSpace(ch)) continue;
            if (ch == '\u200b' || ch == '\u200c' || ch == '\u200d' ||
                ch == '\ufeff' || ch == '\u00a0' || ch == '\u2028' || ch == '\u2029')
                continue;
            if (ch == '"' || ch == '\'' || ch == '`' || ch == '<' || ch == '>') continue;
            buffer.Append(ch);
        }

        var value = buffer.ToString();
        foreach (var prefix in new[] { "apikey:", "api_key:", "api-key:", "key:", "密钥：" })
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(prefix.Length);
                break;
            }
        }

        var clean = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            var ok = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') ||
                     (ch >= 'A' && ch <= 'Z') || ch == '-' || ch == '_' || ch == '.' ||
                     ch == '~' || ch == '+' || ch == '/' || ch == '=';
            if (ok) clean.Append(ch);
        }
        return clean.ToString();
    }

    /// <summary>
    /// 生成要尝试的 Key 候选：原串 → 去掉重复粘贴的半截 → 常见长度前缀/后缀。
    /// Nexus 个人 Key 是 52 位左右的字母数字串，96 位基本都是粘了两遍。
    /// </summary>
    public static IReadOnlyList<string> BuildKeyCandidates(string key)
    {
        var list = new List<string>();
        void Add(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            if (value.Length < 20) return;
            if (list.Contains(value)) return;
            list.Add(value);
        }

        if (string.IsNullOrEmpty(key)) return list;
        Add(key);

        // 整串 = 某个前缀重复两次（第二段可能被长度限制截断）
        for (var len = 20; len <= key.Length / 2; len++)
        {
            if (key.Length > len * 2) continue;
            var head = key.Substring(0, len);
            var tail = key.Substring(len);
            if (head.StartsWith(tail, StringComparison.Ordinal))
            {
                Add(head);
                break;
            }
        }

        // 常见 Key 长度：52 是 Nexus 个人 Key 的典型长度，48/50 兜底
        foreach (var len in new[] { 52, 50, 48 })
        {
            if (key.Length <= len) continue;
            Add(key.Substring(0, len));
            Add(key.Substring(key.Length - len));
        }
        return list;
    }

    static string DescribeValidateError(int status, string body)
    {
        string serverMessage = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            serverMessage = GetString(doc.RootElement, "message");
        }
        catch { }

        if (status == 401)
            return "Nexus 返回 HTTP 401：Key 未被识别（" +
                   (string.IsNullOrWhiteSpace(serverMessage) ? "Please provide a valid API Key" : serverMessage) + "）。";
        if (status == 403)
            return "Nexus 返回 HTTP 403：Key 有效但无权访问，或触发了风控。";
        if (status == 429)
            return "Nexus 返回 HTTP 429：请求过于频繁，请稍后再试。";
        return $"Nexus 返回 HTTP {status}：" +
               (string.IsNullOrWhiteSpace(serverMessage) ? "未知错误" : serverMessage);
    }

    static string TrimForLog(string body)
    {
        if (string.IsNullOrEmpty(body)) return "";
        body = body.Replace("\n", " ").Trim();
        return body.Length > 200 ? body.Substring(0, 200) : body;
    }

    /// <summary>
    /// 获取某个附件的临时下载直链。Nexus 的直链需要 API Key，且有时效性；
    /// 下载完成后不要把 URL 持久化，下一次重新请求。
    /// </summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (string Link, DateTime At)>
        DownloadLinkCache = new();

    public async Task<string> GetDownloadUrlAsync(
        string gameDomain, int modId, long fileId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new NexusApiException("下载需要 Nexus API Key。");

        // 同一个文件 10 分钟内复用直链，失败重试时不必再打一次接口。
        if (DownloadLinkCache.TryGetValue(fileId, out var cached) &&
            DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(10))
            return cached.Link;

        Exception last = null;
        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var link = await FetchDownloadLinkAsync(gameDomain, modId, fileId, ct)
                    .ConfigureAwait(false);
                DownloadLinkCache[fileId] = (link, DateTime.UtcNow);
                return link;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < maxAttempts && IsRetryableDownloadError(ex))
            {
                last = ex;
                Console.WriteLine("[NexusApi] 直链获取失败（第 " + attempt + " 次）：" + ex.Message);
                // 429/网络抖动大多是瞬时的，退避一下再试。
                await Task.Delay(450 * attempt + Random.Shared.Next(0, 350), ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                last = ex;
                break;
            }
        }

        if (last is NexusApiException nexus) throw nexus;
        throw new NexusApiException(
            "获取下载直链失败：" + (last?.Message ?? "Nexus 没有返回直链") + "。可改用内置浏览器下载。");
    }

    static bool IsRetryableDownloadError(Exception ex)
    {
        switch (ex)
        {
            case NexusApiException nexus:
                var message = nexus.Message ?? "";
                if (message.Contains("HTTP 401") || message.Contains("HTTP 403") ||
                    message.Contains("HTTP 404"))
                    return false;
                return message.Contains("HTTP 429") || message.Contains("HTTP 5") ||
                       message.Contains("没有返回下载直链") || message.Contains("网络");
            case TaskCanceledException:
                return true;
            case System.Net.Http.HttpRequestException:
                return true;
            case System.IO.IOException:
                return true;
            case System.Text.Json.JsonException:
                // 偶尔会拿到 Cloudflare 的 HTML 而不是 JSON，重试通常就恢复了。
                return true;
            default:
                return false;
        }
    }

    async Task<string> FetchDownloadLinkAsync(
        string gameDomain, int modId, long fileId, CancellationToken ct)
    {
        var url = $"{_options.ApiBase.TrimEnd('/')}/v1/games/{Uri.EscapeDataString(gameDomain)}/mods/{modId}/files/{fileId}/download_link.json";
        string json;
        try
        {
            json = await GetStringAsync(url, ct).ConfigureAwait(false);
        }
        catch (NexusApiException ex) when (ex.Message.Contains("HTTP 403"))
        {
            // Nexus 的 /download_link 端点只对 Premium 账号返回 CDN 直链；
            // 免费账号即使 API Key 完全正确也会收到 403。
            throw new NexusApiException(
                "Nexus 拒绝生成下载直链（HTTP 403）：免费账号不支持 API 直链下载，只有 Premium 账号可用。请点「浏览器下载」下载 ZIP，再用「导入已下载 ZIP」导入。");
        }
        catch (NexusApiException ex) when (ex.Message.Contains("HTTP 429"))
        {
            throw new NexusApiException("Nexus 接口请求过于频繁（HTTP 429），稍后会自动重试。");
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var link = GetString(item, "URI", "uri", "url", "download_link");
                if (!string.IsNullOrWhiteSpace(link)) return link;
            }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            var link = GetString(doc.RootElement, "URI", "uri", "url", "download_link");
            if (!string.IsNullOrWhiteSpace(link)) return link;
        }

        // 空数组/空对象：文件可能被作者隐藏、正在审核，或该文件不开放 API 下载。
        throw new NexusApiException(
            "Nexus 没有返回下载直链（文件可能已隐藏或不允许 API 下载）。可改用内置浏览器下载。");
    }

    async Task<int> ResolveGameIdAsync(string gameDomain, CancellationToken ct)
    {
        if (gameDomain.Equals("stardewvalley", StringComparison.OrdinalIgnoreCase))
            return StardewGameId;
        var cached = GameIdCache.TryGetValue(gameDomain, out var id);
        if (cached && id > 0) return id;

        const string query = @"query NexusGame($domain: String!) {
  game(domainName: $domain) { id name domainName }
}";
        var json = await PostGraphQlAsync(query, new { domain = gameDomain }, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var game = doc.RootElement.GetProperty("data").GetProperty("game");
        if (game.ValueKind != JsonValueKind.Object)
            throw new NexusApiException($"找不到 Nexus 游戏域名：{gameDomain}");
        var gameId = GetInt(game, _options.GameId, "id");
        if (gameId <= 0)
            throw new NexusApiException($"找不到 Nexus 游戏域名：{gameDomain}");
        GameIdCache[gameDomain] = gameId;
        return gameId;
    }

    async Task<string> PostGraphQlAsync(string query, object variables, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { query, variables });
        var url = $"{_options.ApiBase.TrimEnd('/')}/v2/graphql";
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var hint = response.StatusCode == HttpStatusCode.Unauthorized
                ? "API Key 无效或未设置。"
                : "请检查网络与 Nexus 服务状态。";
            throw new NexusApiException($"Nexus GraphQL 请求失败：HTTP {(int)response.StatusCode}。{hint}");
        }

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("errors", out var errors) &&
            errors.ValueKind == JsonValueKind.Array &&
            errors.GetArrayLength() > 0)
        {
            var message = errors.EnumerateArray()
                .Select(x => GetString(x, "message"))
                .FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "Nexus GraphQL 返回错误。";
            throw new NexusApiException(message);
        }
        return body;
    }

    async Task<string> GetStringAsync(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var hint = response.StatusCode == HttpStatusCode.Unauthorized
                ? "API Key 无效或未设置。"
                : response.StatusCode == HttpStatusCode.Forbidden
                    ? "API Key 没有访问该资源的权限。"
                    : "请检查游戏域名、Mod ID 与网络。";
            throw new NexusApiException($"Nexus API 请求失败：HTTP {(int)response.StatusCode}。{hint}");
        }
        return body;
    }

    /// <summary>解析 Nexus mod 详情 JSON；同时兼容 v1/v2/GraphQL、snake_case/camelCase。</summary>
    public static NexusMod ParseModJson(string json, int fallbackModId = 0, string fallbackGame = "stardewvalley")
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        JsonElement dataRoot = default;
        var hasDataRoot = false;
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("data", out var dataNode) &&
            dataNode.ValueKind == JsonValueKind.Object)
        {
            dataRoot = dataNode;
            hasDataRoot = true;
            root = dataNode;
        }
        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("mod", out var modNode) &&
            modNode.ValueKind == JsonValueKind.Object)
            root = modNode;

        var mod = new NexusMod
        {
            ModId = GetInt(root, fallbackModId, "mod_id", "modId", "id"),
            Name = WebUtility.HtmlDecode(GetString(root, "name", "title", "mod_name")),
            Summary = CleanText(GetString(root, "summary", "short_description", "tagline")),
            Description = CleanText(GetString(root, "description", "about", "body")),
            Author = GetString(root, "author", "uploaded_by", "uploader", "created_by"),
            Version = GetString(root, "version", "mod_version"),
            Category = GetCategory(root),
            GameDomain = GetString(root, "game_domain", "gameDomain", "domain") is { Length: > 0 } gd ? gd : fallbackGame,
            GameName = GetGameName(root),
            PictureUrl = NormalizeUrl(GetString(root, "picture_url", "pictureUrl", "image", "thumbnail")),
            Downloads = GetLong(root, "downloads", "download_count", "total_downloads"),
            Endorsements = GetLong(root, "endorsements", "endorsement_count", "total_endorsements"),
            UpdatedAt = ParseDate(GetString(root, "updated_time", "updated_at", "updatedAt", "updated", "last_updated")),
            DefaultFileId = GetLong(root, "default_file_id", "primary_file_id")
        };

        if (mod.ModId <= 0) mod.ModId = fallbackModId;
        if (string.IsNullOrWhiteSpace(mod.Name)) mod.Name = $"Mod #{mod.ModId}";
        if (string.IsNullOrWhiteSpace(mod.GameName)) mod.GameName = "Stardew Valley";
        if (!string.IsNullOrWhiteSpace(mod.Author) && mod.Author.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            mod.Author = "";

        // GraphQL 的完整响应结构是 data.mod + data.modFiles。
        // 如果调用方直接传完整 JSON，这里把附件和依赖一并吃进来。
        if (hasDataRoot &&
            dataRoot.TryGetProperty("modFiles", out var detailFiles) &&
            detailFiles.ValueKind == JsonValueKind.Array)
            mod.Files.AddRange(ParseFileArray(detailFiles, mod));

        if (root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("modRequirements", out var detailRequirements) &&
            detailRequirements.ValueKind == JsonValueKind.Object &&
            detailRequirements.TryGetProperty("nexusRequirements", out var nexusRequirements) &&
            nexusRequirements.ValueKind == JsonValueKind.Object &&
            nexusRequirements.TryGetProperty("nodes", out var requirementNodes) &&
            requirementNodes.ValueKind == JsonValueKind.Array)
            mod.Dependencies.AddRange(ParseDependencyArray(requirementNodes));

        if (TryGet(root, out var tags, "tags", "tag_list") && tags.ValueKind == JsonValueKind.Array)
        {
            foreach (var tag in tags.EnumerateArray())
            {
                var name = tag.ValueKind == JsonValueKind.String
                    ? tag.GetString()
                    : GetString(tag, "name", "tag", "title");
                if (!string.IsNullOrWhiteSpace(name) && !mod.Tags.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    mod.Tags.Add(new NexusTag(name!));
            }
        }

        if (TryGet(root, out var deps, "dependencies", "requirements") && deps.ValueKind == JsonValueKind.Array)
            mod.Dependencies.AddRange(ParseDependencyArray(deps));

        if (TryGet(root, out var files, "files", "file_list") && files.ValueKind == JsonValueKind.Array)
            mod.Files.AddRange(ParseFileArray(files, mod));

        if (mod.DefaultFileId > 0)
        {
            var preferred = mod.Files.FirstOrDefault(f => f.FileId == mod.DefaultFileId);
            if (preferred != null)
            {
                foreach (var file in mod.Files) file.IsPrimary = false;
                preferred.IsPrimary = true;
            }
        }

        DeduplicateDependencies(mod);
        EnsurePrimaryFile(mod);
        return mod;
    }

    static void DeduplicateDependencies(NexusMod mod)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<NexusDependency>();
        foreach (var dep in mod.Dependencies)
        {
            var key = dep.ModId > 0
                ? "id:" + dep.ModId
                : "name:" + (dep.Name ?? "").Trim() + "|" + (dep.Url ?? "").Trim();
            if (seen.Add(key)) unique.Add(dep);
        }
        mod.Dependencies.Clear();
        mod.Dependencies.AddRange(unique);
    }

    static void EnsurePrimaryFile(NexusMod mod)
    {
        if (mod.Files.Count == 0 || mod.Files.Any(f => f.IsPrimary)) return;
        var main = mod.Files.FirstOrDefault(f => f.Category.Equals("MAIN", StringComparison.OrdinalIgnoreCase));
        (main ?? mod.Files[0]).IsPrimary = true;
    }

    public static IReadOnlyList<NexusFile> ParseFilesJson(string json, int modId = 0)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
            return ParseFileArray(root, new NexusMod { ModId = modId }).ToArray();
        if (root.ValueKind == JsonValueKind.Object &&
            TryGet(root, out var files, "files", "file_list", "data") &&
            files.ValueKind == JsonValueKind.Array)
            return ParseFileArray(files, new NexusMod { ModId = modId }).ToArray();
        return Array.Empty<NexusFile>();
    }

    public static IReadOnlyList<NexusDependency> ParseDependenciesJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (TryGet(root, out var wrapped, "dependencies", "requirements", "data") &&
                wrapped.ValueKind == JsonValueKind.Array)
                return ParseDependencyArray(wrapped).ToArray();
            if (TryGet(root, out var mods, "mods") && mods.ValueKind == JsonValueKind.Array)
                return ParseDependencyArray(mods).ToArray();
        }
        if (root.ValueKind == JsonValueKind.Array)
            return ParseDependencyArray(root).ToArray();
        return Array.Empty<NexusDependency>();
    }

    static IEnumerable<NexusDependency> ParseDependencyArray(JsonElement array)
    {
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                yield return new NexusDependency { Name = item.GetString() ?? "" };
                continue;
            }
            if (item.ValueKind != JsonValueKind.Object) continue;

            var nested = item;
            if (TryGet(item, out var mod, "mod", "dependency", "target") && mod.ValueKind == JsonValueKind.Object)
                nested = mod;

            yield return new NexusDependency
            {
                ModId = GetInt(nested, 0, "mod_id", "modId", "id"),
                Name = GetString(nested, "name", "mod_name", "modName", "title"),
                Url = NormalizeUrl(GetString(nested, "url", "link", "mod_url"))
            };
        }
    }

    static IEnumerable<NexusFile> ParseFileArray(JsonElement array, NexusMod mod)
    {
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var file = new NexusFile
            {
                FileId = GetLong(item, "file_id", "fileId", "id"),
                Name = GetString(item, "name", "file_name", "title"),
                FileName = GetString(item, "file_name", "filename", "uri", "name"),
                Version = GetString(item, "version", "mod_version"),
                Category = GetString(item, "category_name", "category", "file_category"),
                SizeInBytes = GetFileSize(item),
                UploadedAt = ParseDate(GetString(item, "uploaded_time", "uploaded_at", "uploaded", "date")),
                DownloadUrl = NormalizeUrl(GetString(item, "download_url", "download_link")),
                IsPrimary = GetBool(item, "is_primary", "primary", "is_default")
            };
            if (string.IsNullOrWhiteSpace(file.Name)) file.Name = file.FileName;
            if (string.IsNullOrWhiteSpace(file.FileName)) file.FileName = file.Name;
            yield return file;
        }
    }

    static long GetFileSize(JsonElement item)
    {
        // GraphQL 的 sizeInBytes 是真实字节数；v1 的 size 是 KB，需要乘 1024。
        if (TryGet(item, out var bytes, "sizeInBytes", "size_in_bytes", "file_size"))
        {
            var value = ToLong(bytes);
            if (value > 0) return value;
        }
        var kb = GetLong(item, "size");
        return kb > 0 ? kb * 1024 : 0;
    }

    static string GetCategory(JsonElement root)
    {
        if (TryGet(root, out var category, "mod_category", "category", "category_name"))
        {
            if (category.ValueKind == JsonValueKind.String) return category.GetString() ?? "";
            if (category.ValueKind == JsonValueKind.Object)
                return GetString(category, "name", "category_name", "title");
        }
        return "";
    }

    static string GetGameName(JsonElement root)
    {
        if (TryGet(root, out var game, "game", "game_name"))
        {
            if (game.ValueKind == JsonValueKind.String) return game.GetString() ?? "";
            if (game.ValueKind == JsonValueKind.Object)
                return GetString(game, "name", "game_name");
        }
        return "";
    }

    static bool TryGet(JsonElement element, out JsonElement value, params string[] names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in names)
            {
                if (element.TryGetProperty(name, out value)) return true;
            }
            foreach (var property in element.EnumerateObject())
            {
                foreach (var name in names)
                {
                    if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }
        }
        value = default;
        return false;
    }

    static string GetString(JsonElement element, params string[] names)
    {
        if (!TryGet(element, out var value, names)) return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => ""
        };
    }

    static int GetInt(JsonElement element, int fallback, params string[] names)
    {
        var raw = GetString(element, names);
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return (int)d;
        return fallback;
    }

    static long GetLong(JsonElement element, params string[] names)
    {
        if (!TryGet(element, out var value, names)) return 0;
        return ToLong(value);
    }

    static long ToLong(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out var n)) return n;
            if (value.TryGetDouble(out var d)) return (long)d;
        }
        if (value.ValueKind == JsonValueKind.String)
        {
            var raw = value.GetString() ?? "";
            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return (long)d;
        }
        return 0;
    }

    static bool GetBool(JsonElement element, params string[] names)
    {
        var raw = GetString(element, names);
        return raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1";
    }

    static DateTimeOffset? ParseDate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d))
            return d;
        if (long.TryParse(raw, out var unix))
            return DateTimeOffset.FromUnixTimeSeconds(unix);
        return null;
    }

    static string NormalizeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        if (url.StartsWith("//")) return "https:" + url;
        if (url.StartsWith("/")) return "https://www.nexusmods.com" + url;
        return url;
    }

    /// <summary>把 Nexus 的 HTML/BBCode 简介转成可显示的纯文本。</summary>
    public static string CleanText(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var text = html.Replace("\r\n", "\n").Replace("\r", "\n");
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</p\s*>", "\n\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", "");
        text = WebUtility.HtmlDecode(text);

        // Nexus description 实际是 BBCode。去掉常见标签，但保留链接文字。
        text = Regex.Replace(text, @"\[img[^\]]*\].*?\[/img\]", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"\[url=[^\]]*\](.*?)\[/url\]", "$1", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"\[url\](.*?)\[/url\]", "$1", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"\[/?(?:b|i|u|s|center|left|right|quote|code|list|spoiler|hr|n)(?:[^\]]*)\]", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\[(?:color|size|font|url)[^\]]*\]", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\[/?(?:\*|/list)[^\]]*\]", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\[[a-zA-Z/*][^\]]*\]", "", RegexOptions.IgnoreCase);
        text = text.Replace("[/*]", "").Replace("[*]", "• ");
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        return text.Trim();
    }
}

public sealed class NexusKeyValidation
{
    public bool Valid { get; init; }
    public bool Premium { get; init; }
    public string UserName { get; init; } = "";
    public string Message { get; init; } = "";

    /// <summary>Nexus 明确拒绝了 Key（401/403），而不是网络失败。</summary>
    public bool Rejected { get; init; }

    /// <summary>请求根本没到 Nexus（超时、DNS、代理、TLS）。</summary>
    public bool NetworkError { get; init; }

    /// <summary>实际验证成功的那条 Key（可能和用户粘贴的不一样，例如去掉重复）。</summary>
    public string UsedKey { get; set; } = "";

    /// <summary>本次一共试了几种候选。</summary>
    public int TriedCount { get; set; }
}

public sealed class NexusApiException : Exception
{
    public NexusApiException(string message) : base(message) { }
}
