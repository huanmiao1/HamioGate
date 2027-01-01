using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Pages;

internal class SaveManagerPage : LinearLayout
{
    public const int RequestCodeImportSaveFolder = 2202;

    readonly Activity activity;
    readonly TextView summary;
    readonly TextView saveCountBadge;
    readonly TextView sortButton;
    bool sortByModified = true;
    readonly ListView saveListView;
    readonly SaveAdapter adapter;
    readonly List<SaveEntry> saves = new();
    readonly FrameLayout emptyState;

    public SaveManagerPage(Activity activity) : base(activity)
    {
        this.activity = activity;
        var landscape = UiKit.IsLandscape(activity);
        Orientation = landscape ? Orientation.Horizontal : Orientation.Vertical;
        // 根布局已经铺了同一张主题底图；页面保持透明，避免主题纹理叠两层后过重。
        Background = null;
        // 页面铺满全屏（pageHost 竖屏与横屏都不再留上下 padding）：竖屏状态栏间距加到根部 padding，
        // 列表上下留白放进 ListView 的 padding（ClipToPadding=false），列表可滚到屏幕上下边缘而不被中途硬切。
        int pageInsetTop = landscape ? 0 : UiKit.StatusBarHeight(activity) + UiKit.Dp(activity, 14);
        int pageInsetBottom = landscape ? 0 : UiKit.NavigationBarHeight(activity) + UiKit.Dp(activity, 88);
        SetPadding(UiKit.Dp(activity, landscape ? 16 : 20), UiKit.Dp(activity, landscape ? 0 : 4) + pageInsetTop,
            UiKit.Dp(activity, landscape ? 16 : 20), 0);

        var header = new LinearLayout(activity);
        header.Orientation = Orientation.Vertical;
        header.SetPadding(UiKit.Dp(activity, 2), 0, 0, 0);
        header.AddView(UiKit.Overline(activity, LanguageManager.T("SAVE SLOTS")));

        var titleRow = new LinearLayout(activity);
        titleRow.Orientation = Orientation.Horizontal;
        titleRow.SetGravity(GravityFlags.CenterVertical);
        titleRow.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        titleRow.AddView(UiKit.Text(activity, LanguageManager.T("存档管理"), 21f, UiKit.TextMain, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        saveCountBadge = UiKit.HeaderBadge(activity, LanguageManager.T("0 SLOTS"));
        var saveCountGlass = GlassSurfaces.Wrap(activity, saveCountBadge, 14f, 0.07f,
            fillWidth: false);
        titleRow.AddView(saveCountGlass, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 28)));
        header.AddView(titleRow);

        summary = UiKit.Text(activity, LanguageManager.T("读取存档中…"), 11.5f, UiKit.TextGray);
        summary.SetSingleLine(true);
        summary.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        summary.SetPadding(0, UiKit.Dp(activity, 6), 0, 0);
        header.AddView(summary);

        var actionCard = GlassSurfaces.Card(activity, 16f, 10, 10, out var actionContent);
        var actionLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        actionLp.TopMargin = UiKit.Dp(activity, 10);
        actionLp.BottomMargin = UiKit.Dp(activity, 8);

        var row1 = new LinearLayout(activity);
        row1.Orientation = Orientation.Horizontal;
        AddSaveAction(row1, "+ ZIP", OnImportSave, false, false);
        AddSaveAction(row1, "+ 文件夹", OnImportSaveFolder, false, false);
        AddSaveAction(row1, "导出 ZIP", OnExportAllSaves, true, false);
        actionContent.AddView(row1);

        var row2 = new LinearLayout(activity);
        row2.Orientation = Orientation.Horizontal;
        row2.SetPadding(0, UiKit.Dp(activity, 6), 0, 0);
        AddSaveAction(row2, "打开目录", OnOpenSavesFolder, false, false);
        sortButton = AddSaveAction(row2, "按时间", OnSortToggle, false, false);
        AddSaveAction(row2, "刷新", RefreshSaves, false, false);
        actionContent.AddView(row2);

        var listHost = new FrameLayout(activity);
        listHost.SetBackgroundColor(Android.Graphics.Color.Transparent);

        saveListView = new ListView(activity);
        saveListView.VerticalScrollBarEnabled = false;
        saveListView.FastScrollEnabled = false;
        saveListView.DividerHeight = 0;
        saveListView.SetSelector(Android.Resource.Color.Transparent);
        saveListView.SetBackgroundColor(Android.Graphics.Color.Transparent);
        saveListView.CacheColorHint = Android.Graphics.Color.Transparent;
        saveListView.SetClipToPadding(false);
        saveListView.SetPadding(0, landscape ? UiKit.Dp(activity, 12) : 0,
            0, UiKit.Dp(activity, landscape ? 20 : 36) + pageInsetBottom);
        adapter = new SaveAdapter(activity, this, saves);
        saveListView.Adapter = adapter;
        listHost.AddView(saveListView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        emptyState = new FrameLayout(activity);
        emptyState.Visibility = ViewStates.Gone;

        var emptyCard = GlassSurfaces.Card(activity, 16f, 20, 22, out var emptyContent);
        emptyContent.SetGravity(GravityFlags.Center);

        var emptyIcon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_file, 46f);
        emptyContent.AddView(emptyIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 46), UiKit.Dp(activity, 46)));

        var emptyTitle = UiKit.Text(activity, LanguageManager.T("还没有存档"), 15f, UiKit.TextMain, true);
        emptyTitle.Gravity = GravityFlags.Center;
        emptyTitle.SetPadding(0, UiKit.Dp(activity, 10), 0, 0);
        emptyContent.AddView(emptyTitle);

        var emptySub = UiKit.Text(activity, LanguageManager.T("导入 Saves 文件夹或存档 ZIP 即可开始管理"), 10.5f, UiKit.TextGray);
        emptySub.Gravity = GravityFlags.Center;
        emptySub.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        emptyContent.AddView(emptySub);

        var emptyButton = UiKit.TonalButton(activity, LanguageManager.T("导入存档"), 38f);
        emptyButton.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        emptyButton.Click += (s, e) => OnImportSave();
        var emptyButtonLp = new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 118), UiKit.Dp(activity, 38));
        emptyButtonLp.TopMargin = UiKit.Dp(activity, 12);
        emptyButtonLp.Gravity = GravityFlags.Center;
        emptyContent.AddView(emptyButton, emptyButtonLp);

        var emptyCardLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        emptyCardLp.Gravity = GravityFlags.Center;
        emptyCardLp.LeftMargin = UiKit.Dp(activity, 8);
        emptyCardLp.RightMargin = UiKit.Dp(activity, 8);
        emptyState.AddView(emptyCard, emptyCardLp);
        listHost.AddView(emptyState, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        if (landscape)
        {
            var left = new LinearLayout(activity);
            left.Orientation = Orientation.Vertical;
            left.SetPadding(0, UiKit.Dp(activity, 12), 0, UiKit.Dp(activity, 12));
            left.AddView(header);
            left.AddView(actionCard, actionLp);
            AddView(left, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 0.92f));

            var gap = new Space(activity);
            AddView(gap, new LinearLayout.LayoutParams(UiKit.Dp(activity, 14), 1));

            AddView(listHost, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 1.08f));
        }
        else
        {
            AddView(header);
            AddView(actionCard, actionLp);
            AddView(listHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
        }

        Directory.CreateDirectory(SaveManager.GetSavesDir());
    }

    TextView AddSaveAction(LinearLayout row, string text, Action action,
        bool accent = false, bool glass = true)
    {
        var btn = UiKit.ActionPill(activity, text, accent);
        btn.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        btn.SetSingleLine(true);
        btn.Click += (s, e) => action();
        var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 38), 1f);
        lp.RightMargin = UiKit.Dp(activity, 4);
        if (glass)
        {
            row.AddView(GlassSurfaces.Wrap(activity, btn, 19f,
                accent ? 0.07f : 0.08f, accent ? 1.2f : 1.08f), lp);
        }
        else
        {
            var accentColor = UiKit.AccentDeep;
            btn.Background = UiKit.FrostMode ? FrostKit.RippleGlass(activity, 19f, 104) : UiKit.RoundRect(activity,
                Android.Graphics.Color.Argb(150, 255, 255, 255), 19f,
                Android.Graphics.Color.Argb(105, accentColor.R, accentColor.G, accentColor.B), 1f);
            row.AddView(btn, lp);
        }
        return btn;
    }

    public void OnShown() => RefreshSaves();

    public void OnVersionChanged() => RefreshSaves();

    bool isLoading;

    public void RefreshSaves()
    {
        if (isLoading)
            return;
        isLoading = true;
        summary.Text = LanguageManager.T("读取存档中...");

        Task.Run(() =>
        {
            try
            {
                var list = new List<SaveEntry>();
                var root = SaveManager.GetSavesDir();
                Directory.CreateDirectory(root);

                foreach (var dir in Directory.GetDirectories(root))
                {
                    if (Path.GetFileName(dir).StartsWith("."))
                        continue;
                    list.Add(BuildEntry(dir));
                }

                if (sortByModified)
                    list.Sort((a, b) => b.Modified.CompareTo(a.Modified));
                else
                    list.Sort((a, b) => string.Compare(a.Name, b.Name,
                        StringComparison.OrdinalIgnoreCase));

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    saves.Clear();
                    saves.AddRange(list);
                    adapter.NotifyDataSetChanged();
                    emptyState.Visibility = saves.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
                    saveCountBadge.Text = saves.Count + " SLOTS";
                    var totalSize = saves.Sum(s => s.Size);
                    summary.Text = saves.Count == 0
                        ? LanguageManager.T("点按上方「+ ZIP」导入存档")
                        : LanguageManager.T("占用 {0} · 点按条目管理", FormatSize(totalSize));
                    isLoading = false;
                });
            }
            catch (Exception ex)
            {
                isLoading = false;
                ErrorDialogTool.Show(ex, "读取存档失败");
            }
        });
    }

    static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return bytes + " B";
        if (bytes < 1024 * 1024)
            return (bytes / 1024f).ToString("0.0") + " KB";
        return (bytes / (1024f * 1024f)).ToString("0.00") + " MB";
    }

    static SaveEntry BuildEntry(string dir)
    {
        long size = 0;
        int files = 0;
        DateTime modified = Directory.GetLastWriteTime(dir);
        try
        {
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                size += new FileInfo(file).Length;
                files++;
                var t = File.GetLastWriteTime(file);
                if (t > modified)
                    modified = t;
            }
        }
        catch
        {
            // ignore partial permission errors
        }

        return new SaveEntry
        {
            Dir = dir,
            Name = Path.GetFileName(dir),
            Modified = modified,
            Size = size,
            Files = files
        };
    }

    void OnImportSaveFolder()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try
        {
            activity.StartActivityForResult(intent, RequestCodeImportSaveFolder);
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "无法打开文件夹选择器");
        }
    }

    public bool HandleActivityResult(int requestCode, int resultCode, Intent data)
    {
        if (requestCode != RequestCodeImportSaveFolder)
            return false;
        if (resultCode != (int)Result.Ok || data?.Data == null)
            return true;

        var treeUri = data.Data;
        TaskTool.Run(activity, async () =>
        {
            try
            {
                var dest = SaveManager.GetSavesDir();
                Directory.CreateDirectory(dest);
                await Task.Run(() => SafCopyTool.CopyTree(activity, treeUri, dest));
                SaveManager.RemoveEmergencySaveFile();
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    RefreshSaves();
                    ToastNotifyTool.Notify(LanguageManager.T("存档文件夹导入完成"));
                });
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "导入存档文件夹失败");
            }
        });
        return true;
    }

    async void OnExportAllSaves()
    {
        if (saves.Count == 0)
        {
            ToastNotifyTool.Notify(LanguageManager.T("当前没有可导出的存档"));
            return;
        }

        string tempZip = null;
        string fileName = "Saves-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip";
        try
        {
            tempZip = await Task.Run(() =>
            {
                var root = SaveManager.GetSavesDir();
                SaveManager.RemoveEmergencySaveFile();
                var zip = Path.Combine(Application.Context.CacheDir.AbsolutePath, fileName);
                if (File.Exists(zip))
                    File.Delete(zip);
                ZipFile.CreateFromDirectory(root, zip, CompressionLevel.Optimal, false);
                return zip;
            });

            var started = ExportDestinationTool.Export(activity, tempZip, fileName, "application/zip",
                name => DialogTool.Show("导出存档", "已导出到你选择的位置：\n" + name),
                ex => ErrorDialogTool.Show(ex, "导出存档失败"));
            if (!started && File.Exists(tempZip))
                File.Delete(tempZip);
        }
        catch (Exception ex)
        {
            try
            {
                if (tempZip != null && File.Exists(tempZip))
                    File.Delete(tempZip);
            }
            catch { }
            ErrorDialogTool.Show(ex, "导出存档失败");
        }
    }

    void OnOpenSavesFolder()
    {
        try
        {
            Directory.CreateDirectory(SaveManager.GetSavesDir());
            FileTool.OpenAppFilesExternalFilesDir("Saves");
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "无法打开存档目录");
        }
    }

    void OnSortToggle()
    {
        sortByModified = !sortByModified;
        sortButton.Text = LanguageManager.T(sortByModified ? "按时间" : "按名称");
        RefreshSaves();
    }

    async void OnImportSave()
    {
        try
        {
            var pick = await FilePickerTool.PickZipFile("选择存档 ZIP");
            if (pick == null)
                return;

            await Task.Run(() => ImportSaveZip(pick.FullPath, pick.FileName));
            RefreshSaves();
            ToastNotifyTool.Notify(LanguageManager.T("存档导入完成"));
            FileTool.ClearCache();
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "导入存档失败");
        }
    }

    void ImportSaveZip(string zipPath, string zipName)
    {
        var root = SaveManager.GetSavesDir();
        Directory.CreateDirectory(root);

        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Where(e => !FileTool.IsEntryDirectory(e)).ToList();
        if (entries.Count == 0)
            throw new Exception("压缩包为空");

        bool allPrefixedSaves = entries.All(e => e.FullName.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase));
        bool hasRootSaveFiles = entries.Any(e =>
            e.FullName.Equals("SaveGameInfo", StringComparison.OrdinalIgnoreCase));

        string forcedFolder = null;
        if (!allPrefixedSaves && hasRootSaveFiles)
        {
            // 压缩包里直接是一份存档，包一层以 ZIP 名命名的文件夹
            var safeName = Path.GetFileNameWithoutExtension(zipName);
            forcedFolder = UniqueFolder(Path.Combine(root, safeName));
            Directory.CreateDirectory(forcedFolder);
        }

        foreach (var entry in entries)
        {
            var rel = entry.FullName.Replace('\\', '/');
            if (allPrefixedSaves)
                rel = rel.Substring("Saves/".Length);

            string destPath;
            if (forcedFolder != null)
                destPath = Path.Combine(forcedFolder, rel);
            else
                destPath = Path.Combine(root, rel);

            var rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
            var destFull = Path.GetFullPath(destPath);
            if (!destFull.StartsWith(rootFull, StringComparison.Ordinal))
                throw new Exception("压缩包包含非法路径，已停止导入");

            ZipFileTool.Extract(entry, destPath);
        }

        SaveManager.RemoveEmergencySaveFile();
    }

    static string UniqueFolder(string desired)
    {
        if (!Directory.Exists(desired))
            return desired;
        var parent = Path.GetDirectoryName(desired) ?? ".";
        var name = Path.GetFileName(desired);
        for (int i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(parent, $"{name} ({i})");
            if (!Directory.Exists(candidate))
                return candidate;
        }
        return desired;
    }

    internal async void ExportSave(SaveEntry entry)
    {
        string tempZip = null;
        var fileName = entry.Name + ".zip";
        try
        {
            tempZip = await Task.Run(() =>
            {
                var zip = Path.Combine(Application.Context.CacheDir.AbsolutePath, fileName);
                if (File.Exists(zip))
                    File.Delete(zip);
                ZipFile.CreateFromDirectory(entry.Dir, zip, CompressionLevel.Optimal, false);
                return zip;
            });

            var started = ExportDestinationTool.Export(activity, tempZip, fileName, "application/zip",
                name => DialogTool.Show("导出存档", "已导出到你选择的位置：\n" + name),
                ex => ErrorDialogTool.Show(ex, "导出存档失败"));
            if (!started && File.Exists(tempZip))
                File.Delete(tempZip);
        }
        catch (Exception ex)
        {
            try
            {
                if (tempZip != null && File.Exists(tempZip))
                    File.Delete(tempZip);
            }
            catch { }
            ErrorDialogTool.Show(ex, "导出存档失败");
        }
    }

    internal void DeleteSave(SaveEntry entry)
    {
        DialogTool.Show("删除存档", LanguageManager.T("确定删除存档 {0} 吗？\n此操作不可恢复。", entry.Name), "删除", "取消",
            () =>
            {
                try
                {
                    if (Directory.Exists(entry.Dir))
                        Directory.Delete(entry.Dir, true);
                    RefreshSaves();
                    ToastNotifyTool.Notify(LanguageManager.T("已删除存档：{0}", entry.Name));
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "删除存档失败");
                }
            }, () => { });
    }

    internal class SaveEntry
    {
        public string Dir;
        public string Name;
        public DateTime Modified;
        public long Size;
        public int Files;
    }

    class SaveAdapter : BaseAdapter<SaveEntry>
    {
        readonly Activity activity;
        readonly SaveManagerPage page;
        readonly List<SaveEntry> items;

        public SaveAdapter(Activity activity, SaveManagerPage page, List<SaveEntry> items)
        {
            this.activity = activity;
            this.page = page;
            this.items = items;
        }

        public override int Count => items.Count;
        public override SaveEntry this[int position] => items[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View convertView, ViewGroup parent)
        {
            var entry = items[position];
            var card = UiKit.Card(activity, 16f);
            card.SetPadding(UiKit.Dp(activity, 13), UiKit.Dp(activity, 11),
                UiKit.Dp(activity, 13), UiKit.Dp(activity, 9));
            card.Background = null;
            var cardGlass = GlassSurfaces.Panel(activity, 16f, 0.085f);
            cardGlass.AddView(card, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var top = new LinearLayout(activity);
            top.Orientation = Orientation.Horizontal;
            top.SetGravity(GravityFlags.CenterVertical);

            var info = new LinearLayout(activity);
            info.Orientation = Orientation.Vertical;
            top.AddView(info, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f));

            var name = UiKit.Text(activity, entry.Name, 15f, UiKit.TextMain, true);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
            info.AddView(name);

            var meta = UiKit.Text(activity,
                LanguageManager.T("{0} 个文件 · {1} · {2}", entry.Files,
                    FormatSize(entry.Size), entry.Modified.ToString("yyyy-MM-dd HH:mm")),
                10.5f, UiKit.TextGray);
            meta.SetSingleLine(true);
            meta.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            meta.SetPadding(0, UiKit.Dp(activity, 5), 0, 0);
            info.AddView(meta);

            var chevron = UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
                18f, UiKit.AccentDeep);
            top.AddView(chevron, new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 18), UiKit.Dp(activity, 18)));

            card.AddView(top);
            card.AddView(UiKit.Divider(activity, 8, 1));

            var actions = new LinearLayout(activity);
            actions.Orientation = Orientation.Horizontal;
            actions.SetGravity(GravityFlags.End);

            var export = UiKit.TextButton(activity, LanguageManager.T("导出 ZIP"));
            export.Click += (s, e) => page.ExportSave(entry);
            actions.AddView(export);

            var del = UiKit.TextButton(activity, LanguageManager.T("删除"), UiKit.TextGray);
            del.Click += (s, e) => page.DeleteSave(entry);
            actions.AddView(del);

            card.AddView(actions);

            var holder = new LinearLayout(activity);
            holder.Orientation = Orientation.Vertical;
            holder.SetPadding(0, 0, 0, UiKit.Dp(activity, 8));
            holder.AddView(cardGlass, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return holder;
        }

        static string FormatSize(long bytes)
        {
            if (bytes < 1024)
                return bytes + " B";
            if (bytes < 1024 * 1024)
                return (bytes / 1024f).ToString("0.0") + " KB";
            return (bytes / (1024f * 1024f)).ToString("0.00") + " MB";
        }
    }
}
