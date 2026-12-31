using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using SMAPIGameLoader.Launcher;
using System;
using System.IO;
using System.Text;

namespace SMAPIGameLoader.Tool;

/// <summary>
/// 把完整日志/报告写入系统 Download/HamioGate 目录（Android 10+ 用 MediaStore，无需存储权限；
/// Android 9 写到应用外部私有目录 Exports）。返回给用户可读的保存位置。
/// </summary>
internal static class ExportFileHelper
{
    public static string SaveTextToDownloads(string fileName, string content)
        => SaveBytesToDownloads(fileName,
            fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? "application/json" : "text/plain",
            Encoding.UTF8.GetBytes(content ?? ""));

    public static string SaveBytesToDownloads(string fileName, string mimeType, byte[] bytes)
    {
        fileName = SanitizeFileName(fileName);
        var app = Application.Context;
        var resolver = app.ContentResolver;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            Android.Net.Uri uri = null;
            try
            {
                var values = new ContentValues();
                values.Put(MediaStore.MediaColumns.DisplayName, fileName);
                values.Put(MediaStore.MediaColumns.MimeType, mimeType ?? "application/octet-stream");
                values.Put(MediaStore.MediaColumns.RelativePath,
                    Android.OS.Environment.DirectoryDownloads + "/HamioGate");

                uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values);
                if (uri == null) throw new IOException("MediaStore 创建文件失败");

                using (var stream = resolver.OpenOutputStream(uri, "w"))
                {
                    if (stream == null) throw new IOException("无法打开导出文件写入流");
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                }
                return "Download/HamioGate/" + fileName;
            }
            catch
            {
                try
                {
                    if (uri != null) resolver.Delete(uri, null, null);
                }
                catch { }
                return SaveToPrivateExports(fileName, bytes);
            }
        }

        return SaveToPrivateExports(fileName, bytes);
    }

    public static string SaveStreamToDownloads(string fileName, string srcFilePath)
    {
        fileName = SanitizeFileName(fileName);
        var app = Application.Context;
        var resolver = app.ContentResolver;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            Android.Net.Uri uri = null;
            try
            {
                var values = new ContentValues();
                values.Put(MediaStore.MediaColumns.DisplayName, fileName);
                values.Put(MediaStore.MediaColumns.MimeType, "text/plain");
                values.Put(MediaStore.MediaColumns.RelativePath,
                    Android.OS.Environment.DirectoryDownloads + "/HamioGate");
                uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values);
                if (uri == null) throw new IOException("MediaStore 创建文件失败");
                using (var src = new FileStream(srcFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var dst = resolver.OpenOutputStream(uri, "w"))
                {
                    if (dst == null) throw new IOException("无法写入输出流");
                    src.CopyTo(dst, 65536);
                }
                return "Download/HamioGate/" + fileName;
            }
            catch
            {
                try { if (uri != null) resolver.Delete(uri, null, null); } catch { }
            }
        }
        var dir = Path.Combine(FileTool.ExternalFilesDir, "Exports");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        using (var src = new FileStream(srcFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = new FileStream(path, FileMode.Create, FileAccess.Write))
            src.CopyTo(dst, 65536);
        return path;
    }

    public static string SaveTempFileToDownloads(string fileName, string mimeType, string tempFilePath)
    {
        var bytes = File.ReadAllBytes(tempFilePath);
        return SaveBytesToDownloads(fileName, mimeType, bytes);
    }

    static string SaveToPrivateExports(string fileName, byte[] bytes)
    {
        var dir = Path.Combine(FileTool.ExternalFilesDir, "Exports");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static string SanitizeFileName(string name)
    {
        var value = string.IsNullOrWhiteSpace(name) ? "export.txt" : name.Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        value = value.Replace('/', '_').Replace('\\', '_');
        return value.Length > 110 ? value.Substring(0, 110) : value;
    }
}
