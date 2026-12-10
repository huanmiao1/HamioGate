using Newtonsoft.Json;
using SMAPIGameLoader.Tool;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     一个独立版本：拥有自己的 Mods 和 Saves 档案目录。
/// </summary>
internal sealed class VersionProfile
{
    public string Id { get; set; }
    public string Name { get; set; }
    public long CreatedAt { get; set; }

    /// <summary>该版本绑定的 SMAPI 版本号，导入整合包时写入。</summary>
    public string SmapiVersion { get; set; }

    [JsonIgnore]
    public string Dir => Path.Combine(VersionManager.VersionsDir, Id);

    [JsonIgnore]
    public string ModsDir => Path.Combine(Dir, "Mods");

    [JsonIgnore]
    public string SavesDir => Path.Combine(Dir, "Saves");

    [JsonIgnore]
    public string SmapiZipPath => Path.Combine(Dir, "SMAPI", "smapi.zip");

    [JsonIgnore]
    public bool IsDefault => Id == VersionManager.DefaultId;
}

/// <summary>
///     版本隔离：游戏始终读取根目录 Mods/Saves，切换版本时把两套目录整体换位。
/// </summary>
internal static class VersionManager
{
    internal const string DefaultId = "default";
    const string PrefProfilesKey = "smapi.launcher.versions.v1";
    const string PrefActiveKey = "smapi.launcher.active.v1";

    public static readonly string VersionsDir = Path.Combine(FileTool.ExternalFilesDir, "versions");
    public static readonly string LiveModsDir = Path.Combine(FileTool.ExternalFilesDir, "Mods");
    public static readonly string LiveSavesDir = Path.Combine(FileTool.ExternalFilesDir, "Saves");

    static readonly object Sync = new object();
    static List<VersionProfile> profiles = new List<VersionProfile>();
    static string activeId = DefaultId;
    static bool initialized;

    public static event Action Changed;

    public static IReadOnlyList<VersionProfile> Profiles
    {
        get
        {
            EnsureInitialized();
            return profiles;
        }
    }

    public static VersionProfile Active
    {
        get
        {
            EnsureInitialized();
            return FindActive();
        }
    }

    static VersionProfile FindActive()
    {
        var found = profiles.FirstOrDefault(p => p.Id == activeId);
        if (found == null)
        {
            found = profiles.FirstOrDefault(p => p.IsDefault) ?? profiles[0];
            activeId = found.Id;
        }
        return found;
    }

    public static void EnsureInitialized()
    {
        if (initialized)
            return;

        lock (Sync)
        {
            if (initialized)
                return;

            Directory.CreateDirectory(VersionsDir);

            try
            {
                var raw = Preferences.Get(PrefProfilesKey, null);
                if (!string.IsNullOrEmpty(raw))
                    profiles = JsonConvert.DeserializeObject<List<VersionProfile>>(raw) ?? new List<VersionProfile>();
            }
            catch
            {
                profiles.Clear();
            }

            activeId = Preferences.Get(PrefActiveKey, DefaultId);

            if (profiles.All(p => p.Id != DefaultId))
            {
                profiles.Insert(0, new VersionProfile
                {
                    Id = DefaultId,
                    Name = "默认版本",
                    CreatedAt = DateTimeOffset.Now.ToUnixTimeSeconds(),
                });
            }

            foreach (var profile in profiles)
            {
                if (string.IsNullOrEmpty(profile.Id))
                    profile.Id = NewId();
                if (string.IsNullOrEmpty(profile.Name))
                    profile.Name = profile.IsDefault ? "默认版本" : "未命名版本";

                Directory.CreateDirectory(profile.ModsDir);
                Directory.CreateDirectory(profile.SavesDir);
            }

            if (profiles.All(p => p.Id != activeId))
                activeId = DefaultId;

            RecoverActiveData();

            SaveProfiles();
            initialized = true;
        }
    }

    /// <summary>
    ///     上次切换如果在换目录途中被杀，活动版本的档案还在 versions 里，
    ///     这里把数据搬回根目录，避免启动后看到空 Mods/Saves。
    /// </summary>
    static void RecoverActiveData()
    {
        var active = FindActive();
        if (active == null)
            return;

        if (IsEmptyDir(LiveModsDir) && HasEntries(active.ModsDir))
            MoveDir(active.ModsDir, LiveModsDir);

        if (IsEmptyDir(LiveSavesDir) && HasEntries(active.SavesDir))
            MoveDir(active.SavesDir, LiveSavesDir);
    }

    static bool IsEmptyDir(string dir)
    {
        try
        {
            return !Directory.Exists(dir) || !Directory.EnumerateFileSystemEntries(dir).Any();
        }
        catch
        {
            return false;
        }
    }

    static bool HasEntries(string dir)
    {
        try
        {
            return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();
        }
        catch
        {
            return false;
        }
    }

    public static VersionProfile Rename(VersionProfile profile, string name)
    {
        EnsureInitialized();
        if (profile == null)
            throw new Exception("版本不存在");

        name = NormalizeName(name);
        if (name.Length == 0)
            throw new Exception("版本名称不能为空");

        lock (Sync)
        {
            var candidate = name;
            var index = 2;
            while (profiles.Any(p => p.Id != profile.Id &&
                     string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidate = name + " (" + index + ")";
                index++;
            }
            profile.Name = candidate;
            SaveProfiles();
        }

        Changed?.Invoke();
        return profile;
    }

    /// <summary>
    ///     删除一个非当前版本。当前版本的目录正在被游戏使用，禁止直接删除。
    /// </summary>
    public static void Delete(VersionProfile profile)
    {
        EnsureInitialized();
        if (profile == null)
            throw new Exception("版本不存在");

        lock (Sync)
        {
            if (IsActive(profile))
                throw new Exception("当前版本正在使用，不能删除。请先切换到其他版本。");

            // 先删目录，删除失败时不改配置
            if (Directory.Exists(profile.Dir))
                Directory.Delete(profile.Dir, true);

            profiles.RemoveAll(p => p.Id == profile.Id);
            SaveProfiles();
        }

        Changed?.Invoke();
    }

    public static VersionProfile Create(string name)
    {
        EnsureInitialized();

        name = NormalizeName(name);
        if (name.Length == 0)
            name = NextDefaultName();
        name = MakeUniqueName(name);

        var profile = new VersionProfile
        {
            Id = NewId(),
            Name = name,
            CreatedAt = DateTimeOffset.Now.ToUnixTimeSeconds(),
        };

        Directory.CreateDirectory(profile.ModsDir);
        Directory.CreateDirectory(profile.SavesDir);

        lock (Sync)
        {
            profiles.Add(profile);
            SaveProfiles();
        }

        return profile;
    }

    public static void SwitchTo(VersionProfile target)
    {
        EnsureInitialized();
        if (target == null)
            return;

        lock (Sync)
        {
            var from = FindActive();
            if (from.Id == target.Id)
                return;

            Directory.CreateDirectory(target.ModsDir);
            Directory.CreateDirectory(target.SavesDir);

            // 切换前把当前正在使用的 SMAPI 归档到旧版本，便于以后切回来
            try
            {
                var activeZip = SMAPIInstaller.GetActiveBundleZipPath();
                if (activeZip != null && SMAPIInstaller.ValidateSmapiZip(activeZip))
                {
                    var currentVersion = SMAPIInstaller.GetCurrentVersion()?.ToString();
                    SetSmapiBundle(from, currentVersion, activeZip);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("capture active SMAPI failed: " + ex);
            }

            // 当前数据收回自己的档案目录
            MoveDir(LiveModsDir, from.ModsDir);
            MoveDir(LiveSavesDir, from.SavesDir);

            // 目标版本的数据摆到游戏实际读取的根目录
            MoveDir(target.ModsDir, LiveModsDir);
            MoveDir(target.SavesDir, LiveSavesDir);

            activeId = target.Id;
            SaveProfiles();

            // 切版本时恢复该档案绑定的 SMAPI 版本；没有绑定包就保留当前版本。
            try
            {
                if (File.Exists(target.SmapiZipPath))
                    SMAPIInstaller.InstallSMAPIFromZipFile(target.SmapiZipPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine("restore version SMAPI failed: " + ex);
            }
        }

        Changed?.Invoke();
    }

    /// <summary>
    ///     把一个 SMAPI zip 绑定到指定版本，后续切换版本时会自动恢复。
    /// </summary>
    public static void SetSmapiBundle(VersionProfile profile, string version, string sourceZip)
    {
        if (profile == null || string.IsNullOrEmpty(sourceZip) || !File.Exists(sourceZip))
            return;

        var target = profile.SmapiZipPath;
        Directory.CreateDirectory(Path.GetDirectoryName(target));

        if (!string.Equals(Path.GetFullPath(sourceZip), Path.GetFullPath(target),
                StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceZip, target, true);
        }

        profile.SmapiVersion = string.IsNullOrEmpty(version) ? profile.SmapiVersion : version;
        SaveProfiles();
    }

    public static int CountMods(VersionProfile profile)
    {
        try
        {
            var dir = profile != null && profile.Id == activeId ? LiveModsDir : profile?.ModsDir;
            if (dir == null || !Directory.Exists(dir))
                return 0;

            var manifests = new List<string>();
            ModTool.FindManifestFile(dir, manifests);
            return manifests.Count;
        }
        catch
        {
            return 0;
        }
    }

    public static int CountSaves(VersionProfile profile)
    {
        try
        {
            var dir = profile != null && profile.Id == activeId ? LiveSavesDir : profile?.SavesDir;
            if (dir == null || !Directory.Exists(dir))
                return 0;

            return Directory.GetDirectories(dir).Count(d => !Path.GetFileName(d).StartsWith("."));
        }
        catch
        {
            return 0;
        }
    }

    public static bool IsActive(VersionProfile profile)
    {
        EnsureInitialized();
        return profile != null && profile.Id == activeId;
    }

    static string NewId()
    {
        return "v" + Guid.NewGuid().ToString("N").Substring(0, 12);
    }

    static string NormalizeName(string name)
    {
        name = (name ?? string.Empty).Trim().Replace("\r", " ").Replace("\n", " ");
        if (name.Length > 32)
            name = name.Substring(0, 32).Trim();
        return name;
    }

    static string NextDefaultName()
    {
        var index = 2;
        while (profiles.Any(p => string.Equals(p.Name, "版本 " + index, StringComparison.OrdinalIgnoreCase)))
            index++;
        return "版本 " + index;
    }

    static string MakeUniqueName(string name)
    {
        if (profiles.All(p => !string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            return name;

        var index = 2;
        while (true)
        {
            var candidate = name + " (" + index + ")";
            if (profiles.All(p => !string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
            index++;
        }
    }

    static void SaveProfiles()
    {
        try
        {
            Preferences.Set(PrefProfilesKey, JsonConvert.SerializeObject(profiles));
            Preferences.Set(PrefActiveKey, activeId);
        }
        catch (Exception ex)
        {
            Console.WriteLine("save version profiles failed: " + ex);
        }
    }

    static void MoveDir(string source, string destination)
    {
        try
        {
            if (!Directory.Exists(source))
            {
                Directory.CreateDirectory(destination);
                return;
            }

            if (!Directory.Exists(destination))
            {
                var parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);
                Directory.Move(source, destination);
                return;
            }

            // 两边都有目录时逐项合并，优先保留已有目标文件
            foreach (var file in Directory.GetFiles(source))
            {
                var target = Path.Combine(destination, Path.GetFileName(file));
                if (!File.Exists(target))
                    File.Move(file, target);
            }

            foreach (var dir in Directory.GetDirectories(source))
            {
                MoveDir(dir, Path.Combine(destination, Path.GetFileName(dir)));
            }

            try
            {
                if (!Directory.EnumerateFileSystemEntries(source).Any())
                    Directory.Delete(source);
            }
            catch
            {
                // ignore
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"VersionManager.MoveDir failed: {source} -> {destination}: {ex}");
            throw;
        }
    }
}
