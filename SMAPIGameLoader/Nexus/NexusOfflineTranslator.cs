using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Nexus;

public sealed class OfflineTranslationResult
{
    public string Text { get; init; } = "";
    public bool IsPartial { get; init; }
    public string EngineName { get; init; } = "";
}

/// <summary>
/// 离线翻译接口。实现可以是本地词典、ONNX 模型或其它端侧引擎；
/// 页面只依赖这个接口，不访问网络，也不把翻译逻辑耦合到 Nexus API。
/// </summary>
public interface IOfflineTranslator
{
    Task<OfflineTranslationResult> TranslateAsync(
        string text,
        string targetLanguage = "zh-Hans",
        CancellationToken ct = default);
}

/// <summary>
/// 轻量本地词典翻译器：覆盖 Nexus 模组简介里最常见的句式与术语，完全离线。
/// 它不是完整的机器翻译模型；未收录的整句会保留原文并标记 IsPartial，
/// 页面会提示“本地词典未完全覆盖”，不会伪造翻译结果。
/// 如果要上端侧小模型，只需实现 IOfflineTranslator 并替换注入实例。
/// </summary>
public sealed class LocalGlossaryTranslator : IOfflineTranslator
{
    static readonly Dictionary<string, string> Sentences = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Adds an in-game UI to edit other mods' config options."] =
            "添加游戏内 UI，用于编辑其他模组的配置选项。",
        ["This only works for mods that use the Generic Mod Config Menu API."] =
            "仅对使用通用模组配置菜单 API 的模组生效。",
        ["Generic Mod Config Menu adds an in-game UI to edit other mods' config options."] =
            "通用模组配置菜单添加了一个游戏内 UI，用于编辑其他模组的配置选项。",
        ["A config menu for Stardew Valley mods."] =
            "星露谷物语模组的配置菜单。",
        ["Requires SMAPI."] = "需要 SMAPI。",
        ["Requires Stardew Valley 1.6 or later."] = "需要星露谷物语 1.6 或更高版本。",
    };

    static readonly (string Pattern, string Replacement)[] Terms =
    {
        (@"\bGeneric Mod Config Menu\b", "通用模组配置菜单"),
        (@"\bMod Config Menu\b", "模组配置菜单"),
        (@"\bin-game UI\b", "游戏内 UI"),
        (@"\bconfig options\b", "配置选项"),
        (@"\bconfig menu\b", "配置菜单"),
        (@"\bSMAPI\b", "SMAPI"),
        (@"\bStardew Valley\b", "星露谷物语"),
        (@"\bmods?\b", "模组"),
        (@"\bAPI\b", "API"),
        (@"\bRequires\b", "需要"),
    };

    public Task<OfflineTranslationResult> TranslateAsync(
        string text,
        string targetLanguage = "zh-Hans",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Task.FromResult(new OfflineTranslationResult
            {
                Text = "",
                EngineName = "本地离线词典"
            });

        // 已经是中文就不重复翻译。
        if (Regex.IsMatch(text, "[\u4e00-\u9fff]"))
            return Task.FromResult(new OfflineTranslationResult
            {
                Text = text,
                EngineName = "本地离线词典"
            });

        ct.ThrowIfCancellationRequested();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var translated = new List<string>(lines.Length);
        var partial = false;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                translated.Add("");
                continue;
            }

            if (Sentences.TryGetValue(line, out var exact))
            {
                translated.Add(exact);
                continue;
            }

            // 一段里可能有多个英文句子；按句号/问号/叹号切开，尽量命中完整句词典。
            var segments = Regex.Split(line, @"(?<=[.!?])\s+")
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToArray();
            var translatedLine = new List<string>();
            foreach (var segment in segments)
            {
                var sentence = segment.Trim();
                if (Sentences.TryGetValue(sentence, out var sentenceExact))
                {
                    translatedLine.Add(sentenceExact);
                    continue;
                }

                var replaced = sentence;
                foreach (var (pattern, replacement) in Terms)
                    replaced = Regex.Replace(replaced, pattern, replacement, RegexOptions.IgnoreCase);

                translatedLine.Add(replaced);
                partial = true;
            }
            translated.Add(string.Join(" ", translatedLine));
        }

        return Task.FromResult(new OfflineTranslationResult
        {
            Text = string.Join("\n", translated).Trim(),
            IsPartial = partial,
            EngineName = "本地离线词典"
        });
    }
}
