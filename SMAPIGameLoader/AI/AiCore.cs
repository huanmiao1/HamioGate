using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SMAPIGameLoader.Ai
{
    // Pure C# model & logic layer (no Android dependencies) — ported from HarvestGate 1.3.0 src/lib/ai.js.

    public sealed class AiPreset
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string BaseUrl { get; set; }
        public string DefaultModel { get; set; }
        public string[] Models { get; set; }
    }

    public static class AiPresets
    {
        public static readonly AiPreset[] All =
        {
            // 价格/模型名依据 DeepSeek 官方文档（api-docs.deepseek.com，2026-12）：
            // base_url https://api.deepseek.com ；模型 deepseek-flash（DeepSeek-V4.1-Flash-1214）与 deepseek-v4-pro
            new AiPreset
            {
                Id = "deepseek", Label = "DeepSeek",
                BaseUrl = "https://api.deepseek.com",
                DefaultModel = "deepseek-flash",
                Models = new[] { "deepseek-flash", "deepseek-v4-pro" }
            },
            new AiPreset
            {
                Id = "custom", Label = "自定义",
                BaseUrl = "",
                DefaultModel = "",
                Models = new string[0]
            },
        };

        public static AiPreset Find(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

        public static string GuessProvider(string baseUrl)
        {
            string b = (baseUrl ?? "").ToLowerInvariant();
            foreach (var p in All)
            {
                if (p.Id == "custom") continue;
                try
                {
                    string host = new Uri(p.BaseUrl).Host.ToLowerInvariant();
                    if (b.Contains(host)) return p.Id;
                }
                catch { }
            }
            return "custom";
        }
    }

    public sealed class AiProfile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Provider { get; set; } = "custom";
        public string BaseUrl { get; set; } = "";
        public string Model { get; set; } = "";
        public string KeyHint { get; set; } = "";
        public bool HasKey { get; set; }
        public string Thinking { get; set; } = "off";
        public long CreatedAt { get; set; }
        public long UpdatedAt { get; set; }

        [JsonIgnore]
        public string DisplayLabel => string.IsNullOrWhiteSpace(Name) ? (Model ?? "") : Name;
    }

    public sealed class AiUsage
    {
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }
        public int? CacheHitTokens { get; set; }
        public int? CacheMissTokens { get; set; }
        public int? ReasoningTokens { get; set; }
    }

    public sealed class AiChatMessage
    {
        public string Role { get; set; } = "user";
        public string Content { get; set; } = "";

        public AiChatMessage(string role, string content)
        {
            Role = role;
            Content = content;
        }
    }

    public sealed class AiChatResult
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
        public int Status { get; set; }
        public string Error { get; set; } = "";
        public bool Aborted { get; set; }
        public string Content { get; set; } = "";
        public AiUsage Usage { get; set; }
        public string FinishReason { get; set; } = "";
        public int ReasoningChars { get; set; }
        public string Model { get; set; } = "";
        public long ElapsedMs { get; set; }
    }

    public sealed class AiTestResult
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
        public string Reply { get; set; } = "";
        public string Error { get; set; } = "";
        public long LatencyMs { get; set; }
        public string Model { get; set; } = "";
    }

    public sealed class AiSearchItem
    {
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        public string Snippet { get; set; } = "";
        public string Source { get; set; } = "";
    }

    public sealed class AiSearchState
    {
        public string State { get; set; } = "searching"; // searching | done | fail
        public string Query { get; set; } = "";
        public string Engine { get; set; } = "";
        public string Error { get; set; } = "";
        public List<AiSearchItem> Results { get; set; } = new List<AiSearchItem>();
        public bool Cached { get; set; }
        public long TookMs { get; set; }
    }

    // Structured local rule report — rendered natively on Android and serializable into chat history.
    public sealed class AiLocalModLink
    {
        public string Folder { get; set; } = "";
        public string Name { get; set; } = "";
        public int NexusId { get; set; }
    }

    public sealed class AiLocalMissingRow
    {
        public string Name { get; set; } = "";
        public string NexusId { get; set; } = "";
        public string UniqueId { get; set; } = "";
        public string MinVersion { get; set; } = "";
        public string DisabledNote { get; set; } = "";
        public List<AiLocalModLink> Mods { get; set; } = new List<AiLocalModLink>();
    }

    public sealed class AiLocalIssueRow
    {
        public string Folder { get; set; } = "";
        public string Name { get; set; } = "";
        public string Problem { get; set; } = "";
    }

    public sealed class AiLocalSection
    {
        public string Type { get; set; } = ""; // missing | issues | overview
        public bool Available { get; set; } = true;
        public List<AiLocalMissingRow> MissingRows { get; set; } = new List<AiLocalMissingRow>();
        public List<AiLocalIssueRow> Broken { get; set; } = new List<AiLocalIssueRow>();
        public List<AiLocalIssueRow> Dups { get; set; } = new List<AiLocalIssueRow>();
        public List<string> ExtraNotes { get; set; } = new List<string>();
        public int Total { get; set; }
        public int Enabled { get; set; }
        public int Disabled { get; set; }
        public int BrokenCount { get; set; }
        public int MissingCount { get; set; }
    }

    public sealed class AiLocalReport
    {
        public List<AiLocalSection> Sections { get; set; } = new List<AiLocalSection>();

        public string ToPlainText()
        {
            var sb = new StringBuilder();
            foreach (var s in Sections)
            {
                if (s.Type == "missing")
                {
                    sb.AppendLine("【本地检查 · 缺失前置】");
                    if (!s.Available) sb.AppendLine("没有读取到模组目录。");
                    else if (s.MissingRows.Count == 0) sb.AppendLine("没有发现缺失的前置依赖，当前启用的模组依赖齐全。");
                    else
                    {
                        foreach (var r in s.MissingRows)
                        {
                            string tags = (string.IsNullOrEmpty(r.NexusId) ? "" : $"（Nexus {r.NexusId}）")
                                + (string.IsNullOrEmpty(r.UniqueId) ? "" : $"（{r.UniqueId}）")
                                + (string.IsNullOrEmpty(r.MinVersion) ? "" : $"（需要 v{r.MinVersion}+）")
                                + r.DisabledNote;
                            sb.AppendLine($"- {r.Name}{tags} ← 需要它的模组：{string.Join("、", r.Mods.Select(m => m.Name))}");
                        }
                    }
                }
                else if (s.Type == "issues")
                {
                    sb.AppendLine("【本地检查 · 异常与重复】");
                    if (s.Broken.Count + s.Dups.Count + s.ExtraNotes.Count == 0)
                        sb.AppendLine("没有发现 manifest 异常、重复 UniqueID 或无法识别的文件夹。");
                    foreach (var b in s.Broken) sb.AppendLine($"- {b.Name}：manifest.json 无法解析：{b.Problem}");
                    foreach (var d in s.Dups) sb.AppendLine($"- {d.Name}：{d.Problem}");
                    foreach (var n in s.ExtraNotes) sb.AppendLine("· " + n);
                }
                else if (s.Type == "overview")
                {
                    sb.AppendLine("【本地检查 · 模组概览】");
                    sb.AppendLine($"全部 {s.Total} · 已启用 {s.Enabled} · 已停用 {s.Disabled} · manifest 异常 {s.BrokenCount} · 缺失前置种类 {s.MissingCount}");
                }
                sb.AppendLine();
            }
            return sb.ToString().Trim();
        }
    }

    // Persisted chat turn in HamioGate AI history.
    public sealed class AiChatTurn
    {
        public string Role { get; set; } = "user"; // user | assistant
        public string Content { get; set; } = "";
        public string ApiContent { get; set; } = "";
        public AiLocalReport Local { get; set; }
        public AiSearchState Search { get; set; }
        public string Model { get; set; } = "";
        public AiUsage Usage { get; set; }
        public int ReasoningChars { get; set; }
        public long ElapsedMs { get; set; }
        public string Error { get; set; } = "";
        public string ErrorCode { get; set; } = "";
        public bool Aborted { get; set; }
        public bool LocalOnlyReply { get; set; }
        public long Ts { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    public static class AiLogic
    {
        public const int MaxProfiles = 24;
        public const int ChatTimeoutMs = 90000;
        public const int TestTimeoutMs = 30000;
        public const int DefaultChatMaxTokens = 4096;
        public const int MaxMessageChars = 60000;

        public static readonly string[] ThinkingModes = { "off", "low", "high", "max" };

        public static int FirstContentTimeoutMs(string mode)
        {
            switch (NormalizeThinking(mode))
            {
                case "low": return 60000;
                case "high": return 90000;
                case "max": return 150000;
                default: return 45000;
            }
        }

        public static string CleanStr(string value, int max = 400)
        {
            string s = (value ?? "").Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        public static string SanitizeBaseUrl(string value)
        {
            string url = Regex.Replace(value ?? "", @"\s+", "");
            url = CleanStr(url, 400);
            while (url.EndsWith("/", StringComparison.Ordinal)) url = url.Substring(0, url.Length - 1);
            // Users often paste the full endpoint .../v1/chat/completions into BaseUrl.
            while (Regex.IsMatch(url, @"/chat/completions$", RegexOptions.IgnoreCase))
            {
                url = Regex.Replace(url, @"/chat/completions$", "", RegexOptions.IgnoreCase);
                while (url.EndsWith("/", StringComparison.Ordinal)) url = url.Substring(0, url.Length - 1);
            }
            return url;
        }

        // Candidate /chat/completions URLs in priority order.
        public static List<string> BuildEndpointCandidates(string baseUrl)
        {
            string clean = SanitizeBaseUrl(baseUrl);
            var list = new List<string>();
            if (string.IsNullOrEmpty(clean)) return list;
            string primary = clean + "/chat/completions";
            list.Add(primary);

            string path = "";
            try { path = new Uri(clean).AbsolutePath ?? ""; } catch { path = ""; }
            path = path.TrimEnd('/');
            bool hasVersionTail = Regex.IsMatch(path, @"/v\d+[a-z0-9._-]*$", RegexOptions.IgnoreCase);
            if (!hasVersionTail)
            {
                string v1 = clean + "/v1/chat/completions";
                if (!list.Contains(v1, StringComparer.OrdinalIgnoreCase)) list.Add(v1);
            }
            return list;
        }

        public static string ValidateFields(string baseUrl, string model)
        {
            if (!Regex.IsMatch(baseUrl ?? "", @"^https?://[^\s/]+", RegexOptions.IgnoreCase))
                return "接口地址需要以 http:// 或 https:// 开头";
            if (string.IsNullOrWhiteSpace(model))
                return "请填写模型名称";
            return "";
        }

        public static string NormalizeThinking(string value)
        {
            string v = CleanStr(value, 10).ToLowerInvariant();
            return Array.IndexOf(ThinkingModes, v) >= 0 ? v : "off";
        }

        public static string ThinkingLabel(string mode)
        {
            switch (NormalizeThinking(mode))
            {
                case "low": return "轻度思考";
                case "high": return "深度思考";
                case "max": return "最高思考";
                default: return "关闭思考";
            }
        }

        public static string MakeKeyHint(string rawKey)
        {
            string k = (rawKey ?? "").Trim();
            if (string.IsNullOrEmpty(k)) return "";
            if (k.Length <= 8) return k.Substring(0, Math.Min(2, k.Length)) + "••••";
            return k.Substring(0, 3) + "••••" + k.Substring(k.Length - 4, 4);
        }

        static string HostOfUrl(string baseUrl)
        {
            try { return new Uri(baseUrl).Host.ToLowerInvariant(); }
            catch { return ""; }
        }

        public static JObject BuildThinkingParams(string baseUrl, string model, string mode)
        {
            string m = NormalizeThinking(mode);
            bool enabled = m != "off";
            string host = HostOfUrl(baseUrl);
            string modelName = (model ?? "").ToLowerInvariant();
            string effort = m == "low" ? "low" : (m == "max" ? "max" : "high");

            if (Regex.IsMatch(host, @"(^|\.)deepseek\.com$", RegexOptions.IgnoreCase))
            {
                // DeepSeek 官方文档（2026-12）：默认思考开启；关闭用 thinking.type=disabled；
                // 开启时 reasoning_effort 仅 high / max 两档（low、medium 会被服务端映射为 high）。
                if (enabled)
                    return new JObject
                    {
                        ["thinking"] = new JObject { ["type"] = "enabled" },
                        ["reasoning_effort"] = m == "max" ? "max" : "high"
                    };
                return new JObject { ["thinking"] = new JObject { ["type"] = "disabled" } };
            }
            if (Regex.IsMatch(host, @"(^|\.)bigmodel\.cn$", RegexOptions.IgnoreCase)
                || Regex.IsMatch(host, @"(^|\.)moonshot\.cn$", RegexOptions.IgnoreCase))
            {
                return new JObject { ["thinking"] = new JObject { ["type"] = enabled ? "enabled" : "disabled" } };
            }
            if (Regex.IsMatch(host, @"(^|\.)dashscope\.aliyuncs\.com$", RegexOptions.IgnoreCase)
                || Regex.IsMatch(host, @"(^|\.)siliconflow\.(cn|com)$", RegexOptions.IgnoreCase))
            {
                var o = new JObject { ["enable_thinking"] = enabled };
                if (enabled) o["thinking_budget"] = m == "max" ? 16384 : (m == "high" ? 8192 : 2048);
                return o;
            }
            if (Regex.IsMatch(host, @"(^|\.)openrouter\.ai$", RegexOptions.IgnoreCase))
            {
                return new JObject
                {
                    ["reasoning"] = new JObject { ["effort"] = enabled ? (m == "max" ? "xhigh" : effort) : "none" }
                };
            }
            if (Regex.IsMatch(host, @"(^|\.)api\.openai\.com$", RegexOptions.IgnoreCase))
            {
                if (!enabled) return null;
                return new JObject { ["reasoning_effort"] = effort == "max" ? "high" : effort };
            }

            bool looksReasoning = Regex.IsMatch(modelName,
                @"reasoner|reasoning|thinking|qwq|deepseek[-_/]?r1|(^|[-_/])r1([-_/]|$)|(^|[-_/])o[134](-|$)|k2[-_]thinking|deepseek[-_/]?v4|glm[-_/]?(?:4\.[5-9]|[5-9])|qwen3",
                RegexOptions.IgnoreCase);
            if (!looksReasoning || !enabled) return null;
            return new JObject { ["reasoning_effort"] = effort == "max" ? "high" : effort };
        }

        public static List<AiChatMessage> NormalizeMessages(IEnumerable<AiChatMessage> messages)
        {
            var list = new List<AiChatMessage>();
            if (messages == null) return list;
            foreach (var item in messages.Where(x => x != null).TakeLast(60))
            {
                string role = item.Role == "system" || item.Role == "assistant" ? item.Role : "user";
                string content = (item.Content ?? "").Trim();
                string full = item.Content ?? "";
                if (full.Length > MaxMessageChars) full = full.Substring(0, MaxMessageChars);
                if (string.IsNullOrWhiteSpace(content)) continue;
                list.Add(new AiChatMessage(role, full));
            }
            return list;
        }

        public static List<JObject> BuildCandidateBodies(
            string baseUrl, string model, List<AiChatMessage> messages,
            bool stream, double temperature, int maxTokens, string thinkingMode)
        {
            var baseBody = new JObject
            {
                ["model"] = model,
                ["messages"] = new JArray(messages.Select(m => new JObject { ["role"] = m.Role, ["content"] = m.Content })),
                ["stream"] = stream,
                ["temperature"] = temperature,
                ["max_tokens"] = Math.Max(1, maxTokens)
            };
            var thinkingParams = BuildThinkingParams(baseUrl, model, thinkingMode);
            JObject streamOptions = stream ? new JObject { ["stream_options"] = new JObject { ["include_usage"] = true } } : null;

            var candidateBodies = new List<JObject>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void PushCandidate(JObject extra1, JObject extra2)
            {
                var body = (JObject)baseBody.DeepClone();
                foreach (var src in new[] { extra1, extra2 })
                {
                    if (src == null) continue;
                    foreach (var p in src.Properties()) body[p.Name] = p.Value?.DeepClone();
                }
                string key = body.ToString(Formatting.None);
                if (seen.Add(key)) candidateBodies.Add(body);
            }

            PushCandidate(thinkingParams, streamOptions);
            PushCandidate(null, streamOptions);
            PushCandidate(thinkingParams, null);
            PushCandidate(null, null);

            // Last-resort minimal body without temperature/max_tokens for picky gateways.
            var minimal = new JObject
            {
                ["model"] = model,
                ["messages"] = new JArray(messages.Select(m => new JObject { ["role"] = m.Role, ["content"] = m.Content })),
                ["stream"] = stream
            };
            if (seen.Add(minimal.ToString(Formatting.None))) candidateBodies.Add(minimal);
            return candidateBodies;
        }

        public static string HttpErrorCode(int status)
        {
            if (status == 401 || status == 403) return "auth";
            if (status == 429) return "rate";
            if (status == 402) return "quota";
            if (status == 404) return "not_found";
            if (status == 400) return "bad_request";
            if (status >= 500) return "server";
            return "http";
        }

        public static string DescribeHttpError(int status, string detail, string baseUrl = null, string model = null, string extraHint = null)
        {
            string cleanDetail = CleanStr(detail, 280);
            string tail = string.IsNullOrEmpty(cleanDetail) ? "" : " · " + cleanDetail;
            string head;
            if (status == 401 || status == 403) head = $"API Key 无效或没有权限（{status}{tail}）";
            else if (status == 429) head = $"请求过于频繁或额度不足（429{tail}）";
            else if (status == 402) head = $"账户余额或额度不足（402{tail}）";
            else if (status == 404) head = $"接口地址或模型名称不对（HTTP 404{tail}）";
            else if (status == 405) head = $"接口路径不支持 POST（HTTP 405{tail}）";
            else if (status == 400) head = $"请求被拒绝（HTTP 400{tail}）";
            else if (status == 422) head = $"参数校验未通过（HTTP 422{tail}）";
            else if (status >= 500) head = $"模型服务暂时不可用（HTTP {status}{tail}）";
            else head = $"模型服务返回错误（HTTP {status}{tail}）";

            var sb = new StringBuilder(head);
            if (!string.IsNullOrWhiteSpace(model) || !string.IsNullOrWhiteSpace(baseUrl))
            {
                string host = baseUrl ?? "";
                try { host = new Uri(baseUrl).Authority; } catch { }
                sb.Append("\n当前模型：").Append(model ?? "");
                if (!string.IsNullOrEmpty(host)) sb.Append("  |  接口域名：").Append(host);
            }
            if (!string.IsNullOrWhiteSpace(extraHint)) sb.Append("\n").Append(extraHint);
            return sb.ToString();
        }

        public static string ClassifyErrorCode(int status, string message)
        {
            if (status == 401 || status == 403) return "auth";
            if (status == 402) return "quota";
            if (status == 429) return "rate";
            if (status == 404) return "not_found";
            if (status == 400 || status == 422) return "bad_request";
            if (status >= 500) return "server";
            string m = message ?? "";
            if (Regex.IsMatch(m, @"401|403|invalid_api_key|invalid.{0,12}(key|token)|incorrect.{0,12}key|unauthorized|forbidden|authentication|无效.{0,6}(密钥|令牌|Key)|鉴权失败|无权限", RegexOptions.IgnoreCase))
                return "auth";
            if (Regex.IsMatch(m, @"insufficient_quota|insufficient.{0,12}(quota|balance)|quota.{0,12}exceed|余额不足|额度不足|欠费", RegexOptions.IgnoreCase))
                return "quota";
            if (Regex.IsMatch(m, @"429|rate.{0,4}limit|too many requests|请求过于频繁|限流|负载已饱和", RegexOptions.IgnoreCase))
                return "rate";
            if (Regex.IsMatch(m, @"model_not_found|not_found|does not exist|model.{0,80}(not.?found|does not exist|not exist|unknown)|no such model|invalid.{0,10}model|\b404\b|模型.{0,10}(不存在|未找到|不支持|未开通)|渠道不存在", RegexOptions.IgnoreCase))
                return "not_found";
            if (Regex.IsMatch(m, @"400|parameter|invalid.{0,20}(param|argument|request)|参数", RegexOptions.IgnoreCase))
                return "bad_request";
            return "stream_error";
        }

        // Extract error payload returned inside HTTP-200 SSE or JSON responses by OpenAI-compatible relays.
        public static string ExtractRelayError(JToken json, out int status)
        {
            status = 0;
            if (!(json is JObject jo)) return null;

            string msg = null;
            var err = jo["error"];
            if (err != null && err.Type != JTokenType.Null)
            {
                if (err.Type == JTokenType.String) msg = err.Value<string>();
                else if (err is JObject eo)
                {
                    string codeStr = eo.Value<string>("code") ?? "";
                    msg = eo.Value<string>("message") ?? eo.Value<string>("msg") ?? (codeStr.Length > 0 ? codeStr : eo.ToString(Formatting.None));
                    int.TryParse(codeStr, out int ec);
                    if (ec != 0) status = ec;
                    else if (codeStr.Length > 0 && msg != null && !msg.Contains(codeStr, StringComparison.OrdinalIgnoreCase))
                        msg = msg + " [" + codeStr + "]";
                }
            }

            if (string.IsNullOrWhiteSpace(msg))
            {
                bool failedFlag = jo.Value<bool?>("success") == false;
                int? codeNum = null;
                var codeTok = jo["code"];
                if (codeTok != null && (codeTok.Type == JTokenType.Integer)) codeNum = codeTok.Value<int>();
                else if (codeTok != null && int.TryParse(codeTok.ToString(), out int parsedCode)) codeNum = parsedCode;
                bool codeFailed = codeNum.HasValue && codeNum.Value != 0 && codeNum.Value != 200 && jo["choices"] == null;
                if (failedFlag || codeFailed)
                {
                    msg = jo.Value<string>("message") ?? jo.Value<string>("msg");
                    if (codeNum.HasValue && codeNum.Value >= 100 && codeNum.Value <= 599) status = codeNum.Value;
                }
            }

            if (string.IsNullOrWhiteSpace(msg)) return null;
            if (status == 0)
            {
                int.TryParse(jo["status"]?.ToString() ?? "", out int st);
                if (st >= 100 && st <= 599) status = st;
            }
            msg = Regex.Replace(msg, @"\s+", " ").Trim();
            return CleanStr(msg, 300);
        }

        public static string DescribeStreamError(string detail, int status, string model, string baseUrl)
        {
            string code = ClassifyErrorCode(status, detail);
            string prefix;
            switch (code)
            {
                case "auth": prefix = "接口拒绝了 API Key（鉴权失败）"; break;
                case "quota": prefix = "账户额度不足或余额不够"; break;
                case "rate": prefix = "请求触发限流或并发过高"; break;
                case "not_found": prefix = "模型名称在该渠道不存在或未开通"; break;
                case "bad_request": prefix = "接口拒绝了请求参数"; break;
                case "server": prefix = "模型上游服务暂时异常"; break;
                default: prefix = "接口在响应流中返回了错误"; break;
            }
            string statusText = status > 0 ? $"（HTTP {status}）" : "";
            var sb = new StringBuilder(prefix).Append(statusText).Append("：").Append(CleanStr(detail, 260));
            if (!string.IsNullOrWhiteSpace(model)) sb.Append("\n当前模型：").Append(model);
            return sb.ToString();
        }

        public static string ExtractErrorDetail(string errorBody)
        {
            string detail = "";
            try
            {
                var parsed = JObject.Parse(errorBody ?? "");
                var errObj = parsed["error"];
                if (errObj is JValue jv && jv.Type == JTokenType.String) detail = jv.Value<string>();
                else if (errObj is JObject jo)
                {
                    detail = jo.Value<string>("message") ?? jo.Value<string>("code") ?? "";
                }
                if (string.IsNullOrEmpty(detail)) detail = parsed.Value<string>("message") ?? "";
            }
            catch
            {
                detail = errorBody ?? "";
            }
            detail = CleanStr(detail, 300);
            return Regex.Replace(detail, @"\s+", " ");
        }

        public static AiUsage NormalizeUsage(JToken usage)
        {
            if (!(usage is JObject u)) return null;
            double? total = ToNum(u["total_tokens"]);
            double? prompt = ToNum(u["prompt_tokens"]);
            double? completion = ToNum(u["completion_tokens"]);
            if (!total.HasValue && !prompt.HasValue && !completion.HasValue) return null;

            var res = new AiUsage
            {
                TotalTokens = (int)Math.Round(total ?? 0),
                PromptTokens = (int)Math.Round(prompt ?? 0),
                CompletionTokens = (int)Math.Round(completion ?? 0),
            };
            double? hit = ToNum(u["prompt_cache_hit_tokens"]);
            if (!hit.HasValue) hit = ToNum(u["prompt_tokens_details"]?["cached_tokens"]);
            double? miss = ToNum(u["prompt_cache_miss_tokens"]);
            if (!miss.HasValue && hit.HasValue && prompt.HasValue) miss = Math.Max(0, prompt.Value - hit.Value);
            if (hit.HasValue) res.CacheHitTokens = (int)Math.Round(hit.Value);
            if (miss.HasValue) res.CacheMissTokens = (int)Math.Round(miss.Value);
            double? rt = ToNum(u["completion_tokens_details"]?["reasoning_tokens"]);
            if (rt.HasValue) res.ReasoningTokens = (int)Math.Round(rt.Value);
            return res;
        }

        static double? ToNum(JToken t)
        {
            if (t == null) return null;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float)
                return t.Value<double>();
            if (t.Type == JTokenType.String && double.TryParse(t.Value<string>(), NumberStyles.Any, CultureInfo.InvariantCulture, out double v))
                return v;
            return null;
        }

        public static string ContentToText(JToken value)
        {
            if (value == null) return "";
            if (value.Type == JTokenType.String) return value.Value<string>() ?? "";
            if (value is JArray arr)
            {
                var sb = new StringBuilder();
                foreach (var part in arr)
                {
                    if (part.Type == JTokenType.String) sb.Append(part.Value<string>());
                    else if (part is JObject po)
                    {
                        string tx = po.Value<string>("text");
                        if (!string.IsNullOrEmpty(tx)) sb.Append(tx);
                        else
                        {
                            string ct = po.Value<string>("content");
                            if (!string.IsNullOrEmpty(ct)) sb.Append(ct);
                        }
                    }
                }
                return sb.ToString();
            }
            return "";
        }

        public static string ExtractReasoning(JToken container)
        {
            if (!(container is JObject jo)) return "";
            JToken v = jo["reasoning_content"] ?? jo["reasoning"];
            if (v == null) return "";
            if (v.Type == JTokenType.String) return v.Value<string>() ?? "";
            if (v is JArray) return ContentToText(v);
            return "";
        }

        public static string DescribeErrorForUi(AiChatResult res)
        {
            string code = res?.Code ?? "";
            string msg = string.IsNullOrWhiteSpace(res?.Error) ? "AI 请求失败" : res.Error;
            if (code == "no_key") return "当前模型没有可用的 API Key，请在模型设置里补上。";
            if (code == "disabled") return "AI 助手已关闭。";
            return msg;
        }

        public static string ReplyLanguageName(string langCode)
        {
            switch ((langCode ?? "").ToLowerInvariant())
            {
                case "zh-hant-hk":
                case "zh-hant-tw":
                case "zh-hant": return "繁體中文";
                case "en": return "English";
                case "ja": return "日本語";
                case "ko": return "한국어";
                case "es": return "Español";
                case "th": return "ไทย";
                default: return "简体中文";
            }
        }
    }
}
