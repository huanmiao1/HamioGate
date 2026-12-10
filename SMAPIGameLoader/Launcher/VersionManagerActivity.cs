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
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     版本隔离的独立全屏界面。版本列表占据可用高度，操作区固定在页面中，
///     不再使用弹窗和嵌套滚动。
/// </summary>
[Activity(
    Label = "版本隔离",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    Exported = false
)]
public class VersionManagerActivity : AppCompatActivity
{
    bool landscape;
    bool pageIntroShown;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);
        VersionManager.EnsureInitialized();
        landscape = UiKit.IsLandscape(this);
        Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));

        BuildScreen();
        SetupWindow();

        VersionManager.Changed += OnVersionsChanged;
    }

    protected override void OnDestroy()
    {
        VersionManager.Changed -= OnVersionsChanged;
        base.OnDestroy();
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

    public override void OnBackPressed()
    {
        UiKit.FinishWithTransition(this);
    }

    void OnVersionsChanged()
    {
        RunOnUiThread(() =>
        {
            if (!IsFinishing)
                BuildScreen();
        });
    }

    void BuildScreen()
    {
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

        if (landscape)
        {
            var body = new LinearLayout(this);
            body.Orientation = Orientation.Horizontal;
            var bodyLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f);
            bodyLp.TopMargin = UiKit.Dp(this, 10);
            page.AddView(body, bodyLp);

            body.AddView(BuildLandscapeInspector(), new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 0.36f));

            var rightLp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.MatchParent, 0.64f);
            rightLp.LeftMargin = UiKit.Dp(this, 16);
            body.AddView(BuildVersionPanel(), rightLp);
        }
        else
        {
            var panel = BuildVersionPanel();
            var panelLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, 0, 1f);
            panelLp.TopMargin = UiKit.Dp(this, 8);
            page.AddView(panel, panelLp);

            page.AddView(UiKit.Divider(this, 10, 8));
            page.AddView(BuildBundleActions(false), new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 40)));
        }

        SetContentView(UiKit.Constrain(this, root));
        if (!pageIntroShown)
        {
            pageIntroShown = true;
            UiKit.AnimatePageIn(root);
        }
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

        titleCol.AddView(UiKit.Text(this, LanguageManager.T("版本隔离"), 20f, UiKit.TextMain, true));
        var active = VersionManager.Active;
        var sub = UiKit.Text(this,
            LanguageManager.T("当前 {0} · {1} 个版本", LanguageManager.VersionDisplayName(active.Name), VersionManager.Profiles.Count),
            10f, UiKit.TextMuted);
        sub.SetSingleLine(true);
        sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        sub.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        titleCol.AddView(sub);

        var create = UiKit.ActionPill(this, "新增版本", true);
        create.SetTextSize(Android.Util.ComplexUnitType.Sp, 10.5f);
        create.Click += (s, e) => VersionManagerDialog.ShowCreateDialog(this, BuildScreen);
        var createGlass = GlassSurfaces.Wrap(this, create, 18f, 0.05f, 1.04f, false);
        var createLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 36));
        createLp.LeftMargin = UiKit.Dp(this, 8);
        header.AddView(createGlass, createLp);

        return header;
    }

    View BuildVersionPanel()
    {
        var panel = new LinearLayout(this);
        panel.Orientation = Orientation.Vertical;

        var section = new LinearLayout(this);
        section.Orientation = Orientation.Horizontal;
        section.SetGravity(GravityFlags.CenterVertical);
        section.SetPadding(UiKit.Dp(this, 2), 0, UiKit.Dp(this, 2), UiKit.Dp(this, 5));
        section.AddView(UiKit.Text(this, LanguageManager.T("全部版本"), 12f, UiKit.TextMain, true),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        section.AddView(UiKit.Text(this, LanguageManager.T("{0} 个", VersionManager.Profiles.Count),
            9.5f, UiKit.TextMuted));
        panel.AddView(section);

        var scroll = new ScrollView(this);
        scroll.VerticalScrollBarEnabled = false;
        scroll.FillViewport = false;

        var list = new LinearLayout(this);
        list.Orientation = Orientation.Vertical;
        list.SetPadding(0, UiKit.Dp(this, 2), 0, UiKit.Dp(this, 4));
        scroll.AddView(list, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (VersionManager.Profiles.Count == 0)
        {
            list.AddView(UiKit.Text(this, LanguageManager.T("还没有版本，先新增一个版本。"),
                11.5f, UiKit.TextMuted));
        }
        else
        {
            foreach (var profile in VersionManager.Profiles)
                list.AddView(BuildVersionCard(profile), CardLayoutParams());
        }

        panel.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));
        return panel;
    }

    View BuildLandscapeInspector()
    {
        var panel = new LinearLayout(this);
        panel.Orientation = Orientation.Vertical;

        var summaryPanel = GlassSurfaces.Card(this, 18f, 15, 14, out var summary);
        summary.AddView(UiKit.Text(this, LanguageManager.T("当前版本"), 9.5f, UiKit.TextMuted, true));
        var active = UiKit.Text(this, LanguageManager.VersionDisplayName(VersionManager.Active.Name), 17f, UiKit.TextMain, true);
        active.SetSingleLine(true);
        active.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        active.SetPadding(0, UiKit.Dp(this, 4), 0, 0);
        summary.AddView(active);
        summary.AddView(UiKit.Text(this, LanguageManager.T("Mods 与 Saves 独立隔离"),
            10f, UiKit.TextGray));
        panel.AddView(summaryPanel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var spacer = new Space(this);
        panel.AddView(spacer, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        panel.AddView(UiKit.Divider(this, 2, 10));
        panel.AddView(BuildBundleActions(true), new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    View BuildBundleActions(bool vertical)
    {
        var row = new LinearLayout(this);
        row.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;

        var import = UiKit.ActionPill(this, "导入整合包", true);
        import.Click += (s, e) => VersionBundleDialog.ShowImport(this);
        var importGlass = GlassSurfaces.Wrap(this, import, 20f, 0.05f, 1.04f);
        var importLp = vertical
            ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 40))
            : new LinearLayout.LayoutParams(0, UiKit.Dp(this, 40), 1f);
        if (!vertical)
            importLp.RightMargin = UiKit.Dp(this, 4);
        row.AddView(importGlass, importLp);

        var export = UiKit.ActionPill(this, "导出整合包", false);
        export.Click += (s, e) => VersionBundleDialog.ShowExport(this);
        var exportGlass = GlassSurfaces.Wrap(this, export, 20f, 0.05f, 1.04f);
        var exportLp = vertical
            ? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 40))
            : new LinearLayout.LayoutParams(0, UiKit.Dp(this, 40), 1f);
        if (vertical)
        {
            var lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 40));
            lp.TopMargin = UiKit.Dp(this, 8);
            exportLp = lp;
        }
        else
        {
            exportLp.LeftMargin = UiKit.Dp(this, 4);
        }
        row.AddView(exportGlass, exportLp);
        return row;
    }

    View BuildVersionCard(VersionProfile profile)
    {
        var active = VersionManager.IsActive(profile);
        var cardPanel = GlassSurfaces.Card(this, 16f, 13, 11, out var card);
        if (active)
            cardPanel.Tint += 0.035f;

        var row = new LinearLayout(this);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);

        var texts = new LinearLayout(this);
        texts.Orientation = Orientation.Vertical;
        row.AddView(texts, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        var name = UiKit.Text(this, LanguageManager.VersionDisplayName(profile.Name), 14.5f, UiKit.TextMain, true);
        name.SetSingleLine(true);
        name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        texts.AddView(name);

        // 显示当前实际 SMAPI 版本；可在启动页“切换 SMAPI 版本”里更换。
        var smapi = "SMAPI " + (SMAPIInstaller.GetCurrentVersion()?.ToString() ?? LanguageManager.T("未安装"));
        var modCount = VersionManager.CountMods(profile);
        var saveCount = VersionManager.CountSaves(profile);
        var subtitle = UiKit.Text(this,
            active
                ? LanguageManager.T("使用中 · {0} · Mods {1} · 存档 {2}", smapi, modCount, saveCount)
                : LanguageManager.T("{0} · Mods {1} · 存档 {2}", smapi, modCount, saveCount),
            10.5f, UiKit.TextGray);
        subtitle.SetSingleLine(true);
        subtitle.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        subtitle.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        texts.AddView(subtitle);

        if (active)
        {
            var badge = UiKit.Text(this, LanguageManager.T("使用中"), 9.5f, UiKit.AccentDeep, true);
            badge.Gravity = GravityFlags.Center;
            badge.SetPadding(UiKit.Dp(this, 7), 0, UiKit.Dp(this, 7), 0);
            badge.Background = UiKit.RoundRect(this, UiKit.Surface, 9f, UiKit.AccentBorder, 1f);
            row.AddView(badge, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 21)));
        }
        else
        {
            var chevron = UiKit.LineIcon(this, Resource.Drawable.ic_action_chevron, 18f, UiKit.Accent);
            row.AddView(chevron, new LinearLayout.LayoutParams(
                UiKit.Dp(this, 18), UiKit.Dp(this, 18)));
        }

        card.AddView(row);

        var actions = new LinearLayout(this);
        actions.Orientation = Orientation.Horizontal;
        actions.SetGravity(GravityFlags.CenterVertical);
        actions.SetPadding(0, UiKit.Dp(this, 6), 0, 0);

        var rename = UiKit.TextButton(this, LanguageManager.T("重命名"), UiKit.TextGray);
        rename.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
        rename.Click += (s, e) => VersionManagerDialog.ShowRenameDialog(this, profile, BuildScreen);
        actions.AddView(rename);

        if (!active)
        {
            var delete = UiKit.TextButton(this, LanguageManager.T("删除"), UiKit.Danger);
            delete.SetTextSize(Android.Util.ComplexUnitType.Sp, 10f);
            delete.Click += (s, e) => ShowDeleteDialog(profile);
            var deleteLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            deleteLp.LeftMargin = UiKit.Dp(this, 2);
            actions.AddView(delete, deleteLp);
        }

        card.AddView(actions);
        cardPanel.Clickable = true;
        cardPanel.Focusable = true;
        cardPanel.Click += (s, e) =>
        {
            if (active)
            {
                ToastNotifyTool.Notify(LanguageManager.T("当前正在使用：{0}", LanguageManager.VersionDisplayName(profile.Name)));
                return;
            }
            SwitchVersion(profile);
        };
        return cardPanel;
    }

    LinearLayout.LayoutParams CardLayoutParams()
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = UiKit.Dp(this, 8);
        return lp;
    }

    void ShowDeleteDialog(VersionProfile profile)
    {
        new HamioDialog.Builder(this)
            .SetTitle(LanguageManager.T("删除版本"))
            .SetMessage(LanguageManager.T("确定删除版本「{0}」？\n\n该版本的 Mods、Saves 和 SMAPI 配置会一并删除，无法恢复。", LanguageManager.VersionDisplayName(profile.Name)))
            .SetPositiveButton(LanguageManager.T("删除"), (s, e) =>
            {
                try
                {
                    VersionManager.Delete(profile);
                    ToastNotifyTool.Notify(LanguageManager.T("已删除版本：{0}", profile.Name));
                    BuildScreen();
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "删除版本失败");
                }
            })
            .SetNegativeButton(LanguageManager.T("取消"), (s, e) => { })
            .Create()
            .Show();
    }

    void SwitchVersion(VersionProfile target)
    {
        TaskTool.Run(this, () =>
        {
            try
            {
                VersionManager.SwitchTo(target);
                TaskTool.RunMainThread(() =>
                    ToastNotifyTool.Notify(LanguageManager.T("已切换到：{0}", target.Name)));
            }
            catch (Exception ex)
            {
                TaskTool.RunMainThread(() => ErrorDialogTool.Show(ex, "切换版本失败"));
            }
            return Task.CompletedTask;
        });
    }
}
