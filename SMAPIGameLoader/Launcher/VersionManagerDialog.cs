using Android.App;
using Android.Text;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     版本列表 / 新增版本的弹窗。全部自绘，避免系统 SetItems 与 SetMessage 冲突。
/// </summary>
internal static class VersionManagerDialog
{
    public static void Show(Activity activity)
    {
        var profiles = new List<VersionProfile>(VersionManager.Profiles);

        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        root.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 20), 0);

        var current = UiKit.Text(activity,
            LanguageManager.T("当前版本：{0}", LanguageManager.VersionDisplayName(VersionManager.Active.Name)),
            11.5f, UiKit.TextGray);
        current.SetPadding(0, 0, 0, UiKit.Dp(activity, 4));
        root.AddView(current);

        var hint = UiKit.Text(activity, LanguageManager.T("每个版本的 Mods 与 Saves 完全独立，切换后游戏读取对应版本的数据。"),
            11f, UiKit.TextGray);
        hint.SetPadding(0, 0, 0, UiKit.Dp(activity, 10));
        root.AddView(hint);

        var list = new LinearLayout(activity);
        list.Orientation = Orientation.Vertical;

        var cards = new List<View>();
        var targets = new List<VersionProfile>();
        HamioDialog parentDialog = null;
        Action afterRename = () =>
        {
            if (parentDialog != null)
                parentDialog.Dismiss();
            Show(activity);
        };

        foreach (var profile in profiles)
        {
            var active = VersionManager.IsActive(profile);
            var card = BuildProfileCard(activity, profile, active,
                VersionManager.CountMods(profile),
                VersionManager.CountSaves(profile),
                () => ShowRenameDialog(activity, profile, afterRename));
            cards.Add(card);
            targets.Add(profile);
            list.AddView(card, CardLayoutParams(activity));
        }

        var scroll = new ScrollView(activity);
        scroll.VerticalScrollBarEnabled = false;
        scroll.FillViewport = false;
        scroll.AddView(list, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        var density = activity.Resources.DisplayMetrics.Density;
        var desired = (int)(profiles.Count * 84 * density);
        var max = (int)(activity.Resources.DisplayMetrics.HeightPixels * 0.5f);
        scroll.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            Math.Max(UiKit.Dp(activity, 120), Math.Min(desired, max)));

        root.AddView(scroll);

        var builder = new HamioDialog.Builder(activity);
        builder.SetTitle(LanguageManager.T("版本隔离"));
        builder.SetView(root);
        builder.SetPositiveButton(LanguageManager.T("新增版本"), (s, e) => ShowCreateDialog(activity));
        builder.SetNegativeButton(LanguageManager.T("关闭"), (s, e) => { });
        var dialog = builder.Create();
        dialog.UseOwnScrolling();
        parentDialog = dialog;

        root.AddView(UiKit.Divider(activity, 8, 0));

        var bundleRow = new LinearLayout(activity);
        bundleRow.Orientation = Orientation.Horizontal;
        bundleRow.SetPadding(0, UiKit.Dp(activity, 6), 0, UiKit.Dp(activity, 4));

        var importBundle = UiKit.ActionPill(activity, "导入整合包", true);
        importBundle.Click += (s, e) =>
        {
            dialog.Dismiss();
            VersionBundleDialog.ShowImport(activity);
        };
        var importLp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 40), 1f);
        importLp.RightMargin = UiKit.Dp(activity, 5);
        bundleRow.AddView(importBundle, importLp);

        var exportBundle = UiKit.ActionPill(activity, "导出整合包", false);
        exportBundle.Click += (s, e) =>
        {
            dialog.Dismiss();
            VersionBundleDialog.ShowExport(activity);
        };
        var exportLp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 40), 1f);
        exportLp.LeftMargin = UiKit.Dp(activity, 5);
        bundleRow.AddView(exportBundle, exportLp);
        root.AddView(bundleRow);

        for (int i = 0; i < cards.Count; i++)
        {
            var target = targets[i];
            var isActive = VersionManager.IsActive(target);
            cards[i].Click += (s, e) =>
            {
                if (isActive)
                {
                    ToastNotifyTool.Notify(LanguageManager.T("当前正在使用：{0}", target.Name));
                    return;
                }

                dialog.Dismiss();
                SwitchAsync(activity, target);
            };
        }

        dialog.Show();
    }

    static View BuildProfileCard(Activity activity, VersionProfile profile, bool active,
        int mods, int saves, Action onRename)
    {
        var card = UiKit.Card(activity, 14f);
        if (active)
            card.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 14f, UiKit.AccentBorder);

        card.Clickable = true;
        card.Focusable = true;

        var row = new LinearLayout(activity);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);

        var texts = new LinearLayout(activity);
        texts.Orientation = Orientation.Vertical;

        var name = UiKit.Text(activity, LanguageManager.VersionDisplayName(profile.Name), 15f, UiKit.TextMain, true);
        name.SetSingleLine(true);
        name.Ellipsize = TextUtils.TruncateAt.End;
        texts.AddView(name);

        var smapi = string.IsNullOrWhiteSpace(profile.SmapiVersion)
            ? "SMAPI 未记录"
            : "SMAPI " + profile.SmapiVersion;
        var subtitle = UiKit.Text(activity,
            active
                ? LanguageManager.T("使用中 · {0} · Mods {1} · 存档 {2}", smapi, mods, saves)
                : LanguageManager.T("{0} · Mods {1} · 存档 {2} · 点击切换", smapi, mods, saves),
            11.5f, UiKit.TextGray);
        subtitle.SetSingleLine(true);
        subtitle.Ellipsize = TextUtils.TruncateAt.End;
        subtitle.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        texts.AddView(subtitle);

        row.AddView(texts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var rename = UiKit.TextButton(activity, LanguageManager.T("重命名"), UiKit.TextGray);
        rename.Click += (s, e) => onRename();
        row.AddView(rename);

        if (active)
        {
            var badge = UiKit.Text(activity, LanguageManager.T("使用中"), 10.5f, UiKit.AccentDeep, true);
            badge.Gravity = GravityFlags.Center;
            badge.SetPadding(UiKit.Dp(activity, 7), 0, UiKit.Dp(activity, 7), 0);
            badge.Background = UiKit.RoundRect(activity, UiKit.Surface, 9f,
                UiKit.AccentBorder, 1f);
            row.AddView(badge, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 22)));
        }
        else
        {
            var chevron = UiKit.LineIcon(activity, Resource.Drawable.ic_action_chevron,
                18f, UiKit.Accent);
            row.AddView(chevron, new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 18), UiKit.Dp(activity, 18)));
        }

        card.AddView(row);
        return card;
    }

    static LinearLayout.LayoutParams CardLayoutParams(Activity activity)
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = UiKit.Dp(activity, 9);
        return lp;
    }

    static void SwitchAsync(Activity activity, VersionProfile target)
    {
        TaskTool.Run(activity, () =>
        {
            try
            {
                VersionManager.SwitchTo(target);
                TaskTool.RunMainThread(() =>
                    ToastNotifyTool.Notify(LanguageManager.T("已切换到：{0}", target.Name)));
            }
            catch (Exception ex)
            {
                ErrorDialogTool.Show(ex, "切换版本失败");
            }
            return Task.CompletedTask;
        });
    }

    internal static void ShowRenameDialog(Activity activity, VersionProfile profile, Action onRenamed)
    {
        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        root.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 6),
            UiKit.Dp(activity, 20), 0);

        var input = new EditText(activity);
        input.SetSingleLine(true);
        input.Text = profile.Name;
        input.SetTextColor(UiKit.TextMain);
        input.SetHintTextColor(UiKit.TextGray);
        input.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        input.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        input.Background = UiKit.RoundRect(activity, UiKit.CardBg, 12f, UiKit.Stroke);
        root.AddView(input, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var dialog = new HamioDialog.Builder(activity)
            .SetTitle(LanguageManager.T("重命名版本"))
            .SetView(root)
            .SetPositiveButton(LanguageManager.T("保存"), (s, e) =>
            {
                try
                {
                    VersionManager.Rename(profile, input.Text);
                    onRenamed?.Invoke();
                    ToastNotifyTool.Notify(LanguageManager.T("已重命名：{0}", profile.Name));
                }
                catch (Exception ex)
                {
                    ErrorDialogTool.Show(ex, "重命名版本失败");
                }
            })
            .SetNegativeButton(LanguageManager.T("取消"), (s, e) => { })
            .Create();
        dialog.Show();
        input.RequestFocus();
    }

    internal static void ShowCreateDialog(Activity activity, Action onCreated = null)
    {
        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        root.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 8),
            UiKit.Dp(activity, 20), 0);

        var tip = UiKit.Text(activity, LanguageManager.T("新版本的 Mods 和 Saves 与现有版本完全独立，创建后可在列表里切换。"),
            12.5f, UiKit.TextGray);
        tip.SetPadding(0, 0, 0, UiKit.Dp(activity, 10));
        root.AddView(tip);

        var input = new EditText(activity);
        input.Hint = LanguageManager.T("版本名称，例如：1.6 纯净版");
        input.SetSingleLine(true);
        input.SetTextColor(UiKit.TextMain);
        input.SetHintTextColor(UiKit.TextGray);
        input.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        input.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        input.Background = UiKit.RoundRect(activity, UiKit.CardBg, 12f, UiKit.Stroke);
        root.AddView(input, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        var builder = new HamioDialog.Builder(activity);
        builder.SetTitle(LanguageManager.T("新增版本"));
        builder.SetView(root);
        builder.SetPositiveButton(LanguageManager.T("创建"), (s, e) =>
        {
            var profile = VersionManager.Create(input.Text);
            ToastNotifyTool.Notify(LanguageManager.T("已创建版本：{0}，再次打开版本列表即可切换", profile.Name));
            onCreated?.Invoke();
        });
        builder.SetNegativeButton(LanguageManager.T("取消"), (s, e) => { });
        var dialog = builder.Create();
        dialog.Show();

        input.RequestFocus();
    }
}
