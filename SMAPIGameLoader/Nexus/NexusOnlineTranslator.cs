using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Nexus;

/// <summary>
/// 在线翻译：优先使用 Bing 网页翻译（国内可直连、质量比词表好很多），
/// 失败时用 MyMemory 兜底。翻译器本身不保证一定成功，调用方必须再用本地词表兜底。
/// </summary>
internal static class NexusOnlineTranslator
{
    const string BingHost = "https://cn.bing.com";
    static readonly HttpClient Http;
    static readonly SemaphoreSlim TokenGate = new(1, 1);

    static string _bingKey = "";
    static string _bingToken = "";
    static string _bingIg = "";
    static string _bingIid = "translator.5026";
    static DateTime _bingTokenAt = DateTime.MinValue;

    static NexusOnlineTranslator()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseCookies = true,
            CookieContainer = new CookieContainer()
        };
        Http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(22)
        };
        Http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36");
        Http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language",
            "zh-CN,zh;q=0.9,en;q=0.8");
        Http.DefaultRequestHeaders.TryAddWithoutValidation("Accept",
            "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8");
    }

    public static string DetectSource(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "en";
        if (Regex.IsMatch(text, @"[\u0e00-\u0e7f]")) return "th";
        if (Regex.IsMatch(text, @"[\uac00-\ud7af]")) return "ko";
        if (Regex.IsMatch(text, @"[\u3040-\u30ff]")) return "ja";
        if (Regex.IsMatch(text, @"[\u4e00-\u9fff]")) return "zh";
        return "en";
    }

    public static async Task<string> TranslateAsync(
        string text, string sourceCode, string targetCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? "";
        var source = NormalizeSource(sourceCode);
        var target = NormalizeTarget(targetCode);
        if (source == target)
            return text;

        Exception bingError = null;
        try
        {
            var bing = await TranslateBingAsync(text, source, target, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(bing))
                return bing;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            bingError = ex;
        }

        try
        {
            var memory = await TranslateMyMemoryAsync(text, source, target, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(memory))
                return memory;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw bingError ?? ex;
        }

        throw bingError ?? new InvalidOperationException("在线翻译没有返回结果。");
    }

    static async Task<string> TranslateBingAsync(
        string text, string source, string target, CancellationToken ct)
    {
        Exception last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await EnsureBingTokenAsync(ct).ConfigureAwait(false);
                var url = BingHost + "/ttranslatev3?fromLang=" +
                          Uri.EscapeDataString(MapBingSource(source)) +
                          "&to=" + Uri.EscapeDataString(MapBingTarget(target)) +
                          "&text=" + Uri.EscapeDataString(text) +
                          "&IG=" + Uri.EscapeDataString(_bingIg) +
                          "&IID=" + Uri.EscapeDataString(_bingIid);
                using var body = new FormUrlEncodedContent(new[]
                {
                    new System.Collections.Generic.KeyValuePair<string, string>("key", _bingKey),
                    new System.Collections.Generic.KeyValuePair<string, string>("token", _bingToken)
                });
                using var response = await Http.PostAsync(url, body, ct).ConfigureAwait(false);
                var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var value = ParseBingResponse(json);
                if (!string.IsNullOrWhiteSpace(value))
                    return value;

                InvalidateBingToken();
                last = new InvalidOperationException("Bing 返回了空译文。");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                InvalidateBingToken();
            }
        }
        throw last ?? new InvalidOperationException("Bing 翻译失败。");
    }

    static string ParseBingResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        var trimmed = json.TrimStart();
        if (!trimmed.StartsWith("[")) return null;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Array ||
                doc.RootElement.GetArrayLength() == 0)
                return null;
            var first = doc.RootElement[0];
            if (!first.TryGetProperty("translations", out var translations) ||
                translations.ValueKind != JsonValueKind.Array ||
                translations.GetArrayLength() == 0)
                return null;
            var text = translations[0].TryGetProperty("text", out var t) ? t.GetString() : null;
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch
        {
            return null;
        }
    }

    static async Task EnsureBingTokenAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(_bingToken) &&
            DateTime.UtcNow - _bingTokenAt < TimeSpan.FromMinutes(25))
            return;

        await TokenGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(_bingToken) &&
                DateTime.UtcNow - _bingTokenAt < TimeSpan.FromMinutes(25))
                return;

            Exception last = null;
            foreach (var host in new[] { BingHost, "https://www.bing.com" })
            {
                try
                {
                    var html = await Http.GetStringAsync(host + "/translator", ct).ConfigureAwait(false);
                    var keyMatch = Regex.Match(html,
                        @"params_AbusePreventionHelper\s*=\s*\[\s*(\d+)\s*,\s*""([^""]+)""");
                    var igMatch = Regex.Match(html, @"IG\s*:\s*""([^""]+)""");
                    var iidMatch = Regex.Match(html, @"data-iid\s*=\s*""(translator\.\d+)""");
                    if (!keyMatch.Success || !igMatch.Success)
                        throw new InvalidOperationException("Bing 翻译页没有返回 token。");

                    _bingKey = keyMatch.Groups[1].Value;
                    _bingToken = keyMatch.Groups[2].Value;
                    _bingIg = igMatch.Groups[1].Value;
                    _bingIid = iidMatch.Success ? iidMatch.Groups[1].Value : "translator.5026";
                    _bingTokenAt = DateTime.UtcNow;
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            throw last ?? new InvalidOperationException("无法获取 Bing 翻译 token。");
        }
        finally
        {
            TokenGate.Release();
        }
    }

    static void InvalidateBingToken()
    {
        _bingToken = "";
        _bingKey = "";
        _bingTokenAt = DateTime.MinValue;
    }

    static async Task<string> TranslateMyMemoryAsync(
        string text, string source, string target, CancellationToken ct)
    {
        var url = "https://api.mymemory.translated.net/get?q=" +
                  Uri.EscapeDataString(text) +
                  "&langpair=" + Uri.EscapeDataString(MapMyMemorySource(source) +
                  "|" + MapMyMemoryTarget(target));
        using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("responseData", out var data)) return null;
        if (!data.TryGetProperty("translatedText", out var translated)) return null;
        var value = translated.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : WebUtility.HtmlDecode(value).Trim();
    }

    static string NormalizeSource(string code)
    {
        var value = (code ?? "").Trim().ToLowerInvariant().Replace('_', '-');
        if (value.StartsWith("zh", StringComparison.Ordinal)) return "zh";
        if (value.StartsWith("ja", StringComparison.Ordinal)) return "ja";
        if (value.StartsWith("ko", StringComparison.Ordinal)) return "ko";
        if (value.StartsWith("th", StringComparison.Ordinal)) return "th";
        if (value.StartsWith("es", StringComparison.Ordinal)) return "es";
        return "en";
    }

    static string NormalizeTarget(string code)
    {
        var value = (code ?? "").Trim().ToLowerInvariant().Replace('_', '-');
        if (value.StartsWith("zh-hant", StringComparison.Ordinal) ||
            value.StartsWith("zh-tw", StringComparison.Ordinal) ||
            value == "zh-tw") return "zh-TW";
        if (value.StartsWith("zh", StringComparison.Ordinal)) return "zh";
        if (value.StartsWith("ja", StringComparison.Ordinal)) return "ja";
        if (value.StartsWith("ko", StringComparison.Ordinal)) return "ko";
        if (value.StartsWith("th", StringComparison.Ordinal)) return "th";
        if (value.StartsWith("es", StringComparison.Ordinal)) return "es";
        return "en";
    }

    static string MapBingSource(string source)
        => source == "zh" ? "zh-Hans" : source;

    static string MapBingTarget(string target)
        => target == "zh" ? "zh-Hans" : target == "zh-TW" ? "zh-Hant" : target;

    static string MapMyMemorySource(string source)
        => source == "zh" ? "zh-CN" : source;

    static string MapMyMemoryTarget(string target)
        => target == "zh" ? "zh-CN" : target == "zh-TW" ? "zh-TW" : target;
}
