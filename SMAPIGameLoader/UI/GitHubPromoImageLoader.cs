using Android.Graphics;
using Android.Views;
using Android.Widget;
using System;
using System.Collections.Generic;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.UI;

/// <summary>
/// GitHub 仓库宣传图加载：磁盘缓存 + 有界内存字节缓存 + 并发合并下载 + 尺寸/比例校验。
/// 只把成功解码的图片设到 ImageView 并置为 Visible；失败保持调用方原来的隐藏占位，不闪空白框。
/// </summary>
internal static class GitHubPromoImageLoader
{
    const string BrowserUa =
        "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36";
    const int MaxBytes = 8 * 1024 * 1024;
    const long MaxMemoryCacheBytes = 24L * 1024 * 1024;
    const int MaxMemoryCacheItems = 32;

    static readonly HttpClient Http = CreateClient();
    static readonly object Sync = new();
    static readonly Dictionary<string, Task<byte[]>> InFlight = new Dictionary<string, Task<byte[]>>();
    static readonly Dictionary<string, byte[]> MemCache = new Dictionary<string, byte[]>();
    static readonly LinkedList<string> MemOrder = new LinkedList<string>();
    static long MemBytes;

    static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(22) };
    }

    public static async Task LoadAsync(ImageView target, string url, int maxEdge = 480,
        CancellationToken ct = default)
    {
        if (target == null || string.IsNullOrWhiteSpace(url)) return;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;

        Bitmap bitmap = null;
        try
        {
            byte[] bytes = await GetBytesAsync(url).WaitAsync(ct).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0 || ct.IsCancellationRequested) return;
            bitmap = DecodeSampled(bytes, maxEdge);
            if (bitmap == null || ct.IsCancellationRequested) return;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            return;
        }

        target.Post(() =>
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                target.SetScaleType(ImageView.ScaleType.CenterCrop);
                target.SetImageBitmap(bitmap);
                target.Visibility = ViewStates.Visible;
            }
            catch { }
        });
    }

    static async Task<byte[]> GetBytesAsync(string url)
    {
        Task<byte[]> task = null;
        byte[] cachedBytes = null;
        bool fromMemory = false;
        lock (Sync)
        {
            if (MemCache.TryGetValue(url, out cachedBytes) && cachedBytes != null)
            {
                fromMemory = true;
            }
            else if (!InFlight.TryGetValue(url, out task))
            {
                task = FetchBytesInternalAsync(url);
                InFlight[url] = task;
            }
        }
        if (fromMemory) return cachedBytes;

        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            lock (Sync)
            {
                if (InFlight.TryGetValue(url, out var cur) && ReferenceEquals(cur, task))
                    InFlight.Remove(url);
            }
        }
    }

    static async Task<byte[]> FetchBytesInternalAsync(string url)
    {
        string cacheFile = CachePath(url);
        try
        {
            if (File.Exists(cacheFile))
            {
                byte[] diskBytes = await File.ReadAllBytesAsync(cacheFile).ConfigureAwait(false);
                if (IsDecodableImage(diskBytes))
                {
                    PutMemory(url, diskBytes);
                    return diskBytes;
                }
            }
        }
        catch { }

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUa);
        req.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/png,image/*,*/*;q=0.8");
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, CancellationToken.None)
            .ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (contentType.Length > 0 &&
            !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Equals("binary/octet-stream", StringComparison.OrdinalIgnoreCase))
            return null;
        if (resp.Content.Headers.ContentLength.HasValue &&
            resp.Content.Headers.ContentLength.Value > MaxBytes)
            return null;

        await using var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[65536];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
        {
            ms.Write(buffer, 0, read);
            if (ms.Length > MaxBytes) return null;
        }
        byte[] bytes = ms.ToArray();
        if (!IsDecodableImage(bytes)) return null;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            await File.WriteAllBytesAsync(cacheFile, bytes).ConfigureAwait(false);
        }
        catch { }

        PutMemory(url, bytes);
        return bytes;
    }

    static bool IsDecodableImage(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 32) return false;
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            if (bounds.OutWidth < 80 || bounds.OutHeight < 40) return false;
            float ratio = bounds.OutWidth / (float)bounds.OutHeight;
            return ratio >= 0.6f && ratio <= 5.0f;
        }
        catch { return false; }
    }

    static Bitmap DecodeSampled(byte[] bytes, int maxEdge)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
        if (bounds.OutWidth < 80 || bounds.OutHeight < 40) return null;
        float ratio = bounds.OutWidth / (float)bounds.OutHeight;
        if (ratio < 0.6f || ratio > 5.0f) return null;

        int sample = 1;
        while (Math.Max(bounds.OutWidth / sample, bounds.OutHeight / sample) > maxEdge)
            sample *= 2;

        var options = new BitmapFactory.Options
        {
            InSampleSize = sample,
            InPreferredConfig = Bitmap.Config.Argb8888
        };
        return BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, options);
    }

    static void PutMemory(string url, byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0 || bytes.Length > 2 * 1024 * 1024) return;
        lock (Sync)
        {
            if (MemCache.ContainsKey(url)) return;
            MemCache[url] = bytes;
            MemOrder.AddLast(url);
            MemBytes += bytes.Length;
            while ((MemBytes > MaxMemoryCacheBytes || MemOrder.Count > MaxMemoryCacheItems) && MemOrder.First != null)
            {
                string oldest = MemOrder.First.Value;
                MemOrder.RemoveFirst();
                if (MemCache.TryGetValue(oldest, out var b))
                {
                    MemBytes -= b.Length;
                    MemCache.Remove(oldest);
                }
            }
        }
    }

    static void TouchLocked(string url)
    {
        // LinkedList 里顺序只作粗略 FIFO；命中时不搬移也能保持有界，这里保持 O(1) 不额外遍历。
    }

    static string CachePath(string url)
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        string dir = Path.Combine(Android.App.Application.Context.CacheDir!.AbsolutePath, "github-promos");
        return Path.Combine(dir, hash[..24] + ".img");
    }
}
