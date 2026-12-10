using System.Collections.Generic;

namespace SMAPIGameLoader.Nexus;

/// <summary>本次 App 进程内的社区翻译列表缓存，避免同一个 Mod 反复打开都重新加载整页。</summary>
internal static class NexusTranslationStore
{
    static readonly Dictionary<string, List<NexusCommunityTranslation>> Cache = new();

    static string Key(string domain, int modId)
        => (string.IsNullOrWhiteSpace(domain) ? "stardewvalley" : domain) + ":" + modId;

    public static List<NexusCommunityTranslation> Get(string domain, int modId)
    {
        if (modId <= 0) return new List<NexusCommunityTranslation>();
        return Cache.TryGetValue(Key(domain, modId), out var rows)
            ? rows : new List<NexusCommunityTranslation>();
    }

    public static void Put(string domain, int modId, List<NexusCommunityTranslation> rows)
    {
        if (modId <= 0 || rows == null || rows.Count == 0) return;
        Cache[Key(domain, modId)] = rows;
    }
}
