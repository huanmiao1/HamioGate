using Android.App;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 主体页的语言入口。语言名称始终使用各自的原生写法，切换后重建当前页面。
/// </summary>
internal static class LanguagePickerDialog
{
    public static void Show(Activity activity)
    {
        var dialog = new HamioDialog(activity);
        dialog.SetTitle(LanguageManager.T("语言"));
        dialog.SetMessage(LanguageManager.T("选择应用显示语言"));

        var list = new LinearLayout(activity);
        list.Orientation = Orientation.Vertical;
        list.SetPadding(0, UiKit.Dp(activity, 1), 0, UiKit.Dp(activity, 2));

        foreach (var option in LanguageManager.Options)
        {
            var selected = option.Language == LanguageManager.Current;
            var row = new LinearLayout(activity);
            row.Orientation = Orientation.Horizontal;
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(UiKit.Dp(activity, 12), 0, UiKit.Dp(activity, 10), 0);
            row.Background = UiKit.RoundRect(activity,
                selected ? UiKit.AccentSoft : Color.Transparent, 13f,
                selected ? UiKit.AccentBorder : null, selected ? 1f : 0f);
            row.Clickable = true;
            row.Focusable = true;

            var name = UiKit.Text(activity, option.NativeName, 13f,
                selected ? UiKit.AccentDeep : UiKit.TextMain, selected);
            name.SetSingleLine(true);
            name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            row.AddView(name, new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f));

            var mark = UiKit.Text(activity, selected ? "✓" : "", 15f,
                UiKit.AccentDeep, true);
            mark.Gravity = GravityFlags.Center;
            row.AddView(mark, new LinearLayout.LayoutParams(
                UiKit.Dp(activity, 24), UiKit.Dp(activity, 24)));

            var lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 44));
            lp.BottomMargin = UiKit.Dp(activity, 3);
            list.AddView(row, lp);

            row.Click += (s, e) =>
            {
                if (option.Language == LanguageManager.Current)
                {
                    dialog.Dismiss();
                    return;
                }

                LanguageManager.SetLanguage(activity, option.Language);
                dialog.Dismiss();

                // 让弹窗淡出结束后再重建页面，避免 Dialog 与旧 Activity 同时销毁。
                activity.Window?.DecorView?.PostDelayed(() =>
                {
                    try
                    {
                        if (!activity.IsFinishing && !activity.IsDestroyed)
                            activity.Recreate();
                    }
                    catch
                    {
                        // 页面可能已经离开，忽略即可。
                    }
                }, 230);
            };
        }

        dialog.SetCustomView(list);
        dialog.AddButton(LanguageManager.T("取消"), UiKit.TextGray, false, null);
        dialog.PrepareButtons();
        dialog.Show();
    }
}
