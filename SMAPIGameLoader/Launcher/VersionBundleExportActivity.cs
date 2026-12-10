using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     独立的全屏“导出整合包”页面。
///     Mods / Saves 列表放在一个原生 ScrollView 中，底部操作固定，不再嵌弹窗滚动。
/// </summary>
[Activity(
    Label = "导出整合包",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    Exported = false
)]
public class VersionBundleExportActivity : AppCompatActivity
{
    sealed class SelectableRow
    {
        public BundleModItem Mod;
        public BundleSaveItem Save;
        public TextView Marker;
        public bool Checked = true;

        public void SetChecked(bool value)
        {
            Checked = value;
            Marker.Text = value ? "✓" : "";
            Marker.SetTextColor(value ? Color.White : UiKit.TextMuted);
            Marker.Background = value
                ? UiKit.RoundRect(Marker.Context, UiKit.Accent, 7f)
                : UiKit.RoundRect(Marker.Context, UiKit.Surface, 7f, UiKit.Stroke, 1f);
        }
    }

    VersionProfile profile;
    List<BundleModItem> mods = new();
    List<BundleSaveItem> saves = new();
    readonly List<SelectableRow> modRows = new();
    readonly List<SelectableRow> saveRows = new();

    EditText nameInput;
    TextView selectionSummary;
    TextView modSelectAll;
    TextView saveSelectAll;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);
        VersionManager.EnsureInitialized();
        profile = VersionManager.Active;
        Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));

        BuildScreen();
        SetupWindow();
    }

    void SetupWindow()
    {
        Window.SetStatusBarColor(Color.Transparent);
        Window.SetNavigationBarColor(Color.Transparent);
        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller != null)
        {
            controller.AppearanceLightStatusBars = true;
            controller.AppearanceLightNavigationBars = true;
        }
        UiKit.ApplyStatusBarVisibility(this);
    }

    void BuildScreen()
    {
        mods = VersionBundleManager.ScanMods(profile);
        saves = VersionBundleManager.ScanSaves(profile);

        var safeTop = (UiKit.IsLandscape(this) ? 0 : UiKit.StatusBarHeight(this)) + UiKit.Dp(this, 8);
        var safeBottom = UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 10);
        var page = new LinearLayout(this);
        page.Orientation = Orientation.Vertical;
        page.SetPadding(UiKit.Dp(this, 18), safeTop, UiKit.Dp(this, 18), safeBottom);

        var root = new FrameLayout(this);
        root.Background = UiKit.PageBackground(this);
        if (ThemeManager.HasCustomBackground)
        {
            var headerScrim = new View(this);
            headerScrim.Background = UiKit.HeaderScrim(this, 148f);
            headerScrim.Clickable = false;
            headerScrim.Focusable = false;
            headerScrim.ImportantForAccessibility = ImportantForAccessibility.No;
            root.AddView(headerScrim, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 148),
                GravityFlags.Top));
        }
        root.AddView(page, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        page.AddView(BuildHeader(), new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var scroll = new ScrollView(this);
        scroll.VerticalScrollBarEnabled = false;
        scroll.FillViewport = false;
        scroll.OverScrollMode = OverScrollMode.Never;

        var content = new LinearLayout(this);
        content.Orientation = Orientation.Vertical;
        content.SetPadding(0, UiKit.Dp(this, 10), 0, UiKit.Dp(this, 6));
        scroll.AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        BuildContent(content);
        page.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));
        page.AddView(BuildFooter(), new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        SetContentView(UiKit.Constrain(this, root));
        RefreshSelection();
        UiKit.AnimatePageIn(root);
    }

    View BuildHeader()
    {
        var header = new LinearLayout(this);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);

        var back = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_back, 38f, false);
        back.ContentDescription = "返回";
        back.Clickable = true;
        back.Focusable = true;
        back.Click += (s, e) => UiKit.FinishWithTransition(this);
        header.AddView(back, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 38), UiKit.Dp(this, 38)));

        var titleCol = new LinearLayout(this);
        titleCol.Orientation = Orientation.Vertical;
        var titleLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 11);
        header.AddView(titleCol, titleLp);

        titleCol.AddView(UiKit.Text(this, LanguageManager.T("导出整合包"), 20f, UiKit.TextMain, true));
        var sub = UiKit.Text(this, LanguageManager.T("把当前版本打包成可分享的整合包"), 10f, UiKit.TextMuted);
        sub.SetSingleLine(true);
        sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        sub.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        titleCol.AddView(sub);
        return header;
    }

    void BuildContent(LinearLayout content)
    {
        var hero = UiKit.Card(this, 18f);
        hero.SetPadding(UiKit.Dp(this, 15), UiKit.Dp(this, 14),
            UiKit.Dp(this, 15), UiKit.Dp(this, 13));

        var heroRow = new LinearLayout(this);
        heroRow.Orientation = Orientation.Horizontal;
        heroRow.SetGravity(GravityFlags.CenterVertical);

        var icon = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_layers, 38f, true);
        heroRow.AddView(icon, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 38), UiKit.Dp(this, 38)));

        var heroText = new LinearLayout(this);
        heroText.Orientation = Orientation.Vertical;
        var heroTextLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        heroTextLp.LeftMargin = UiKit.Dp(this, 11);
        heroRow.AddView(heroText, heroTextLp);

        heroText.AddView(UiKit.Text(this, LanguageManager.T("当前版本"), 9f, UiKit.TextMuted, true));
        var heroName = UiKit.Text(this, profile.Name, 16f, UiKit.TextMain, true);
        heroName.SetSingleLine(true);
        heroName.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        heroName.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        heroText.AddView(heroName);

        var meta = UiKit.Text(this,
            LanguageManager.T("SMAPI {0} · {1} 个模组 · {2} 个存档",
                ResolveProfileSmapi(), mods.Count, saves.Count),
            10.5f, UiKit.TextGray);
        meta.SetSingleLine(true);
        meta.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        meta.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        heroText.AddView(meta);

        hero.AddView(heroRow);
        content.AddView(hero, CardLayoutParams(10));

        var note = new LinearLayout(this);
        note.Orientation = Orientation.Horizontal;
        note.SetGravity(GravityFlags.Top);
        note.SetPadding(UiKit.Dp(this, 11), UiKit.Dp(this, 10),
            UiKit.Dp(this, 11), UiKit.Dp(this, 10));
        note.Background = UiKit.RoundRect(this, UiKit.AccentSoft, 14f,
            UiKit.AccentBorder, 1f);

        var noteIcon = UiKit.LineIcon(this, Resource.Drawable.ic_action_info, 16f,
            UiKit.AccentDeep);
        note.AddView(noteIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 18), UiKit.Dp(this, 18)));

        var noteText = UiKit.Text(this, LanguageManager.T("导出时会打开系统目录选择。整合包包含所选模组、存档和当前 SMAPI 包；导入后会创建一个新版本并切换。"),
            10.8f, UiKit.TextGray);
        noteText.SetLineSpacing(0f, 1.22f);
        var noteTextLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        noteTextLp.LeftMargin = UiKit.Dp(this, 8);
        note.AddView(noteText, noteTextLp);
        content.AddView(note, CardLayoutParams(8));

        var nameLabel = UiKit.Text(this, LanguageManager.T("整合包名称"), 11f, UiKit.TextMain, true);
        nameLabel.SetPadding(0, UiKit.Dp(this, 4), 0, UiKit.Dp(this, 5));
        content.AddView(nameLabel);

        nameInput = new EditText(this);
        nameInput.SetSingleLine(true);
        nameInput.Text = DefaultBundleName();
        nameInput.SetTextColor(UiKit.TextMain);
        nameInput.SetHintTextColor(UiKit.TextGray);
        nameInput.SetTextSize(Android.Util.ComplexUnitType.Sp, 13.5f);
        nameInput.SetPadding(UiKit.Dp(this, 12), UiKit.Dp(this, 10),
            UiKit.Dp(this, 12), UiKit.Dp(this, 10));
        nameInput.Background = UiKit.RoundRect(this, UiKit.Surface, 14f, UiKit.Stroke);
        content.AddView(nameInput, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        modSelectAll = BuildSectionHeader(content, "模组", mods.Count);
        var modCard = BuildSelectableCard(mods, true);
        content.AddView(modCard, CardLayoutParams(8));

        saveSelectAll = BuildSectionHeader(content, "存档", saves.Count);
        var saveCard = BuildSelectableCard(saves, false);
        content.AddView(saveCard, CardLayoutParams(6));
    }

    TextView BuildSectionHeader(LinearLayout content, string title, int count)
    {
        var header = new LinearLayout(this);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(UiKit.Dp(this, 2), UiKit.Dp(this, 9),
            UiKit.Dp(this, 2), UiKit.Dp(this, 5));

        var titleView = UiKit.Text(this, title, 12.5f, UiKit.TextMain, true);
        header.AddView(titleView, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        header.AddView(UiKit.Text(this, LanguageManager.T("{0} 个", count),
            9.5f, UiKit.TextMuted));

        var selectAll = UiKit.TextButton(this, LanguageManager.T("全选"), UiKit.AccentDeep);
        selectAll.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        selectAll.SetPadding(UiKit.Dp(this, 6), 0, UiKit.Dp(this, 2), 0);
        if (count == 0)
        {
            selectAll.Enabled = false;
            selectAll.Alpha = 0.35f;
        }
        else if (title == "模组")
        {
            selectAll.Click += (s, e) => ToggleAll(modRows);
        }
        else
        {
            selectAll.Click += (s, e) => ToggleAll(saveRows);
        }
        header.AddView(selectAll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 30)));

        content.AddView(header);
        return selectAll;
    }

    LinearLayout BuildSelectableCard(object items, bool modSection)
    {
        var card = UiKit.Card(this, 18f);
        card.SetPadding(UiKit.Dp(this, 8), UiKit.Dp(this, 3),
            UiKit.Dp(this, 8), UiKit.Dp(this, 3));

        var list = modSection ? (IEnumerable<object>)mods : saves;
        if (list == null || !list.Any())
        {
            var empty = UiKit.Text(this, modSection
                ? "当前版本没有可导出的模组"
                : "当前版本没有可导出的存档", 11f, UiKit.TextMuted);
            empty.SetPadding(UiKit.Dp(this, 6), UiKit.Dp(this, 10),
                UiKit.Dp(this, 6), UiKit.Dp(this, 10));
            card.AddView(empty);
            return card;
        }

        var index = 0;
        foreach (var entry in list)
        {
            var row = modSection
                ? BuildModRow((BundleModItem)entry)
                : BuildSaveRow((BundleSaveItem)entry);
            card.AddView(row);
            if (index++ < list.Count() - 1)
                card.AddView(BuildDivider());
        }
        return card;
    }

    View BuildModRow(BundleModItem item)
    {
        var selectable = new SelectableRow { Mod = item };
        var row = BuildRowShell(out var marker);
        selectable.Marker = marker;
        selectable.SetChecked(true);

        var texts = new LinearLayout(this);
        texts.Orientation = Orientation.Vertical;
        row.AddView(texts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var title = UiKit.Text(this, item.Name, 12.5f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        texts.AddView(title);

        var meta = UiKit.Text(this, LanguageManager.T("v") + item.Version + (item.Enabled ? "" : LanguageManager.T(" · 已禁用")),
            9.5f, item.Enabled ? UiKit.TextMuted : UiKit.Danger);
        meta.SetSingleLine(true);
        meta.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        meta.SetPadding(0, UiKit.Dp(this, 2), 0, 0);
        texts.AddView(meta);

        row.Click += (s, e) =>
        {
            selectable.SetChecked(!selectable.Checked);
            RefreshSelection();
        };
        modRows.Add(selectable);
        return row;
    }

    View BuildSaveRow(BundleSaveItem item)
    {
        var selectable = new SelectableRow { Save = item };
        var row = BuildRowShell(out var marker);
        selectable.Marker = marker;
        selectable.SetChecked(true);

        var texts = new LinearLayout(this);
        texts.Orientation = Orientation.Vertical;
        row.AddView(texts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var title = UiKit.Text(this, item.Name, 12.5f, UiKit.TextMain, true);
        title.SetSingleLine(true);
        title.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        texts.AddView(title);

        var meta = UiKit.Text(this,
            FormatSize(item.Size) + " · " + item.Modified.ToString("yyyy-MM-dd HH:mm"),
            9.5f, UiKit.TextMuted);
        meta.SetSingleLine(true);
        meta.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        meta.SetPadding(0, UiKit.Dp(this, 2), 0, 0);
        texts.AddView(meta);

        row.Click += (s, e) =>
        {
            selectable.SetChecked(!selectable.Checked);
            RefreshSelection();
        };
        saveRows.Add(selectable);
        return row;
    }

    LinearLayout BuildRowShell(out TextView marker)
    {
        var row = new LinearLayout(this);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(this, 6), UiKit.Dp(this, 6),
            UiKit.Dp(this, 6), UiKit.Dp(this, 6));
        row.Clickable = true;
        row.Focusable = true;

        marker = UiKit.Text(this, LanguageManager.T(""), 12f, Color.White, true);
        marker.Gravity = GravityFlags.Center;
        marker.SetPadding(0, 0, 0, 0);
        row.AddView(marker, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 22), UiKit.Dp(this, 22)));

        var spacer = new View(this);
        var spacerLp = new LinearLayout.LayoutParams(UiKit.Dp(this, 10), 1);
        row.AddView(spacer, spacerLp);
        return row;
    }

    View BuildDivider()
    {
        var divider = new View(this);
        divider.SetBackgroundColor(UiKit.Stroke);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 1));
        lp.LeftMargin = UiKit.Dp(this, 34);
        divider.LayoutParameters = lp;
        return divider;
    }

    View BuildFooter()
    {
        var footer = UiKit.Card(this, 18f);
        footer.SetPadding(UiKit.Dp(this, 13), UiKit.Dp(this, 8),
            UiKit.Dp(this, 10), UiKit.Dp(this, 8));
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = UiKit.Dp(this, 8);
        footer.LayoutParameters = lp;

        var row = new LinearLayout(this);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);
        footer.AddView(row);

        selectionSummary = UiKit.Text(this, LanguageManager.T(""), 10.5f, UiKit.TextGray);
        selectionSummary.SetLineSpacing(0f, 1.1f);
        row.AddView(selectionSummary, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        var cancel = UiKit.TextButton(this, LanguageManager.T("取消"), UiKit.TextGray);
        cancel.SetTextSize(Android.Util.ComplexUnitType.Sp, 10.5f);
        cancel.Click += (s, e) => UiKit.FinishWithTransition(this);
        row.AddView(cancel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 42)));

        var export = UiKit.Text(this, LanguageManager.T("导出"), 11.5f, Color.White, true);
        export.Gravity = GravityFlags.Center;
        export.SetPadding(UiKit.Dp(this, 16), 0, UiKit.Dp(this, 16), 0);
        export.Background = UiKit.RoundRect(this, UiKit.Accent, 12f);
        export.Clickable = true;
        export.Focusable = true;
        export.Click += (s, e) => ExportBundle();
        var exportLp = new LinearLayout.LayoutParams(
            UiKit.Dp(this, 98), UiKit.Dp(this, 40));
        exportLp.LeftMargin = UiKit.Dp(this, 6);
        row.AddView(export, exportLp);
        return footer;
    }

    void ToggleAll(List<SelectableRow> rows)
    {
        if (rows.Count == 0)
            return;
        var allSelected = rows.All(r => r.Checked);
        foreach (var row in rows)
            row.SetChecked(!allSelected);
        RefreshSelection();
    }

    void RefreshSelection()
    {
        if (selectionSummary == null)
            return;

        var selectedMods = modRows.Count(r => r.Checked);
        var selectedSaves = saveRows.Count(r => r.Checked);
        selectionSummary.Text = LanguageManager.T("已选 {0}/{1} 模组 · {2}/{3} 存档",
            selectedMods, mods.Count, selectedSaves, saves.Count);

        UpdateSelectAllLabel(modSelectAll, modRows);
        UpdateSelectAllLabel(saveSelectAll, saveRows);
    }

    void UpdateSelectAllLabel(TextView action, List<SelectableRow> rows)
    {
        if (action == null)
            return;
        action.Text = LanguageManager.T(rows.Count > 0 && rows.All(r => r.Checked)
            ? "取消全选"
            : "全选");
    }

    void ExportBundle()
    {
        if (TaskTool.IsBusy)
        {
            ToastNotifyTool.Notify(LanguageManager.T("有任务正在进行，请稍候"));
            return;
        }

        nameInput.ClearFocus();
        var selectedMods = mods.Where((m, i) => modRows[i].Checked).ToList();
        var selectedSaves = saves.Where((s, i) => saveRows[i].Checked).ToList();
        HideKeyboard();
        var chosenName = nameInput.Text?.Trim();
        if (string.IsNullOrEmpty(chosenName))
            chosenName = DefaultBundleName();

        var activity = this;
        TaskTool.Run(activity, () =>
        {
            try
            {
                TaskTool.SetTitle(LanguageManager.T("正在导出整合包"));
                TaskTool.NewLine("正在收集版本内容…");
                var zipPath = VersionBundleManager.CreateExportArchive(activity, profile,
                    chosenName, selectedMods, selectedSaves, out var fileName);
                TaskTool.NewLine("正在打开保存位置…");
                TaskTool.RunMainThread(() =>
                {
                    var started = ExportDestinationTool.Export(activity, zipPath, fileName,
                        "application/zip",
                        name => ShowExportDone(name),
                        ex => ErrorDialogTool.Show(ex, "导出整合包失败"));
                    if (!started && File.Exists(zipPath))
                        File.Delete(zipPath);
                });
            }
            catch (Exception ex)
            {
                TaskTool.RunMainThread(() =>
                    ErrorDialogTool.Show(ex, "导出整合包失败"));
            }
            return Task.CompletedTask;
        });
    }

    string DefaultBundleName()
    {
        return profile.Name.EndsWith("-整合包", StringComparison.OrdinalIgnoreCase)
            ? profile.Name
            : profile.Name + "-整合包";
    }

    void HideKeyboard()
    {
        try
        {
            var inputMethod = (Android.Views.InputMethods.InputMethodManager)
                GetSystemService(Android.Content.Context.InputMethodService);
            inputMethod?.HideSoftInputFromWindow(nameInput.WindowToken, 0);
        }
        catch
        {
            // 键盘可能已经关闭
        }
    }

    void ShowExportDone(string fileName)
    {
        var dialog = new HamioDialog.Builder(this)
            .SetTitle(LanguageManager.T("导出完成"))
            .SetMessage(LanguageManager.T("整合包已保存到你选择的位置：\n") + fileName)
            .SetPositiveButton(LanguageManager.T("完成"), (s, e) =>
            {
                nameInput.PostDelayed(() => UiKit.FinishWithTransition(this), 280);
            })
            .Create();
        dialog.Show();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (ExportDestinationTool.HandleActivityResult(this, requestCode, resultCode, data))
        {
            if (resultCode != Result.Ok)
                ToastNotifyTool.Notify(LanguageManager.T("已取消导出"));
            return;
        }
    }

    public override void OnBackPressed()
    {
        UiKit.FinishWithTransition(this);
    }

    static LinearLayout.LayoutParams CardLayoutParams(int bottomDp)
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = UiKit.Dp(Application.Context, bottomDp);
        return lp;
    }

    string ResolveProfileSmapi()
    {
        try
        {
            var current = SMAPIInstaller.GetCurrentVersion();
            if (current != null && current.ToString() != "0.0.0.0")
                return current.ToString();
        }
        catch
        {
            // ignore
        }
        return string.IsNullOrWhiteSpace(profile.SmapiVersion)
            ? SMAPIInstaller.BuiltInVersion
            : profile.SmapiVersion;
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
