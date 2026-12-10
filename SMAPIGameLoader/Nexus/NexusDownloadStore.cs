using Android.App;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SMAPIGameLoader.Nexus;

public static class NexusDownloadStatus
{
    public const string Queued = "queued";
    public const string Downloading = "downloading";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string Installed = "installed";
    public const string Saved = "saved";
    public const string Paused = "paused";
    public const string Installing = "installing";
    public const string Saving = "saving";
}

public sealed class NexusDownloadRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string UserAgent { get; set; } = "";
    public string Cookie { get; set; } = "";
    public string Referer { get; set; } = "";
    public long ManagerId { get; set; } = -1;
    public string LocalUri { get; set; } = "";
    public string LocalPath { get; set; } = "";
    public string PartialPath { get; set; } = "";
    public string InstallTargetPath { get; set; } = "";
    public string SaveUri { get; set; } = "";
    public string SaveDisplayName { get; set; } = "";
    public bool FinalizeStarted { get; set; }
    public bool IsZip { get; set; }
    public bool InstallAfterDownload { get; set; }
    public bool SaveAfterDownload { get; set; }
    /// <summary>安装目标是某个 Mod 文件夹，下载完成后按翻译包覆盖，而不是新建 Mod。</summary>
    public bool TranslationTarget { get; set; }
    public string Status { get; set; } = NexusDownloadStatus.Queued;
    public int Progress { get; set; }
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public string Error { get; set; } = "";
    public long CreatedAt { get; set; } = DateTimeOffset.Now.ToUnixTimeSeconds();
}

/// <summary>
/// 下载记录持久化：浏览器下载、下载中心、完成后的安装/保存都读同一份记录。
/// 记录只保存元数据；文件仍由 DownloadManager 或缓存目录持有。
/// </summary>
public static class NexusDownloadStore
{
    const string Prefs = "hamiogate_downloads";
    const string Key = "records_v1";
    static readonly object Sync = new();
    static List<NexusDownloadRecord> records;

    static Android.Content.ISharedPreferences Preferences =>
        Application.Context.GetSharedPreferences(Prefs, Android.Content.FileCreationMode.Private);

    static void EnsureLoaded()
    {
        if (records != null) return;
        lock (Sync)
        {
            if (records != null) return;
            try
            {
                var json = Preferences.GetString(Key, "");
                records = string.IsNullOrWhiteSpace(json)
                    ? new List<NexusDownloadRecord>()
                    : JsonConvert.DeserializeObject<List<NexusDownloadRecord>>(json)
                      ?? new List<NexusDownloadRecord>();
            }
            catch
            {
                records = new List<NexusDownloadRecord>();
            }
        }
    }

    static void Persist()
    {
        try
        {
            Preferences.Edit().PutString(Key, JsonConvert.SerializeObject(records)).Apply();
        }
        catch { }
    }

    public static IReadOnlyList<NexusDownloadRecord> List()
    {
        EnsureLoaded();
        lock (Sync)
            return records.OrderByDescending(x => x.CreatedAt).Select(Clone).ToList();
    }

    public static NexusDownloadRecord Find(string id)
    {
        EnsureLoaded();
        lock (Sync)
        {
            var hit = records.FirstOrDefault(x => x.Id == id);
            return hit == null ? null : Clone(hit);
        }
    }

    public static NexusDownloadRecord FindByManagerId(long managerId)
    {
        EnsureLoaded();
        lock (Sync)
        {
            var hit = records.FirstOrDefault(x => x.ManagerId == managerId);
            return hit == null ? null : Clone(hit);
        }
    }

    public static NexusDownloadRecord Add(string title, string fileName, string sourceUrl,
        long managerId, bool isZip, bool installAfter, bool saveAfter,
        string installTargetPath = "", string saveUri = "", string saveDisplayName = "",
        string userAgent = "", string cookie = "", string referer = "",
        bool translationTarget = false)
    {
        EnsureLoaded();
        var item = new NexusDownloadRecord
        {
            Title = title ?? "",
            FileName = fileName ?? "",
            SourceUrl = sourceUrl ?? "",
            ManagerId = managerId,
            IsZip = isZip,
            InstallAfterDownload = installAfter,
            SaveAfterDownload = saveAfter,
            TranslationTarget = translationTarget,
            InstallTargetPath = installTargetPath ?? "",
            SaveUri = saveUri ?? "",
            SaveDisplayName = saveDisplayName ?? "",
            UserAgent = userAgent ?? "",
            Cookie = cookie ?? "",
            Referer = referer ?? "",
            CreatedAt = DateTimeOffset.Now.ToUnixTimeSeconds()
        };
        lock (Sync)
        {
            records.Insert(0, item);
            if (records.Count > 80)
                records.RemoveRange(80, records.Count - 80);
            Persist();
        }
        return Clone(item);
    }

    public static void Update(NexusDownloadRecord item, bool persist = true)
    {
        if (item == null) return;
        EnsureLoaded();
        lock (Sync)
        {
            var index = records.FindIndex(x => x.Id == item.Id);
            if (index < 0) return;
            records[index] = Clone(item);
            if (persist) Persist();
        }
    }

    public static void Remove(string id)
    {
        EnsureLoaded();
        lock (Sync)
        {
            records.RemoveAll(x => x.Id == id);
            Persist();
        }
    }

    public static void ClearFinished()
    {
        EnsureLoaded();
        lock (Sync)
        {
            records.RemoveAll(x => x.Status == NexusDownloadStatus.Completed ||
                                  x.Status == NexusDownloadStatus.Failed ||
                                  x.Status == NexusDownloadStatus.Installed ||
                                  x.Status == NexusDownloadStatus.Saved);
            Persist();
        }
    }

    static NexusDownloadRecord Clone(NexusDownloadRecord x) => new()
    {
        Id = x.Id,
        Title = x.Title,
        FileName = x.FileName,
        SourceUrl = x.SourceUrl,
        UserAgent = x.UserAgent,
        Cookie = x.Cookie,
        Referer = x.Referer,
        ManagerId = x.ManagerId,
        LocalUri = x.LocalUri,
        LocalPath = x.LocalPath,
        PartialPath = x.PartialPath,
        InstallTargetPath = x.InstallTargetPath,
        SaveUri = x.SaveUri,
        SaveDisplayName = x.SaveDisplayName,
        FinalizeStarted = x.FinalizeStarted,
        IsZip = x.IsZip,
        InstallAfterDownload = x.InstallAfterDownload,
        SaveAfterDownload = x.SaveAfterDownload,
        TranslationTarget = x.TranslationTarget,
        Status = x.Status,
        Progress = x.Progress,
        BytesDownloaded = x.BytesDownloaded,
        TotalBytes = x.TotalBytes,
        Error = x.Error,
        CreatedAt = x.CreatedAt
    };
}
