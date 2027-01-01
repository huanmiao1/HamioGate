using Android.App;
using Android.Content;
using Color = Android.Graphics.Color;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using Newtonsoft.Json.Linq;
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

internal class ModManagerPage : LinearLayout
{
    public const int RequestCodeImportFolder = 2201;

    readonly Activity activity;
    readonly bool landscape;
    readonly SegmentedBar modeBar;
    LinearLayout listModeView;
    LinearLayout fileModeView;
    LinearLayout listControls;
    LinearLayout fileControls;
    FrameLayout listHost;
    FrameLayout fileHost;

    // list mode
    readonly TextView modSummary;
    readonly TextView modCountBadge;
    readonly ListView modListView;
    readonly ModListAdapter modAdapter;
    readonly TextView modFilterChip;

    readonly FrameLayout modEmptyState;
    readonly TextView modEmptyTitle;
    readonly TextView modEmptySub;
    readonly FrameLayout fileEmptyState;
    readonly List<ModEntry> mods = new();
    readonly List<ModCollection> collections = new();
    readonly List<ModNode> rootNodes = new();
    readonly List<ModEntry> visibleMods = new();
    readonly List<ModRow> visibleRows = new();
    readonly HashSet<string> expandedCollections = new(StringComparer.Ordinal);
    readonly List<string> order = new();
    string modQuery = "";
    bool scanning;
    bool refreshPending;

    // file mode
    readonly TextView pathText;
    readonly ListView fileListView;
    readonly FileListAdapter fileAdapter;
    readonly List<FileEntry> fileEntries = new();
    string currentDir;
    string selectedPath;
    string cutPath;
    string pendingFolderDest;

    const string OrderFileName = ".mod-order.txt";

    public ModManagerPage(Activity activity) : base(activity)
    {
        this.activity = activity;
        landscape = UiKit.IsLandscape(activity);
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
        header.AddView(UiKit.Overline(activity, LanguageManager.T("MOD LIBRARY")));

        var titleRow = new LinearLayout(activity);
        titleRow.Orientation = Orientation.Horizontal;
        titleRow.SetGravity(GravityFlags.CenterVertical);
        titleRow.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        titleRow.AddView(UiKit.Text(activity, LanguageManager.T("模组管理"), 21f, UiKit.TextMain, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        modCountBadge = UiKit.HeaderBadge(activity, LanguageManager.T("0/0"));
        var modCountGlass = GlassSurfaces.Wrap(activity, modCountBadge, 14f, 0.07f,
            fillWidth: false);
        titleRow.AddView(modCountGlass, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 28)));
        header.AddView(titleRow);

        modSummary = UiKit.Text(activity, LanguageManager.T("正在读取模组…"), 11.5f, UiKit.TextGray);
        modSummary.SetSingleLine(true);
        modSummary.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        modSummary.SetPadding(0, UiKit.Dp(activity, 6), 0, 0);
        header.AddView(modSummary);

        modeBar = new SegmentedBar(activity, new[] { "列表", "文件" }, 42f, 14f);
        var modeAccent = UiKit.AccentDeep;
        modeBar.UseGlass(
            UiKit.FrostMode ? Color.Argb(135, 62, 124, 210) : Color.Argb(252, 255, 255, 255),
            Color.Argb(130, modeAccent.R, modeAccent.G, modeAccent.B));
        var modeGlass = GlassSurfaces.Wrap(activity, modeBar, 21f, 0.07f);
        var modeLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 42));
        modeLp.TopMargin = UiKit.Dp(activity, 12);
        modeLp.BottomMargin = UiKit.Dp(activity, 8);
        modeBar.SelectionChanged += index => SwitchMode(index);

        // ---------- List mode ----------
        modListView = new ListView(activity);
        modListView.VerticalScrollBarEnabled = false;
        modListView.FastScrollEnabled = false;
        modListView.DividerHeight = 0;
        modListView.SetSelector(Android.Resource.Color.Transparent);
        modListView.SetBackgroundColor(Color.Transparent);
        modListView.CacheColorHint = Color.Transparent;
        modListView.SetClipToPadding(false);
        int listPadTop = landscape ? UiKit.Dp(activity, 12) : 0;
        int listPadBottom = UiKit.Dp(activity, landscape ? 20 : 36) + pageInsetBottom;
        modListView.SetPadding(0, listPadTop, 0, listPadBottom);
        modAdapter = new ModListAdapter(activity, this, visibleRows);
        modListView.Adapter = modAdapter;

        listControls = new LinearLayout(activity);
        listControls.Orientation = Orientation.Vertical;

        var summaryRow = new LinearLayout(activity);
        summaryRow.Orientation = Orientation.Horizontal;
        summaryRow.SetGravity(GravityFlags.CenterVertical);
        summaryRow.SetPadding(UiKit.Dp(activity, 2), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 2), UiKit.Dp(activity, 8));

        var listModeLabel = UiKit.Text(activity, LanguageManager.T("当前版本 Mods"), 10f, UiKit.TextMuted, true);
        summaryRow.AddView(listModeLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        modFilterChip = UiKit.Chip(activity, LanguageManager.T("筛选"), false);
        modFilterChip.SetTextSize(Android.Util.ComplexUnitType.Sp, 10.5f);
        modFilterChip.Click += (s, e) => ShowModFilterDialog();
        var filterLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 26));
        filterLp.RightMargin = UiKit.Dp(activity, 6);
        summaryRow.AddView(GlassSurfaces.Wrap(activity, modFilterChip, 13f, 0.075f,
            fillWidth: false), filterLp);

        var refreshBtn = UiKit.Chip(activity, LanguageManager.T("刷新"), false);
        refreshBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 10.5f);
        refreshBtn.Click += (s, e) => RefreshMods();
        summaryRow.AddView(GlassSurfaces.Wrap(activity, refreshBtn, 14f, 0.075f,
            fillWidth: false), new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 28)));
        listControls.AddView(summaryRow);

        // 列表模式也提供目录入口和导入操作，保持与文件模式的能力一致
        var listActionRow = new LinearLayout(activity);
        listActionRow.Orientation = Orientation.Horizontal;
        listActionRow.SetPadding(UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 2),
            UiKit.Dp(activity, 8));
        AddAction(listActionRow, "打开目录", OnOpenModsFolder);
        AddAction(listActionRow, "+ ZIP", OnImportZipFromList, true);
        AddAction(listActionRow, "+ 文件夹", OnImportFolderFromList);
        listControls.AddView(listActionRow);

        listHost = new FrameLayout(activity);
        listHost.SetBackgroundColor(Color.Transparent);
        listHost.AddView(modListView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        modEmptyState = new FrameLayout(activity);
        modEmptyState.Visibility = ViewStates.Gone;
        var emptyCard = GlassSurfaces.Card(activity, 16f, 20, 22, out var emptyContent);
        emptyContent.SetGravity(GravityFlags.Center);
        var emptyIcon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_layers, 44f);
        emptyContent.AddView(emptyIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 44), UiKit.Dp(activity, 44)));
        modEmptyTitle = UiKit.Text(activity, LanguageManager.T("还没有模组"), 15f, UiKit.TextMain, true);
        modEmptyTitle.Gravity = GravityFlags.Center;
        modEmptyTitle.SetPadding(0, UiKit.Dp(activity, 10), 0, 0);
        emptyContent.AddView(modEmptyTitle);
        modEmptySub = UiKit.Text(activity, LanguageManager.T("把模组文件夹放进 Mods 目录，或用上方按钮导入"),
            10.5f, UiKit.TextGray);
        modEmptySub.Gravity = GravityFlags.Center;
        modEmptySub.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        emptyContent.AddView(modEmptySub);
        var emptyLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        emptyLp.Gravity = GravityFlags.Center;
        emptyLp.LeftMargin = UiKit.Dp(activity, 2);
        emptyLp.RightMargin = UiKit.Dp(activity, 2);
        modEmptyState.AddView(emptyCard, emptyLp);
        listHost.AddView(modEmptyState, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // ---------- File mode ----------
        fileControls = new LinearLayout(activity);
        fileControls.Orientation = Orientation.Vertical;

        var actionCard = GlassSurfaces.Card(activity, 16f, 10, 10, out var actionContent);

        var actions1 = new LinearLayout(activity);
        actions1.Orientation = Orientation.Horizontal;
        AddAction(actions1, "+ ZIP", OnImportZip);
        AddAction(actions1, "+ 文件夹", OnImportFolder);
        AddAction(actions1, "重命名", OnRenameFile);
        actionContent.AddView(actions1);

        var actions2 = new LinearLayout(activity);
        actions2.Orientation = Orientation.Horizontal;
        actions2.SetPadding(0, UiKit.Dp(activity, 8), 0, 0);
        AddAction(actions2, "剪切", OnCut);
        AddAction(actions2, "粘贴", OnPaste);
        AddAction(actions2, "删除", OnDeleteFile);
        actionContent.AddView(actions2);

        var actionCardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        actionCardLp.TopMargin = UiKit.Dp(activity, 2);
        actionCardLp.BottomMargin = UiKit.Dp(activity, 8);
        fileControls.AddView(actionCard, actionCardLp);

        var pathCard = new LinearLayout(activity);
        pathCard.Orientation = Orientation.Horizontal;
        pathCard.SetGravity(GravityFlags.CenterVertical);
        pathCard.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 7),
            UiKit.Dp(activity, 8), UiKit.Dp(activity, 7));
        pathCard.Background = UiKit.RoundRect(activity, UiKit.SurfaceBlue, 13f, UiKit.Stroke);

        pathText = UiKit.Text(activity, LanguageManager.T("/Mods"), 11.5f, UiKit.AccentDeep, true);
        pathText.SetSingleLine(true);
        pathText.Ellipsize = Android.Text.TextUtils.TruncateAt.Start;
        pathCard.AddView(pathText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var newFolder = UiKit.Chip(activity, LanguageManager.T("新建"), false);
        newFolder.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        newFolder.Click += (s, e) => OnNewFolder();
        var newFolderLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 26));
        newFolderLp.RightMargin = UiKit.Dp(activity, 5);
        pathCard.AddView(GlassSurfaces.Wrap(activity, newFolder, 13f, 0.06f, 1.05f, false),
            newFolderLp);

        var goUp = UiKit.Chip(activity, LanguageManager.T("上级"), false);
        goUp.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        goUp.Click += (s, e) => OnGoUp();
        var goUpLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 26));
        goUpLp.RightMargin = UiKit.Dp(activity, 5);
        pathCard.AddView(GlassSurfaces.Wrap(activity, goUp, 13f, 0.06f, 1.05f, false),
            goUpLp);

        var fileRefresh = UiKit.Chip(activity, LanguageManager.T("刷新"), false);
        fileRefresh.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        fileRefresh.Click += (s, e) => RefreshFileList();
        pathCard.AddView(GlassSurfaces.Wrap(activity, fileRefresh, 13f, 0.06f, 1.05f, false),
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 28)));
        fileControls.AddView(GlassSurfaces.Wrap(activity, pathCard, 13f, 0.065f),
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var hintCard = new LinearLayout(activity);
        hintCard.Orientation = Orientation.Horizontal;
        hintCard.SetGravity(GravityFlags.CenterVertical);
        hintCard.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        hintCard.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 13f, UiKit.Stroke);

        var hintIcon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_info, 26f, false);
        hintCard.AddView(hintIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 26), UiKit.Dp(activity, 26)));

        var hint = UiKit.Text(activity, LanguageManager.T("文件模式只整理文件，不改变启用状态；长按选中后可重命名、剪切或删除。"),
            10.5f, UiKit.TextGray);
        hint.SetLineSpacing(0f, 1.15f);
        var hintLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        hintLp.LeftMargin = UiKit.Dp(activity, 9);
        hintCard.AddView(hint, hintLp);

        var hintCardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        hintCardLp.TopMargin = UiKit.Dp(activity, 8);
        hintCardLp.BottomMargin = UiKit.Dp(activity, 8);
        fileControls.AddView(GlassSurfaces.Wrap(activity, hintCard, 13f, 0.06f),
            hintCardLp);

        fileListView = new ListView(activity);
        fileListView.VerticalScrollBarEnabled = false;
        fileListView.FastScrollEnabled = false;
        fileListView.DividerHeight = 0;
        fileListView.SetSelector(Android.Resource.Color.Transparent);
        fileListView.SetBackgroundColor(Color.Transparent);
        fileListView.CacheColorHint = Color.Transparent;
        fileListView.SetClipToPadding(false);
        fileListView.SetPadding(0, listPadTop, 0, listPadBottom);
        fileAdapter = new FileListAdapter(activity, this, fileEntries);
        fileListView.Adapter = fileAdapter;
        fileListView.ItemClick += (s, e) => OnFileRowClick(e.Position);
        fileListView.ItemLongClick += (s, e) =>
        {
            OnFileRowLongClick(e.Position);
            e.Handled = true;
        };
        fileHost = new FrameLayout(activity);
        fileHost.SetBackgroundColor(Color.Transparent);
        fileHost.AddView(fileListView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        fileEmptyState = new FrameLayout(activity);
        fileEmptyState.Visibility = ViewStates.Gone;
        var fileEmptyCard = GlassSurfaces.Card(activity, 16f, 20, 22, out var fileEmptyContent);
        fileEmptyContent.SetGravity(GravityFlags.Center);
        var fileEmptyIcon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_folder, 44f);
        fileEmptyContent.AddView(fileEmptyIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 44), UiKit.Dp(activity, 44)));
        var fileEmptyTitle = UiKit.Text(activity, LanguageManager.T("这个文件夹是空的"), 15f, UiKit.TextMain, true);
        fileEmptyTitle.Gravity = GravityFlags.Center;
        fileEmptyTitle.SetPadding(0, UiKit.Dp(activity, 10), 0, 0);
        fileEmptyContent.AddView(fileEmptyTitle);
        var fileEmptySub = UiKit.Text(activity, LanguageManager.T("用上方「+ ZIP」或「+ 文件夹」导入内容"), 10.5f, UiKit.TextGray);
        fileEmptySub.Gravity = GravityFlags.Center;
        fileEmptySub.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        fileEmptyContent.AddView(fileEmptySub);
        var fileEmptyLp = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        fileEmptyLp.Gravity = GravityFlags.Center;
        fileEmptyLp.LeftMargin = UiKit.Dp(activity, 2);
        fileEmptyLp.RightMargin = UiKit.Dp(activity, 2);
        fileEmptyState.AddView(fileEmptyCard, fileEmptyLp);
        fileHost.AddView(fileEmptyState, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        if (landscape)
        {
            var left = new LinearLayout(activity);
            left.Orientation = Orientation.Vertical;
            left.SetPadding(0, UiKit.Dp(activity, 12), 0, UiKit.Dp(activity, 12));
            left.AddView(header);
            left.AddView(modeGlass, modeLp);
            left.AddView(listControls);
            left.AddView(fileControls);

            var right = new LinearLayout(activity);
            right.Orientation = Orientation.Vertical;
            right.AddView(listHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
            right.AddView(fileHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));

            AddView(left, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 0.86f));
            var gap = new Space(activity);
            AddView(gap, new LinearLayout.LayoutParams(UiKit.Dp(activity, 14), 1));
            AddView(right, new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 1.14f));

            listControls.Visibility = ViewStates.Visible;
            fileControls.Visibility = ViewStates.Gone;
            listHost.Visibility = ViewStates.Visible;
            fileHost.Visibility = ViewStates.Gone;
        }
        else
        {
            listModeView = new LinearLayout(activity);
            listModeView.Orientation = Orientation.Vertical;
            listModeView.AddView(listControls);
            listModeView.AddView(listHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));

            fileModeView = new LinearLayout(activity);
            fileModeView.Orientation = Orientation.Vertical;
            fileModeView.AddView(fileControls);
            fileModeView.AddView(fileHost, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
            fileModeView.Visibility = ViewStates.Gone;

            AddView(header);
            AddView(modeGlass, modeLp);
            AddView(listModeView, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
            AddView(fileModeView, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f));
        }

        currentDir = ModTool.ModsDir;
        Directory.CreateDirectory(currentDir);
    }

    void AddAction(LinearLayout row, string text, Action action, bool accent = false,
        bool glass = true)
    {
        var btn = UiKit.ActionPill(activity, text, accent);
        btn.SetTextSize(Android.Util.ComplexUnitType.Sp, 11.5f);
        btn.SetSingleLine(true);
        btn.Click += (s, e) => action();
        var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 40), 1f);
        lp.RightMargin = UiKit.Dp(activity, 4);
        if (glass)
        {
            row.AddView(GlassSurfaces.Wrap(activity, btn, 20f,
                accent ? 0.07f : 0.08f, accent ? 1.2f : 1.08f), lp);
        }
        else
        {
            var accentColor = UiKit.AccentDeep;
            btn.Background = UiKit.FrostMode ? FrostKit.RippleGlass(activity, 20f, 104) : UiKit.RoundRect(activity,
                Android.Graphics.Color.Argb(42, 255, 255, 255), 20f,
                Android.Graphics.Color.Argb(120, accentColor.R, accentColor.G, accentColor.B), 1f);
            row.AddView(btn, lp);
        }
    }

    void SwitchMode(int index)
    {
        if (landscape)
        {
            listControls.Visibility = index == 0 ? ViewStates.Visible : ViewStates.Gone;
            fileControls.Visibility = index == 1 ? ViewStates.Visible : ViewStates.Gone;
            listHost.Visibility = index == 0 ? ViewStates.Visible : ViewStates.Gone;
            fileHost.Visibility = index == 1 ? ViewStates.Visible : ViewStates.Gone;
        }
        else
        {
            listModeView.Visibility = index == 0 ? ViewStates.Visible : ViewStates.Gone;
            fileModeView.Visibility = index == 1 ? ViewStates.Visible : ViewStates.Gone;
        }
        if (index == 1)
            RefreshFileList();
        else
            RefreshMods();
    }

    public void OnShown()
    {
        if (modeBar.SelectedIndex == 1)
            RefreshFileList();
        else
            RefreshMods();
    }

    public void OnVersionChanged()
    {
        currentDir = ModTool.ModsDir;
        selectedPath = null;
        cutPath = null;
        pendingFolderDest = null;
        fileAdapter.SelectedPath = null;

        if (modeBar.SelectedIndex == 1)
            RefreshFileList();
        else
            RefreshMods();
    }

    // ---------------- Mod list mode ----------------

    public void RefreshMods()
    {
        // 扫描期间又有人要求刷新（比如连续开关两个模组）就记一笔，扫完再补跑一次，
        // 既不会阻塞 UI，也不会把后一次状态丢掉。
        if (scanning)
        {
            refreshPending = true;
            return;
        }
        scanning = true;

        Task.Run(() =>
        {
            var result = new ModScanResult();
            Directory.CreateDirectory(ModTool.ModsDir);
            ScanRootMods(result);

            var order = new List<string>();
            var orderFilePath = Path.Combine(ModTool.ModsDir, OrderFileName);
            if (File.Exists(orderFilePath))
                order.AddRange(File.ReadAllLines(orderFilePath).Where(x => !string.IsNullOrWhiteSpace(x)));

            var ordered = new List<ModEntry>();
            foreach (var rel in order)
            {
                var hit = result.Mods.FirstOrDefault(m => m.RelPath == rel);
                if (hit != null && ordered.Contains(hit) == false)
                    ordered.Add(hit);
            }
            foreach (var m in result.Mods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (ordered.Contains(m) == false)
                    ordered.Add(m);
            }

            var orderIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < ordered.Count; i++)
                orderIndex[ordered[i].RelPath] = i;
            SortNodes(result.RootNodes, orderIndex);
            result.Mods.Clear();
            result.Mods.AddRange(ordered);
            result.Order.AddRange(ordered.Select(m => m.RelPath));

            return result;
        }).ContinueWith(task => activity.RunOnUiThread(() => ApplyScanResult(task)));
    }

    sealed class ModScanResult
    {
        public readonly List<ModEntry> Mods = new();
        public readonly List<ModCollection> Collections = new();
        public readonly List<ModNode> RootNodes = new();
        public readonly List<string> Order = new();

    }

    void ApplyScanResult(Task<ModScanResult> task)
    {
        scanning = false;
        if (activity.IsFinishing)
            return;
        if (task.IsFaulted)
        {
            ErrorDialogTool.Show(task.Exception, "模组列表刷新失败");
            if (refreshPending)
            {
                refreshPending = false;
                RefreshMods();
            }
            return;
        }

        var result = task.Result;
        mods.Clear();
        mods.AddRange(result.Mods);
        collections.Clear();
        collections.AddRange(result.Collections);
        rootNodes.Clear();
        rootNodes.AddRange(result.RootNodes);
        order.Clear();
        order.AddRange(result.Order);

        var enabledCount = mods.Count(m => m.Enabled);
        modCountBadge.Text = $"{enabledCount}/{mods.Count}";
        ApplyModFilter();

        if (refreshPending)
        {
            refreshPending = false;
            RefreshMods();
        }
    }

    void ScanRootMods(ModScanResult result)
    {
        if (Directory.Exists(ModTool.ModsDir) == false)
            return;

        if (File.Exists(Path.Combine(ModTool.ModsDir, "manifest.json")))
        {
            var rootEntry = CreateModEntry(ModTool.ModsDir, false, null);
            result.Mods.Add(rootEntry);
            result.RootNodes.Add(new ModNode { Mod = rootEntry });
            return;
        }

        foreach (var child in Directory.GetDirectories(ModTool.ModsDir))
        {
            var name = Path.GetFileName(child);
            if (ShouldSkipFolder(name))
                continue;

            var node = ScanModNode(child, IsDisabledFolderName(name), null, result);
            if (node != null)
                result.RootNodes.Add(node);
        }
    }

    ModNode ScanModNode(string dir, bool disabled, ModCollection parent, ModScanResult result)
    {
        if (Directory.Exists(dir) == false)
            return null;

        if (File.Exists(Path.Combine(dir, "manifest.json")))
        {
            var entry = CreateModEntry(dir, disabled, parent);
            if (entry == null)
                return null;
            result.Mods.Add(entry);
            return new ModNode { Mod = entry };
        }

        var rel = GetRelative(dir);
        var item = new ModCollection
        {
            Dir = dir,
            Name = GetCollectionName(dir),
            RelPath = rel,
            Enabled = disabled == false,
            Parent = parent,
            Depth = parent == null ? 0 : parent.Depth + 1,
            IsExpanded = expandedCollections.Contains(rel),
        };

        foreach (var child in Directory.GetDirectories(dir))
        {
            var name = Path.GetFileName(child);
            if (ShouldSkipFolder(name))
                continue;

            var childDisabled = disabled || IsDisabledFolderName(name);
            var childNode = ScanModNode(child, childDisabled, item, result);
            if (childNode != null)
                item.Children.Add(childNode);
        }

        foreach (var childNode in item.Children)
        {
            if (childNode.IsCollection)
                item.AllMods.AddRange(childNode.Collection.AllMods);
            else if (childNode.Mod != null)
                item.AllMods.Add(childNode.Mod);
        }

        if (item.AllMods.Count == 0)
            return null;

        result.Collections.Add(item);
        return new ModNode { Collection = item };
    }

    static bool ShouldSkipFolder(string name)
        => name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
           name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) ||
           name.StartsWith(".hg-", StringComparison.OrdinalIgnoreCase);

    void SortNodes(List<ModNode> nodes, Dictionary<string, int> orderIndex)
    {
        nodes.Sort((a, b) =>
        {
            var orderA = NodeOrder(a, orderIndex);
            var orderB = NodeOrder(b, orderIndex);
            if (orderA != orderB)
                return orderA.CompareTo(orderB);
            return string.Compare(NodeName(a), NodeName(b), StringComparison.OrdinalIgnoreCase);
        });

        foreach (var node in nodes)
        {
            if (node.IsCollection)
                SortNodes(node.Collection.Children, orderIndex);
        }
    }

    static int NodeOrder(ModNode node, Dictionary<string, int> orderIndex)
    {
        var min = int.MaxValue;
        if (node.IsCollection)
        {
            foreach (var mod in node.Collection.AllMods)
            {
                if (orderIndex.TryGetValue(mod.RelPath, out var index) && index < min)
                    min = index;
            }
        }
        else if (node.Mod != null && orderIndex.TryGetValue(node.Mod.RelPath, out var value))
        {
            min = value;
        }
        return min;
    }

    static string NodeName(ModNode node)
        => node.IsCollection ? node.Collection.Name : node.Mod?.Name ?? "";

    void ApplyModFilter()
    {
        visibleMods.Clear();
        var q = (modQuery ?? string.Empty).Trim();
        foreach (var mod in mods)
        {
            if (q.Length == 0 ||
                mod.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                mod.RelPath.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                visibleMods.Add(mod);
            }
        }
        // RelPath 已包含合集的层级路径，因此上面的匹配也能命中任意层级的合集文件夹。

        visibleRows.Clear();
        foreach (var node in rootNodes)
            AddDisplayRows(node, 0, q, q.Length > 0);

        modAdapter.NotifyDataSetChanged();
        if (modEmptyState != null)
        {
            modEmptyState.Visibility = visibleRows.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
            if (modEmptyTitle != null)
                modEmptyTitle.Text = LanguageManager.T(q.Length == 0 ? "还没有模组" : "没有匹配的模组");
            if (modEmptySub != null)
                modEmptySub.Text = LanguageManager.T(q.Length == 0
                    ? "把模组文件夹放进 Mods 目录，或从文件模式导入 ZIP"
                    : "换个关键词试试，或清除筛选条件");
        }
        if (q.Length == 0)
        {
            modFilterChip.Text = LanguageManager.T("筛选");
            modFilterChip.SetTextColor(UiKit.TextGray);
            modSummary.SetTextColor(UiKit.TextGray);
            modSummary.Text = collections.Count > 0
                ? LanguageManager.T("当前版本独立运行 · 合集可一键禁用")
                : LanguageManager.T("当前版本独立运行 · 开关即时生效");
        }
        else
        {
            modFilterChip.Text = LanguageManager.T("筛选");
            modFilterChip.SetTextColor(UiKit.AccentDeep);
            modSummary.Text = LanguageManager.T("筛选「{0}」· {1} / {2} 个", q, visibleMods.Count, mods.Count);
        }
    }

    static bool NodeMatches(ModNode node, string q)
    {
        if (q.Length == 0)
            return true;
        if (node.IsCollection)
        {
            var collection = node.Collection;
            if (collection.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                collection.RelPath.Contains(q, StringComparison.OrdinalIgnoreCase))
                return true;
            return collection.AllMods.Any(m => m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                               m.RelPath.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        return node.Mod != null &&
            (node.Mod.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             node.Mod.RelPath.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    void AddDisplayRows(ModNode node, int depth, string q, bool forceExpand)
    {
        if (node == null || NodeMatches(node, q) == false)
            return;

        if (node.IsCollection)
        {
            visibleRows.Add(new ModRow { Collection = node.Collection, Depth = depth });
            if (forceExpand || node.Collection.IsExpanded)
            {
                foreach (var child in node.Collection.Children)
                    AddDisplayRows(child, depth + 1, q, forceExpand);
            }
            return;
        }

        visibleRows.Add(new ModRow { Mod = node.Mod, Depth = depth });
    }

    internal void ToggleCollectionExpanded(ModCollection collection)
    {
        if (collection == null)
            return;
        collection.IsExpanded = !collection.IsExpanded;
        if (collection.IsExpanded)
            expandedCollections.Add(collection.RelPath);
        else
            expandedCollections.Remove(collection.RelPath);
        ApplyModFilter();
    }

    void ShowModFilterDialog()
    {
        var input = new EditText(activity);
        input.SetSingleLine(true);
        input.Hint = LanguageManager.T("输入模组名称或文件夹");
        input.Text = modQuery;
        input.SetTextColor(UiKit.TextMain);
        input.SetHintTextColor(UiKit.TextMuted);
        input.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        input.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        input.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);

        new HamioDialog.Builder(activity)
            .SetTitle(LanguageManager.T("筛选模组"))
            .SetView(input)
            .SetPositiveButton(LanguageManager.T("应用"), (s, e) =>
            {
                modQuery = input.Text?.Trim() ?? string.Empty;
                ApplyModFilter();
            })
            .SetNeutralButton(LanguageManager.T("清除"), (s, e) =>
            {
                modQuery = string.Empty;
                ApplyModFilter();
            })
            .SetNegativeButton(LanguageManager.T("取消"), (s, e) => { })
            .Create()
            .Show();
    }

    static string GetCollectionName(string dir)
    {
        var original = Path.GetFileName(dir);
        var name = original;
        if (name.StartsWith("."))
            name = name.Substring(1);
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - ".disabled".Length);
        return string.IsNullOrWhiteSpace(name) ? original : name;
    }

    ModEntry CreateModEntry(string dir, bool parentDisabled, ModCollection collection = null)
    {
        string name = Path.GetFileName(dir);
        string version = "-";
        string uniqueId = null;
        try
        {
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")));
            name = manifest["Name"]?.ToString() ?? name;
            version = manifest["Version"]?.ToString() ?? "-";
            uniqueId = manifest["UniqueID"]?.ToString();
        }
        catch
        {
            // ignore broken manifest, still list folder
        }

        bool enabled = parentDisabled == false &&
            !Path.GetFileName(dir).StartsWith(".") &&
            !Path.GetFileName(dir).EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
        return new ModEntry
        {
            Dir = dir,
            Name = name,
            Version = version,
            UniqueID = uniqueId,
            Enabled = enabled,
            RelPath = GetRelative(dir),
            Collection = collection,
        };
    }

    string GetRelative(string path)
    {
        var rel = Path.GetRelativePath(ModTool.ModsDir, path);
        return rel == "." ? "" : rel.Replace('\\', '/');
    }

    static bool HasDisabledParent(string dir)
    {
        var parent = Directory.GetParent(dir)?.FullName;
        while (parent != null && parent.Length > ModTool.ModsDir.Length)
        {
            var name = Path.GetFileName(parent);
            if (name.StartsWith(".") || name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                return true;
            parent = Directory.GetParent(parent)?.FullName;
        }
        return false;
    }

    static bool IsDisabledFolderName(string name)
        => name.StartsWith(".") || name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

    static string GetEnabledFolderName(string name)
    {
        if (name.StartsWith("."))
            name = name.Substring(1);
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - ".disabled".Length);
        return name;
    }

    internal void OnToggleCollection(ModCollection collection, bool enable)
    {
        try
        {
            if (collection == null || Directory.Exists(collection.Dir) == false)
            {
                RefreshMods();
                return;
            }

            var folderName = Path.GetFileName(collection.Dir);
            var parentDir = Directory.GetParent(collection.Dir)?.FullName;
            if (parentDir == null)
                return;

            var currentlyDisabled = IsDisabledFolderName(folderName);
            if (enable == !currentlyDisabled)
                return;

            string target;
            if (enable)
            {
                var cleanName = GetEnabledFolderName(folderName);
                if (string.IsNullOrWhiteSpace(cleanName))
                    return;
                target = Path.Combine(parentDir, cleanName);
            }
            else
            {
                target = Path.Combine(parentDir, "." + folderName);
            }

            if (File.Exists(target) || Directory.Exists(target))
            {
                ToastNotifyTool.Notify(LanguageManager.T("同名文件夹已存在，无法切换"));
                RefreshMods();
                return;
            }

            var oldRel = GetRelative(collection.Dir);
            Directory.Move(collection.Dir, target);
            var newRel = GetRelative(target);
            for (var i = 0; i < order.Count; i++)
            {
                if (order[i] == oldRel)
                    order[i] = newRel;
                else if (order[i].StartsWith(oldRel + "/", StringComparison.Ordinal))
                    order[i] = newRel + order[i].Substring(oldRel.Length);
            }
            PersistOrder();
            RefreshMods();
            ToastNotifyTool.Notify(LanguageManager.T(
                enable ? "已启用合集：{0}" : "已禁用合集：{0}", collection.Name));
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "合集切换失败");
            RefreshMods();
        }
    }

    internal void OnToggleMod(ModEntry entry, bool enable)
    {
        try
        {
            if (HasDisabledParent(entry.Dir))
            {
                ToastNotifyTool.Notify(LanguageManager.T("父文件夹已被禁用，请先启用父文件夹"));
                RefreshMods();
                return;
            }

            var folderName = Path.GetFileName(entry.Dir);
            var parentDir = Directory.GetParent(entry.Dir)?.FullName;
            if (parentDir == null)
                return;

            bool currentlyDisabled = IsDisabledFolderName(folderName);
            if (enable == !currentlyDisabled)
                return;

            string target;
            if (enable)
            {
                var name = folderName;
                if (name.StartsWith("."))
                    name = name.Substring(1);
                if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - ".disabled".Length);
                target = Path.Combine(parentDir, name);
            }
            else
            {
                target = Path.Combine(parentDir, "." + folderName);
            }

            if (File.Exists(target) || Directory.Exists(target))
            {
                ToastNotifyTool.Notify(LanguageManager.T("同名文件夹已存在，无法切换"));
                RefreshMods();
                return;
            }

            string oldRel = entry.RelPath;
            Directory.Move(entry.Dir, target);
            string newRel = GetRelative(target);
            for (int i = 0; i < order.Count; i++)
            {
                if (order[i] == oldRel)
                    order[i] = newRel;
            }
            PersistOrder();
            RefreshMods();
            ToastNotifyTool.Notify(LanguageManager.T(enable ? "已启用：{0}" : "已禁用：{0}", entry.Name));
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "切换模组状态失败");
            RefreshMods();
        }
    }

    internal async void ExportMod(ModEntry entry)
    {
        string tempZip = null;
        var fileName = SafeExportName(entry.Name) + ".zip";
        try
        {
            tempZip = await Task.Run(() =>
            {
                var zipPath = Path.Combine(Application.Context.CacheDir.AbsolutePath,
                    "mod-export-" + Guid.NewGuid().ToString("N") + ".zip");
                using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    var rootName = SafeExportName(entry.Name);
                    foreach (var file in Directory.GetFiles(entry.Dir, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(entry.Dir, file).Replace('\\', '/');
                        zip.CreateEntryFromFile(file, rootName + "/" + rel, CompressionLevel.Optimal);
                    }
                }
                return zipPath;
            });

            var started = ExportDestinationTool.Export(activity, tempZip, fileName,
                "application/zip",
                name => DialogTool.Show(LanguageManager.T("导出模组"), LanguageManager.T("已导出到你选择的位置：\n") + name),
                ex => ErrorDialogTool.Show(ex, "导出模组失败"));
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
            ErrorDialogTool.Show(ex, "导出模组失败");
        }
    }

    static string SafeExportName(string name)
    {
        name = (name ?? string.Empty).Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Replace('/', '_').Replace('\\', '_');
        if (string.IsNullOrWhiteSpace(name))
            name = "mod";
        return name;
    }

    internal void OnDeleteMod(ModEntry entry)
    {
        DialogTool.Show("删除模组", LanguageManager.T("确定要删除 {0} 吗？\n此操作会删除整个文件夹，不可恢复。", entry.Name),
            "删除", "取消",
            () =>
            {
                try
                {
                    if (Directory.Exists(entry.Dir))
                        Directory.Delete(entry.Dir, true);
                    RefreshMods();
                    ToastNotifyTool.Notify(LanguageManager.T("已删除：{0}", entry.Name));
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "删除模组失败");
                }
            }, () => { });
    }

    internal void MoveMod(ModEntry entry, int direction)
    {
        int index = order.IndexOf(entry.RelPath);
        if (index < 0)
        {
            // not in order file yet: rebuild order from current list
            order.Clear();
            order.AddRange(mods.Select(m => m.RelPath));
            index = order.IndexOf(entry.RelPath);
        }

        int target = index + direction;
        if (index < 0 || target < 0 || target >= order.Count)
            return;

        (order[index], order[target]) = (order[target], order[index]);
        PersistOrder();
        RefreshMods();
    }

    void PersistOrder()
    {
        try
        {
            Directory.CreateDirectory(ModTool.ModsDir);
            File.WriteAllLines(Path.Combine(ModTool.ModsDir, OrderFileName), order);
        }
        catch (Exception ex)
        {
            Console.WriteLine("save mod order failed: " + ex);
        }
    }

    // ---------------- File operation mode ----------------

    public void RefreshFileList()
    {
        try
        {
            fileEntries.Clear();
            Directory.CreateDirectory(ModTool.ModsDir);
            currentDir = ResolveVisibleDir(currentDir);

            var dirs = Directory.GetDirectories(currentDir)
                .Where(p => ShouldSkipFolder(Path.GetFileName(p)) == false &&
                            IsDisabledFolderName(Path.GetFileName(p)) == false)
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
            var files = Directory.GetFiles(currentDir)
                .Where(p => Path.GetFileName(p) != OrderFileName)
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);

            foreach (var d in dirs)
            {
                int itemCount = 0;
                try
                {
                    itemCount = Directory.GetFileSystemEntries(d)
                        .Count(p => ShouldSkipFolder(Path.GetFileName(p)) == false &&
                                    IsDisabledFolderName(Path.GetFileName(p)) == false);
                }
                catch
                {
                    // 无权限读取时仍显示文件夹，只是计数为 0
                }
                fileEntries.Add(new FileEntry
                {
                    Path = d,
                    IsDirectory = true,
                    Name = Path.GetFileName(d),
                    ItemCount = itemCount,
                });
            }
            foreach (var f in files)
                fileEntries.Add(new FileEntry { Path = f, IsDirectory = false, Name = Path.GetFileName(f), Size = new FileInfo(f).Length });

            fileAdapter.SelectedPath = selectedPath;
            fileAdapter.NotifyDataSetChanged();
            if (fileEmptyState != null)
                fileEmptyState.Visibility = fileEntries.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
            UpdatePathText();
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "读取 Mods 目录失败");
        }
    }

    string ResolveVisibleDir(string desired)
    {
        var root = ModTool.ModsDir;
        if (string.IsNullOrEmpty(desired))
            return root;

        var current = desired;
        while (current != null && current.StartsWith(root, StringComparison.Ordinal))
        {
            if (Directory.Exists(current) && IsDisabledPath(current) == false)
                return current;
            current = Directory.GetParent(current)?.FullName;
        }
        return root;
    }

    static bool IsDisabledPath(string dir)
    {
        if (dir == null)
            return true;
        var rel = Path.GetRelativePath(ModTool.ModsDir, dir);
        if (rel == ".")
            return false;
        foreach (var part in rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsDisabledFolderName(part))
                return true;
        }
        return false;
    }

    void UpdatePathText()
    {
        var rel = Path.GetRelativePath(ModTool.ModsDir, currentDir).Replace('\\', '/');
        pathText.Text = rel == "." ? "/Mods" : "/Mods/" + rel;
    }

    void OnFileRowClick(int position)
    {
        if (position < 0 || position >= fileEntries.Count)
            return;
        var entry = fileEntries[position];
        if (entry.IsDirectory)
        {
            currentDir = entry.Path;
            selectedPath = null;
            RefreshFileList();
        }
        else
        {
            selectedPath = entry.Path;
            fileAdapter.SelectedPath = selectedPath;
            fileAdapter.NotifyDataSetChanged();
        }
    }

    void OnFileRowLongClick(int position)
    {
        if (position < 0 || position >= fileEntries.Count)
            return;
        selectedPath = fileEntries[position].Path;
        fileAdapter.SelectedPath = selectedPath;
        fileAdapter.NotifyDataSetChanged();
        ToastNotifyTool.Notify(LanguageManager.T("已选择：{0}", fileEntries[position].Name));
    }

    void OnGoUp()
    {
        if (currentDir == ModTool.ModsDir)
            return;
        var parent = Directory.GetParent(currentDir)?.FullName;
        if (parent != null && parent.StartsWith(ModTool.ModsDir))
        {
            currentDir = parent;
            selectedPath = null;
            RefreshFileList();
        }
    }

    void OnRenameFile()
    {
        if (selectedPath == null ||
            (!File.Exists(selectedPath) && !Directory.Exists(selectedPath)))
        {
            ToastNotifyTool.Notify(LanguageManager.T("请先长按选择要重命名的文件或文件夹"));
            return;
        }

        var oldName = Path.GetFileName(selectedPath);
        var isDir = Directory.Exists(selectedPath);
        var input = new EditText(activity);
        input.SetSingleLine(true);
        input.Text = oldName;
        input.SetTextColor(UiKit.TextMain);
        input.SetHintTextColor(UiKit.TextMuted);
        input.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        input.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        input.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);

        new HamioDialog.Builder(activity)
            .SetTitle(LanguageManager.T("重命名") + (isDir ? "文件夹" : "文件"))
            .SetView(input)
            .SetPositiveButton(LanguageManager.T("重命名"), (s, e) =>
            {
                try
                {
                    var newName = input.Text?.Trim();
                    if (string.IsNullOrWhiteSpace(newName) || newName == oldName)
                        return;
                    if (newName.Contains("/") || newName.Contains("\\") ||
                        newName == "." || newName == "..")
                    {
                        ToastNotifyTool.Notify(LanguageManager.T("名称非法"));
                        return;
                    }

                    var parent = Path.GetDirectoryName(selectedPath);
                    var target = Path.Combine(parent, newName);
                    if (File.Exists(target) || Directory.Exists(target))
                    {
                        ToastNotifyTool.Notify(LanguageManager.T("同名文件或文件夹已存在"));
                        return;
                    }

                    if (isDir)
                        Directory.Move(selectedPath, target);
                    else
                        File.Move(selectedPath, target);

                    selectedPath = target;
                    RefreshFileList();
                    ToastNotifyTool.Notify(LanguageManager.T("已重命名为：{0}", newName));
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "重命名失败");
                }
            })
            .SetNegativeButton(LanguageManager.T("取消"), (s, e) => { })
            .Create()
            .Show();
    }

    void OnNewFolder()
    {
        var input = new EditText(activity);
        input.SetSingleLine(true);
        input.Hint = LanguageManager.T("文件夹名称");
        input.SetTextColor(UiKit.TextMain);
        input.SetHintTextColor(UiKit.TextMuted);
        input.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        input.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        input.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);
        var dialog = new HamioDialog.Builder(activity)
            .SetTitle(LanguageManager.T("新建文件夹"))
            .SetView(input)
            .SetPositiveButton(LanguageManager.T("创建"), (s, e) =>
            {
                try
                {
                    var name = input.Text?.Trim();
                    if (string.IsNullOrWhiteSpace(name))
                        return;
                    var path = UniquePath(Path.Combine(currentDir, name));
                    Directory.CreateDirectory(path);
                    RefreshFileList();
                    ToastNotifyTool.Notify(LanguageManager.T("已创建：{0}", Path.GetFileName(path)));
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "新建文件夹失败");
                }
            })
            .SetNegativeButton(LanguageManager.T("取消"), (s, e) => { })
            .Create();
        dialog.Show();
    }

    void OnCut()
    {
        if (selectedPath == null || File.Exists(selectedPath) == false && Directory.Exists(selectedPath) == false)
        {
            ToastNotifyTool.Notify(LanguageManager.T("请先长按选择要剪切的文件或文件夹"));
            return;
        }
        cutPath = selectedPath;
        ToastNotifyTool.Notify(LanguageManager.T("已剪切：{0}\n进入目标目录后点“粘贴”", Path.GetFileName(cutPath)));
        selectedPath = null;
        fileAdapter.SelectedPath = null;
        fileAdapter.NotifyDataSetChanged();
    }

    void OnPaste()
    {
        if (cutPath == null)
        {
            ToastNotifyTool.Notify(LanguageManager.T("剪贴板没有内容"));
            return;
        }
        try
        {
            var target = UniquePath(Path.Combine(currentDir, Path.GetFileName(cutPath)));
            if (Directory.Exists(cutPath))
                Directory.Move(cutPath, target);
            else if (File.Exists(cutPath))
                File.Move(cutPath, target);
            else
                throw new Exception("源文件不存在");

            cutPath = null;
            RefreshFileList();
            ToastNotifyTool.Notify(LanguageManager.T("已粘贴到：{0}", Path.GetFileName(target)));
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "粘贴失败");
        }
    }

    void OnDeleteFile()
    {
        if (selectedPath == null || File.Exists(selectedPath) == false && Directory.Exists(selectedPath) == false)
        {
            ToastNotifyTool.Notify(LanguageManager.T("请先选择要删除的内容"));
            return;
        }

        var name = Path.GetFileName(selectedPath);
        DialogTool.Show("删除", LanguageManager.T("确定删除 {0} 吗？", name), "删除", "取消",
            () =>
            {
                try
                {
                    if (Directory.Exists(selectedPath))
                        Directory.Delete(selectedPath, true);
                    else if (File.Exists(selectedPath))
                        File.Delete(selectedPath);

                    selectedPath = null;
                    RefreshFileList();
                    ToastNotifyTool.Notify(LanguageManager.T("已删除：{0}", name));
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "删除失败");
                }
            }, () => { });
    }

    void OnOpenModsFolder()
    {
        try
        {
            FileTool.OpenAppFilesExternalFilesDir("Mods");
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "打开模组目录失败");
        }
    }

    void OnImportFolder()
    {
        BeginImportFolder(currentDir);
    }

    void OnImportFolderFromList()
    {
        BeginImportFolder(ModTool.ModsDir);
    }

    void BeginImportFolder(string destination)
    {
        pendingFolderDest = destination;
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try
        {
            activity.StartActivityForResult(intent, RequestCodeImportFolder);
        }
        catch (Exception ex)
        {
            pendingFolderDest = null;
            ErrorDialogTool.Show(ex, "无法打开文件夹选择器");
        }
    }

    public bool HandleActivityResult(int requestCode, int resultCode, Intent data)
    {
        if (requestCode != RequestCodeImportFolder)
            return false;
        if (resultCode != (int)Result.Ok || data?.Data == null)
            return true;

        var treeUri = data.Data;
        var destRoot = pendingFolderDest ?? ModTool.ModsDir;
        TaskTool.Run(activity, async () =>
        {
            try
            {
                await Task.Run(() => SafCopyTool.CopyTree(activity, treeUri, destRoot));
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    RefreshFileList();
                    RefreshMods();
                    ToastNotifyTool.Notify(LanguageManager.T("文件夹导入完成"));
                });
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "导入文件夹失败");
            }
            finally
            {
                pendingFolderDest = null;
            }
        });
        return true;
    }

    void OnImportZip()
    {
        ImportZip(currentDir);
    }

    void OnImportZipFromList()
    {
        ImportZip(ModTool.ModsDir);
    }

    async void ImportZip(string destination)
    {
        try
        {
            var pick = await FilePickerTool.PickZipFile("选择要导入的模组 ZIP");
            if (pick == null)
                return;

            var dest = destination ?? ModTool.ModsDir;
            Directory.CreateDirectory(dest);
            try
            {
                var result = await ModZipImportService.ImportAsync(
                    pick.FullPath, dest, default, Path.GetFileNameWithoutExtension(pick.FileName));
                RefreshFileList();
                RefreshMods();
                ToastNotifyTool.Notify(LanguageManager.T("ZIP 导入完成"));
                new HamioDialog.Builder(activity)
                    .SetTitle("安装完成")
                    .SetMessage(result.Message)
                    .SetPositiveButton("好", (s, e) => { })
                    .Create().Show();
                FileTool.ClearCache();
            }
            catch (InvalidDataException ex) when (ex.Message.Contains("manifest.json"))
            {
                // 非标准模组压缩包（纯贴图/音效/配置合集等）给出确认后原样解压，不直接硬失败。
                new HamioDialog.Builder(activity)
                    .SetTitle("未检测到 manifest.json")
                    .SetMessage("这个 ZIP 不是标准 SMAPI 模组包。如果里面装的是贴图、地图素材或配置合集，可以确认后原样解压到当前目录。\n\n仍要解压到「" +
                                Path.GetFileName(dest.TrimEnd(Path.DirectorySeparatorChar)) + "」吗？")
                    .SetNegativeButton("取消", (s, e) => { })
                    .SetPositiveButton("原样解压", (s, e) =>
                    {
                        Task.Run(() =>
                        {
                            try
                            {
                                using var rawZip = ZipFile.OpenRead(pick.FullPath);
                                rawZip.ExtractToDirectory(dest, true);
                                activity.RunOnUiThread(() =>
                                {
                                    RefreshFileList();
                                    RefreshMods();
                                    ToastNotifyTool.Notify("已原样解压到目标目录");
                                    FileTool.ClearCache();
                                });
                            }
                            catch (Exception rawEx)
                            {
                                activity.RunOnUiThread(() => ErrorDialogTool.Show(rawEx, "解压失败"));
                            }
                        });
                    })
                    .Create().Show();
            }
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "导入 ZIP 失败");
        }
    }

    static string UniquePath(string desired)
    {
        if (File.Exists(desired) == false && Directory.Exists(desired) == false)
            return desired;

        var dir = Path.GetDirectoryName(desired);
        var name = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        if (string.IsNullOrEmpty(dir))
            dir = ".";
        for (int i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (File.Exists(candidate) == false && Directory.Exists(candidate) == false)
                return candidate;
        }
        return desired;
    }

    internal class ModCollection
    {
        public string Dir;
        public string Name;
        public string RelPath;
        public bool Enabled;
        public bool IsExpanded;
        public int Depth;
        public ModCollection Parent;
        public readonly List<ModNode> Children = new();
        public readonly List<ModEntry> AllMods = new();
    }

    internal class ModNode
    {
        public ModEntry Mod;
        public ModCollection Collection;
        public bool IsCollection => Collection != null;
    }

    internal class ModRow
    {
        public ModEntry Mod;
        public ModCollection Collection;
        public int Depth;
        public bool IsCollection => Collection != null;
    }

    internal class ModEntry
    {
        public string Dir;
        public string Name;
        public string Version;
        public string UniqueID;

        public bool Enabled;
        public string RelPath;
        public ModCollection Collection;
    }

    internal class FileEntry
    {
        public string Path;
        public string Name;
        public bool IsDirectory;
        public long Size;
        public int ItemCount;
    }

    class ModListAdapter : BaseAdapter<ModRow>
    {
        readonly Activity activity;
        readonly ModManagerPage page;
        readonly List<ModRow> items;

        public ModListAdapter(Activity activity, ModManagerPage page, List<ModRow> items)
        {
            this.activity = activity;
            this.page = page;
            this.items = items;
        }

        public override int Count => items.Count;
        public override ModRow this[int position] => items[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View convertView, ViewGroup parent)
        {
            var row = items[position];
            return row.IsCollection ? BuildCollectionRow(row) : BuildModRow(row);
        }

        View BuildCollectionRow(ModRow row)
        {
            var collection = row.Collection;
            var holder = new LinearLayout(activity);
            holder.Orientation = Orientation.Vertical;
            holder.SetPadding(UiKit.Dp(activity, row.Depth * 12), 0,
                0, UiKit.Dp(activity, 7));

            var card = new LinearLayout(activity);
            card.Orientation = Orientation.Vertical;
            card.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 8),
                UiKit.Dp(activity, 11), UiKit.Dp(activity, 8));
            card.Background = null;
            card.Clickable = true;
            card.Focusable = true;
            card.Click += (s, e) => page.ToggleCollectionExpanded(collection);

            var cardGlass = GlassSurfaces.Panel(activity, 16f, 0.085f);
            cardGlass.AddView(card, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var top = new LinearLayout(activity);
            top.Orientation = Orientation.Horizontal;
            top.SetGravity(GravityFlags.CenterVertical);

            var chevron = UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
                16f, UiKit.TextMuted);
            chevron.Rotation = collection.IsExpanded ? 90f : 0f;
            var chevronLp = new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 16), UiKit.Dp(activity, 16));
            chevronLp.RightMargin = UiKit.Dp(activity, 5);
            top.AddView(chevron, chevronLp);

            var icon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_layers, 24f);
            top.AddView(icon, new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 24), UiKit.Dp(activity, 24)));

            var info = new LinearLayout(activity);
            info.Orientation = Orientation.Vertical;
            var infoLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f);
            infoLp.LeftMargin = UiKit.Dp(activity, 8);
            top.AddView(info, infoLp);

            var name = UiKit.Text(activity, collection.Name, 13f, UiKit.TextMain, true);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            info.AddView(name);

            var sub = UiKit.Text(activity,
                LanguageManager.T("合集 · {0} 个模组", collection.AllMods.Count),
                9.5f, UiKit.TextMuted);
            sub.SetSingleLine(true);
            sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            sub.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
            info.AddView(sub);

            // 合集卡只保留两行信息：把操作提示并进副标题，列表能多露出一整行。
            sub.Text = LanguageManager.T("合集 · {0} 个模组 · 关闭开关禁用全部",
                collection.AllMods.Count);

            var sw = new SwitchCompat(activity);
            UiKit.StyleSwitch(sw);
            sw.SetPadding(0, 0, 0, 0);
            sw.Checked = collection.Enabled;
            sw.Enabled = HasDisabledParent(collection.Dir) == false;
            sw.CheckedChange += (s, e) => page.OnToggleCollection(collection, e.IsChecked);
            top.AddView(sw);

            card.AddView(top);

            // 点击整张合集卡也能展开/收起，开关仍然只负责启用/禁用合集。
            chevron.Clickable = true;
            chevron.Click += (s, e) => page.ToggleCollectionExpanded(collection);
            icon.Clickable = true;
            icon.Click += (s, e) => page.ToggleCollectionExpanded(collection);
            name.Clickable = true;
            name.Click += (s, e) => page.ToggleCollectionExpanded(collection);
            sub.Clickable = true;
            sub.Click += (s, e) => page.ToggleCollectionExpanded(collection);

            holder.AddView(cardGlass, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return holder;
        }

        View BuildModRow(ModRow row)
        {
            var entry = row.Mod;
            var holder = new LinearLayout(activity);
            holder.Orientation = Orientation.Vertical;
            holder.SetPadding(UiKit.Dp(activity, row.Depth * 12), 0,
                0, UiKit.Dp(activity, 8));

            var card = UiKit.Card(activity, 16f);
            card.SetPadding(UiKit.Dp(activity, 13), UiKit.Dp(activity, 11),
                UiKit.Dp(activity, 13), UiKit.Dp(activity, 8));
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
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            info.AddView(name);

            var metaRow = new LinearLayout(activity);
            metaRow.Orientation = Orientation.Horizontal;
            metaRow.SetGravity(GravityFlags.CenterVertical);
            metaRow.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);

            // 版本和目录并在同一行：保留信息量，但每张卡少一行，列表更紧凑。
            var versionText = string.IsNullOrWhiteSpace(entry.Version)
                ? LanguageManager.T("版本未知")
                : "v" + entry.Version;
            var versionLine = UiKit.Text(activity,
                versionText + " · " + entry.RelPath, 10.2f, UiKit.TextGray);
            versionLine.SetSingleLine(true);
            versionLine.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            metaRow.AddView(versionLine, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f));

            var state = UiKit.Text(activity, entry.Enabled ? LanguageManager.T("启用") : LanguageManager.T("禁用"),
                9f, entry.Enabled ? UiKit.AccentDeep : UiKit.TextMuted, true);
            state.Gravity = GravityFlags.Center;
            state.SetPadding(UiKit.Dp(activity, 7), 0, UiKit.Dp(activity, 7), 0);
            state.Background = entry.Enabled
                ? UiKit.RoundRect(activity, UiKit.AccentSoft, 9f, UiKit.AccentBorder, 1f)
                : UiKit.RoundRect(activity, UiKit.SurfaceSoft, 9f, UiKit.Stroke, 1f);
            metaRow.AddView(state, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 19)));

            info.AddView(metaRow);

            var sw = new SwitchCompat(activity);
            UiKit.StyleSwitch(sw);
            sw.SetPadding(0, 0, 0, 0);
            sw.Checked = entry.Enabled;
            sw.Enabled = entry.Collection == null || entry.Collection.Enabled;
            sw.CheckedChange += (s, e) => page.OnToggleMod(entry, e.IsChecked);
            top.AddView(sw);

            card.AddView(top);

            card.AddView(UiKit.Divider(activity, 6, 1));

            var actions = new LinearLayout(activity);
            actions.Orientation = Orientation.Horizontal;
            actions.SetGravity(GravityFlags.End);

            var up = UiKit.TextButton(activity, LanguageManager.T("上移"));
            up.Click += (s, e) => page.MoveMod(entry, -1);
            actions.AddView(up);

            var down = UiKit.TextButton(activity, LanguageManager.T("下移"));
            down.Click += (s, e) => page.MoveMod(entry, 1);
            actions.AddView(down);

            var export = UiKit.TextButton(activity, LanguageManager.T("导出"), UiKit.AccentDeep);
            export.Click += (s, e) => page.ExportMod(entry);
            actions.AddView(export);

            var del = UiKit.TextButton(activity, LanguageManager.T("删除"), UiKit.TextGray);
            del.Click += (s, e) => page.OnDeleteMod(entry);
            actions.AddView(del);

            card.AddView(actions);

            var cardLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            holder.AddView(cardGlass, cardLp);
            return holder;
        }
    }

    class FileListAdapter : BaseAdapter<FileEntry>
    {
        readonly Activity activity;
        readonly ModManagerPage page;
        readonly List<FileEntry> items;
        public string SelectedPath;

        public FileListAdapter(Activity activity, ModManagerPage page, List<FileEntry> items)
        {
            this.activity = activity;
            this.page = page;
            this.items = items;
        }

        public override int Count => items.Count;
        public override FileEntry this[int position] => items[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View convertView, ViewGroup parent)
        {
            var entry = items[position];
            bool selected = SelectedPath != null && SelectedPath == entry.Path;

            var holder = new LinearLayout(activity);
            holder.Orientation = Orientation.Vertical;
            holder.SetPadding(0, 0, 0, UiKit.Dp(activity, 7));

            var row = new LinearLayout(activity);
            row.Orientation = Orientation.Horizontal;
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(UiKit.Dp(activity, 11), 0, UiKit.Dp(activity, 10), 0);
            row.Background = selected
                ? UiKit.RoundRect(activity, UiKit.AccentSoft, 14f, UiKit.Accent, 1f)
                : UiKit.RoundRect(activity, UiKit.CardBg, 14f, UiKit.Stroke);
            row.LayoutParameters = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 60));

            var icon = UiKit.LineIconBadge(activity,
                entry.IsDirectory ? Resource.Drawable.ic_action_folder : Resource.Drawable.ic_action_file,
                30f, selected);
            row.AddView(icon, new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 30), UiKit.Dp(activity, 30)));

            var info = new LinearLayout(activity);
            info.Orientation = Orientation.Vertical;
            var infoLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f);
            infoLp.LeftMargin = UiKit.Dp(activity, 10);
            row.AddView(info, infoLp);

            var name = UiKit.Text(activity, entry.Name, 14.5f, UiKit.TextMain, entry.IsDirectory);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            info.AddView(name);

            var metaText = entry.IsDirectory
                ? LanguageManager.T("文件夹 · {0} 项", entry.ItemCount)
                : FormatSize(entry.Size);
            var meta = UiKit.Text(activity, metaText, 10.5f, UiKit.TextGray);
            meta.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
            info.AddView(meta);

            if (entry.IsDirectory)
            {
                var chevron = UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
                    16f, UiKit.TextMuted);
                row.AddView(chevron, new LinearLayout.LayoutParams(
                    UiKit.Dp(activity, 16), UiKit.Dp(activity, 16)));
            }

            holder.AddView(row);

            var lp = new AbsListView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            holder.LayoutParameters = lp;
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
