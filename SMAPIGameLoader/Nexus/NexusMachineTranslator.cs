using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using SMAPIGameLoader.UI;
namespace SMAPIGameLoader.Nexus;

public sealed class MachineTranslationResult
{
    public string Text { get; init; } = "";
    public bool IsPartial { get; init; }
    public string EngineName { get; init; } = "";
    public int TotalBlocks { get; init; }
}

/// <summary>
/// Nexus 详情页和内置浏览器网页翻译。
/// 首选 Bing 在线翻译，失败时用 MyMemory，最后用内置小词表兜底；
/// 词表只负责“保证每块都有目标语言文字”，不追求逐词准确。
/// </summary>
public static class NexusMachineTranslator
{
    const int MaxBlockChars = 300;
    const int MaxBatchChars = 700;
    const int MaxConcurrency = 3;
    static readonly ConcurrentDictionary<string, string> Cache = new();

    public static bool CanTranslateTo(string interfaceCode)
        => MapTarget(interfaceCode) != null;

    public static string TargetName(string interfaceCode) => interfaceCode switch
    {
        "zh-Hans" => "简体中文",
        "zh-Hant-HK" => "繁體中文（港澳）",
        "zh-Hant-TW" => "繁體中文（台灣）",
        "ja" => "日本語",
        "th" => "ไทย",
        "ko" => "한국어",
        "es" => "Español",
        _ => interfaceCode
    };

    static string MapTarget(string interfaceCode)
    {
        var code = (interfaceCode ?? "").Trim().ToLowerInvariant().Replace('_', '-');
        if (code.StartsWith("zh-hant", StringComparison.Ordinal) ||
            code.StartsWith("zh-tw", StringComparison.Ordinal) ||
            code.StartsWith("zh-hk", StringComparison.Ordinal))
            return "zh-TW";
        if (code.StartsWith("zh", StringComparison.Ordinal))
            return "zh";
        if (code.StartsWith("ja", StringComparison.Ordinal)) return "ja";
        if (code.StartsWith("th", StringComparison.Ordinal)) return "th";
        if (code.StartsWith("ko", StringComparison.Ordinal)) return "ko";
        if (code.StartsWith("es", StringComparison.Ordinal)) return "es";
        return null;
    }

    public static async Task<MachineTranslationResult> TranslateAsync(
        string text,
        string interfaceCode,
        Action<int, int> progress = null,
        CancellationToken ct = default)
    {
        var target = MapTarget(interfaceCode);
        if (string.IsNullOrWhiteSpace(text) || target == null)
        {
            return new MachineTranslationResult
            {
                Text = text ?? "",
                EngineName = "原文",
                TotalBlocks = 0
            };
        }

        var cacheKey = target + "\u0001" + text;
        if (Cache.TryGetValue(cacheKey, out var cached))
        {
            return new MachineTranslationResult
            {
                Text = cached,
                EngineName = "在线翻译（缓存）",
                TotalBlocks = 0
            };
        }

        var blocks = SplitBlocks(text);
        if (blocks.Count == 0)
            return new MachineTranslationResult { Text = "", EngineName = "原文" };

        var translations = new string[blocks.Count];
        var fallbackUsed = new bool[blocks.Count];
        var unchanged = new bool[blocks.Count];
        var completed = 0;
        using var gate = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);

        var tasks = new Task[blocks.Count];
        for (var i = 0; i < blocks.Count; i++)
        {
            var index = i;
            var block = blocks[i];
            tasks[i] = Task.Run(async () =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var result = await TranslateBlockAsync(block, target, ct)
                        .ConfigureAwait(false);
                    translations[index] = result.Text;
                    fallbackUsed[index] = result.UsedFallback;
                    unchanged[index] = result.Unchanged;
                }
                catch (OperationCanceledException)
                {
                    translations[index] = block;
                    unchanged[index] = true;
                }
                catch
                {
                    // 模型和词表都失败时保留原文；不让一个块拖垮整页译文。
                    translations[index] = block;
                    unchanged[index] = true;
                }
                finally
                {
                    gate.Release();
                    var done = Interlocked.Increment(ref completed);
                    try { progress?.Invoke(done, blocks.Count); } catch { }
                }
            }, ct);
        }

        await Task.WhenAll(tasks);

        var output = new StringBuilder();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (output.Length > 0) output.Append("\n\n");
            var value = string.IsNullOrWhiteSpace(translations[i])
                ? blocks[i]
                : translations[i];
            output.Append(value.Trim());
        }

        var resultText = output.ToString().Trim();
        if (resultText.Length == 0)
            resultText = text;

        // 只要有实际词表/模型产出，就缓存；离线结果下次打开详情页可以秒出。
        Cache[cacheKey] = resultText;

        return new MachineTranslationResult
        {
            Text = resultText,
            EngineName = fallbackUsed.Any(x => x)
                ? "在线翻译 + 词表兜底"
                : "在线翻译（Bing）",
            TotalBlocks = blocks.Count,
            IsPartial = unchanged.Any(x => x)
        };
    }

    /// <summary>
    /// 网页正文大量短文本的批量入口。避免为每个 DOM 节点各建一套翻译任务和信号量。
    /// </summary>
    public static async Task<string[]> TranslateManyAsync(
        IReadOnlyList<string> texts,
        string interfaceCode,
        Action<int, int> progress = null,
        CancellationToken ct = default)
    {
        var target = MapTarget(interfaceCode);
        if (texts == null || texts.Count == 0) return Array.Empty<string>();
        if (target == null)
            return texts.Select(x => x ?? "").ToArray();

        var results = new string[texts.Count];
        var batches = BuildTextBatches(texts, target, results);
        var gate = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);
        var completedBatches = 0;
        var tasks = batches.Select(batch => Task.Run(async () =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                string translated;
                try
                {
                    var block = await TranslateBlockAsync(batch.Joined, target, ct)
                        .ConfigureAwait(false);
                    translated = block.Text;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    translated = "";
                }

                if (!SplitBatchResult(translated, batch, results))
                {
                    // 批量翻译错位/丢行时逐个重试，保证每个 DOM 节点都有结果。
                    for (var i = 0; i < batch.Indexes.Count; i++)
                    {
                        var index = batch.Indexes[i];
                        var original = texts[index] ?? "";
                        try
                        {
                            var single = await TranslateBlockAsync(original, target, ct)
                                .ConfigureAwait(false);
                            results[index] = string.IsNullOrWhiteSpace(single.Text)
                                ? original
                                : single.Text;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch
                        {
                            results[index] = original;
                        }
                    }
                }

                for (var i = 0; i < batch.Indexes.Count; i++)
                {
                    var index = batch.Indexes[i];
                    var original = texts[index] ?? "";
                    var value = results[index];
                    if (string.IsNullOrEmpty(value)) value = original;
                    results[index] = value;
                    var cacheKey = target + "\u0001" + original;
                    if (!string.IsNullOrWhiteSpace(value) &&
                        !string.Equals(value, original, StringComparison.Ordinal))
                        Cache[cacheKey] = value;
                }
            }
            finally
            {
                gate.Release();
                var done = Interlocked.Increment(ref completedBatches);
                try { progress?.Invoke(done, batches.Count); } catch { }
            }
        }, ct)).ToArray();

        if (tasks.Length > 0)
            await Task.WhenAll(tasks);
        for (var i = 0; i < results.Length; i++)
            if (string.IsNullOrEmpty(results[i])) results[i] = texts[i] ?? "";
        return results;
    }

    sealed class TextBatch
    {
        public List<int> Indexes { get; } = new();
        public string Joined { get; set; } = "";
        public List<string> Parts { get; } = new();
    }

    static List<TextBatch> BuildTextBatches(
        IReadOnlyList<string> texts, string target, string[] results)
    {
        const string Sep = "\n<<<HAMIO_HG_SEP>>>\n";
        var batches = new List<TextBatch>();
        var current = new TextBatch();
        var currentLength = 0;

        void Flush()
        {
            if (current.Indexes.Count == 0) return;
            current.Joined = string.Join(Sep, current.Parts);
            batches.Add(current);
            current = new TextBatch();
            currentLength = 0;
        }

        for (var i = 0; i < texts.Count; i++)
        {
            var original = texts[i] ?? "";
            if (string.IsNullOrWhiteSpace(original)) { results[i] = original; continue; }
            var cacheKey = target + "\u0001" + original;
            if (Cache.TryGetValue(cacheKey, out var cached))
            {
                results[i] = cached;
                continue;
            }
            if (original.Length > MaxBlockChars)
            {
                Flush();
                current.Indexes.Add(i);
                current.Parts.Add(original);
                Flush();
                continue;
            }

            var addition = (current.Parts.Count == 0 ? 0 : Sep.Length) + original.Length;
            if (current.Indexes.Count > 0 && currentLength + addition > MaxBatchChars)
                Flush();
            current.Indexes.Add(i);
            current.Parts.Add(original);
            currentLength += addition;
        }
        Flush();
        return batches;
    }

    static bool SplitBatchResult(string translated, TextBatch batch, string[] results)
    {
        if (batch.Indexes.Count <= 1)
        {
            if (batch.Indexes.Count == 1)
                results[batch.Indexes[0]] = string.IsNullOrWhiteSpace(translated)
                    ? batch.Parts[0]
                    : translated.Trim();
            return true;
        }

        var parts = (translated ?? "").Split(new[] { "<<<HAMIO_HG_SEP>>>" },
            StringSplitOptions.None);
        if (parts.Length != batch.Indexes.Count) return false;
        for (var i = 0; i < parts.Length; i++)
        {
            var value = parts[i].Trim().Trim('\n', ' ');
            results[batch.Indexes[i]] = string.IsNullOrWhiteSpace(value)
                ? batch.Parts[i]
                : value;
        }
        return true;
    }

    static async Task<BlockTranslation> TranslateBlockAsync(
        string block, string target, CancellationToken ct)
    {
        var source = NexusOnlineTranslator.DetectSource(block);

        // 原文已经是目标语言时不需要再翻，避免中文页面被“翻译”成更奇怪的中文。
        if ((source == "zh" && target == "zh") ||
            (source == "ja" && target == "ja") ||
            (source == "ko" && target == "ko") ||
            (source == "th" && target == "th") ||
            (source == "es" && target == "es"))
            return new BlockTranslation(block, false, false);

        try
        {
            var value = await NexusOnlineTranslator.TranslateAsync(
                block, source, target, ct).ConfigureAwait(false);
            value = NormalizeTarget(value, target);
            if (!string.IsNullOrWhiteSpace(value) &&
                NexusLocalFallbackTranslator.LooksLikeTarget(value, target) &&
                !string.Equals(value.Trim(), block.Trim(), StringComparison.OrdinalIgnoreCase))
                return new BlockTranslation(value, false, false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 在线服务超时/限流时继续走本地词表。
        }

        var fallback = NexusLocalFallbackTranslator.Translate(block, target);
        fallback = NormalizeTarget(fallback, target);
        if (NexusLocalFallbackTranslator.LooksLikeTarget(fallback, target) &&
            !string.Equals(fallback.Trim(), block.Trim(), StringComparison.OrdinalIgnoreCase))
            return new BlockTranslation(fallback, true, false);

        return new BlockTranslation(fallback.Length > 0 ? fallback : block, true, true);
    }

    sealed class BlockTranslation
    {
        public BlockTranslation(string text, bool usedFallback, bool unchanged)
        {
            Text = text;
            UsedFallback = usedFallback;
            Unchanged = unchanged;
        }

        public string Text { get; }
        public bool UsedFallback { get; }
        public bool Unchanged { get; }
    }

    static string NormalizeTarget(string text, string target)
    {
        if (target == "zh-TW")
            return LanguageManager.ToTraditional(text);
        return text;
    }

    static List<string> SplitBlocks(string text)
    {
        var normalized = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (normalized.Length == 0) return new List<string>();

        var result = new List<string>();
        var current = new StringBuilder();
        void Flush()
        {
            if (current.Length == 0) return;
            var value = current.ToString().Trim();
            if (value.Length > 0) result.Add(value);
            current.Clear();
        }

        var paragraphs = Regex.Split(normalized, @"\n\s*\n")
            .Select(p => Regex.Replace(p, @"[ \t]+", " ").Trim())
            .Where(p => p.Length > 0);

        foreach (var paragraph in paragraphs)
        {
            if (paragraph.Length > MaxBlockChars)
            {
                Flush();
                var sentences = Regex.Split(paragraph, @"(?<=[.!?。！？])\s+|(?<=[;；])\s+")
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToList();
                foreach (var sentence in sentences)
                {
                    if (sentence.Length > MaxBlockChars)
                    {
                        foreach (var piece in HardSplit(sentence, MaxBlockChars))
                        {
                            if (string.IsNullOrWhiteSpace(piece)) continue;
                            if (current.Length > 0 &&
                                current.Length + piece.Length + 1 > MaxBlockChars)
                                Flush();
                            if (current.Length > 0) current.Append(' ');
                            current.Append(piece.Trim());
                        }
                        continue;
                    }
                    if (current.Length > 0 &&
                        current.Length + sentence.Length + 1 > MaxBlockChars)
                        Flush();
                    if (current.Length > 0) current.Append(' ');
                    current.Append(sentence.Trim());
                }
                Flush();
                continue;
            }

            if (current.Length > 0 &&
                current.Length + paragraph.Length + 2 > MaxBlockChars)
                Flush();
            if (current.Length > 0) current.Append("\n\n");
            current.Append(paragraph);
        }

        Flush();
        return result;
    }

    static IEnumerable<string> HardSplit(string text, int max)
    {
        var start = 0;
        while (start < text.Length)
        {
            var length = Math.Min(max, text.Length - start);
            if (start + length < text.Length)
            {
                var cut = text.LastIndexOf(' ', start + length - 1, length);
                if (cut > start + 40) length = cut - start;
            }
            yield return text.Substring(start, length).Trim();
            start += length;
            while (start < text.Length && text[start] == ' ') start++;
        }
    }
}
