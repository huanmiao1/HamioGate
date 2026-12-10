using Android.App;
using Android.Content;
using Android.Widget;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 下载完成后的统一动作：复制到本地、打开安装目标选择、或调用系统“另存为”。
/// </summary>
internal static class DownloadActions
{
    static readonly object FinalizeSync = new();
    static readonly HashSet<string> Finalizing = new();
    public static bool IsZip(NexusDownloadRecord record)
        => record != null && (record.IsZip ||
            record.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    public static async Task<string> EnsureLocalFileAsync(Context context,
        NexusDownloadRecord record)
    {
        if (record == null) throw new InvalidOperationException("下载记录不存在。");
        if (!string.IsNullOrWhiteSpace(record.LocalPath) && File.Exists(record.LocalPath))
            return record.LocalPath;

        var uriText = record.LocalUri;
        if (string.IsNullOrWhiteSpace(uriText) && record.ManagerId >= 0)
        {
            try
            {
                var manager = (DownloadManager)context.GetSystemService(Context.DownloadService);
                uriText = manager?.GetUriForDownloadedFile(record.ManagerId)?.ToString() ?? "";
            }
            catch { }
        }
        if (!string.IsNullOrWhiteSpace(record.PartialPath) &&
            File.Exists(record.PartialPath))
            throw new IOException("文件还没有下载完成。");
        if (string.IsNullOrWhiteSpace(uriText))
            throw new IOException("下载文件还没有落盘。");

        var name = Sanitize(record.FileName, "nexus-download.zip");
        var dir = Path.Combine(context.CacheDir.AbsolutePath, "download-center");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, record.Id + "_" + name);
        if (File.Exists(target) && new FileInfo(target).Length > 0)
        {
            record.LocalPath = target;
            NexusDownloadStore.Update(record);
            return target;
        }

        var uri = Android.Net.Uri.Parse(uriText);
        if (uri.Scheme != null && uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(uri.Path, target, true);
        }
        else
        {
            using var input = context.ContentResolver.OpenInputStream(uri);
            if (input == null) throw new IOException("无法读取下载文件。");
            using var output = File.Create(target);
            input.CopyTo(output);
        }

        record.LocalPath = target;
        NexusDownloadStore.Update(record);
        return target;
    }

    public static void PauseDownload(Activity activity, NexusDownloadRecord record)
    {
        if (activity == null || record == null) return;
        if (record.ManagerId >= 0)
        {
            Toast.MakeText(activity, LanguageManager.T("旧下载任务不支持暂停，请重新下载。"),
                ToastLength.Long).Show();
            return;
        }
        NexusDownloadEngine.Pause(record.Id);
        Toast.MakeText(activity, LanguageManager.T("已暂停下载：{0}", record.FileName),
            ToastLength.Short).Show();
    }

    public static void ResumeDownload(Activity activity, NexusDownloadRecord record)
    {
        if (activity == null || record == null) return;
        if (record.ManagerId >= 0)
        {
            Toast.MakeText(activity, LanguageManager.T("旧下载任务不支持继续，请重新下载。"),
                ToastLength.Long).Show();
            return;
        }
        if (!NexusDownloadEngine.Resume(activity, record))
        {
            Toast.MakeText(activity, LanguageManager.T("无法继续下载，请重新下载。"),
                ToastLength.Long).Show();
            return;
        }
        Toast.MakeText(activity, LanguageManager.T("已继续下载：{0}", record.FileName),
            ToastLength.Short).Show();
    }

    public static void DeleteDownload(Activity activity, NexusDownloadRecord record,
        bool deleteFile)
    {
        if (activity == null || record == null) return;
        NexusDownloadEngine.Stop(record.Id);
        NexusDownloadStore.Remove(record.Id);
        if (!deleteFile)
        {
            Toast.MakeText(activity, LanguageManager.T("已删除记录，文件保留。"),
                ToastLength.Short).Show();
            return;
        }

        Task.Run(() =>
        {
            try
            {
                for (var i = 0; i < 15 && NexusDownloadEngine.IsActive(record.Id); i++)
                    System.Threading.Thread.Sleep(100);
                if (record.ManagerId >= 0)
                {
                    var manager = (DownloadManager)activity.GetSystemService(Context.DownloadService);
                    manager?.Remove(record.ManagerId);
                }
                DeletePath(record.LocalPath);
                DeletePath(record.PartialPath);
                DeleteDocument(activity, record.SaveUri);
                activity.RunOnUiThread(() => Toast.MakeText(activity,
                    LanguageManager.T("已删除记录和文件。"), ToastLength.Short).Show());
            }
            catch (Exception ex)
            {
                activity.RunOnUiThread(() => Toast.MakeText(activity,
                    LanguageManager.T("删除文件失败：{0}", ex.Message),
                    ToastLength.Long).Show());
            }
        });
    }

    public static async Task FinalizeAfterDownloadAsync(Context context,
        NexusDownloadRecord record)
    {
        if (context == null || record == null) return;
        var installTarget = record.InstallTargetPath ?? "";
        var saveUri = record.SaveUri ?? "";
        if (string.IsNullOrWhiteSpace(installTarget) && string.IsNullOrWhiteSpace(saveUri))
            return;
        lock (FinalizeSync)
        {
            var current = NexusDownloadStore.Find(record.Id);
            if (current == null || current.FinalizeStarted ||
                !Finalizing.Add(record.Id)) return;
            record.FinalizeStarted = true;
        }
        record.Error = "";
        NexusDownloadStore.Update(record);
        string path = null;
        try
        {
            path = await EnsureLocalFileAsync(context, record);
            if (!string.IsNullOrWhiteSpace(saveUri))
            {
                record.Status = NexusDownloadStatus.Saving;
                NexusDownloadStore.Update(record);
                using (var input = File.OpenRead(path))
                using (var output = context.ContentResolver.OpenOutputStream(
                    Android.Net.Uri.Parse(saveUri), "wt"))
                {
                    if (output == null) throw new IOException("无法写入所选保存位置。");
                    input.CopyTo(output);
                }

                record.Status = NexusDownloadStatus.Saved;
                record.LocalPath = "";
                NexusDownloadStore.Update(record);
                DeletePath(path);
                Notify(context, LanguageManager.T("已保存到所选位置：{0}",
                    string.IsNullOrWhiteSpace(record.SaveDisplayName)
                        ? record.FileName : record.SaveDisplayName));
                return;
            }

            record.Status = NexusDownloadStatus.Installing;
            NexusDownloadStore.Update(record);
            await ModZipImportService.ImportAsync(path, installTarget, default,
                record.Title, "", "", record.TranslationTarget);
            record.Status = NexusDownloadStatus.Installed;
            record.LocalPath = "";
            NexusDownloadStore.Update(record);
            DeletePath(path);
            Notify(context, record.TranslationTarget
                ? LanguageManager.T("已把翻译覆盖到：{0}", Path.GetFileName(installTarget))
                : LanguageManager.T("已安装到 Mods：{0}", record.FileName));
        }
        catch (Exception ex)
        {
            // ZIP 尾部缺少 End of Central Directory，说明下载内容不完整。
            // 这不是“重试安装”能解决的，删掉坏文件并回到可重新下载的状态，
            // 否则用户会一直对着同一个坏包点重试。
            var corruptZip = ex is InvalidDataException ||
                ex.Message.IndexOf("End of Central Directory",
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                ex.Message.IndexOf("ZIP 文件不完整",
                    StringComparison.OrdinalIgnoreCase) >= 0 ||
                ex.Message.IndexOf("压缩包是空的",
                    StringComparison.OrdinalIgnoreCase) >= 0;
            if (corruptZip)
            {
                DeletePath(path);
                record.LocalPath = "";
                record.PartialPath = "";
                record.BytesDownloaded = 0;
                record.Progress = 0;
                record.Status = NexusDownloadStatus.Failed;
                record.Error = LanguageManager.T(
                    "下载的 ZIP 文件不完整或已损坏，已删除，请重新下载。");
            }
            else
            {
                record.Status = NexusDownloadStatus.Completed;
                record.Error = LanguageManager.T("自动安装或保存失败：{0}", ex.Message);
            }
            NexusDownloadStore.Update(record);
            Notify(context, record.Error);
        }
        finally
        {
            lock (FinalizeSync) Finalizing.Remove(record.Id);
        }
    }

    /// <summary>
    /// 1.2.8 留下的坏包：下载记录已经是 completed，但其实 ZIP 末尾缺了
    /// 中央目录。进下载中心时把这些记录退回 failed，按钮才会变成“重新下载”，
    /// 而不是让用户一直点“重试安装”。
    /// </summary>
    public static void RepairCorruptCompletedDownloads()
    {
        foreach (var item in NexusDownloadStore.List())
        {
            try
            {
                if (item == null || item.Status != NexusDownloadStatus.Completed)
                    continue;
                if (string.IsNullOrWhiteSpace(item.Error) ||
                    item.Error.IndexOf("End of Central Directory",
                        StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var path = item.LocalPath;
                var broken = true;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    try
                    {
                        using var archive = ZipFile.OpenRead(path);
                        broken = archive.Entries.Count == 0;
                    }
                    catch (InvalidDataException) { broken = true; }
                    catch (EndOfStreamException) { broken = true; }
                    catch { continue; }
                }

                if (!broken) continue;
                DeletePath(path);
                DeletePath(item.PartialPath);
                DeletePath((item.PartialPath ?? "") + ".seg");
                var latest = NexusDownloadStore.Find(item.Id);
                if (latest == null) continue;
                latest.LocalPath = "";
                latest.PartialPath = "";
                latest.BytesDownloaded = 0;
                latest.Progress = 0;
                latest.FinalizeStarted = false;
                latest.Status = NexusDownloadStatus.Failed;
                latest.Error = LanguageManager.T(
                    "下载的 ZIP 文件不完整或已损坏，已删除，请重新下载。");
                NexusDownloadStore.Update(latest);
            }
            catch { }
        }
    }

    public static void RetryFinalize(Activity activity, NexusDownloadRecord record)
    {
        if (activity == null || record == null) return;
        record.FinalizeStarted = false;
        record.Error = "";
        NexusDownloadStore.Update(record);
        Toast.MakeText(activity, LanguageManager.T("正在重试安装或保存…"),
            ToastLength.Short).Show();
        _ = FinalizeAfterDownloadAsync(activity, record);
    }

    public static void OpenInstallTarget(Activity activity, NexusDownloadRecord record)
    {
        if (activity == null || record == null) return;
        if (!IsZip(record))
        {
            Toast.MakeText(activity, LanguageManager.T("只有 ZIP 才能安装到 Mods。"),
                ToastLength.Long).Show();
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var path = await EnsureLocalFileAsync(activity, record);
                activity.RunOnUiThread(() =>
                {
                    if (activity.IsFinishing) return;
                    var intent = new Intent(activity, typeof(ModInstallTargetActivity));
                    intent.PutExtra(ModInstallTargetActivity.ExtraZipPath, path);
                    intent.PutExtra(ModInstallTargetActivity.ExtraTitle,
                        string.IsNullOrWhiteSpace(record.Title) ? record.FileName : record.Title);
                    intent.PutExtra(ModInstallTargetActivity.ExtraRecordId, record.Id);
                    intent.PutExtra(ModInstallTargetActivity.ExtraSourceName,
                        string.IsNullOrWhiteSpace(record.FileName)
                            ? record.Title : record.FileName);
                    activity.StartActivity(intent);
                });
            }
            catch (Exception ex)
            {
                activity.RunOnUiThread(() =>
                    Toast.MakeText(activity,
                        LanguageManager.T("读取下载文件失败：{0}", ex.Message),
                        ToastLength.Long).Show());
            }
        });
    }

    public static void SaveToPhone(Activity activity, NexusDownloadRecord record)
    {
        if (activity == null || record == null) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var path = await EnsureLocalFileAsync(activity, record);
                activity.RunOnUiThread(() =>
                {
                    if (activity.IsFinishing) return;
                    var mime = IsZip(record) ? "application/zip" : "application/octet-stream";
                    ExportDestinationTool.Export(activity, path,
                        string.IsNullOrWhiteSpace(record.FileName)
                            ? Path.GetFileName(path)
                            : record.FileName,
                        mime,
                        name =>
                        {
                            var latest = NexusDownloadStore.Find(record.Id);
                            if (latest != null)
                            {
                                latest.Status = NexusDownloadStatus.Saved;
                                latest.Error = "";
                                NexusDownloadStore.Update(latest);
                            }
                            Toast.MakeText(activity,
                                LanguageManager.T("已保存到所选位置：{0}", name),
                                ToastLength.Long).Show();
                        },
                        ex => Toast.MakeText(activity,
                            LanguageManager.T("保存失败：{0}", ex.Message),
                            ToastLength.Long).Show(),
                        deleteSourceAfter: false);
                });
            }
            catch (Exception ex)
            {
                activity.RunOnUiThread(() =>
                    Toast.MakeText(activity,
                        LanguageManager.T("保存下载文件失败：{0}", ex.Message),
                        ToastLength.Long).Show());
            }
        });
    }

    static void DeletePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    static void DeleteDocument(Context context, string uriText)
    {
        if (string.IsNullOrWhiteSpace(uriText)) return;
        try
        {
            var uri = Android.Net.Uri.Parse(uriText);
            if (uri.Scheme != null &&
                uri.Scheme.Equals("content", StringComparison.OrdinalIgnoreCase))
                Android.Provider.DocumentsContract.DeleteDocument(
                    context.ContentResolver, uri);
        }
        catch { }
    }

    static void Notify(Context context, string message)
    {
        try
        {
            Android.OS.Handler handler = new(Android.OS.Looper.MainLooper);
            handler.Post(() => Toast.MakeText(context, message,
                ToastLength.Short).Show());
        }
        catch { }
    }

    static string Sanitize(string name, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(name) ? fallback : name;
        foreach (var c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        return value.Trim().Length == 0 ? fallback : value;
    }
}
