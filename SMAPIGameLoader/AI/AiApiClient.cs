using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    // OpenAI-compatible chat completion client with provider-specific thinking params,
    // 400/422 candidate-body fallback, SSE streaming, and thinking/idle timeouts.
    // Pure C# (no Android APIs) so it can also run unit tests on desktop .NET.
    public static class AiApiClient
    {
        static readonly Lazy<HttpClient> HttpClientLazy = new Lazy<HttpClient>(() =>
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true,
                MaxConnectionsPerServer = 8,
            };
            return new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        });

        static HttpClient Http => HttpClientLazy.Value;

        static readonly ConcurrentDictionary<string, CancellationTokenSource> Requests =
            new ConcurrentDictionary<string, CancellationTokenSource>(StringComparer.Ordinal);

        public static bool AbortRequest(string requestId)
        {
            if (string.IsNullOrEmpty(requestId)) return false;
            if (Requests.TryGetValue(requestId, out var cts))
            {
                try { cts.Cancel(); } catch { }
                return true;
            }
            return false;
        }

        public static void AbortAll()
        {
            foreach (var kv in Requests.ToArray())
            {
                try { kv.Value.Cancel(); } catch { }
            }
            Requests.Clear();
        }

        public sealed class ChatOptions
        {
            public string RequestId { get; set; } = "";
            public List<AiChatMessage> Messages { get; set; } = new List<AiChatMessage>();
            public bool Stream { get; set; } = true;
            public double Temperature { get; set; } = 0.3;
            public int? MaxTokens { get; set; }
            public int? TimeoutMs { get; set; }
            public int? FirstContentTimeoutMs { get; set; }
            public string ThinkingOverride { get; set; } = null;
            public Action<string> OnDelta { get; set; }
            public Action<string> OnReasoning { get; set; }
        }

        public static async Task<AiChatResult> ChatAsync(
            AiProfile profile, string apiKey, ChatOptions options, CancellationToken userToken)
        {
            var started = Stopwatch.StartNew();
            apiKey = (apiKey ?? "").Trim();
            if (string.IsNullOrEmpty(apiKey))
                return new AiChatResult { Ok = false, Code = "no_key", Error = "这个模型还没有填写 API Key" };

            profile = profile ?? new AiProfile();
            string baseUrl = AiLogic.SanitizeBaseUrl(profile.BaseUrl);
            string invalid = AiLogic.ValidateFields(baseUrl, profile.Model);
            if (!string.IsNullOrEmpty(invalid))
                return new AiChatResult { Ok = false, Code = "config", Error = invalid };

            var urlCandidates = AiLogic.BuildEndpointCandidates(baseUrl);
            if (urlCandidates.Count == 0)
                return new AiChatResult { Ok = false, Code = "config", Error = "接口地址无效，请检查 BaseUrl" };

            options = options ?? new ChatOptions();
            var messages = AiLogic.NormalizeMessages(options.Messages);
            if (messages.Count == 0)
                return new AiChatResult { Ok = false, Code = "empty", Error = "没有要发送的内容" };

            string thinkingMode = AiLogic.NormalizeThinking(options.ThinkingOverride ?? profile.Thinking);
            int defaultMax = thinkingMode == "off" ? AiLogic.DefaultChatMaxTokens
                : thinkingMode == "low" ? 8192
                : thinkingMode == "high" ? 12288 : 16384;
            int maxTokens = options.MaxTokens.HasValue && options.MaxTokens.Value > 0 ? options.MaxTokens.Value : defaultMax;

            var candidateBodies = AiLogic.BuildCandidateBodies(
                baseUrl, profile.Model, messages, options.Stream, options.Temperature, maxTokens, thinkingMode);

            int timeoutMs = options.TimeoutMs.HasValue && options.TimeoutMs.Value > 0
                ? options.TimeoutMs.Value : AiLogic.ChatTimeoutMs;
            int firstContentTimeoutMs = options.FirstContentTimeoutMs.HasValue && options.FirstContentTimeoutMs.Value > 0
                ? options.FirstContentTimeoutMs.Value : AiLogic.FirstContentTimeoutMs(thinkingMode);

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(userToken);
            if (userToken.IsCancellationRequested) linkedCts.Cancel();
            if (!string.IsNullOrEmpty(options.RequestId)) Requests[options.RequestId] = linkedCts;

            Timer idleTimer = null;
            Timer firstTimer = null;
            int timedOut = 0, firstTimedOut = 0;
            Stream currentStream = null;

            void SafeCancelStream()
            {
                try { linkedCts.Cancel(); } catch { }
                try { currentStream?.Dispose(); } catch { }
            }

            void ArmIdleTimer()
            {
                try { idleTimer?.Change(timeoutMs, System.Threading.Timeout.Infinite); } catch { }
            }

            idleTimer = new Timer(_ =>
            {
                Interlocked.Exchange(ref timedOut, 1);
                SafeCancelStream();
            }, null, timeoutMs, System.Threading.Timeout.Infinite);

            firstTimer = new Timer(_ =>
            {
                Interlocked.Exchange(ref firstTimedOut, 1);
                SafeCancelStream();
            }, null, firstContentTimeoutMs, System.Threading.Timeout.Infinite);

            string full = "";
            string reasoning = "";
            AiUsage usage = null;
            string finish = "";
            bool sawContent = false;
            bool completed = false;
            HttpResponseMessage response = null;
            string streamError = "";
            int streamErrorStatus = 0;
            string plainRawSnippet = "";

            void HandleContent(string piece)
            {
                if (string.IsNullOrEmpty(piece)) return;
                if (!sawContent)
                {
                    sawContent = true;
                    try { firstTimer?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite); } catch { }
                }
                full += piece;
                options.OnDelta?.Invoke(piece);
            }

            void HandleReasoning(string piece)
            {
                if (string.IsNullOrEmpty(piece)) return;
                reasoning += piece;
                options.OnReasoning?.Invoke(piece);
                // Reasoning chunks prove the stream is alive; keep idle timer alive and don't trip first-content timer forever.
            }

            void MergeUsage(JToken uTok)
            {
                var next = AiLogic.NormalizeUsage(uTok);
                if (next == null) return;
                if (usage == null) { usage = next; return; }
                if (next.TotalTokens != 0 || usage.TotalTokens == 0) usage.TotalTokens = next.TotalTokens;
                if (next.PromptTokens != 0 || usage.PromptTokens == 0) usage.PromptTokens = next.PromptTokens;
                if (next.CompletionTokens != 0 || usage.CompletionTokens == 0) usage.CompletionTokens = next.CompletionTokens;
                if (next.CacheHitTokens.HasValue) usage.CacheHitTokens = next.CacheHitTokens;
                if (next.CacheMissTokens.HasValue) usage.CacheMissTokens = next.CacheMissTokens;
                if (next.ReasoningTokens.HasValue) usage.ReasoningTokens = next.ReasoningTokens;
            }

            void ProcessSseData(string data)
            {
                JObject json;
                try { json = JObject.Parse(data); } catch { return; }
                if (json == null) return;

                if (string.IsNullOrEmpty(streamError))
                {
                    string relayErr = AiLogic.ExtractRelayError(json, out int rStatus);
                    if (!string.IsNullOrEmpty(relayErr))
                    {
                        streamError = relayErr;
                        streamErrorStatus = rStatus;
                    }
                }

                if (json["usage"] != null && json["usage"].Type != JTokenType.Null) MergeUsage(json["usage"]);
                var choice = json["choices"] as JArray;
                var first = choice != null && choice.Count > 0 ? choice[0] as JObject : null;
                if (first == null) return;
                string fr = first.Value<string>("finish_reason");
                if (!string.IsNullOrEmpty(fr)) finish = fr;
                var delta = first["delta"] as JObject ?? first["message"] as JObject ?? new JObject();
                HandleReasoning(AiLogic.ExtractReasoning(delta));
                HandleContent(AiLogic.ContentToText(delta["content"]));
                if (string.IsNullOrEmpty(AiLogic.ContentToText(delta["content"])))
                {
                    string refusal = delta.Value<string>("refusal");
                    if (!string.IsNullOrEmpty(refusal)) HandleContent(refusal);
                    else
                    {
                        string legacyText = first.Value<string>("text");
                        if (!string.IsNullOrEmpty(legacyText)) HandleContent(legacyText);
                    }
                }
            }

            void ProcessSseLine(string rawLine)
            {
                string line = (rawLine ?? "").Trim().TrimStart('\uFEFF');
                if (line.Length == 0 || line.StartsWith(":", StringComparison.Ordinal)) return;
                if (line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    string data = line.Substring(5).Trim();
                    if (data.Length == 0) return;
                    if (data == "[DONE]" || data.Equals("[done]", StringComparison.OrdinalIgnoreCase)) { completed = true; return; }
                    ProcessSseData(data);
                    return;
                }
                // Some relays emit bare JSON error payloads inside an SSE stream without "data:" prefix.
                if (line.StartsWith("{", StringComparison.Ordinal) && !completed)
                {
                    ProcessSseData(line);
                }
            }

            try
            {
                int status = 0;
                string errorText = "";
                string currentUrl = urlCandidates[0];
                var attemptedUrls = new List<string>();
                bool succeededHttp = false;

                for (int ui = 0; ui < urlCandidates.Count; ui++)
                {
                    currentUrl = urlCandidates[ui];
                    attemptedUrls.Add(currentUrl);
                    bool urlRouteMiss = false;

                    for (int attempt = 0; attempt < candidateBodies.Count; attempt++)
                    {
                        if (userToken.IsCancellationRequested || linkedCts.IsCancellationRequested)
                            throw new OperationCanceledException(linkedCts.Token);

                        ArmIdleTimer();
                        try { firstTimer?.Change(firstContentTimeoutMs, System.Threading.Timeout.Infinite); } catch { }

                        using var req = new HttpRequestMessage(HttpMethod.Post, currentUrl);
                        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
                        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
                        if (currentUrl.IndexOf("openrouter.ai", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            req.Headers.TryAddWithoutValidation("HTTP-Referer", "https://hamiogate.local");
                            req.Headers.TryAddWithoutValidation("X-Title", "HamioGate");
                        }
                        req.Content = new StringContent(candidateBodies[attempt].ToString(Formatting.None), Encoding.UTF8, "application/json");

                        try { response?.Dispose(); } catch { }
                        response = null;
                        response = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token).ConfigureAwait(false);
                        status = (int)response.StatusCode;
                        string respMedia = (response.Content?.Headers?.ContentType?.MediaType ?? "").ToLowerInvariant();

                        if (response.IsSuccessStatusCode && !respMedia.Contains("text/html"))
                        {
                            succeededHttp = true;
                            break;
                        }

                        try { errorText = await response.Content.ReadAsStringAsync(linkedCts.Token).ConfigureAwait(false); }
                        catch { errorText = ""; }

                        // HTML landing page returned with HTTP 200 usually means BaseUrl missed /v1.
                        if (response.IsSuccessStatusCode && respMedia.Contains("text/html"))
                        {
                            status = 200;
                            urlRouteMiss = true;
                            errorText = "接口返回了网页 HTML 而不是模型数据（通常是 BaseUrl 路径不对或缺少 /v1）";
                            break;
                        }

                        if (status == 404 || status == 405)
                        {
                            urlRouteMiss = true;
                            break;
                        }

                        bool bodyRetryable = (status == 400 || status == 422) && attempt < candidateBodies.Count - 1;
                        if (!bodyRetryable) break;
                    }

                    if (succeededHttp || !urlRouteMiss) break;
                    if (ui + 1 >= urlCandidates.Count) break;
                }

                if (!succeededHttp || response == null)
                {
                    string detail = AiLogic.ExtractErrorDetail(errorText);
                    if (status == 200 && !string.IsNullOrEmpty(errorText) && errorText.Contains("网页 HTML"))
                        detail = errorText;
                    string extraHint = "";
                    if (status == 404)
                    {
                        if (attemptedUrls.Count > 1)
                        {
                            var paths = attemptedUrls.Select(u => { try { return new Uri(u).AbsolutePath; } catch { return u; } }).ToList();
                            extraHint = "已尝试路径：" + string.Join("、", paths) + "。请核对渠道要求的 BaseUrl 与模型名。";
                        }
                        else
                        {
                            extraHint = "提示：BaseUrl 粘贴完整 .../chat/completions 也可以，请检查是否漏写或错写 /v1，以及模型名是否与渠道后台完全一致。";
                        }
                    }
                    return new AiChatResult
                    {
                        Ok = false,
                        Code = AiLogic.HttpErrorCode(status),
                        Status = status,
                        Error = AiLogic.DescribeHttpError(status, detail, currentUrl, profile.Model, extraHint),
                        ElapsedMs = started.ElapsedMilliseconds
                    };
                }

                string mediaType = (response.Content?.Headers?.ContentType?.MediaType ?? "").ToLowerInvariant();
                bool headerSaysSse = mediaType.Contains("text/event-stream");

                using (var rawStream = await response.Content.ReadAsStreamAsync(linkedCts.Token).ConfigureAwait(false))
                {
                    currentStream = rawStream;
                    var byteBuf = new byte[16384];
                    var decoder = Encoding.UTF8.GetDecoder();
                    var charChunk = new char[32768];
                    var pending = new StringBuilder();

                    void DrainCompleteLines(bool flushAll)
                    {
                        int consumed = 0;
                        while (!completed)
                        {
                            int nl = -1;
                            for (int i = consumed; i < pending.Length; i++)
                            {
                                if (pending[i] == '\n') { nl = i; break; }
                            }
                            if (nl < 0) break;
                            string line = pending.ToString(consumed, nl - consumed);
                            consumed = nl + 1;
                            ProcessSseLine(line);
                        }
                        if (consumed > 0) pending.Remove(0, consumed);
                        if (flushAll && !completed && pending.Length > 0)
                        {
                            string rest = pending.ToString();
                            pending.Clear();
                            ProcessSseLine(rest);
                        }
                        if (completed) pending.Clear();
                    }

                    void FeedSseBytes(byte[] buf, int count)
                    {
                        if (count <= 0) return;
                        ArmIdleTimer();
                        int offset = 0;
                        while (offset < count)
                        {
                            int step = Math.Min(count - offset, charChunk.Length);
                            decoder.Convert(buf, offset, step, charChunk, 0, charChunk.Length, false, out int bytesUsed, out int charsUsed, out _);
                            offset += bytesUsed;
                            if (charsUsed > 0) pending.Append(charChunk, 0, charsUsed);
                            else break;
                        }
                        if (pending.Length > 4 * 1024 * 1024)
                        {
                            string chunkAll = pending.ToString();
                            pending.Clear();
                            foreach (var l in chunkAll.Split('\n'))
                            {
                                ProcessSseLine(l);
                                if (completed) break;
                            }
                        }
                        else
                        {
                            DrainCompleteLines(false);
                        }
                    }

                    int firstRead = 0;
                    try
                    {
                        firstRead = await rawStream.ReadAsync(byteBuf.AsMemory(0, byteBuf.Length), linkedCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (ObjectDisposedException) { throw new OperationCanceledException(linkedCts.Token); }

                    bool sniffedSse = false;
                    if (firstRead > 0)
                    {
                        string head = Encoding.UTF8.GetString(byteBuf, 0, Math.Min(firstRead, 512)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                        sniffedSse = head.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                                     head.StartsWith("event:", StringComparison.OrdinalIgnoreCase) ||
                                     head.StartsWith(":", StringComparison.Ordinal);
                    }

                    bool isSse = headerSaysSse || sniffedSse;

                    if (isSse)
                    {
                        if (firstRead > 0) FeedSseBytes(byteBuf, firstRead);
                        while (!completed)
                        {
                            int read;
                            try
                            {
                                read = await rawStream.ReadAsync(byteBuf.AsMemory(0, byteBuf.Length), linkedCts.Token).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (ObjectDisposedException) { throw new OperationCanceledException(linkedCts.Token); }
                            if (read <= 0) break;
                            FeedSseBytes(byteBuf, read);
                        }
                        if (!completed)
                        {
                            try
                            {
                                decoder.Convert(Array.Empty<byte>(), 0, 0, charChunk, 0, charChunk.Length, true, out _, out int tailChars, out _);
                                if (tailChars > 0) pending.Append(charChunk, 0, tailChars);
                            }
                            catch { }
                            DrainCompleteLines(true);
                        }
                    }
                    else
                    {
                        var ms = new System.IO.MemoryStream();
                        if (firstRead > 0) ms.Write(byteBuf, 0, firstRead);
                        while (ms.Length <= 32L * 1024 * 1024)
                        {
                            int read = await rawStream.ReadAsync(byteBuf.AsMemory(0, byteBuf.Length), linkedCts.Token).ConfigureAwait(false);
                            if (read <= 0) break;
                            ArmIdleTimer();
                            ms.Write(byteBuf, 0, read);
                        }
                        string text = Encoding.UTF8.GetString(ms.ToArray());
                        string trimmedStart = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');

                        if (trimmedStart.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                            trimmedStart.StartsWith(":", StringComparison.Ordinal))
                        {
                            foreach (var l in text.Split('\n'))
                            {
                                ProcessSseLine(l);
                                if (completed) break;
                            }
                        }
                        else if (trimmedStart.StartsWith("<", StringComparison.Ordinal))
                        {
                            return new AiChatResult
                            {
                                Ok = false, Code = "bad_response",
                                Error = "接口地址返回了网页 HTML 而不是模型数据（通常是 BaseUrl 填了网页地址或缺少 /v1）。\n当前模型：" + profile.Model,
                                ElapsedMs = started.ElapsedMilliseconds
                            };
                        }
                        else
                        {
                            plainRawSnippet = AiLogic.CleanStr(Regex.Replace(text ?? "", @"\s+", " "), 160);
                            JToken parsedToken;
                            try { parsedToken = JToken.Parse(text); }
                            catch
                            {
                                return new AiChatResult
                                {
                                    Ok = false,
                                    Code = "bad_response",
                                    Error = "模型返回了无法解析的内容" + (string.IsNullOrEmpty(plainRawSnippet) ? "（响应体为空）" : "：" + plainRawSnippet),
                                    ElapsedMs = started.ElapsedMilliseconds
                                };
                            }

                            if (parsedToken is JObject json)
                            {
                                string relayErr = AiLogic.ExtractRelayError(json, out int rStatus);
                                if (!string.IsNullOrEmpty(relayErr) && json["choices"] == null)
                                {
                                    return new AiChatResult
                                    {
                                        Ok = false,
                                        Code = AiLogic.ClassifyErrorCode(rStatus, relayErr),
                                        Status = rStatus,
                                        Error = AiLogic.DescribeStreamError(relayErr, rStatus, profile.Model, baseUrl),
                                        ElapsedMs = started.ElapsedMilliseconds
                                    };
                                }
                                var choice = (json["choices"] as JArray)?.FirstOrDefault() as JObject;
                                var msg = choice?["message"] as JObject ?? choice?["delta"] as JObject ?? new JObject();
                                HandleReasoning(AiLogic.ExtractReasoning(msg));
                                HandleContent(AiLogic.ContentToText(msg["content"]));
                                if (string.IsNullOrEmpty(full))
                                {
                                    string refusal = msg.Value<string>("refusal");
                                    if (!string.IsNullOrEmpty(refusal)) HandleContent(refusal);
                                }
                                if (json["usage"] != null && json["usage"].Type != JTokenType.Null) MergeUsage(json["usage"]);
                                string fr = choice?.Value<string>("finish_reason");
                                if (!string.IsNullOrEmpty(fr)) finish = fr;
                            }
                        }
                    }
                }

                // Never report a content-less reply as success.
                if (string.IsNullOrWhiteSpace(full))
                {
                    if (!string.IsNullOrWhiteSpace(streamError))
                    {
                        return new AiChatResult
                        {
                            Ok = false,
                            Code = AiLogic.ClassifyErrorCode(streamErrorStatus, streamError),
                            Status = streamErrorStatus,
                            Error = AiLogic.DescribeStreamError(streamError, streamErrorStatus, profile.Model, baseUrl),
                            Usage = usage,
                            ReasoningChars = reasoning.Length,
                            ElapsedMs = started.ElapsedMilliseconds
                        };
                    }

                    if (reasoning.Length > 0)
                    {
                        return new AiChatResult
                        {
                            Ok = false,
                            Code = "empty_content",
                            ReasoningChars = reasoning.Length,
                            Error = $"模型只输出了思考过程（约 {reasoning.Length} 字），没有输出正文（结束原因：{(string.IsNullOrEmpty(finish) ? "未知" : finish)}）。中转渠道的思考参数可能不兼容，可直接点下方「关闭思考重试」。",
                            ElapsedMs = started.ElapsedMilliseconds
                        };
                    }

                    string emptyExtra = string.IsNullOrEmpty(plainRawSnippet) ? "" : "\n接口返回片段：" + plainRawSnippet;
                    return new AiChatResult
                    {
                        Ok = false,
                        Code = "empty_response",
                        Error = $"模型返回了空回复（未收到正文内容）。常见原因：渠道下该模型名不可用、接口对 stream 流式兼容异常或上游中断。可点「重试」，或到「模型设置」用「测试连接」检查。" + emptyExtra,
                        ElapsedMs = started.ElapsedMilliseconds
                    };
                }

                string modelOut = profile.Model;
                return new AiChatResult
                {
                    Ok = true,
                    Content = full,
                    Usage = usage,
                    FinishReason = finish,
                    ReasoningChars = reasoning.Length,
                    Model = modelOut,
                    ElapsedMs = started.ElapsedMilliseconds
                };
            }
            catch (Exception ex)
            {
                bool cancelled = userToken.IsCancellationRequested || ex is OperationCanceledException || ex is ObjectDisposedException;
                if (userToken.IsCancellationRequested || (Volatile.Read(ref timedOut) == 0 && Volatile.Read(ref firstTimedOut) == 0 && cancelled))
                {
                    return new AiChatResult
                    {
                        Ok = false, Aborted = true, Code = "aborted", Error = "已停止生成",
                        Content = full, ReasoningChars = reasoning.Length, ElapsedMs = started.ElapsedMilliseconds
                    };
                }
                if (Volatile.Read(ref firstTimedOut) != 0 && Volatile.Read(ref timedOut) == 0)
                {
                    int sec = (int)Math.Round(firstContentTimeoutMs / 1000.0);
                    return new AiChatResult
                    {
                        Ok = false,
                        Code = "thinking_timeout",
                        Error = $"模型超过 {sec} 秒还没有开始回答（可能仍在思考），已自动停止。可在模型设置里把「思考模式」设为「关闭思考」再试。",
                        Content = full,
                        ElapsedMs = started.ElapsedMilliseconds
                    };
                }
                if (Volatile.Read(ref timedOut) != 0)
                {
                    int sec = (int)Math.Round(timeoutMs / 1000.0);
                    return new AiChatResult
                    {
                        Ok = false, Code = "timeout", Error = $"等待模型响应超过 {sec} 秒",
                        Content = full, ElapsedMs = started.ElapsedMilliseconds
                    };
                }
                return new AiChatResult
                {
                    Ok = false, Code = "network",
                    Error = "网络请求失败：" + (string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message),
                    Content = full,
                    ElapsedMs = started.ElapsedMilliseconds
                };
            }
            finally
            {
                try { firstTimer?.Dispose(); } catch { }
                try { idleTimer?.Dispose(); } catch { }
                try { response?.Dispose(); } catch { }
                if (!string.IsNullOrEmpty(options.RequestId))
                    Requests.TryRemove(options.RequestId, out _);
            }
        }

        public static async Task<AiTestResult> TestProfileAsync(
            string baseUrl, string model, string apiKey, CancellationToken userToken)
        {
            var started = Stopwatch.StartNew();
            baseUrl = AiLogic.SanitizeBaseUrl(baseUrl);
            model = AiLogic.CleanStr(model, 200);
            string invalid = AiLogic.ValidateFields(baseUrl, model);
            if (!string.IsNullOrEmpty(invalid))
                return new AiTestResult { Ok = false, Error = invalid };
            apiKey = (apiKey ?? "").Trim();
            if (string.IsNullOrEmpty(apiKey))
                return new AiTestResult { Ok = false, Error = "请先填写 API Key 再测试连接" };

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(userToken);
            var profile = new AiProfile { BaseUrl = baseUrl, Model = model, Thinking = "off" };
            var res = await ChatAsync(profile, apiKey, new ChatOptions
            {
                Messages = new List<AiChatMessage> { new AiChatMessage("user", "请只回复两个字：正常") },
                Stream = false,
                Temperature = 0,
                MaxTokens = 512,
                TimeoutMs = AiLogic.TestTimeoutMs,
                ThinkingOverride = "off",
            }, cts.Token).ConfigureAwait(false);

            if (!res.Ok)
                return new AiTestResult { Ok = false, Code = res.Code ?? "", Error = res.Error ?? "连接失败", LatencyMs = started.ElapsedMilliseconds };
            string reply = AiLogic.CleanStr(res.Content, 60);
            if (string.IsNullOrEmpty(reply)) reply = "连接成功（模型没有返回正文）";
            return new AiTestResult
            {
                Ok = true, Reply = reply, LatencyMs = started.ElapsedMilliseconds, Model = profile.Model
            };
        }
    }
}
