using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SMAPIGameLoader.Nexus;

/// <summary>
/// Nexus 模组详情的数据模型。字段名与 Nexus API v2 / v1 的常见 JSON 字段保持兼容，
/// 解析层会同时接受 snake_case 与 camelCase，避免被不同版本的 API 字段名绑死。
/// </summary>
public sealed class NexusMod
{
    public int ModId { get; set; }
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Category { get; set; } = "";
    public string GameDomain { get; set; } = "stardewvalley";
    public string GameName { get; set; } = "Stardew Valley";
    public string PictureUrl { get; set; } = "";
    public long Downloads { get; set; }
    public long Endorsements { get; set; }
    public long DefaultFileId { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    public List<NexusTag> Tags { get; } = new();
    public List<NexusDependency> Dependencies { get; } = new();
    public List<NexusFile> Files { get; } = new();

    public NexusFile? PrimaryFile =>
        Files.FirstOrDefault(f => f.IsPrimary) ?? Files.FirstOrDefault();

    public string UpdatedText => UpdatedAt is null
        ? "更新时间未知"
        : "更新于 " + UpdatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public sealed class NexusTag
{
    public string Name { get; set; } = "";
    public NexusTag() { }
    public NexusTag(string name) => Name = name;
}

public sealed class NexusDependency
{
    public int ModId { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public bool IsInstalled { get; set; }
    public string InstalledName { get; set; } = "";
    public string InstalledVersion { get; set; } = "";

    public string StatusText => IsInstalled
        ? (string.IsNullOrWhiteSpace(InstalledVersion) ? "已安装" : $"已安装 · {InstalledVersion}")
        : "缺失";

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Mod #{ModId}" : Name;
    public string ModIdText => ModId > 0 ? $"#{ModId}" : "";
}

public sealed class NexusFile
{
    public long FileId { get; set; }
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Version { get; set; } = "";
    public string Category { get; set; } = "";
    public long SizeInBytes { get; set; }
    public DateTimeOffset? UploadedAt { get; set; }
    public string DownloadUrl { get; set; } = "";
    public bool IsPrimary { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? FileName : Name;
    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "" : $"v{Version}";
    public bool IsOldVersion => Category.Equals("OLD_VERSION", StringComparison.OrdinalIgnoreCase)
        || Category.Equals("ARCHIVED", StringComparison.OrdinalIgnoreCase);
    public string CategoryText
    {
        get
        {
            if (Category.Equals("MAIN", StringComparison.OrdinalIgnoreCase)) return "主文件";
            if (Category.Equals("OPTIONAL", StringComparison.OrdinalIgnoreCase)) return "可选";
            if (Category.Equals("OLD_VERSION", StringComparison.OrdinalIgnoreCase)) return "旧版本";
            if (Category.Equals("ARCHIVED", StringComparison.OrdinalIgnoreCase)) return "归档";
            if (Category.Equals("MISCELLANEOUS", StringComparison.OrdinalIgnoreCase)) return "杂项";
            return string.IsNullOrWhiteSpace(Category) ? "文件" : Category;
        }
    }
    public string SizeText
    {
        get
        {
            if (SizeInBytes <= 0) return "";
            var mb = SizeInBytes / 1024d / 1024d;
            return mb >= 1 ? $"{mb:0.#} MB" : $"{SizeInBytes / 1024d:0.#} KB";
        }
    }
    public string UploadedText => UploadedAt is null
        ? ""
        : UploadedAt.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public string MetaText
    {
        get
        {
            var parts = new[] { VersionText, SizeText, UploadedText }
                .Where(x => !string.IsNullOrWhiteSpace(x));
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>本地 Mods 目录里扫描到的已安装模组。</summary>
public sealed class LocalModInfo
{
    public string DirectoryPath { get; set; } = "";
    public string UniqueId { get; set; } = "";
    public string Name { get; set; } = "";
    public string FolderName => string.IsNullOrWhiteSpace(DirectoryPath)
        ? "" : Path.GetFileName(DirectoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    public string Version { get; set; } = "";
    public int NexusId { get; set; }
    public bool Enabled { get; set; } = true;
    public List<string> UpdateKeys { get; } = new();
}
