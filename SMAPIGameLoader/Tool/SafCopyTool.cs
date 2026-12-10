using Android.Content;
using Android.Provider;
using System;
using System.IO;

namespace SMAPIGameLoader.Tool;

/// <summary>
///     通过 SAF（ACTION_OPEN_DOCUMENT_TREE）递归复制用户选择的文件夹
/// </summary>
internal static class SafCopyTool
{
    const string ColDocumentId = "document_id";
    const string ColDisplayName = "display_name";
    const string ColMimeType = "mime_type";
    const string MimeDir = "vnd.android.document/directory";

    public static void CopyTree(Context context, Android.Net.Uri treeUri, string destRoot)
    {
        var rootDocId = DocumentsContract.GetTreeDocumentId(treeUri);
        var rootUri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, rootDocId);
        var name = QueryDisplayName(context, rootUri);
        if (string.IsNullOrWhiteSpace(name))
            name = "ImportedFolder";

        var dest = UniquePath(Path.Combine(destRoot, Sanitize(name)));
        Directory.CreateDirectory(dest);
        CopyChildren(context, treeUri, rootDocId, dest);
    }

    static string QueryDisplayName(Context context, Android.Net.Uri uri)
    {
        try
        {
            using var cursor = context.ContentResolver.Query(uri, new[] { ColDisplayName }, null, null, null);
            if (cursor != null && cursor.MoveToFirst())
                return cursor.GetString(0);
        }
        catch
        {
            // ignore
        }
        return null;
    }

    static void CopyChildren(Context context, Android.Net.Uri treeUri, string parentDocId, string destDir)
    {
        var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, parentDocId);
        var cursor = context.ContentResolver.Query(childrenUri,
            new[] { ColDocumentId, ColDisplayName, ColMimeType }, null, null, null);

        try
        {
            while (cursor != null && cursor.MoveToNext())
            {
                var docId = cursor.GetString(0);
                var name = Sanitize(cursor.GetString(1) ?? "unnamed");
                var mime = cursor.GetString(2) ?? "";

                if (mime == MimeDir)
                {
                    var childDir = Path.Combine(destDir, name);
                    Directory.CreateDirectory(childDir);
                    CopyChildren(context, treeUri, docId, childDir);
                    continue;
                }

                var docUri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, docId);
                var destFile = Path.Combine(destDir, name);
                Directory.CreateDirectory(Path.GetDirectoryName(destFile));
                using var input = context.ContentResolver.OpenInputStream(docUri);
                if (input == null)
                    continue;
                using var output = File.Create(destFile);
                input.CopyTo(output);
            }
        }
        finally
        {
            cursor?.Close();
        }
    }

    static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "unnamed" : name;
    }

    static string UniquePath(string desired)
    {
        if (!File.Exists(desired) && !Directory.Exists(desired))
            return desired;

        var dir = Path.GetDirectoryName(desired) ?? ".";
        var name = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        for (int i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
        return desired;
    }
}
