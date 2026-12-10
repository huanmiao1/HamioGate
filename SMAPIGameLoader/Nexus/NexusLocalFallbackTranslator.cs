using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Android.App;

namespace SMAPIGameLoader.Nexus;

/// <summary>
/// 离线模型的最后一道兜底：打包在 APK 里的本地词表。
/// 不做语法重排，只保证每个英文块都能产出目标语言文字，不会出现翻到一半或整段失败。
/// </summary>
internal static class NexusLocalFallbackTranslator
{
    static readonly ConcurrentDictionary<string, Lazy<Dictionary<string, string>>> Tables = new();

    static readonly Dictionary<string, string[]> Phrases = new()
    {
        ["zh"] = new[]
        {
            "stardew valley\t星露谷物语", "nexus mods\tNexus Mods", "smapi\tSMAPI",
            "modding\t模组制作", "mods\t模组", "mod\t模组", "requirements\t前置依赖",
            "installation\t安装", "configuration\t配置", "config\t配置",
            "manifest\t清单", "save file\t存档", "multiplayer\t多人游戏",
            "content patcher\tContent Patcher"
        },
        ["ja"] = new[]
        {
            "stardew valley\tスターデュー バレー", "nexus mods\tNexus Mods", "smapi\tSMAPI",
            "modding\tmod制作", "mods\tmod", "mod\tmod", "requirements\t必要なもの",
            "installation\tインストール", "configuration\t設定", "config\t設定",
            "manifest\tマニフェスト", "save file\tセーブデータ", "multiplayer\tマルチプレイ"
        },
        ["ko"] = new[]
        {
            "stardew valley\t스타듀 밸리", "nexus mods\tNexus Mods", "smapi\tSMAPI",
            "modding\t모드 제작", "mods\t모드", "mod\t모드", "requirements\t필수 모드",
            "installation\t설치", "configuration\t설정", "config\t설정",
            "manifest\t매니페스트", "save file\t저장 파일", "multiplayer\t멀티플레이"
        },
        ["es"] = new[]
        {
            "stardew valley\tStardew Valley", "nexus mods\tNexus Mods", "smapi\tSMAPI",
            "modding\tcreación de mods", "mods\tmods", "mod\tmod", "requirements\trequisitos",
            "installation\tinstalación", "configuration\tconfiguración", "config\tconfiguración",
            "manifest\tmanifiesto", "save file\tarchivo de guardado", "multiplayer\tmultijugador"
        },
        ["th"] = new[]
        {
            "stardew valley\tStardew Valley", "nexus mods\tNexus Mods", "smapi\tSMAPI",
            "modding\tการสร้างมอด", "mods\tมอด", "mod\tมอด", "requirements\tสิ่งที่ต้องมี",
            "installation\tการติดตั้ง", "configuration\tการตั้งค่า", "config\tการตั้งค่า",
            "manifest\tไฟล์ manifest", "save file\tไฟล์เซฟ", "multiplayer\tหลายผู้เล่น"
        }
    };

    static readonly Dictionary<string, Dictionary<string, string>> WordOverrides = new()
    {
        ["zh"] = new()
        {
            ["a"] = "", ["an"] = "", ["the"] = "",
            ["of"] = "的", ["and"] = "和", ["to"] = "到", ["in"] = "在",
            ["on"] = "在", ["with"] = "与", ["for"] = "为", ["is"] = "是",
            ["are"] = "是", ["be"] = "是", ["was"] = "是", ["were"] = "是",
            ["has"] = "有", ["have"] = "有", ["can"] = "可以", ["will"] = "将",
            ["not"] = "不", ["it"] = "它", ["this"] = "这", ["that"] = "那",
            ["you"] = "你", ["your"] = "你的", ["we"] = "我们", ["they"] = "他们"
        },
        ["ja"] = new()
        {
            ["a"] = "", ["an"] = "", ["the"] = "",
            ["of"] = "の", ["and"] = "と", ["to"] = "へ", ["in"] = "で",
            ["on"] = "で", ["with"] = "と", ["for"] = "のために", ["is"] = "です",
            ["are"] = "です", ["be"] = "です", ["was"] = "でした", ["were"] = "でした",
            ["has"] = "がある", ["have"] = "がある", ["can"] = "できる",
            ["will"] = "する", ["not"] = "ない", ["it"] = "それ", ["this"] = "これ",
            ["that"] = "それ", ["you"] = "あなた", ["your"] = "あなたの"
        },
        ["ko"] = new()
        {
            ["a"] = "", ["an"] = "", ["the"] = "",
            ["of"] = "의", ["and"] = "와", ["to"] = "로", ["in"] = "에서",
            ["on"] = "에서", ["with"] = "와", ["for"] = "위해", ["is"] = "입니다",
            ["are"] = "입니다", ["be"] = "입니다", ["was"] = "였습니다", ["were"] = "였습니다",
            ["has"] = "있습니다", ["have"] = "있습니다", ["can"] = "할 수 있습니다",
            ["will"] = "할 것입니다", ["not"] = "안", ["it"] = "그것", ["this"] = "이것",
            ["that"] = "저것", ["you"] = "당신", ["your"] = "당신의"
        },
        ["es"] = new()
        {
            ["a"] = "un", ["an"] = "un", ["the"] = "el",
            ["of"] = "de", ["and"] = "y", ["to"] = "a", ["in"] = "en",
            ["on"] = "en", ["with"] = "con", ["for"] = "para", ["is"] = "es",
            ["are"] = "son", ["be"] = "ser", ["was"] = "era", ["were"] = "eran",
            ["has"] = "tiene", ["have"] = "tener", ["can"] = "puede",
            ["will"] = "será", ["not"] = "no", ["it"] = "eso", ["this"] = "esto",
            ["that"] = "eso", ["you"] = "tú", ["your"] = "tu"
        },
        ["th"] = new()
        {
            ["a"] = "", ["an"] = "", ["the"] = "",
            ["of"] = "ของ", ["and"] = "และ", ["to"] = "ไปยัง", ["in"] = "ใน",
            ["on"] = "บน", ["with"] = "กับ", ["for"] = "สำหรับ", ["is"] = "คือ",
            ["are"] = "คือ", ["be"] = "เป็น", ["was"] = "เคยเป็น", ["were"] = "เคยเป็น",
            ["has"] = "มี", ["have"] = "มี", ["can"] = "สามารถ",
            ["will"] = "จะ", ["not"] = "ไม่", ["it"] = "มัน", ["this"] = "นี้",
            ["that"] = "นั้น", ["you"] = "คุณ", ["your"] = "ของคุณ"
        }
    };

    public static string Translate(string text, string target)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? "";
        var lang = target == "zh-TW" ? "zh" : target;
        var table = GetTable(lang);
        var overrides = WordOverrides[lang];
        if (table.Count == 0) return text;

        var prepared = ApplyPhrases(text, lang);
        var builder = new StringBuilder(prepared.Length + 16);
        var joinWithSpace = lang is "ko" or "es";
        var lastWasWord = false;

        foreach (Match match in Regex.Matches(prepared,
                     @"[A-Za-z][A-Za-z0-9'’]*|\d+(?:[.,]\d+)*|\s+|[^\sA-Za-z0-9]+"))
        {
            var token = match.Value;
            if (string.IsNullOrEmpty(token)) continue;

            if (char.IsWhiteSpace(token[0]))
            {
                if (joinWithSpace && lastWasWord)
                    builder.Append(' ');
                else if (token.Contains('\n'))
                    builder.Append('\n');
                lastWasWord = false;
                continue;
            }

            if (!char.IsLetter(token[0]))
            {
                builder.Append(ConvertPunctuation(token, lang));
                lastWasWord = false;
                continue;
            }

            var translated = Lookup(table, token, overrides);
            if (translated == "")
            {
                lastWasWord = false;
                continue;
            }
            if (!string.IsNullOrEmpty(translated))
            {
                if (joinWithSpace && lastWasWord)
                    builder.Append(' ');
                builder.Append(translated);
                lastWasWord = true;
            }
            else
            {
                if (joinWithSpace && lastWasWord)
                    builder.Append(' ');
                builder.Append(token);
                lastWasWord = true;
            }
        }

        return builder.ToString().Trim();
    }

    static string Lookup(Dictionary<string, string> table, string word,
        Dictionary<string, string> overrides)
    {
        var key = word.ToLowerInvariant();
        if (overrides != null && overrides.TryGetValue(key, out var overrideValue))
            return overrideValue;
        if (table.TryGetValue(key, out var value)) return value;
        if (key.EndsWith("'s", StringComparison.Ordinal) &&
            table.TryGetValue(key.Substring(0, key.Length - 2), out value))
            return value;

        if (key.Length > 4 && key.EndsWith("ies", StringComparison.Ordinal) &&
            table.TryGetValue(key.Substring(0, key.Length - 3) + "y", out value))
            return value;
        if (key.Length > 3 && key.EndsWith("es", StringComparison.Ordinal) &&
            table.TryGetValue(key.Substring(0, key.Length - 2), out value))
            return value;
        if (key.Length > 3 && key.EndsWith("s", StringComparison.Ordinal) &&
            table.TryGetValue(key.Substring(0, key.Length - 1), out value))
            return value;
        if (key.Length > 5 && key.EndsWith("ing", StringComparison.Ordinal) &&
            table.TryGetValue(key.Substring(0, key.Length - 3), out value))
            return value;
        if (key.Length > 4 && key.EndsWith("ed", StringComparison.Ordinal) &&
            table.TryGetValue(key.Substring(0, key.Length - 2), out value))
            return value;
        return null;
    }

    static string ApplyPhrases(string text, string lang)
    {
        var phrases = Phrases.TryGetValue(lang, out var list) ? list : null;
        if (phrases == null) return text;
        foreach (var pair in phrases)
        {
            var parts = pair.Split('\t');
            if (parts.Length != 2 || parts[0].Length == 0) continue;
            var pattern = @"(?<![A-Za-z0-9])" + Regex.Escape(parts[0]) +
                          @"(?![A-Za-z0-9])";
            text = Regex.Replace(text, pattern, parts[1],
                RegexOptions.IgnoreCase);
        }
        return text;
    }

    static Dictionary<string, string> GetTable(string lang)
    {
        var key = lang is "zh" or "ja" or "ko" or "es" or "th" ? lang : "zh";
        return Tables.GetOrAdd(key, l => new Lazy<Dictionary<string, string>>(
            () => LoadTable(l), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    static Dictionary<string, string> LoadTable(string lang)
    {
        var table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = Application.Context.Assets.Open(
                "mlmodels/fallback_en_" + lang + ".txt");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                var word = line.Substring(0, tab).Trim();
                var value = line.Substring(tab + 1).Trim();
                if (word.Length == 0 || value.Length == 0) continue;
                table[word] = value;
            }
        }
        catch
        {
            // 资源损坏时返回空表，翻译层还会保留原文，不会崩溃。
        }
        return table;
    }

    static string ConvertPunctuation(string token, string lang)
    {
        if (lang != "zh") return token;
        return token
            .Replace(",", "，")
            .Replace(".", "。")
            .Replace("!", "！")
            .Replace("?", "？")
            .Replace(":", "：")
            .Replace(";", "；")
            .Replace("(", "（")
            .Replace(")", "）");
    }

    public static bool LooksLikeTarget(string text, string target)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return target switch
        {
            "zh" or "zh-TW" => Regex.IsMatch(text, @"[\u4e00-\u9fff]"),
            "ja" => Regex.IsMatch(text, @"[\u3040-\u30ff\u4e00-\u9fff]"),
            "ko" => Regex.IsMatch(text, @"[\uac00-\ud7af]"),
            "th" => Regex.IsMatch(text, @"[\u0e00-\u0e7f]"),
            "es" => Regex.IsMatch(text, @"[A-Za-z]"),
            _ => false
        };
    }
}
