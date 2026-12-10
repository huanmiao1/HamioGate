using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Nexus;

/// <summary>
/// 纯 .NET 的分段下载器：把文件切成若干块，用多条 HTTP Range 连接同时下载，
/// 每块写进同一个预分配文件。支持 .seg 台账，暂停后继续只补没下完的分段。
/// 不依赖 Android API，方便在桌面端用同样的代码做完整性测试。
/// </summary>
public static class NexusMultiPartDownloader
{
    const int BufferSize = 64 * 1024;
    public const long MinChunkBytes = 512 * 1024;

    sealed class SegmentState
    {
        public long Total { get; set; }
        public long[] Starts { get; set; } = Array.Empty<long>();
        public long[] Ends { get; set; } = Array.Empty<long>();
        public long[] Done { get; set; } = Array.Empty<long>();
    }

    public sealed class Result
    {
        public long Bytes { get; init; }
        public int Threads { get; init; }
    }

    public static async Task<Result> DownloadAsync(HttpClient http, string url,
        IReadOnlyDictionary<string, string> headers, string partPath, long total,
        int threads, Action<long> onProgress, Action<long> onReset,
        CancellationToken ct)
    {
        var segmentsPath = partPath + ".seg";
        long[] starts;
        long[] ends;
        long[] done;

        if (!TryLoadSegments(segmentsPath, partPath, total,
                out starts, out ends, out done))
        {
            // 不能用 floor(total/threads) 当每段长度：128 段乘以这个长度
            // 可能小于文件总长，最后几个字节会没有线程负责，ZIP 的中央目录
            // 尾部就会留下 0，出现 “End of Central Directory record could not be found”。
            // 这里按 i/count 的边界精确切分，保证最后一段一定落在 total - 1。
            var count = (int)Math.Min(Math.Max(1, threads),
                Math.Max(1, (total + MinChunkBytes - 1) / MinChunkBytes));
            starts = new long[count];
            ends = new long[count];
            done = new long[count];
            for (var i = 0; i < count; i++)
            {
                starts[i] = total * i / count;
                ends[i] = total * (i + 1) / count - 1;
            }
            if (starts[0] != 0 || ends[^1] != total - 1)
                throw new IOException("下载分段计算错误。");
            TryDelete(partPath);
        }

        using (var seed = new FileStream(partPath, FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.ReadWrite))
        {
            seed.SetLength(total);
        }

        var already = done.Sum();
        onReset?.Invoke(already);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var workers = new Task[starts.Length];
        for (var i = 0; i < starts.Length; i++)
        {
            var index = i;
            workers[i] = Task.Run(() => RunChunkAsync(http, url, headers, partPath,
                total, starts[index], ends[index], done, index, onProgress, linked.Token));
        }

        try
        {
            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        catch
        {
            try { linked.Cancel(); } catch { }
            try { await Task.WhenAll(workers).ConfigureAwait(false); } catch { }
            SaveSegments(segmentsPath, total, starts, ends, done);
            throw;
        }

        ct.ThrowIfCancellationRequested();
        for (var i = 0; i < done.Length; i++)
        {
            var span = ends[i] - starts[i] + 1;
            if (done[i] != span)
                throw new IOException("分段下载不完整，请重新下载。");
        }
        var length = new FileInfo(partPath).Length;
        if (length != total)
            throw new IOException("下载未完成，文件大小不一致。");
        TryDelete(segmentsPath);
        return new Result { Bytes = total, Threads = starts.Length };
    }

    static async Task RunChunkAsync(HttpClient http, string url,
        IReadOnlyDictionary<string, string> headers, string partPath, long total,
        long start, long end, long[] done, int index, Action<long> onProgress,
        CancellationToken ct)
    {
        var position = start + Interlocked.Read(ref done[index]);
        var failures = 0;
        while (position <= end)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                ApplyHeaders(request, headers);
                request.Headers.TryAddWithoutValidation(
                    "Range", $"bytes={position}-{end}");
                using var response = await http.SendAsync(request,
                    HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    throw new IOException("HTTP 416");

                if (response.StatusCode != HttpStatusCode.PartialContent)
                    throw new IOException("HTTP " + (int)response.StatusCode);

                var media = response.Content.Headers.ContentType?.MediaType ?? "";
                if (media.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new InvalidDataException("Nexus 返回了登录页或错误页，请重新登录后再下载。");

                var range = response.Content.Headers.ContentRange;
                if (range == null || range.From != position ||
                    range.To != Math.Min(end, total - 1) ||
                    (range.Length.HasValue && range.Length.Value != total))
                    throw new IOException("服务器返回了错误的 Range 分段。");

                await using var input = await response.Content
                    .ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = new FileStream(partPath, FileMode.Open,
                    FileAccess.Write, FileShare.ReadWrite);
                output.Seek(position, SeekOrigin.Begin);

                var buffer = new byte[BufferSize];
                while (position <= end)
                {
                    ct.ThrowIfCancellationRequested();
                    var want = (int)Math.Min(buffer.Length, end - position + 1);
                    var read = await input.ReadAsync(
                        buffer.AsMemory(0, want), ct).ConfigureAwait(false);
                    if (read <= 0) break;
                    await output.WriteAsync(
                        buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    position += read;
                    Interlocked.Exchange(ref done[index], position - start);
                    onProgress?.Invoke(read);
                }
                if (position > end) return;
                throw new IOException("连接提前中断。");
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                failures++;
                if (failures >= 4) throw;
                await Task.Delay(300 * failures, ct).ConfigureAwait(false);
            }
        }
    }

    public static void ApplyHeaders(HttpRequestMessage request,
        IReadOnlyDictionary<string, string> headers)
    {
        if (headers == null) return;
        foreach (var pair in headers)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) ||
                string.IsNullOrWhiteSpace(pair.Value))
                continue;
            request.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
        }
    }

    static bool TryLoadSegments(string path, string partPath, long total,
        out long[] starts, out long[] ends, out long[] done)
    {
        starts = Array.Empty<long>();
        ends = Array.Empty<long>();
        done = Array.Empty<long>();
        try
        {
            if (!File.Exists(path) || !File.Exists(partPath)) return false;
            if (new FileInfo(partPath).Length != total) return false;

            var state = JsonSerializer.Deserialize<SegmentState>(File.ReadAllText(path));
            if (state == null || state.Total != total) return false;
            if (state.Starts.Length != state.Ends.Length ||
                state.Starts.Length != state.Done.Length ||
                state.Starts.Length == 0)
                return false;

            starts = state.Starts;
            ends = state.Ends;
            done = state.Done;
            for (var i = 0; i < done.Length; i++)
            {
                if (starts[i] < 0 || ends[i] < starts[i] || ends[i] >= total)
                    return false;
                if (i == 0 && starts[i] != 0) return false;
                if (i > 0 && starts[i] != ends[i - 1] + 1) return false;
                if (done[i] < 0) done[i] = 0;
                var span = ends[i] - starts[i] + 1;
                if (done[i] > span) done[i] = span;
            }
            if (ends[^1] != total - 1) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    static void SaveSegments(string path, long total, long[] starts,
        long[] ends, long[] done)
    {
        try
        {
            var state = new SegmentState
            {
                Total = total,
                Starts = starts,
                Ends = ends,
                Done = done
            };
            File.WriteAllText(path, JsonSerializer.Serialize(state));
        }
        catch { }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
