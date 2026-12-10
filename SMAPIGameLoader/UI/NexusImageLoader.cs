using Android.Graphics;
using Android.Widget;
using System;
using System.IO;
using Path = System.IO.Path;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 轻量图片加载：磁盘缓存 + 按最大边采样，避免 Nexus 的大截图把内存撑爆。
/// 不引入 Glide/Picasso，保持 APK 依赖最少。
/// </summary>
internal static class NexusImageLoader
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        http.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent", "HamioGate/1.1.0 (Android; +https://github.com/hamiogate)");
        return http;
    }

    public static async Task LoadAsync(ImageView target, string url, CancellationToken ct = default)
    {
        if (target == null || string.IsNullOrWhiteSpace(url)) return;

        try
        {
            var bitmap = await GetBitmapAsync(url, ct).ConfigureAwait(false);
            if (bitmap == null || ct.IsCancellationRequested) return;
            target.Post(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    target.SetImageBitmap(bitmap);
                    target.SetScaleType(ImageView.ScaleType.CenterCrop);
                }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* 图片失败不阻断详情页，保留绿色占位底 */ }
    }

    static async Task<Bitmap> GetBitmapAsync(string url, CancellationToken ct)
    {
        var cacheFile = CachePath(url);
        if (File.Exists(cacheFile))
        {
            var cached = DecodeFile(cacheFile, ct);
            if (cached != null) return cached;
        }

        using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, 81920, ct).ConfigureAwait(false);
        var bytes = buffer.ToArray();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            await File.WriteAllBytesAsync(cacheFile, bytes, ct).ConfigureAwait(false);
        }
        catch (Exception) { /* 缓存失败仍然显示 */ }

        return DecodeBytes(bytes);
    }

    static Bitmap DecodeFile(string path, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var bytes = File.ReadAllBytes(path);
            return DecodeBytes(bytes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    static Bitmap DecodeBytes(byte[] bytes)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;

        var sample = 1;
        while (Math.Max(bounds.OutWidth / sample, bounds.OutHeight / sample) > 1600)
            sample *= 2;

        var options = new BitmapFactory.Options
        {
            InSampleSize = sample,
            InPreferredConfig = Bitmap.Config.Argb8888
        };
        return BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, options);
    }

    static string CachePath(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
        var dir = Path.Combine(Android.App.Application.Context.CacheDir!.AbsolutePath, "nexus-images");
        return Path.Combine(dir, hash[..24] + ".img");
    }
}
