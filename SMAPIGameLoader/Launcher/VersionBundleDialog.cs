using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Launcher;

internal static class VersionBundleDialog
{
    public static void ShowExport(Activity activity)
    {
        UiKit.PushActivity(activity, typeof(VersionBundleExportActivity));
    }

    public static async void ShowImport(Activity activity)
    {
        try
        {
            var pick = await FilePickerTool.PickZipFile("选择 HamioGate 整合包");
            if (pick == null)
                return;

            var info = await Task.Run(() => VersionBundleManager.Inspect(pick.FullPath));
            ShowImportSummary(activity, pick, info);
        }
        catch (Exception ex)
        {
            ErrorDialogTool.Show(ex, "读取整合包失败");
        }
    }

    static void ShowImportSummary(Activity activity, FileResult pick, BundleInspection info)
    {
        var content = new LinearLayout(activity);
        content.Orientation = Orientation.Vertical;
        content.SetPadding(UiKit.Dp(activity, 20), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 20), UiKit.Dp(activity, 8));

        var title = UiKit.Text(activity, info.Manifest.Name ?? "未命名整合包",
            21f, UiKit.TextMain, true);
        title.SetPadding(0, 0, 0, 0);
        content.AddView(title);

        var summaryCard = UiKit.Card(activity, 18f);
        summaryCard.SetPadding(UiKit.Dp(activity, 14), UiKit.Dp(activity, 12),
            UiKit.Dp(activity, 14), UiKit.Dp(activity, 12));
        AddInfoRow(activity, summaryCard, "模组", info.ModCount + " 个");
        AddInfoRow(activity, summaryCard, "存档", info.SaveCount + " 个");
        AddInfoRow(activity, summaryCard, "SMAPI", info.SmapiVersion);
        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = UiKit.Dp(activity, 12);
        content.AddView(summaryCard, cardLp);

        var note = UiKit.Text(activity, LanguageManager.T("导入会创建一个全新的版本并立即切换，现有版本不会被覆盖。"),
            11.5f, UiKit.TextGray);
        note.SetLineSpacing(0f, 1.2f);
        note.SetPadding(0, UiKit.Dp(activity, 12), 0, UiKit.Dp(activity, 10));
        content.AddView(note);

        var nameLabel = UiKit.Text(activity, LanguageManager.T("新版本名称"), 11f, UiKit.TextMuted, true);
        nameLabel.SetPadding(0, 0, 0, UiKit.Dp(activity, 5));
        content.AddView(nameLabel);

        var nameInput = new EditText(activity);
        nameInput.SetSingleLine(true);
        nameInput.Text = info.Manifest.Name ?? LanguageManager.T("导入版本");
        nameInput.SetTextColor(UiKit.TextMain);
        nameInput.SetHintTextColor(UiKit.TextGray);
        nameInput.SetTextSize(Android.Util.ComplexUnitType.Sp, 14f);
        nameInput.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 10),
            UiKit.Dp(activity, 12), UiKit.Dp(activity, 10));
        nameInput.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);
        content.AddView(nameInput, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var builder = new HamioDialog.Builder(activity);
        builder.SetTitle((string)null);
        builder.SetView(content);
        builder.SetNegativeButton(LanguageManager.T("取消"), (s, e) => { });
        builder.SetPositiveButton(LanguageManager.T("导入并切换"), (s, e) =>
        {
            var chosenName = nameInput.Text?.Trim();
            if (string.IsNullOrEmpty(chosenName))
                chosenName = info.Manifest.Name ?? "导入版本";

            TaskTool.Run(activity, () =>
            {
                try
                {
                    var profile = VersionBundleManager.Import(activity, pick.FullPath, chosenName);
                    TaskTool.RunMainThread(() =>
                        DialogTool.Show("导入完成",
                            $"已导入并切换到：{profile.Name}\nSMAPI：{info.SmapiVersion}"));
                }
                catch (Exception ex)
                {
                    TaskTool.RunMainThread(() =>
                        ErrorDialogTool.Show(ex, "导入整合包失败"));
                }
                return Task.CompletedTask;
            });
        });

        builder.Create().Show();
    }

    static void AddSelectSection(Activity activity, LinearLayout parent, string title,
        int count, List<View> rows, List<CheckBox> checks)
    {
        var header = new LinearLayout(activity);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(0, UiKit.Dp(activity, 14), 0, UiKit.Dp(activity, 6));

        var headerTitle = UiKit.Text(activity, LanguageManager.T(title) + " · " + count, 13f, UiKit.TextMain, true);
        header.AddView(headerTitle, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));

        var selectAll = new CheckBox(activity);
        selectAll.Text = LanguageManager.T("全选");
        selectAll.SetTextSize(Android.Util.ComplexUnitType.Sp, 11.5f);
        selectAll.SetTextColor(UiKit.TextGray);
        selectAll.SetMinHeight(0);
        selectAll.SetMinWidth(0);
        selectAll.SetPadding(0, 0, 0, 0);
        selectAll.Checked = rows.Count > 0;
        header.AddView(selectAll);
        parent.AddView(header);

        var card = UiKit.Card(activity, 18f);
        card.SetPadding(UiKit.Dp(activity, 6), UiKit.Dp(activity, 4),
            UiKit.Dp(activity, 6), UiKit.Dp(activity, 4));

        if (rows.Count == 0)
        {
            var empty = UiKit.Text(activity, LanguageManager.T("当前版本没有可选择的") + title, 11.5f, UiKit.TextMuted);
            empty.SetPadding(UiKit.Dp(activity, 8), UiKit.Dp(activity, 8),
                UiKit.Dp(activity, 8), UiKit.Dp(activity, 8));
            card.AddView(empty);
        }
        else
        {
            foreach (var row in rows)
            {
                card.AddView(row);
                if (row is CheckBox cb)
                    checks.Add(cb);
            }
        }

        parent.AddView(card, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        bool syncing = false;
        selectAll.CheckedChange += (s, e) =>
        {
            if (syncing)
                return;
            syncing = true;
            foreach (var cb in checks)
                cb.Checked = e.IsChecked;
            syncing = false;
        };

        foreach (var cb in checks)
        {
            cb.CheckedChange += (s, e) =>
            {
                if (syncing)
                    return;
                syncing = true;
                selectAll.Checked = checks.Count > 0 && checks.All(c => c.Checked);
                syncing = false;
            };
        }
    }

    static CheckBox BuildModRow(Activity activity, BundleModItem item)
    {
        var cb = NewCheckBox(activity);
        var status = item.Enabled ? "" : " · 已禁用";
        cb.Text = item.Name + "  ·  v" + item.Version + status;
        return cb;
    }

    static CheckBox BuildSaveRow(Activity activity, BundleSaveItem item)
    {
        var cb = NewCheckBox(activity);
        cb.Text = item.Name + "  ·  " + FormatSize(item.Size) + "  ·  " +
            item.Modified.ToString("yyyy-MM-dd HH:mm");
        return cb;
    }

    static CheckBox NewCheckBox(Activity activity)
    {
        var cb = new CheckBox(activity);
        cb.SetTextSize(Android.Util.ComplexUnitType.Sp, 12f);
        cb.SetTextColor(UiKit.TextMain);
        cb.SetSingleLine(true);
        cb.Ellipsize = TextUtils.TruncateAt.End;
        cb.SetMinHeight(0);
        cb.SetMinWidth(0);
        cb.SetPadding(UiKit.Dp(activity, 6), UiKit.Dp(activity, 3),
            UiKit.Dp(activity, 6), UiKit.Dp(activity, 3));
        return cb;
    }

    static void AddInfoRow(Activity activity, LinearLayout card, string label, string value)
    {
        var row = new LinearLayout(activity);
        row.Orientation = Orientation.Horizontal;
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, UiKit.Dp(activity, 4), 0, UiKit.Dp(activity, 4));
        row.AddView(UiKit.Text(activity, label, 11.5f, UiKit.TextGray),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row.AddView(UiKit.Text(activity, value, 12f, UiKit.AccentDeep, true));
        card.AddView(row);
    }

    static string ResolveProfileSmapi(VersionProfile profile)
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
        if (!string.IsNullOrWhiteSpace(profile.SmapiVersion))
            return profile.SmapiVersion;
        return SMAPIInstaller.BuiltInVersion;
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
