using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    // Multi-engine parallel web search ported 1:1 from HarvestGate src/lib/web-search.js.
    // No API key needed: 7 web engines (Bing, Baidu, Sogou, 360, Quark, Toutiao, DuckDuckGo)
    // + 3 Stardew Valley wiki search APIs, merged round-robin and ranked by focus terms.
    // Pure C# (no Android APIs).
    public sealed class AiWebSearchResult
    {
        public bool Ok { get; set; }
        public string Error { get; set; } = "";
        public string Query { get; set; } = "";
        public string Engine { get; set; } = "";
        public List<AiSearchItem> Results { get; set; } = new List<AiSearchItem>();
        public long TookMs { get; set; }
        public bool Cached { get; set; }
    }

    public static class AiWebSearch
    {
        const int DefaultTimeoutMs = 6500;
        const int QuickWaitMs = 3200;
        const long CacheTtlMs = 10 * 60 * 1000L;
        const int MaxCache = 40;
        const int MaxSnippet = 320;

        const string Ua = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        const string MobileUa = "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";

        static readonly RegexOptions CiSingle = RegexOptions.IgnoreCase | RegexOptions.Singleline;
        static readonly RegexOptions Ci = RegexOptions.IgnoreCase;

        static readonly Dictionary<string, string> NamedEntities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'",
            ["nbsp"] = " ", ["ensp"] = " ", ["emsp"] = " ", ["middot"] = "·", ["hellip"] = "…",
            ["mdash"] = "—", ["ndash"] = "–", ["ldquo"] = "“", ["rdquo"] = "”", ["lsquo"] = "‘",
            ["rsquo"] = "’", ["laquo"] = "«", ["raquo"] = "»", ["copy"] = "©", ["reg"] = "®", ["times"] = "×",
        };

        static readonly Lazy<HttpClient> HttpLazy = new Lazy<HttpClient>(() =>
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                AllowAutoRedirect = true,
                UseCookies = true,
                CookieContainer = new CookieContainer(),
                MaxConnectionsPerServer = 16,
            };
            return new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        });

        static HttpClient Http => HttpLazy.Value;

        static readonly object CacheLock = new object();
        static readonly Dictionary<string, KeyValuePair<long, AiWebSearchResult>> Cache =
            new Dictionary<string, KeyValuePair<long, AiWebSearchResult>>(StringComparer.Ordinal);

        static string SafeFromCodePoint(int code)
        {
            if (code <= 0 || code > 0x10ffff) return "";
            try
            {
                if (code <= 0xffff) return ((char)code).ToString();
                return char.ConvertFromUtf32(code);
            }
            catch { return ""; }
        }

        public static string DecodeEntities(string value)
        {
            string s = value ?? "";
            s = Regex.Replace(s, @"&#x([0-9a-f]+);", m =>
            {
                return int.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, null, out int code)
                    ? SafeFromCodePoint(code) : m.Value;
            }, Ci);
            s = Regex.Replace(s, @"&#(\d+);", m =>
            {
                return int.TryParse(m.Groups[1].Value, out int code)
                    ? SafeFromCodePoint(code) : m.Value;
            });
            s = Regex.Replace(s, @"&([a-z]+);", m =>
            {
                return NamedEntities.TryGetValue(m.Groups[1].Value, out string v) ? v : m.Value;
            }, Ci);
            return s;
        }

        public static string StripTags(string html)
        {
            string s = html ?? "";
            s = Regex.Replace(s, @"<(script|style|noscript)[^>]*>[\s\S]*?</\1>", " ", CiSingle);
            s = Regex.Replace(s, @"<[^>]+>", " ");
            return Regex.Replace(DecodeEntities(s), @"\s+", " ").Trim();
        }

        public static string Clip(string value, int max = MaxSnippet)
        {
            string s = Regex.Replace(value ?? "", @"\s+", " ").Trim();
            if (s.Length > max) return s.Substring(0, Math.Max(0, max - 1)).TrimEnd() + "…";
            return s;
        }

        public static string NormalizeHttpUrl(string raw, string baseUrl = "https://www.bing.com")
        {
            string s = DecodeEntities(raw ?? "").Trim();
            if (s.Length == 0 || Regex.IsMatch(s, @"^(javascript:|data:|#)", Ci)) return "";
            try
            {
                var baseUri = new Uri(baseUrl ?? "https://www.bing.com");
                if (!Uri.TryCreate(baseUri, s, out var u)) return "";
                if (u.Scheme != "http" && u.Scheme != "https") return "";
                return u.AbsoluteUri;
            }
            catch { return ""; }
        }

        static string GetQueryParam(Uri uri, string key)
        {
            string q = uri.Query ?? "";
            if (q.StartsWith("?", StringComparison.Ordinal)) q = q.Substring(1);
            foreach (var part in q.Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string k = eq >= 0 ? part.Substring(0, eq) : part;
                string v = eq >= 0 ? part.Substring(eq + 1) : "";
                if (string.Equals(WebUtility.UrlDecode(k), key, StringComparison.Ordinal))
                    return WebUtility.UrlDecode(v) ?? "";
            }
            return "";
        }

        public static string DecodeBingUrl(string raw)
        {
            string href = NormalizeHttpUrl(raw, "https://www.bing.com");
            if (string.IsNullOrEmpty(href)) return "";
            try
            {
                var u = new Uri(href);
                string host = Regex.Replace(u.Host, @"^www\.", "", Ci);
                if (Regex.IsMatch(host, @"bing\.com$", Ci) && u.AbsolutePath.StartsWith("/ck/", StringComparison.Ordinal))
                {
                    string enc = GetQueryParam(u, "u");
                    if (enc.StartsWith("a1", StringComparison.Ordinal))
                    {
                        string b64 = enc.Substring(2).Replace('-', '+').Replace('_', '/');
                        while (b64.Length % 4 != 0) b64 += "=";
                        string target = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                        if (Regex.IsMatch(target, @"^https?://", Ci)) return target;
                    }
                    return "";
                }
            }
            catch { }
            return href;
        }

        public static string CleanQuestion(string text)
        {
            string q = Regex.Replace(text ?? "", @"\s+", " ").Trim();
            q = Regex.Replace(q, @"^[【\[（(]+\s*", "");
            var leadRe = new Regex(@"^(?:请帮我|帮我查看|帮我查一下|帮我找一下|帮我看一下|帮我搜一下|我想知道|我想问一下|查看一下|搜索一下|查一下|找一下|看一下|搜一下|请问|请帮我|麻烦|帮我|帮忙|我想问|我想|问一下|查看|告诉我|你知道|能否|可以|请|一下)+[\s，,：:、]*");
            for (int i = 0; i < 8; i++)
            {
                string next = leadRe.Replace(q, "").Trim();
                if (next == q) break;
                q = next;
            }
            q = Regex.Replace(q, @"[？?！!。]+$", "").Trim();
            return q;
        }

        public static List<string> BuildQueryVariants(string text)
        {
            string baseQ = CleanQuestion(text);
            var list = new List<string>();
            if (string.IsNullOrEmpty(baseQ)) return list;

            bool hasGame = Regex.IsMatch(baseQ, @"星露谷|星露谷物语|stardew", Ci);
            string canonical = Regex.IsMatch(baseQ, @"星露谷(?!物语)")
                ? Regex.Replace(Regex.Replace(baseQ, @"星露谷(里|中|的)?", "星露谷物语 "), @"\s+", " ").Trim()
                : baseQ;
            bool cjk = Regex.IsMatch(baseQ, @"[\u4e00-\u9fff]");
            string primary = (hasGame ? canonical : $"{baseQ} {(cjk ? "星露谷物语" : "Stardew Valley")}");
            if (primary.Length > 160) primary = primary.Substring(0, 160);
            list.Add(primary);

            bool asksMod = Regex.IsMatch(baseQ, @"模组|\bmods?\b", Ci);
            if (asksMod && !cjk)
            {
                string subject = Regex.Replace(baseQ, @"stardew\s*valley|stardew", " ", Ci);
                subject = Regex.Replace(subject, @"\b(what\s+is|what's|which|the|a|an|mod|mods|is|are|please|find|search|for|look\s+up)\b", " ", Ci);
                subject = Regex.Replace(subject, @"[?？!！。，,：:；;、]+", " ");
                subject = Regex.Replace(subject, @"\s+", " ").Trim();
                if (!string.IsNullOrEmpty(subject) && subject != baseQ && subject.Length <= 48)
                {
                    string v = (subject + " Stardew Valley mod");
                    if (v.Length > 160) v = v.Substring(0, 160);
                    list.Add(v);
                }
            }
            if (asksMod && cjk)
            {
                string subject = Regex.Replace(baseQ, @"星露谷物语|星露谷(里|中|的)?|stardew\s*valley|stardew", " ", Ci);
                subject = Regex.Replace(subject, @"是什么模组|是啥模组|叫什么模组|什么模组|啥模组|是什么|是啥|叫什么|叫啥|有没有|一个|这个|那个|请问|帮我|查一下|找一下|查看一下|模组|\bmods?\b", " ", Ci);
                subject = Regex.Replace(subject, @"[？?！!。，,：:；;、\s]+", " ").Trim();
                if (!string.IsNullOrEmpty(subject) && subject != baseQ && subject.Length <= 24)
                {
                    string v = $"星露谷物语 {subject} 模组";
                    if (v.Length > 160) v = v.Substring(0, 160);
                    list.Add(v);
                }
            }
            if (!hasGame && cjk)
            {
                var guideWords = new Regex(@"怎么|如何|什么|哪些|哪个|哪里|攻略|喜欢|礼物|赚钱|种|钓|任务|剧情|季节|生日|结婚|好感|玩法|介绍|下载");
                if (baseQ.Length <= 8 && !guideWords.IsMatch(baseQ))
                {
                    string v = $"星露谷物语 {baseQ} 模组";
                    if (v.Length > 160) v = v.Substring(0, 160);
                    list.Add(v);
                }
                string rawShort = baseQ.Length > 160 ? baseQ.Substring(0, 160) : baseQ;
                list.Add(rawShort);
            }
            if (!hasGame && !cjk)
            {
                string v1 = baseQ + " Stardew Valley mod";
                if (v1.Length > 160) v1 = v1.Substring(0, 160);
                list.Add(v1);
                string v2 = baseQ.Length > 160 ? baseQ.Substring(0, 160) : baseQ;
                list.Add(v2);
            }

            var dedup = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in list) if (seen.Add(s)) dedup.Add(s);
            return dedup;
        }

        public static string WikiQuery(string text)
        {
            string raw = CleanQuestion(text);
            string baseQ = Regex.Replace(raw, @"星露谷物语|星露谷(里|中|的)?|stardew\s*valley|stardew", " ", Ci);
            baseQ = Regex.Replace(baseQ, @"[？?！!。，,：:；;]+", " ");
            baseQ = Regex.Replace(baseQ, @"\s+", " ").Trim();

            bool cjk = Regex.IsMatch(baseQ, @"[\u4e00-\u9fff]");
            string subject = baseQ;
            if (cjk)
            {
                // MediaWiki full-text search ANDs tokens: a compact entity noun hits the article page
                // whereas "阿比盖尔 最喜欢的礼物" almost never matches verbatim in wiki text.
                var m = Regex.Match(baseQ, @"^(.{1,14}?)(?:最喜欢的|最喜欢|最爱|最爱的|喜欢|讨厌|生日|住在|在哪里|在哪|哪里|攻略|怎么玩|怎么|如何|是什么|是啥|叫什么|叫什么模组|模组|效果|作用|掉落|价格|多少钱|做法|配方|任务)");
                if (m.Success) subject = m.Groups[1].Value.Trim();
                subject = Regex.Replace(subject, @"\s+", "");
                subject = Regex.Replace(subject, @"(攻略|介绍|详解)$", "");
                if (string.IsNullOrWhiteSpace(subject)) subject = Regex.Replace(baseQ, @"\s+", "");
                if (subject.Length > 12) subject = subject.Substring(0, 12);
                return subject;
            }
            else
            {
                subject = Regex.Replace(baseQ, @"\b(favorite|favourite|loved|liked|best|top)\s+gifts?\b|\bbirthday\b|\bschedule\b|\bheart\s+events?\b|\bhow\s+to\b|\bwhat\s+is\b|\bwhere\s+is\b|\bguide\b|\bmod(s)?\b|\bwiki\b", " ", Ci);
                subject = Regex.Replace(subject, @"\s+", " ").Trim();
                var words = subject.Split(' ').Where(w => w.Length > 0).Take(2).ToArray();
                if (words.Length == 0) words = baseQ.Split(' ').Where(w => w.Length > 0).Take(2).ToArray();
                subject = string.Join(" ", words);
                if (subject.Length > 40) subject = subject.Substring(0, 40);
                return subject;
            }
        }

        static List<string> SplitBlocks(string html, string startPattern, int maxBlock = 12000)
        {
            var matches = Regex.Matches(html ?? "", startPattern, Ci);
            var starts = new List<int>();
            foreach (Match m in matches)
            {
                starts.Add(m.Index);
                if (starts.Count > 60) break;
            }
            var blocks = new List<string>();
            for (int i = 0; i < starts.Count; i++)
            {
                int end = i + 1 < starts.Count ? starts[i + 1] : (html ?? "").Length;
                int len = Math.Min(end, starts[i] + maxBlock) - starts[i];
                if (len > 0) blocks.Add((html ?? "").Substring(starts[i], len));
            }
            return blocks;
        }

        static string FirstGroupMatch(string text, params string[] patterns)
        {
            foreach (var p in patterns)
            {
                var m = Regex.Match(text, p, CiSingle);
                if (m.Success) return m.Groups[1].Value;
            }
            return "";
        }

        public static List<AiSearchItem> ParseBing(string html, int limit = 6)
        {
            var outList = new List<AiSearchItem>();
            foreach (var block in SplitBlocks(html ?? "", @"<li[^>]*class=""[^""]*\bb_algo\b[^""]*""[^>]*>"))
            {
                var h2m = Regex.Match(block, @"<h2[^>]*>([\s\S]*?)</h2>", CiSingle);
                string title = h2m.Success ? StripTags(h2m.Groups[1].Value) : "";
                string rawLink = "";
                if (h2m.Success)
                {
                    var a = Regex.Match(h2m.Groups[1].Value, @"<a[^>]*href=""([^""]+)""", CiSingle);
                    if (a.Success) rawLink = a.Groups[1].Value;
                }
                if (string.IsNullOrEmpty(rawLink))
                {
                    var a = Regex.Match(block, @"<a[^>]*href=""([^""]+)""", CiSingle);
                    if (a.Success) rawLink = a.Groups[1].Value;
                }
                string url = DecodeBingUrl(rawLink);
                string snipRaw = FirstGroupMatch(block,
                    @"<p[^>]*class=""[^""]*b_lineclamp[^""]*""[^>]*>([\s\S]*?)</p>",
                    @"<p[^>]*>([\s\S]*?)</p>",
                    @"<div[^>]*class=""[^""]*b_caption[^""]*""[^>]*>([\s\S]*?)</div>");
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) continue;
                outList.Add(new AiSearchItem { Title = Clip(title, 140), Url = url, Snippet = Clip(StripTags(snipRaw)), Source = "必应" });
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static List<AiSearchItem> ParseBingRss(string xml, int limit = 6)
        {
            var outList = new List<AiSearchItem>();
            var items = Regex.Matches(xml ?? "", @"<item\b[^>]*>([\s\S]*?)</item>", Ci);
            foreach (Match im in items)
            {
                string raw = im.Groups[1].Value;
                string Pick(string tag)
                {
                    var m = Regex.Match(raw, "<" + tag + @"[^>]*>([\s\S]*?)</" + tag + ">", CiSingle);
                    if (!m.Success) return "";
                    string v = Regex.Replace(m.Groups[1].Value, @"<!\[CDATA\[([\s\S]*?)\]\]>", "$1");
                    return tag == "link" ? v.Trim() : StripTags(v);
                }
                string title = Pick("title");
                string url = NormalizeHttpUrl(Pick("link"), "https://www.bing.com");
                string snippet = Pick("description");
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) continue;
                outList.Add(new AiSearchItem { Title = Clip(title, 140), Url = url, Snippet = Clip(snippet), Source = "必应" });
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static List<AiSearchItem> ParseBaidu(string html, int limit = 6)
        {
            string text = html ?? "";
            if (Regex.IsMatch(text, @"(安全验证|百度安全验证|wappass\.baidu\.com)", Ci)
                && !Regex.IsMatch(text, @"class=""result", Ci))
                throw new Exception("百度搜索需要验证码");

            var outList = new List<AiSearchItem>();
            foreach (var block in SplitBlocks(text, @"<div[^>]*class=""[^""]*\bresult\b[^""]*""[^>]*>"))
            {
                var h3 = Regex.Match(block, @"<h3[^>]*>([\s\S]*?)</h3>", CiSingle);
                if (!h3.Success) continue;
                string title = StripTags(h3.Groups[1].Value);
                var mu = Regex.Match(block, @"\bmu=""(https?://[^""]+)""", CiSingle);
                string rawUrl = "";
                if (mu.Success) rawUrl = mu.Groups[1].Value;
                else
                {
                    var a1 = Regex.Match(h3.Groups[1].Value, @"<a[^>]*href=""([^""]+)""", CiSingle);
                    if (a1.Success) rawUrl = a1.Groups[1].Value;
                    else
                    {
                        var a2 = Regex.Match(block, @"<a[^>]*href=""(https?://[^""]+)""", CiSingle);
                        if (a2.Success) rawUrl = a2.Groups[1].Value;
                    }
                }
                string url = NormalizeHttpUrl(rawUrl, "https://www.baidu.com");
                string snipRaw = FirstGroupMatch(block,
                    @"<span[^>]*class=""[^""]*summary-text[^""]*""[^>]*>([\s\S]*?)</span>",
                    @"<div[^>]*class=""[^""]*c-abstract[^""]*""[^>]*>([\s\S]*?)</div>",
                    @"<span[^>]*class=""[^""]*content-right[^""]*""[^>]*>([\s\S]*?)</span>",
                    @"<span[^>]*class=""[^""]*c-color-text[^""]*""[^>]*>([\s\S]*?)</span>");
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) continue;
                outList.Add(new AiSearchItem { Title = Clip(title, 140), Url = url, Snippet = Clip(StripTags(snipRaw)), Source = "百度" });
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static List<AiSearchItem> ParseSogou(string html, int limit = 6)
        {
            string text = html ?? "";
            if (Regex.IsMatch(text, @"(请输入验证码|访问过于频繁|antispider)", Ci)
                && !Regex.IsMatch(text, @"class=""vrwrap|class=""rb""", Ci))
                throw new Exception("搜狗搜索需要验证码");

            var outList = new List<AiSearchItem>();
            foreach (var block in SplitBlocks(text, @"<div[^>]*class=""[^""]*\b(?:vrwrap|rb)\b[^""]*""[^>]*>"))
            {
                var h3 = Regex.Match(block, @"<h3[^>]*>([\s\S]*?)</h3>", CiSingle);
                if (!h3.Success) continue;
                string title = StripTags(h3.Groups[1].Value);
                var a = Regex.Match(h3.Groups[1].Value, @"<a[^>]*href=""([^""]+)""", CiSingle);
                string url = a.Success ? NormalizeHttpUrl(a.Groups[1].Value, "https://www.sogou.com") : "";
                string snipRaw = FirstGroupMatch(block,
                    @"<p[^>]*class=""[^""]*(?:star-wiki|space-txt|str_info)[^""]*""[^>]*>([\s\S]*?)</p>",
                    @"<p[^>]*>([\s\S]*?)</p>");
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) continue;
                outList.Add(new AiSearchItem { Title = Clip(title, 140), Url = url, Snippet = Clip(StripTags(snipRaw)), Source = "搜狗" });
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static List<AiSearchItem> Parse360(string html, int limit = 6)
        {
            string text = html ?? "";
            if (Regex.IsMatch(text, @"(访问异常|安全验证|验证码)")
                && !Regex.IsMatch(text, @"class=""[^""]*res-list", Ci))
                throw new Exception("360 搜索需要验证");

            var outList = new List<AiSearchItem>();
            foreach (var block in SplitBlocks(text, @"<li[^>]*class=""[^""]*\bres-list\b[^""]*""[^>]*>"))
            {
                int gt = block.IndexOf('>');
                string openTag = gt >= 0 ? block.Substring(0, gt + 1) : "";
                if (Regex.IsMatch(openTag, @"\b(?:g-ad|res-list-ad|ad-result|e_360|res-ad)\b", Ci)) continue;

                var h3 = Regex.Match(block, @"<h3[^>]*>([\s\S]*?)</h3>", CiSingle);
                if (!h3.Success) continue;
                string title = StripTags(h3.Groups[1].Value);

                string aTag = "";
                var aInH3 = Regex.Match(h3.Groups[1].Value, @"<a\b[^>]*>", CiSingle);
                if (aInH3.Success) aTag = aInH3.Value;
                else
                {
                    var aBlock = Regex.Match(block, @"<a\b[^>]*>", CiSingle);
                    if (aBlock.Success) aTag = aBlock.Value;
                }

                string mdUrl = "";
                var m1 = Regex.Match(aTag, @"\bdata-mdurl=""([^""]+)""", CiSingle);
                if (m1.Success) mdUrl = m1.Groups[1].Value;
                else
                {
                    var m2 = Regex.Match(block, @"\bdata-mdurl=""([^""]+)""", CiSingle);
                    if (m2.Success) mdUrl = m2.Groups[1].Value;
                    else
                    {
                        var m3 = Regex.Match(aTag, @"\bdata-url=""([^""]+)""", CiSingle);
                        if (m3.Success) mdUrl = m3.Groups[1].Value;
                    }
                }
                var href = Regex.Match(aTag, @"\bhref=""([^""]+)""", CiSingle);
                string rawUrl = !string.IsNullOrEmpty(mdUrl) ? mdUrl : (href.Success ? href.Groups[1].Value : "");
                string url = NormalizeHttpUrl(rawUrl, "https://www.so.com");

                string snipRaw = FirstGroupMatch(block,
                    @"<p[^>]*class=""[^""]*res-desc[^""]*""[^>]*>([\s\S]*?)</p>",
                    @"<div[^>]*class=""[^""]*res-desc[^""]*""[^>]*>([\s\S]*?)</div>",
                    @"<p[^>]*>([\s\S]*?)</p>");
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) continue;
                outList.Add(new AiSearchItem { Title = Clip(title, 140), Url = url, Snippet = Clip(StripTags(snipRaw)), Source = "360搜索" });
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static List<AiSearchItem> ParseQuark(string html, int limit = 6)
        {
            string text = html ?? "";
            if (Regex.IsMatch(text, @"(安全验证|验证码)") && !Regex.IsMatch(text, @"application/json"))
                throw new Exception("夸克搜索需要验证");

            var outList = new List<AiSearchItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Push(string title, string snippet, string rawUrl)
            {
                if (outList.Count >= limit) return;
                string t = StripTags(title ?? "");
                string u = NormalizeHttpUrl(rawUrl, "https://quark.sm.cn");
                if (t.Length == 0 || u.Length == 0) return;
                string key = u.TrimEnd('/').ToLowerInvariant();
                if (!seen.Add(key)) return;
                outList.Add(new AiSearchItem { Title = Clip(t, 140), Url = u, Snippet = Clip(StripTags(snippet ?? "")), Source = "夸克" });
            }

            int steps = 0;
            void Visit(JToken node, int depth)
            {
                if (node == null || depth > 14 || outList.Count >= limit || steps > 5000) return;
                steps++;
                if (node is JArray arr)
                {
                    foreach (var item in arr) Visit(item, depth + 1);
                    return;
                }
                if (!(node is JObject jo)) return;
                var tp = (jo["titleProps"] ?? jo["title_props"]) as JObject;
                var sp = (jo["summaryProps"] ?? jo["summary_props"]) as JObject;
                var src = (jo["sourceProps"] ?? jo["source_props"]) as JObject;

                string T(JToken token) => token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
                string tpContent = tp != null ? T(tp["content"]) : null;
                if (tpContent != null)
                {
                    string snip = sp != null ? T(sp["content"]) : null;
                    string dest = T(tp["dest_url"]) ?? (sp != null ? T(sp["dest_url"]) : null)
                        ?? (src != null ? T(src["dest_url"]) : null) ?? T(jo["norm_url"]) ?? T(jo["url"]);
                    Push(tpContent, snip, dest);
                }
                else
                {
                    string nt = T(jo["title"]);
                    string nu = T(jo["url"]);
                    if (nt != null && nu != null)
                    {
                        string sn = T(jo["desc"]) ?? T(jo["summary"]) ?? T(jo["abstract"]) ?? "";
                        if (!string.IsNullOrEmpty(sn)) Push(nt, sn, T(jo["norm_url"]) ?? nu);
                    }
                }

                foreach (var prop in jo.Properties())
                {
                    if (prop.Name == "titleProps" || prop.Name == "summaryProps" || prop.Name == "sourceProps") continue;
                    if (prop.Value is JObject || prop.Value is JArray) Visit(prop.Value, depth + 1);
                }
            }

            foreach (Match m in Regex.Matches(text, @"<script[^>]*type=[""']application/json[""'][^>]*>([\s\S]*?)</script>", CiSingle))
            {
                if (outList.Count >= limit) break;
                JToken json;
                try { json = JToken.Parse(m.Groups[1].Value); } catch { continue; }
                Visit(json, 0);
            }
            return outList;
        }

        public static string ExtractBalancedJson(string text, int start)
        {
            if (string.IsNullOrEmpty(text) || start < 0 || start >= text.Length) return null;
            int depth = 0;
            bool inStr = false, esc = false;
            for (int i = start; i < text.Length; i++)
            {
                char ch = text[i];
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (ch == '\\') esc = true;
                    else if (ch == '"') inStr = false;
                }
                else if (ch == '"') inStr = true;
                else if (ch == '{') depth++;
                else if (ch == '}')
                {
                    depth--;
                    if (depth == 0) return text.Substring(start, i - start + 1);
                }
            }
            return null;
        }

        public static List<AiSearchItem> ParseToutiao(string html, int limit = 6)
        {
            string text = html ?? "";
            var outList = new List<AiSearchItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matches = Regex.Matches(text, @"\.call\(T,\{\s*data:\s*");
            int steps = 0;
            foreach (Match m in matches)
            {
                if (outList.Count >= limit || steps >= 60) break;
                steps++;
                int start = m.Index + m.Length;
                if (start >= text.Length || text[start] != '{') continue;
                string chunk = ExtractBalancedJson(text, start);
                if (chunk == null) continue;
                JObject data;
                try { data = JObject.Parse(chunk); } catch { continue; }

                string S(JToken t) => t != null && t.Type == JTokenType.String ? t.Value<string>() : null;
                var display = data["display"] as JObject ?? new JObject();
                var emp = (data["emphasized"] as JObject) ?? (display["emphasized"] as JObject) ?? new JObject();
                var empTitle = S(emp["title"]);
                string title = empTitle ?? S(data["title"]) ?? S((display["title"] as JObject)?["text"]) ?? "";
                var empSummary = S(emp["summary"]);
                string snippet = empSummary ?? S(data["abstract"]) ?? S((display["summary"] as JObject)?["text"]) ?? "";
                string rawUrl = S(data["article_url"]) ?? S(data["url"]) ?? "";
                try
                {
                    if (!string.IsNullOrEmpty(rawUrl) && Uri.TryCreate(rawUrl, UriKind.Absolute, out var u))
                    {
                        string h5 = GetQueryParam(u, "h5_url");
                        if (!string.IsNullOrEmpty(h5) && Regex.IsMatch(h5, @"^https?://", Ci)) rawUrl = h5;
                    }
                }
                catch { }
                string url = NormalizeHttpUrl(rawUrl, "https://so.toutiao.com");
                string t = StripTags(title);
                if (t.Length == 0 || url.Length == 0) continue;
                string key = url.TrimEnd('/').ToLowerInvariant();
                if (!seen.Add(key)) continue;
                outList.Add(new AiSearchItem { Title = Clip(t, 140), Url = url, Snippet = Clip(StripTags(snippet)), Source = "头条" });
            }
            return outList;
        }

        public static string DecodeDdgUrl(string raw)
        {
            string href = NormalizeHttpUrl(raw, "https://duckduckgo.com");
            if (string.IsNullOrEmpty(href)) return "";
            try
            {
                var u = new Uri(href);
                if (Regex.IsMatch(u.Host, @"(^|\.)duckduckgo\.com$", Ci) && Regex.IsMatch(u.AbsolutePath, @"^/l/?", Ci))
                {
                    string target = GetQueryParam(u, "uddg");
                    if (!string.IsNullOrEmpty(target)) return NormalizeHttpUrl(target, "https://duckduckgo.com");
                }
            }
            catch { }
            return href;
        }

        public static List<AiSearchItem> ParseDdg(string html, int limit = 6)
        {
            var outList = new List<AiSearchItem>();
            foreach (var block in SplitBlocks(html ?? "", @"<div[^>]*class=""[^""]*\bresults_links\b[^""]*""[^>]*>"))
            {
                var a = Regex.Match(block, @"<a\b[^>]*class=""[^""]*result__a[^""]*""[^>]*href=""([^""]+)""[^>]*>([\s\S]*?)</a>", CiSingle);
                if (!a.Success)
                    a = Regex.Match(block, @"<a\b[^>]*href=""([^""]+)""[^>]*class=""[^""]*result__a[^""]*""[^>]*>([\s\S]*?)</a>", CiSingle);
                if (!a.Success) continue;
                string title = StripTags(a.Groups[2].Value);
                string url = DecodeDdgUrl(a.Groups[1].Value);
                string snipRaw = FirstGroupMatch(block, @"class=""[^""]*result__snippet[^""]*""[^>]*>([\s\S]*?)</(?:a|div|span)>");
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(url)) continue;
                outList.Add(new AiSearchItem { Title = Clip(title, 140), Url = url, Snippet = Clip(StripTags(snipRaw)), Source = "DuckDuckGo" });
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static List<string> QueryTerms(string query)
        {
            var terms = new List<string>();
            var set = new HashSet<string>(StringComparer.Ordinal);
            string q = (query ?? "").ToLowerInvariant();
            foreach (Match rm in Regex.Matches(q, @"[\u4e00-\u9fff]+"))
            {
                string run = rm.Value;
                if (run.Length <= 2)
                {
                    if (run.Length == 2 && set.Add(run)) terms.Add(run);
                    continue;
                }
                for (int i = 0; i < run.Length - 1; i++)
                {
                    string bg = run.Substring(i, 2);
                    if (set.Add(bg)) terms.Add(bg);
                }
            }
            foreach (Match wm in Regex.Matches(q, @"[a-z0-9]{2,}"))
            {
                string w = wm.Value;
                if (set.Add(w)) terms.Add(w);
            }
            return terms;
        }

        static readonly HashSet<char> FocusStopChars = new HashSet<char>("的了呢吗吧啊呀哦和与及在是有我你他她它这那个种里中上最".ToCharArray());

        public static List<string> FocusChars(string text)
        {
            string stripped = (text ?? "").ToLowerInvariant();
            stripped = Regex.Replace(stripped, @"星露谷物语|星露谷(里|中|的)?|stardew\s*valley|stardew", " ");
            stripped = Regex.Replace(stripped, @"是什么模组|是啥模组|叫什么模组|什么模组|啥模组|是什么|是啥|叫什么|叫啥|怎么样|怎么玩|怎么|如何|哪些|哪里|哪个|攻略|请问|帮我|查看一下|查一下|找一下|看一下|一下|有没有|模组|\bmods?\b", " ", Ci);
            var outList = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(stripped, @"[\u4e00-\u9fff]"))
            {
                string ch = m.Value;
                if (FocusStopChars.Contains(ch[0]) || !seen.Add(ch)) continue;
                outList.Add(ch);
            }
            return outList;
        }

        static int FocusScore(AiSearchItem item, List<string> chars)
        {
            if (chars.Count == 0) return 0;
            string title = (item.Title ?? "").ToLowerInvariant();
            string hay = title + " " + (item.Snippet ?? "").ToLowerInvariant();
            int score = 0;
            foreach (var ch in chars)
            {
                if (title.Contains(ch, StringComparison.Ordinal)) score += 2;
                else if (hay.Contains(ch, StringComparison.Ordinal)) score += 1;
            }
            return score;
        }

        public static List<AiSearchItem> RankByFocus(List<AiSearchItem> results, string focusText)
        {
            var chars = FocusChars(focusText);
            if (chars.Count == 0) return results;
            return results
                .Select((item, idx) => (item, idx, score: FocusScore(item, chars)))
                .OrderByDescending(x => x.score)
                .ThenBy(x => x.idx)
                .Select(x => x.item)
                .ToList();
        }

        public static List<AiSearchItem> FilterRelevant(List<AiSearchItem> results, string query, string focusText)
        {
            var terms = QueryTerms(query);
            if (terms.Count == 0) return results;
            int minHits = terms.Count >= 5 ? 2 : 1;
            var chars = FocusChars(string.IsNullOrEmpty(focusText) ? query : focusText);
            var scored = new List<(AiSearchItem item, int score, int idx)>();
            for (int idx = 0; idx < results.Count; idx++)
            {
                var item = results[idx];
                string hay = ((item.Title ?? "") + " " + (item.Snippet ?? "")).ToLowerInvariant();
                int hits = 0;
                foreach (var term in terms) if (hay.Contains(term, StringComparison.Ordinal)) hits++;
                if (hits >= minHits) scored.Add((item, FocusScore(item, chars), idx));
            }
            if (scored.Count == 0) return new List<AiSearchItem>();
            return scored.OrderByDescending(x => x.score).ThenBy(x => x.idx).Select(x => x.item).ToList();
        }

        static string Enc(string s) => Uri.EscapeDataString(s ?? "");

        static async Task<string> RequestAsync(string url, Dictionary<string, string> extraHeaders, long deadline)
        {
            long remaining = deadline > 0 ? deadline - Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency : DefaultTimeoutMs;
            int waitMs = Math.Max(600, (int)Math.Min(DefaultTimeoutMs, remaining));

            using var cts = new CancellationTokenSource();
            cts.CancelAfter(waitMs + 50);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", Ua);
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8");
            req.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.7");
            if (extraHeaders != null)
            {
                foreach (var kv in extraHeaders)
                    req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }

            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (resp == null) throw new Exception("搜索服务没有响应");
            if (!resp.IsSuccessStatusCode) throw new Exception($"搜索服务返回 {(int)resp.StatusCode}");

            using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var ms = new System.IO.MemoryStream();
            var buf = new byte[16384];
            while (ms.Length < 8L * 1024 * 1024)
            {
                int r = await stream.ReadAsync(buf.AsMemory(0, buf.Length), cts.Token).ConfigureAwait(false);
                if (r <= 0) break;
                ms.Write(buf, 0, r);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        sealed class EngineOutcome
        {
            public string Name = "";
            public List<AiSearchItem> Results = new List<AiSearchItem>();
            public string Error = "";
        }

        static async Task<EngineOutcome> RunWebEngineAsync(string id, string name, string query, int limit, long deadline, string focusText)
        {
            try
            {
                List<AiSearchItem> raw = new List<AiSearchItem>();
                switch (id)
                {
                    case "bing":
                    {
                        string u = $"https://www.bing.com/search?q={Enc(query)}&count=8&setlang=zh-Hans&cc=CN";
                        string rssUrl = $"https://www.bing.com/search?format=rss&q={Enc(query)}&count=8";
                        var rssHeaders = new Dictionary<string, string> { ["Accept"] = "application/rss+xml,application/xml,text/xml;q=0.9,*/*;q=0.8" };
                        // Fetch HTML and RSS concurrently: when Bing serves anti-bot dictionary pages on HTML,
                        // FilterRelevant drops them and clean RSS items still make it through.
                        var htmlTask = RequestAsync(u, null, deadline);
                        var rssTask = RequestAsync(rssUrl, rssHeaders, deadline);
                        List<AiSearchItem> htmlItems = new List<AiSearchItem>();
                        List<AiSearchItem> rssItems = new List<AiSearchItem>();
                        try { string html = await htmlTask.ConfigureAwait(false); htmlItems = ParseBing(html, limit); } catch { }
                        try { string rss = await rssTask.ConfigureAwait(false); rssItems = ParseBingRss(rss, limit); } catch { }
                        raw = htmlItems.Concat(rssItems).ToList();
                        break;
                    }
                    case "baidu":
                        raw = ParseBaidu(await RequestAsync($"https://www.baidu.com/s?wd={Enc(query)}&rn=8&ie=utf-8", null, deadline).ConfigureAwait(false), limit);
                        break;
                    case "sogou":
                        raw = ParseSogou(await RequestAsync($"https://www.sogou.com/web?query={Enc(query)}", null, deadline).ConfigureAwait(false), limit);
                        break;
                    case "so360":
                        raw = Parse360(await RequestAsync($"https://www.so.com/s?q={Enc(query)}", null, deadline).ConfigureAwait(false), limit);
                        break;
                    case "quark":
                        raw = ParseQuark(await RequestAsync(
                            $"https://quark.sm.cn/s?q={Enc(query)}",
                            new Dictionary<string, string> { ["User-Agent"] = MobileUa },
                            deadline).ConfigureAwait(false), limit);
                        break;
                    case "toutiao":
                        raw = ParseToutiao(await RequestAsync($"https://so.toutiao.com/search?keyword={Enc(query)}", null, deadline).ConfigureAwait(false), limit);
                        break;
                    case "ddg":
                        raw = ParseDdg(await RequestAsync($"https://html.duckduckgo.com/html/?q={Enc(query)}", null, deadline).ConfigureAwait(false), limit);
                        break;
                }

                var filtered = FilterRelevant(raw, query, string.IsNullOrEmpty(focusText) ? query : focusText);
                return new EngineOutcome { Name = name, Results = filtered, Error = "" };
            }
            catch (Exception ex)
            {
                return new EngineOutcome { Name = name, Results = new List<AiSearchItem>(), Error = ex.Message ?? "请求失败" };
            }
        }

        static readonly (string id, string name)[] Engines =
        {
            ("bing", "必应"), ("baidu", "百度"), ("sogou", "搜狗"), ("so360", "360搜索"),
            ("quark", "夸克"), ("toutiao", "头条"), ("ddg", "DuckDuckGo")
        };

        static async Task<(List<AiSearchItem> results, List<string> engines, List<string> errors)> CollectWebResultsAsync(
            string query, int limit, long deadline, string focusText)
        {
            var outcomes = new EngineOutcome[Engines.Length];
            int perEngineLimit = Math.Min(8, Math.Max(3, limit));
            var tasks = new List<Task>();
            for (int i = 0; i < Engines.Length; i++)
            {
                int idx = i;
                tasks.Add(Task.Run(async () =>
                {
                    long nowMs = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;
                    if (deadline > 0 && nowMs > deadline - 400)
                    {
                        outcomes[idx] = new EngineOutcome { Name = Engines[idx].name, Error = "已到搜索总时长上限" };
                        return;
                    }
                    outcomes[idx] = await RunWebEngineAsync(Engines[idx].id, Engines[idx].name, query, perEngineLimit, deadline, focusText).ConfigureAwait(false);
                }));
            }
            var allDone = Task.WhenAll(tasks);
            await Task.WhenAny(allDone, Task.Delay(QuickWaitMs)).ConfigureAwait(false);

            bool SomeResults() => outcomes.Any(o => o != null && o.Results != null && o.Results.Count > 0);
            if (!SomeResults())
            {
                long nowMs = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;
                long remaining = deadline > 0 ? deadline - nowMs : 0;
                if (remaining > 60)
                    await Task.WhenAny(allDone, Task.Delay((int)Math.Min(remaining, 30000))).ConfigureAwait(false);
            }

            var succeeded = new List<EngineOutcome>();
            var errors = new List<string>();
            foreach (var o in outcomes)
            {
                if (o == null) continue;
                if (o.Results != null && o.Results.Count > 0) succeeded.Add(o);
                else if (!string.IsNullOrEmpty(o.Error)) errors.Add($"{o.Name}：{o.Error}");
            }

            int maxLen = succeeded.Count == 0 ? 0 : succeeded.Max(o => o.Results.Count);
            var merged = new List<AiSearchItem>();
            for (int i = 0; i < maxLen; i++)
                foreach (var o in succeeded)
                    if (o.Results.Count > i) merged.Add(o.Results[i]);

            return (merged, succeeded.Select(o => o.Name).ToList(), errors);
        }

        static async Task<List<AiSearchItem>> SearchWikiAsync(string source, string baseApi, string baseLink, string q, int limit, long deadline)
        {
            try
            {
                string url = $"{baseApi}?action=query&list=search&srsearch={Enc(q)}&format=json&srlimit={limit}";
                string text = await RequestAsync(url, new Dictionary<string, string> { ["Accept"] = "application/json" }, deadline).ConfigureAwait(false);
                JObject json;
                try { json = JObject.Parse(text); } catch { return new List<AiSearchItem>(); }
                var arr = json["query"]?["search"] as JArray;
                List<AiSearchItem> ParseArr(JArray a)
                {
                    var list = new List<AiSearchItem>();
                    if (a == null) return list;
                    foreach (var it in a)
                    {
                        string title = it?["title"]?.Value<string>() ?? "";
                        if (string.IsNullOrEmpty(title)) continue;
                        string href = baseLink + Enc(title.Replace(" ", "_"));
                        list.Add(new AiSearchItem
                        {
                            Title = Clip(title, 120),
                            Url = href,
                            Snippet = Clip(StripTags(it?["snippet"]?.Value<string>() ?? "")),
                            Source = source
                        });
                    }
                    return list;
                }
                var outList = ParseArr(arr);
                if (outList.Count == 0 && !string.IsNullOrWhiteSpace(q))
                {
                    string firstWord = q.Split(' ').FirstOrDefault(w => w.Length > 0) ?? q;
                    string firstCjk = Regex.Match(q, @"[\u4e00-\u9fff]{2,8}")?.Value ?? "";
                    string fallbackQ = firstWord.Length < firstCjk.Length ? firstCjk : firstWord;
                    if (!string.IsNullOrEmpty(fallbackQ) && fallbackQ != q
                        && Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency < deadline - 900)
                    {
                        string url2 = $"{baseApi}?action=query&list=search&srsearch={Enc(fallbackQ)}&format=json&srlimit={limit}";
                        string text2 = await RequestAsync(url2, new Dictionary<string, string> { ["Accept"] = "application/json" }, deadline).ConfigureAwait(false);
                        try { outList = ParseArr(JObject.Parse(text2)["query"]?["search"] as JArray); } catch { }
                    }
                }
                return outList;
            }
            catch { return new List<AiSearchItem>(); }
        }

        static List<AiSearchItem> Dedupe(List<AiSearchItem> list, int limit = 8)
        {
            var seenUrl = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenTitle = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var outList = new List<AiSearchItem>();
            foreach (var item in list)
            {
                if (item == null || string.IsNullOrEmpty(item.Title) || string.IsNullOrEmpty(item.Url)) continue;
                string u = item.Url.TrimEnd('/').ToLowerInvariant();
                string t = item.Title.ToLowerInvariant();
                if (seenUrl.Contains(u) || seenTitle.Contains(t)) continue;
                seenUrl.Add(u);
                seenTitle.Add(t);
                outList.Add(item);
                if (outList.Count >= limit) break;
            }
            return outList;
        }

        public static async Task<AiWebSearchResult> SearchAsync(string query, int limit = 8, int budgetMs = 9000)
        {
            var sw = Stopwatch.StartNew();
            var variants = BuildQueryVariants(query);
            if (variants.Count == 0)
                return new AiWebSearchResult { Ok = false, Error = "搜索内容为空", Query = "", Results = new List<AiSearchItem>() };

            limit = Math.Min(10, Math.Max(3, limit));
            string cacheKey = $"{variants[0]}|{limit}";
            lock (CacheLock)
            {
                if (Cache.TryGetValue(cacheKey, out var cached) && Environment.TickCount64 - cached.Key < CacheTtlMs)
                {
                    return CloneResult(cached.Value, sw.ElapsedMilliseconds, true);
                }
            }

            long startMono = sw.ElapsedMilliseconds;
            long deadline = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency + budgetMs;
            string wq = WikiQuery(query);

            var wikiTask = Task.Run(async () =>
            {
                var tasks = new[]
                {
                    SearchWikiAsync("星露谷中文 Wiki", "https://zh.stardewvalleywiki.com/mediawiki/api.php", "https://zh.stardewvalleywiki.com/", wq, 2, deadline),
                    SearchWikiAsync("BWIKI", "https://wiki.biligame.com/stardewvalley/api.php", "https://wiki.biligame.com/stardewvalley/", wq, 2, deadline),
                    SearchWikiAsync("Stardew Wiki", "https://stardewvalleywiki.com/mediawiki/api.php", "https://stardewvalleywiki.com/", wq, 2, deadline),
                };
                await Task.WhenAny(Task.WhenAll(tasks), Task.Delay((int)Math.Max(1, deadline - (Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency)))).ConfigureAwait(false);
                var items = new List<AiSearchItem>();
                foreach (var t in tasks) if (t.Status == TaskStatus.RanToCompletion && t.Result != null) items.AddRange(t.Result);
                return items;
            });

            var web = await CollectWebResultsAsync(variants[0], limit, deadline, query).ConfigureAwait(false);
            long nowMono = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;
            for (int vi = 1; vi < variants.Count && web.results.Count < Math.Min(4, limit); vi++)
            {
                if (nowMono > deadline - 800) break;
                var extra = await CollectWebResultsAsync(variants[vi], limit, deadline, query).ConfigureAwait(false);
                nowMono = Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;
                if (extra.results.Count > 0)
                {
                    web = (
                        results: web.results.Concat(extra.results).ToList(),
                        engines: web.engines.Concat(extra.engines).Distinct().ToList(),
                        errors: web.errors.Concat(extra.errors).ToList()
                    );
                }
                else
                {
                    web.errors = web.errors.Concat(extra.errors).ToList();
                }
            }
            string webEngineLabel = string.Join(" + ", web.engines);

            List<AiSearchItem> wikiItems = new List<AiSearchItem>();
            try
            {
                long remain = Math.Max(0, deadline - (Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency));
                var done = await Task.WhenAny(wikiTask, Task.Delay((int)Math.Min(remain, 30000))).ConfigureAwait(false);
                if (ReferenceEquals(done, wikiTask)) wikiItems = await wikiTask.ConfigureAwait(false);
            }
            catch { }

            var webRanked = RankByFocus(Dedupe(web.results, limit), query);
            var wikiRanked = RankByFocus(Dedupe(wikiItems, 4), query).Take(2).ToList();
            int keepWeb = Math.Max(1, limit - wikiRanked.Count);
            var mergedInput = webRanked.Take(keepWeb).Concat(wikiRanked).ToList();
            var merged = RankByFocus(Dedupe(mergedInput, limit + 1), query).Take(limit).ToList();

            if (merged.Count > 0)
            {
                var sources = new List<string>();
                if (!string.IsNullOrEmpty(webEngineLabel)) sources.Add(webEngineLabel);
                if (wikiRanked.Count > 0)
                    sources.AddRange(wikiRanked.Select(x => x.Source).Distinct());

                var value = new AiWebSearchResult
                {
                    Ok = true,
                    Query = variants[0],
                    Results = merged,
                    Engine = string.Join(" + ", sources),
                    TookMs = sw.ElapsedMilliseconds,
                    Cached = false,
                };
                lock (CacheLock)
                {
                    if (Cache.Count >= MaxCache)
                    {
                        var oldest = Cache.OrderBy(x => x.Value.Key).First().Key;
                        Cache.Remove(oldest);
                    }
                    Cache[cacheKey] = new KeyValuePair<long, AiWebSearchResult>(Environment.TickCount64, value);
                }
                return CloneResult(value, sw.ElapsedMilliseconds, false);
            }

            string detail = web.errors.Count > 0 ? string.Join("；", web.errors.Take(3)) : "没有找到相关结果";
            return new AiWebSearchResult
            {
                Ok = false,
                Error = $"联网搜索暂时不可用（{detail}）",
                Query = variants[0],
                Results = new List<AiSearchItem>(),
                TookMs = sw.ElapsedMilliseconds
            };
        }

        static AiWebSearchResult CloneResult(AiWebSearchResult src, long tookMs, bool cached)
        {
            return new AiWebSearchResult
            {
                Ok = src.Ok,
                Error = src.Error,
                Query = src.Query,
                Engine = src.Engine,
                Results = src.Results.Select(r => new AiSearchItem { Title = r.Title, Url = r.Url, Snippet = r.Snippet, Source = r.Source }).ToList(),
                TookMs = tookMs,
                Cached = cached
            };
        }

        public static void ClearCache()
        {
            lock (CacheLock) Cache.Clear();
        }
    }
}
