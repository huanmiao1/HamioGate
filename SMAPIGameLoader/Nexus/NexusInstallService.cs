using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SMAPIGameLoader.Nexus;

namespace SMAPIGameLoader.Nexus;

public sealed class ModInstallResult
{
    public string ModDirectory { get; init; } = "";
    public string ModName { get; init; } = "";
    public string UniqueId { get; init; } = "";
    public string Version { get; init; } = "";
}

/// <summary>
/// 下载 → 校验 → 解压 → 导入 HamioGate/Mods 的完整流程。
/// 所有临时文件都放在系统临时目录，失败时不会污染 Mods；解压时拒绝 Zip Slip 路径。
/// </summary>
public sealed class ModInstallService
{
    readonly NexusApiClient _api;
    readonly string _modsRoot;

    public ModInstallService(NexusApiClient api, string modsRoot)
    {
        _api = api;
        _modsRoot = modsRoot;
    }

    public async Task<ModInstallResult> DownloadAndInstallAsync(
        NexusMod mod,
        NexusFile file,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var url = file.DownloadUrl;
        // API 返回的 download_url 有时是网页地址；只有看起来像直链时才直接用，
        // 否则统一走 Nexus 的 download_link 端点拿带时效的直链。
        if (string.IsNullOrWhiteSpace(url) || !LooksLikeDirectFile(url))
            url = await _api.GetDownloadUrlAsync(mod.GameDomain, mod.ModId, file.FileId, ct).ConfigureAwait(false);

        var tempRoot = Path.Combine(Path.GetTempPath(), "hamiogate-nexus", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var fileName = SanitizeFileName(
            string.IsNullOrWhiteSpace(file.FileName) ? file.Name : file.FileName,
            "mod-" + file.FileId);
        if (fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("当前只内置 ZIP 解压；7z/RAR 需要额外解压库，未加入本项目依赖。");
        if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            fileName += ".zip";
        var zipPath = Path.Combine(tempRoot, fileName);

        try
        {
            await DownloadFileAsync(url, zipPath, progress, ct).ConfigureAwait(false);
            progress?.Report(100);
            // 解压和复制是同步 IO，放到线程池，避免大包卡住 Avalonia UI 线程。
            return await Task.Run(() => ImportZip(zipPath, file, ct), ct).ConfigureAwait(false);
        }
        finally
        {
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
        }
    }

    async Task DownloadFileAsync(string url, string target, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await _api.HttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? 0;
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var output = File.Create(target);
        var buffer = new byte[81920];
        long read = 0;
        while (true)
        {
            var n = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (n <= 0) break;
            await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            read += n;
            if (total > 0) progress?.Report(read * 100d / total);
        }
    }

    ModInstallResult ImportZip(string zipPath, NexusFile file, CancellationToken ct)
    {
        var staging = Path.Combine(Path.GetTempPath(), "hamiogate-nexus-stage", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var relative = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (string.IsNullOrWhiteSpace(relative) || relative.EndsWith("/", StringComparison.Ordinal))
                        continue;

                    var full = Path.GetFullPath(Path.Combine(staging, relative));
                    if (!full.StartsWith(Path.GetFullPath(staging) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new InvalidDataException("压缩包包含非法路径，已中止导入。");

                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    entry.ExtractToFile(full, true);
                }
            }

            var manifest = Directory.EnumerateFiles(staging, "manifest.json", SearchOption.AllDirectories)
                .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar))
                .FirstOrDefault();
            if (manifest == null)
                throw new InvalidDataException("压缩包内没有找到 manifest.json，可能不是 SMAPI 模组包。");

            var manifestDir = Path.GetDirectoryName(manifest)!;
            var modName = ReadManifestName(manifest);
            var uniqueId = ReadManifestUniqueId(manifest);
            var version = ReadManifestVersion(manifest);
            var targetName = manifestDir.Equals(staging, StringComparison.OrdinalIgnoreCase)
                ? SanitizeFileName(modName.Length > 0 ? modName : Path.GetFileNameWithoutExtension(zipPath), "Mod")
                : SanitizeFileName(Path.GetFileName(manifestDir), "Mod");

            Directory.CreateDirectory(_modsRoot);
            var target = Path.Combine(_modsRoot, targetName);
            target = MakeUniqueDirectory(target);
            if (manifestDir.Equals(staging, StringComparison.OrdinalIgnoreCase))
                Directory.Move(staging, target);
            else
                Directory.Move(manifestDir, target);

            return new ModInstallResult
            {
                ModDirectory = target,
                ModName = string.IsNullOrWhiteSpace(modName) ? targetName : modName,
                UniqueId = uniqueId,
                Version = version
            };
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
        }
    }

    static bool LooksLikeDirectFile(string url)
    {
        var lower = url.ToLowerInvariant();
        return lower.Contains(".zip") || lower.Contains(".7z") || lower.Contains(".rar") ||
               lower.Contains("/download/") || lower.Contains("download_link");
    }

    static string MakeUniqueDirectory(string target)
    {
        if (!Directory.Exists(target)) return target;
        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{target} ({i})";
            if (!Directory.Exists(candidate)) return candidate;
        }
        return target + " (" + Guid.NewGuid().ToString("N")[..6] + ")";
    }

    static string ReadManifestName(string path) => ReadManifestField(path, "Name", "name");
    static string ReadManifestUniqueId(string path) => ReadManifestField(path, "UniqueID", "uniqueID", "unique_id");
    static string ReadManifestVersion(string path) => ReadManifestField(path, "Version", "version");

    static string ReadManifestField(string path, params string[] names)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            foreach (var name in names)
            {
                if (!doc.RootElement.TryGetProperty(name, out var value)) continue;
                if (value.ValueKind == System.Text.Json.JsonValueKind.String) return value.GetString() ?? "";
            }
        }
        catch { }
        return "";
    }

    static string SanitizeFileName(string name, string fallback)
    {
        var cleaned = Regex.Replace(name ?? "", @"[\\/:*?""<>|]", "_").Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = fallback;
        return cleaned.Length > 90 ? cleaned[..90] : cleaned;
    }
}
