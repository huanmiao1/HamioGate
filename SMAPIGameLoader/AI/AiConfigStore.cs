using Android.Content;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xamarin.Essentials;
using Preferences = Xamarin.Essentials.Preferences;
using SecureStorage = Xamarin.Essentials.SecureStorage;

namespace SMAPIGameLoader.Ai
{
    // Persistent AI configuration and chat history on Android.
    // API keys use the same proven storage strategy as NexusApiKeyStore:
    // SecureStorage (Android Keystore backed) + Preferences fallback + in-memory cache.
    public static class AiConfigStore
    {
        const string PrefStateKey = "hamiogate.ai.config.v1";
        const string KeyPrefPrefix = "hamiogate.ai.key.plain.";
        const string KeySecurePrefix = "hamiogate.ai.key.secure.";
        const int MaxHistoryTurns = 60;

        static readonly object Sync = new object();
        static bool initialized;
        static bool enabled = true;
        static bool webSearch = true;
        static string activeId = "";
        static List<AiProfile> profiles = new List<AiProfile>();
        static readonly Dictionary<string, string> keyCache = new Dictionary<string, string>(StringComparer.Ordinal);

        public static event Action Changed;

        static string StateFilePath => Path.Combine(FileTool.InternalFilesDir, "ai_history.json");
        static string TempStateFilePath => StateFilePath + ".tmp";

        static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public static void EnsureInit()
        {
            if (initialized) return;
            lock (Sync)
            {
                if (initialized) return;
                try
                {
                    string raw = Preferences.Get(PrefStateKey, "");
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        var jo = JObject.Parse(raw);
                        enabled = jo.Value<bool?>("enabled") ?? true;
                        webSearch = jo.Value<bool?>("webSearch") ?? true;
                        activeId = jo.Value<string>("activeId") ?? "";
                        var arr = jo["profiles"] as JArray;
                        if (arr != null)
                        {
                            profiles = arr.ToObject<List<AiProfile>>() ?? new List<AiProfile>();
                            profiles = profiles.Where(p => p != null && !string.IsNullOrEmpty(p.Id)).Take(AiLogic.MaxProfiles).ToList();
                        }
                    }
                }
                catch { }
                initialized = true;

                // Warm in-memory key cache in background; fallback Preferences is readable synchronously.
                Task.Run(async () =>
                {
                    List<AiProfile> snapshot;
                    lock (Sync) snapshot = profiles.ToList();
                    foreach (var p in snapshot)
                    {
                        try
                        {
                            string sec = await SecureStorage.GetAsync(KeySecurePrefix + p.Id);
                            if (!string.IsNullOrWhiteSpace(sec))
                            {
                                lock (Sync) keyCache[p.Id] = sec;
                            }
                        }
                        catch { }
                    }
                });
            }
        }

        static void PersistLocked()
        {
            try
            {
                var arr = new JArray();
                foreach (var p in profiles)
                {
                    arr.Add(new JObject
                    {
                        ["id"] = p.Id,
                        ["name"] = p.Name,
                        ["provider"] = p.Provider,
                        ["baseUrl"] = p.BaseUrl,
                        ["model"] = p.Model,
                        ["keyHint"] = p.KeyHint,
                        ["thinking"] = p.Thinking,
                        ["createdAt"] = p.CreatedAt,
                        ["updatedAt"] = p.UpdatedAt
                    });
                }
                var jo = new JObject
                {
                    ["enabled"] = enabled,
                    ["webSearch"] = webSearch,
                    ["activeId"] = activeId,
                    ["profiles"] = arr
                };
                Preferences.Set(PrefStateKey, jo.ToString(Formatting.None));
            }
            catch (Exception ex)
            {
                Console.WriteLine("AiConfigStore persist err: " + ex.Message);
            }
        }

        static void RaiseChanged()
        {
            try { Changed?.Invoke(); } catch { }
        }

        static AiProfile CloneProfile(AiProfile p)
        {
            return new AiProfile
            {
                Id = p.Id, Name = p.Name, Provider = p.Provider, BaseUrl = p.BaseUrl,
                Model = p.Model, KeyHint = p.KeyHint, Thinking = p.Thinking,
                CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt, HasKey = p.HasKey
            };
        }

        public static string GetKey(AiProfile p)
        {
            EnsureInit();
            if (p == null || string.IsNullOrEmpty(p.Id)) return "";
            string k = null;
            lock (Sync)
            {
                if (keyCache.TryGetValue(p.Id, out var cached) && !string.IsNullOrEmpty(cached)) k = cached;
            }
            if (string.IsNullOrEmpty(k))
            {
                try { k = Preferences.Get(KeyPrefPrefix + p.Id, "") ?? ""; } catch { k = ""; }
            }
            return (k ?? "").Trim();
        }

        public static bool IsEnabled
        {
            get { EnsureInit(); lock (Sync) return enabled; }
        }

        public static void SetEnabled(bool value)
        {
            EnsureInit();
            lock (Sync) { enabled = value; PersistLocked(); }
            RaiseChanged();
        }

        public static bool WebSearchEnabled
        {
            get { EnsureInit(); lock (Sync) return webSearch; }
        }

        public static void SetWebSearch(bool value)
        {
            EnsureInit();
            lock (Sync) { webSearch = value; PersistLocked(); }
            RaiseChanged();
        }

        public static List<AiProfile> Profiles
        {
            get
            {
                EnsureInit();
                lock (Sync)
                {
                    var list = profiles.Select(CloneProfile).ToList();
                    foreach (var p in list) p.HasKey = GetKey(p).Length > 0;
                    return list;
                }
            }
        }

        public static AiProfile ActiveProfile
        {
            get
            {
                EnsureInit();
                lock (Sync)
                {
                    var p = profiles.FirstOrDefault(x => x.Id == activeId) ?? profiles.FirstOrDefault();
                    if (p == null) return null;
                    var c = CloneProfile(p);
                    c.HasKey = GetKey(c).Length > 0;
                    return c;
                }
            }
        }

        public static bool HasActiveKey
        {
            get
            {
                var p = ActiveProfile;
                return IsEnabled && p != null && GetKey(p).Length > 0;
            }
        }

        public static async Task<(bool ok, string error, AiProfile profile)> SaveProfileAsync(
            string id, string name, string provider, string baseUrl, string model,
            string apiKey, string thinking, bool clearKey = false, bool makeActive = false)
        {
            EnsureInit();
            baseUrl = AiLogic.SanitizeBaseUrl(baseUrl);
            model = AiLogic.CleanStr(model, 200);
            string invalid = AiLogic.ValidateFields(baseUrl, model);
            if (!string.IsNullOrEmpty(invalid)) return (false, invalid, null);

            provider = AiLogic.CleanStr(provider, 40);
            if (string.IsNullOrEmpty(provider)) provider = AiPresets.GuessProvider(baseUrl);
            name = AiLogic.CleanStr(name, 80);
            if (string.IsNullOrEmpty(name)) name = model;
            string rawKey = (apiKey ?? "").Trim();
            string thinkingNorm = AiLogic.NormalizeThinking(thinking);

            AiProfile target = null;
            string oldKey = null;
            bool isNew = false;
            lock (Sync)
            {
                if (!string.IsNullOrEmpty(id)) target = profiles.FirstOrDefault(p => p.Id == id);
                if (target == null)
                {
                    isNew = true;
                    if (string.IsNullOrEmpty(rawKey)) return (false, "请填写 API Key", null);
                    if (profiles.Count >= AiLogic.MaxProfiles)
                        return (false, $"最多保存 {AiLogic.MaxProfiles} 个模型，请先删除不用的模型", null);
                    target = new AiProfile
                    {
                        Id = $"ai_{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x}_{Guid.NewGuid().ToString("N").Substring(0, 6)}",
                        CreatedAt = NowMs
                    };
                }
                else
                {
                    oldKey = GetKey(target);
                }
            }

            string effectiveKey = isNew ? rawKey : (!string.IsNullOrEmpty(rawKey) ? rawKey : (clearKey ? "" : oldKey ?? ""));
            if (string.IsNullOrEmpty(effectiveKey)) return (false, "请填写 API Key", null);

            // Persist secret outside lock (SecureStorage is async).
            try { Preferences.Set(KeyPrefPrefix + target.Id, effectiveKey); } catch { }
            try { await SecureStorage.SetAsync(KeySecurePrefix + target.Id, effectiveKey).ConfigureAwait(false); } catch { }

            lock (Sync)
            {
                keyCache[target.Id] = effectiveKey;
                if (isNew)
                {
                    target.Name = name;
                    target.Provider = provider;
                    target.BaseUrl = baseUrl;
                    target.Model = model;
                    target.Thinking = thinkingNorm;
                    target.KeyHint = AiLogic.MakeKeyHint(effectiveKey);
                    target.UpdatedAt = NowMs;
                    target.HasKey = true;
                    profiles.Add(target);
                    if (string.IsNullOrEmpty(activeId) || makeActive) activeId = target.Id;
                }
                else
                {
                    var existing = profiles.First(p => p.Id == target.Id);
                    existing.Name = name;
                    existing.Provider = provider;
                    existing.BaseUrl = baseUrl;
                    existing.Model = model;
                    existing.Thinking = thinkingNorm;
                    existing.KeyHint = AiLogic.MakeKeyHint(effectiveKey);
                    existing.UpdatedAt = NowMs;
                    if (!string.IsNullOrEmpty(id) && clearKey && string.IsNullOrEmpty(rawKey)) existing.KeyHint = "";
                    if (makeActive) activeId = existing.Id;
                    if (!profiles.Any(p => p.Id == activeId)) activeId = profiles.First().Id;
                    target = existing;
                }
                PersistLocked();
            }
            RaiseChanged();
            return (true, "", CloneProfile(target));
        }

        public static void SetActive(string id)
        {
            EnsureInit();
            lock (Sync)
            {
                if (profiles.Any(p => p.Id == id)) activeId = id;
                PersistLocked();
            }
            RaiseChanged();
        }

        public static void SetThinking(string id, string thinking)
        {
            EnsureInit();
            lock (Sync)
            {
                var p = profiles.FirstOrDefault(x => x.Id == id);
                if (p != null)
                {
                    p.Thinking = AiLogic.NormalizeThinking(thinking);
                    p.UpdatedAt = NowMs;
                    PersistLocked();
                }
            }
            RaiseChanged();
        }

        public static async Task<bool> DeleteProfileAsync(string id)
        {
            EnsureInit();
            bool removed = false;
            lock (Sync)
            {
                var p = profiles.FirstOrDefault(x => x.Id == id);
                if (p != null)
                {
                    profiles.Remove(p);
                    keyCache.Remove(id);
                    removed = true;
                    if (activeId == id) activeId = profiles.FirstOrDefault()?.Id ?? "";
                    PersistLocked();
                }
            }
            if (!removed) return false;
            try { Preferences.Remove(KeyPrefPrefix + id); } catch { }
            try { await Task.Run(() => SecureStorage.Remove(KeySecurePrefix + id)).ConfigureAwait(false); } catch { }
            RaiseChanged();
            return true;
        }

        // ---- Chat history ----

        public static List<AiChatTurn> LoadHistorySync()
        {
            try
            {
                if (!File.Exists(StateFilePath)) return new List<AiChatTurn>();
                string raw = File.ReadAllText(StateFilePath);
                var list = JsonConvert.DeserializeObject<List<AiChatTurn>>(raw);
                return list ?? new List<AiChatTurn>();
            }
            catch { return new List<AiChatTurn>(); }
        }

        public static void SaveHistory(List<AiChatTurn> turns)
        {
            if (turns == null) return;
            List<AiChatTurn> snapshot = turns.TakeLast(MaxHistoryTurns).ToList();
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(FileTool.InternalFilesDir);
                    string json = JsonConvert.SerializeObject(snapshot);
                    File.WriteAllText(TempStateFilePath, json);
                    if (File.Exists(StateFilePath)) File.Delete(StateFilePath);
                    File.Move(TempStateFilePath, StateFilePath);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("SaveHistory err: " + ex.Message);
                }
            });
        }
    }
}
