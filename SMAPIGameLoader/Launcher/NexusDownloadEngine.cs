using Android.Content;
using Android.OS;
using Android.Widget;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 内置下载器：支持多线程分段下载、断点续传、暂停/继续，下载完成后按预先选好的
/// 安装目录或保存 URI 自动收尾。旧版本 DownloadManager 记录仍可继续在列表里查看。
/// </summary>
internal static class NexusDownloadEngine
{
    sealed class Running
    {
        public CancellationTokenSource Cancellation = new();
        public Task Task;
    }

    static readonly Dictionary<string, Running> Active = new();
    static readonly HashSet<string> Paused = new();
    static readonly HashSet<string> ResumeQueue = new();
    static readonly object Sync = new();
    const int BufferSize = 64 * 1024;
    const int ProgressIntervalMs = 200;
    const long MinRangedBytes = 1024 * 1024;

    public static bool IsActive(string id)
    {
        lock (Sync) return Active.ContainsKey(id);
    }

    public static bool Start(Context context, NexusDownloadRecord record)
    {
        if (context == null || record == null ||
            string.IsNullOrWhiteSpace(record.SourceUrl))
            return false;

        var app = context.ApplicationContext ?? context;
        Running running;
        lock (Sync)
        {
            if (Active.ContainsKey(record.Id)) return false;
            running = new Running();
            Active[record.Id] = running;
            Paused.Remove(record.Id);
            ResumeQueue.Remove(record.Id);
        }

        record.Status = NexusDownloadStatus.Queued;
        record.Error = "";
        NexusDownloadStore.Update(record);
        running.Task = Task.Run(() => RunAsync(app, record.Id, running, running.Cancellation.Token));
        return true;
    }

    public static void Pause(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        lock (Sync) Paused.Add(id);
        var record = NexusDownloadStore.Find(id);
        if (record != null)
        {
            record.Status = NexusDownloadStatus.Paused;
            NexusDownloadStore.Update(record);
        }
        CancelRunning(id);
    }

    public static void Stop(string id)
    {
        lock (Sync)
        {
            ResumeQueue.Remove(id);
            Paused.Remove(id);
        }
        CancelRunning(id);
    }

    static void CancelRunning(string id)
    {
        Running running;
        lock (Sync) running = Active.TryGetValue(id, out var hit) ? hit : null;
        try { running?.Cancellation.Cancel(); } catch { }
    }

    public static bool Resume(Context context, NexusDownloadRecord record)
    {
        if (record == null || string.IsNullOrWhiteSpace(record.SourceUrl)) return false;
        lock (Sync)
        {
            Paused.Remove(record.Id);
            if (Active.ContainsKey(record.Id))
            {
                // 上一段网络读取还在退出中，等它结束后自动续传。
                ResumeQueue.Add(record.Id);
                record.Status = NexusDownloadStatus.Queued;
                NexusDownloadStore.Update(record);
                return true;
            }
        }
        return Start(context, record);
    }

    static async Task RunAsync(Context context, string id, Running running, CancellationToken ct)
    {
        NexusDownloadRecord record = NexusDownloadStore.Find(id);
        var wasCompleted = false;
        ProgressReporter progress = null;
        try
        {
            if (record == null) return;
            var paths = BuildDownloadPaths(context, record.FileName, record.IsZip);
            record.PartialPath = paths.Part;
            record.LocalPath = "";
            record.Status = NexusDownloadStatus.Downloading;
            record.Error = "";
            NexusDownloadStore.Update(record);

            var threads = NexusDownloadSettings.Threads;
            // 暂停/继续时 .part 已经被预分配到完整大小，绝不能因为一次探测失败
            // 又退回单连接把进度清空。这里先看 .seg 台账，能续传就直接续传。
            var segmentPath = paths.Part + ".seg";
            var partLength = File.Exists(paths.Part) ? new FileInfo(paths.Part).Length : 0;
            var hasLedger = File.Exists(segmentPath);
            var knownTotal = record.TotalBytes > 0 ? record.TotalBytes : partLength;
            var resumable = hasLedger && partLength > 0 && knownTotal > 0 &&
                            partLength == knownTotal;
            progress = new ProgressReporter(record,
                resumable ? Math.Min(record.BytesDownloaded, knownTotal) : 0,
                resumable ? knownTotal : 0);
            progress.Start();

            using var http = CreateHttpClient();
            var headers = BuildHeaders(record);

            var ranged = false;
            if (resumable)
            {
                // 不再先发 Range 探测请求：续传只需要 .seg 里的分段台账。
                progress.SetTotal(knownTotal);
                var result = await NexusMultiPartDownloader.DownloadAsync(
                    http, record.SourceUrl, headers, paths.Part, knownTotal,
                    threads, progress.Add, progress.ResetTo, ct).ConfigureAwait(false);
                Console.WriteLine($"[NexusDownload] resumed bytes={result.Bytes} threads={result.Threads}");
                ranged = true;
            }
            else if (threads > 1)
            {
                var probe = await ProbeAsync(http, record, headers, ct).ConfigureAwait(false);
                if (probe.Ranged && probe.Total >= MinRangedBytes)
                {
                    progress.SetTotal(probe.Total);
                    var result = await NexusMultiPartDownloader.DownloadAsync(
                        http, record.SourceUrl, headers, paths.Part, probe.Total,
                        threads, progress.Add, progress.ResetTo, ct).ConfigureAwait(false);
                    Console.WriteLine($"[NexusDownload] ranged done bytes={result.Bytes} threads={result.Threads}");
                    ranged = true;
                }
                else if (probe.Total > 0)
                {
                    progress.SetTotal(probe.Total);
                }
            }

            if (!ranged)
                await DownloadSingleAsync(http, record, paths, headers, progress, ct)
                    .ConfigureAwait(false);

            progress.Stop();
            ct.ThrowIfCancellationRequested();
            Finish(record, paths);
            wasCompleted = true;
        }
        catch (System.OperationCanceledException)
        {
            // 暂停/删除由外部更新状态；必须停掉进度循环，否则旧的循环会在
            // 续传开始后继续写回旧进度，出现 22% 突然跳回 0% 的假象。
            try { progress?.Stop(); } catch { }
        }
        catch (Exception ex)
        {
            try { progress?.Stop(); } catch { }
            var latest = NexusDownloadStore.Find(id);
            if (latest != null)
            {
                if (IsPaused(id))
                {
                    latest.Status = NexusDownloadStatus.Paused;
                }
                else
                {
                    latest.Status = NexusDownloadStatus.Failed;
                    latest.Error = LanguageManager.T("下载失败：{0}", ex.Message);
                    Console.WriteLine("[NexusDownload] failed " + ex);
                }
                NexusDownloadStore.Update(latest);
            }
        }
        finally
        {
            if (running != null)
            {
                var restart = false;
                lock (Sync)
                {
                    var active = Active.TryGetValue(id, out var hit) ? hit : null;
                    if (active != null && active.Cancellation.Token == ct)
                        Active.Remove(id);
                    Paused.Remove(id);
                    restart = ResumeQueue.Remove(id);
                }
                if (restart)
                {
                    var latest = NexusDownloadStore.Find(id);
                    if (latest != null) Start(context, latest);
                }
            }
        }

        if (wasCompleted)
        {
            var latest = NexusDownloadStore.Find(id);
            if (latest != null)
            {
                Notify(LanguageManager.T("下载完成：{0}", latest.FileName));
                try
                {
                    await DownloadActions.FinalizeAfterDownloadAsync(context, latest);
                }
                catch (Exception ex)
                {
                    latest.Status = NexusDownloadStatus.Completed;
                    latest.Error = LanguageManager.T("自动处理下载文件失败：{0}", ex.Message);
                    NexusDownloadStore.Update(latest);
                    Notify(latest.Error);
                }
            }
        }
    }

    // ------------------------------------------------------------------ HTTP

    static HttpClient CreateHttpClient()
    {
        // 超时交给 CancellationToken 控制；HttpClient 默认 100 秒会腰斩大文件下载。
        return new HttpClient(new HttpClientHandler())
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    static IReadOnlyDictionary<string, string> BuildHeaders(NexusDownloadRecord record)
    {
        var headers = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(record.UserAgent))
            headers["User-Agent"] = record.UserAgent;
        if (!string.IsNullOrWhiteSpace(record.Cookie))
            headers["Cookie"] = record.Cookie;
        if (!string.IsNullOrWhiteSpace(record.Referer))
            headers["Referer"] = record.Referer;
        headers["Accept-Encoding"] = "identity";
        return headers;
    }

    static async Task<(bool Ranged, long Total)> ProbeAsync(HttpClient http,
        NexusDownloadRecord record, IReadOnlyDictionary<string, string> headers,
        CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, record.SourceUrl);
            NexusMultiPartDownloader.ApplyHeaders(request, headers);
            request.Headers.TryAddWithoutValidation("Range", "bytes=0-0");
            using var response = await http.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var total = response.Content.Headers.ContentRange?.Length ?? 0;
                return (total > 0, total);
            }
            if (response.StatusCode == HttpStatusCode.OK)
            {
                // 服务器忽略 Range，只能走单连接。
                var length = response.Content.Headers.ContentLength ?? 0;
                return (false, length);
            }
            return (false, 0);
        }
        catch (Exception)
        {
            return (false, 0);
        }
    }

    // ------------------------------------------------------------------ 单连接

    static async Task DownloadSingleAsync(HttpClient http, NexusDownloadRecord record,
        DownloadPaths paths, IReadOnlyDictionary<string, string> headers,
        ProgressReporter progress, CancellationToken ct)
    {
        var segmentPath = paths.Part + ".seg";
        // 单连接没有分段台账，无法判断现有 .part 是“已经下载的字节”，
        // 还是多线程预分配出来的空洞。直接从头写，宁可重下，也不能把
        // 预分配的 0 当成已完成内容，最后得到一个打不开的 ZIP。
        TryDelete(paths.Part);
        TryDelete(segmentPath);

        using var request = new HttpRequestMessage(HttpMethod.Get, record.SourceUrl);
        NexusMultiPartDownloader.ApplyHeaders(request, headers);

        using var response = await http.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new IOException("HTTP " + (int)response.StatusCode);

        var media = response.Content.Headers.ContentType?.MediaType ?? "";
        if (media.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0)
            throw new InvalidDataException(
                "Nexus 返回了登录页或错误页，请重新登录后再下载。");

        var total = response.Content.Headers.ContentLength ?? 0;
        progress.SetTotal(total);
        progress.ResetTo(0);
        if (total > 0)
        {
            record.TotalBytes = total;
            record.BytesDownloaded = 0;
            record.Progress = 0;
            NexusDownloadStore.Update(record);
        }

        await using var input = await response.Content.ReadAsStreamAsync(ct)
            .ConfigureAwait(false);
        await using var output = new FileStream(paths.Part, FileMode.Create,
            FileAccess.Write, FileShare.Read);
        var buffer = new byte[BufferSize];
        long written = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct)
                .ConfigureAwait(false);
            if (read <= 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            written += read;
            progress.Add(read);
        }

        if (total > 0 && written != total)
            throw new IOException("下载未完成，文件大小不一致。");
        if (total > 0)
            record.BytesDownloaded = written;
    }

    // ------------------------------------------------------------------ 收尾

    static void Finish(NexusDownloadRecord record, DownloadPaths paths)
    {
        var length = new FileInfo(paths.Part).Length;
        if (record.TotalBytes > 0 && length != record.TotalBytes)
            throw new IOException("下载未完成，文件大小不一致。");
        ValidateArchive(record, paths.Part);
        MoveToFinal(record, paths);
    }

    static void ValidateArchive(NexusDownloadRecord record, string path)
    {
        var looksLikeZip = record.IsZip ||
            path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        if (!looksLikeZip) return;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            if (archive.Entries.Count == 0)
                throw new InvalidDataException("压缩包是空的。");
        }
        catch (Exception ex) when (
            ex is InvalidDataException || ex is EndOfStreamException)
        {
            throw new IOException(
                "下载的 ZIP 文件不完整或已损坏，请重新下载。", ex);
        }
    }

    static void MoveToFinal(NexusDownloadRecord record, DownloadPaths paths)
    {
        var length = new FileInfo(paths.Part).Length;
        File.Move(paths.Part, paths.Final, true);
        TryDelete(paths.Part + ".seg");
        record.LocalPath = paths.Final;
        record.PartialPath = "";
        record.BytesDownloaded = length;
        record.TotalBytes = length;
        record.Progress = 100;
        record.Status = NexusDownloadStatus.Completed;
        record.Error = "";
        NexusDownloadStore.Update(record);
    }

    // ------------------------------------------------------------------ 进度

    sealed class ProgressReporter
    {
        readonly NexusDownloadRecord record;
        readonly CancellationTokenSource stop = new();
        Task loop;
        long done;
        long total;

        public ProgressReporter(NexusDownloadRecord record,
            long initialDone = 0, long initialTotal = 0)
        {
            this.record = record;
            done = Math.Max(0, initialDone);
            total = Math.Max(0, initialTotal);
        }

        public void SetTotal(long value)
        {
            if (value > 0) Interlocked.Exchange(ref total, value);
        }

        public void ResetTo(long value) => Interlocked.Exchange(ref done, value);

        public void Add(long value) => Interlocked.Add(ref done, value);

        public void Start()
        {
            loop = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    try { await Task.Delay(ProgressIntervalMs, stop.Token); }
                    catch (System.OperationCanceledException) { break; }
                    Publish();
                }
            });
        }

        public void Stop()
        {
            try { stop.Cancel(); } catch { }
            Publish(true);
        }

        void Publish(bool force = false)
        {
            if (!force && stop.IsCancellationRequested) return;
            try
            {
                var current = Interlocked.Read(ref done);
                var size = Interlocked.Read(ref total);
                // 只改进度字段，不能整条覆盖，否则旧进度循环会把“已暂停”
                // 状态又写回“下载中”，也会把续传后的新进度踩掉。
                var latest = NexusDownloadStore.Find(record.Id);
                if (latest == null) return;
                latest.BytesDownloaded = current;
                if (size > 0)
                {
                    latest.TotalBytes = size;
                    latest.Progress = (int)Math.Max(0, Math.Min(99, current * 100L / size));
                }
                NexusDownloadStore.Update(latest);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ 工具

    static bool IsPaused(string id)
    {
        lock (Sync) return Paused.Contains(id);
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    static DownloadPaths BuildDownloadPaths(Context context, string fileName, bool isZip)
    {
        var storage = context.GetExternalFilesDir(null);
        var dir = Path.Combine(storage?.AbsolutePath ?? context.FilesDir.AbsolutePath,
            "Download");
        Directory.CreateDirectory(dir);
        var name = Sanitize(fileName, "nexus-download");
        var final = Path.Combine(dir, name);
        var part = final + ".part";
        if (isZip && string.IsNullOrWhiteSpace(Path.GetExtension(name)))
        {
            name += ".zip";
            final = Path.Combine(dir, name);
            part = final + ".part";
        }
        return new DownloadPaths { Final = final, Part = part };
    }

    static string Sanitize(string name, string fallback)
    {
        var value = string.IsNullOrWhiteSpace(name) ? fallback : name;
        foreach (var c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        value = value.Trim().TrimStart('.');
        return value.Length == 0 ? fallback : value;
    }

    static void Notify(string message)
    {
        new Handler(Looper.MainLooper).Post(() =>
        {
            try
            {
                Toast.MakeText(Android.App.Application.Context, message,
                    ToastLength.Short).Show();
            }
            catch { }
        });
    }

    sealed class DownloadPaths
    {
        public string Final { get; set; } = "";
        public string Part { get; set; } = "";
    }
}
