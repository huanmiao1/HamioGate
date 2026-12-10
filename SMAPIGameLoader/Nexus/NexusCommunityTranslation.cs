using System;
using System.Collections.Generic;
using System.Text.Json;

namespace SMAPIGameLoader.Nexus;

/// <summary>
/// Nexus Mods 页面上「Translations」表格的一行。
/// 同一语言可能出现多次（不同作者各做了一个翻译），这里不去重。
/// </summary>
public sealed class NexusCommunityTranslation
{
    public string Language { get; init; } = "";
    public string Author { get; init; } = "";
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";

    public string DisplayLanguage => string.IsNullOrWhiteSpace(Language) ? "Other" : Language.Trim();
    public string DisplayAuthor => string.IsNullOrWhiteSpace(Author) ? "未知作者" : Author.Trim();
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? "未命名翻译" : Name.Trim();
}

public static class NexusCommunityTranslationParser
{
    public static List<NexusCommunityTranslation> Parse(string json)
    {
        var result = new List<NexusCommunityTranslation>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("rows", out var rows))
                    root = rows;
                else if (root.TryGetProperty("translations", out var tr))
                    root = tr;
            }
            if (root.ValueKind != JsonValueKind.Array) return result;

            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var language = Read(item, "language", "lang", "Language");
                var author = Read(item, "author", "Author");
                var name = Read(item, "name", "title", "Name", "Title");
                var url = Read(item, "url", "href", "Url", "Url");
                if (string.IsNullOrWhiteSpace(language) &&
                    string.IsNullOrWhiteSpace(name) &&
                    string.IsNullOrWhiteSpace(url))
                    continue;

                if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(url))
                {
                    var tail = url.TrimEnd('/');
                    var slash = tail.LastIndexOf('/');
                    if (slash >= 0) name = tail.Substring(slash + 1);
                }

                result.Add(new NexusCommunityTranslation
                {
                    Language = Clean(language),
                    Author = Clean(author),
                    Name = Clean(name),
                    Url = url?.Trim() ?? ""
                });
            }
        }
        catch
        {
            // 页面结构变了或回调返回了非 JSON 时，页面会显示空状态并提供重新读取。
        }
        return result;
    }

    static string Read(JsonElement item, params string[] names)
    {
        foreach (var name in names)
        {
            if (item.TryGetProperty(name, out var value))
            {
                if (value.ValueKind == JsonValueKind.String)
                    return value.GetString() ?? "";
                if (value.ValueKind == JsonValueKind.Number)
                    return value.ToString();
            }
        }
        return "";
    }

    static string Clean(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return value.Replace("\r", " ").Replace("\n", " ")
            .Replace("  ", " ").Trim();
    }
}
