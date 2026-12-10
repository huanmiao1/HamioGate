using Android.App;
using SMAPIGameLoader.UI;
using Android.Content;
using System;
using System.IO;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Tool;

/// <summary>
/// 所有导出统一走系统“保存到”选择器，让用户自己决定保存目录。
/// </summary>
internal static class ExportDestinationTool
{
    public const int RequestCode = 2301;

    static string pendingSource;
    static string pendingName;
    static Action<string> pendingSuccess;
    static Action<Exception> pendingError;
    static bool pendingDeleteSource;
    static bool busy;

    public static bool Export(Activity activity, string sourcePath, string suggestedName,
        string mimeType, Action<string> onSuccess, Action<Exception> onError,
        bool deleteSourceAfter = true)
    {
        if (busy)
        {
            ToastNotifyTool.Notify(LanguageManager.T("已有导出任务正在进行"));
            return false;
        }
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            onError?.Invoke(new Exception("导出源文件不存在"));
            return false;
        }

        pendingSource = sourcePath;
        pendingName = suggestedName ?? Path.GetFileName(sourcePath);
        pendingSuccess = onSuccess;
        pendingError = onError;
        pendingDeleteSource = deleteSourceAfter;

        try
        {
            var intent = new Intent(Intent.ActionCreateDocument);
            intent.SetType(string.IsNullOrWhiteSpace(mimeType) ? "application/octet-stream" : mimeType);
            intent.PutExtra(Intent.ExtraTitle, pendingName);
            busy = true;
            activity.StartActivityForResult(intent, RequestCode);
            return true;
        }
        catch (Exception ex)
        {
            ResetPending();
            onError?.Invoke(ex);
            return false;
        }
    }

    public static bool HandleActivityResult(Context context, int requestCode,
        Result resultCode, Intent data)
    {
        if (requestCode != RequestCode)
            return false;

        var source = pendingSource;
        var name = pendingName;
        var success = pendingSuccess;
        var error = pendingError;
        var deleteSource = pendingDeleteSource;
        ResetPending();

        if (resultCode != Result.Ok || data?.Data == null)
        {
            CleanupSource(source, deleteSource);
            return true;
        }

        var uri = data.Data;
        Task.Run(() =>
        {
            Exception failure = null;
            try
            {
                using var input = File.OpenRead(source);
                using var output = context.ContentResolver.OpenOutputStream(uri, "wt");
                if (output == null)
                    throw new Exception("无法写入所选目录");
                input.CopyTo(output);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                CleanupSource(source, deleteSource);
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (failure == null)
                    success?.Invoke(name);
                else
                    error?.Invoke(failure);
            });
        });

        return true;
    }

    static void ResetPending()
    {
        pendingSource = null;
        pendingName = null;
        pendingSuccess = null;
        pendingError = null;
        pendingDeleteSource = false;
        busy = false;
    }

    static void CleanupSource(string path, bool delete)
    {
        if (!delete || string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 临时文件清理失败不影响导出结果
        }
    }
}
