using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;

namespace SMAPIGameLoader.Launcher;

/// <summary>
///     关于作者弹窗。自绘 M3 卡片，避免系统 AlertDialog 默认样式破坏整体视觉。
/// </summary>
internal static class AboutDialog
{
    public static void Show(Activity activity)
    {
        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        root.SetPadding(UiKit.Dp(activity, 18), UiKit.Dp(activity, 16),
            UiKit.Dp(activity, 18), UiKit.Dp(activity, 14));
        root.Background = UiKit.RoundRect(activity, UiKit.Surface, 18f, UiKit.Stroke);

        var header = new LinearLayout(activity);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);

        var iconId = activity.Resources.GetIdentifier("icon", "drawable", activity.PackageName);
        if (iconId == 0)
            iconId = activity.Resources.GetIdentifier("Icon", "drawable", activity.PackageName);
        View logoView;
        if (iconId != 0)
        {
            var image = new ImageView(activity);
            image.SetImageResource(iconId);
            image.SetScaleType(ImageView.ScaleType.CenterInside);
            image.Background = null;
            logoView = image;
        }
        else
        {
            var letter = UiKit.Text(activity, LanguageManager.T("H"), 20f, UiKit.AccentDeep, true);
            letter.Gravity = GravityFlags.Center;
            letter.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 22f);
            logoView = letter;
        }
        header.AddView(logoView, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 44), UiKit.Dp(activity, 44)));

        var titleCol = new LinearLayout(activity);
        titleCol.Orientation = Orientation.Vertical;
        var titleLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(activity, 12);
        header.AddView(titleCol, titleLp);

        titleCol.AddView(UiKit.Text(activity, LanguageManager.T("关于 HamioGate"), 16f, UiKit.TextMain, true));
        var sub = UiKit.Text(activity, LanguageManager.T("HamioGate · SMAPI 启动器"), 10f, UiKit.TextMuted, true);
        sub.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
        titleCol.AddView(sub);

        root.AddView(header);
        root.AddView(UiKit.Divider(activity, 14, 10));

        AddInfo(activity, root, LanguageManager.T("作者"), "哔哩哔哩@鲩缪");
        AddInfo(activity, root, LanguageManager.T("辅助模型"), "DeepSeek V4.1 Flash");
        AddInfo(activity, root, LanguageManager.T("QQ 交流群"), "751138091");
        AddInfo(activity, root, LanguageManager.T("项目基础"),
            "GitHub 作者 NRTnarathip 开源的 NRT SMAPI-Android-1.1.7，二次开发完成");

        var close = UiKit.TonalButton(activity, LanguageManager.T("关闭"), 40f);
        root.AddView(close, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 40)));

        var width = Math.Min(activity.Resources.DisplayMetrics.WidthPixels - UiKit.Dp(activity, 40),
            UiKit.Dp(activity, 420));
        var shell = new FrameLayout(activity);
        shell.AddView(root, new FrameLayout.LayoutParams(
            Math.Max(UiKit.Dp(activity, 280), width),
            ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));

        var dialog = new Dialog(activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dialog.SetContentView(shell);

        dialog.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window.SetDimAmount(0.38f);
        dialog.Window.SetGravity(GravityFlags.Center);
        dialog.Show();

        dialog.Window.SetGravity(GravityFlags.Center);
        dialog.Window.SetLayout(ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent);
        UiKit.CenterDialogWindow(dialog, root, Math.Max(UiKit.Dp(activity, 280), width));
        UiKit.AnimateDialogIn(root);

        close.Click += (s, e) => UiKit.HideDialogWithAnimation(dialog, root);
    }

    static void AddInfo(Activity activity, LinearLayout root, string label, string value)
    {
        var labelView = UiKit.Text(activity, label, 10f, UiKit.TextMuted, true);
        root.AddView(labelView);

        var valueView = UiKit.Text(activity, value, 13f, UiKit.TextMain);
        valueView.SetTextIsSelectable(true);
        valueView.SetLineSpacing(0f, 1.15f);
        valueView.SetPadding(0, UiKit.Dp(activity, 4), 0, UiKit.Dp(activity, 12));
        root.AddView(valueView);
    }
}
