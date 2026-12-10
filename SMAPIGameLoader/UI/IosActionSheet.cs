using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

/// <summary>
///     iOS 操作表：底部浮层，动作分组 + 独立取消按钮，行高 52、发丝分隔。
///     用于把列表里的多个小按钮收进一个入口，保持界面干净。
/// </summary>
internal static class IosActionSheet
{
    public static void Show(Activity activity, string title,
        params (string Text, bool Destructive, Action Click)[] actions)
    {
        if (activity == null || activity.IsFinishing)
            return;

        var screenWidth = activity.Resources.DisplayMetrics.WidthPixels;
        var width = Math.Min(screenWidth - UiKit.Dp(activity, 16), UiKit.Dp(activity, 460));

        var column = new LinearLayout(activity);
        column.Orientation = Orientation.Vertical;

        var group = new LinearLayout(activity);
        group.Orientation = Orientation.Vertical;
        group.Background = UiKit.RoundRect(activity, Color.Argb(250, 255, 253, 249),
            14f, UiKit.Stroke);
        column.AddView(group, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var dialog = new Dialog(activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);

        if (!string.IsNullOrWhiteSpace(title))
        {
            var header = UiKit.Text(activity, title, 13f, UiKit.TextMuted);
            header.Gravity = GravityFlags.Center;
            header.SetPadding(UiKit.Dp(activity, 16), UiKit.Dp(activity, 14),
                UiKit.Dp(activity, 16), UiKit.Dp(activity, 12));
            header.SetMaxLines(2);
            header.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            group.AddView(header);
            group.AddView(Divider(activity));
        }

        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var row = UiKit.Text(activity, action.Text, 17f,
                action.Destructive ? UiKit.Danger : UiKit.Accent);
            row.Gravity = GravityFlags.Center;
            row.Background = UiKit.Ripple(activity, Color.Transparent, 0f,
                Color.Argb(14, 0, 0, 0));
            row.Clickable = true;
            row.Focusable = true;
            row.Click += (s, e) =>
            {
                dialog.Dismiss();
                action.Click?.Invoke();
            };
            group.AddView(row, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 52)));
            if (i < actions.Length - 1)
                group.AddView(Divider(activity));
        }

        var cancel = UiKit.Text(activity, LanguageManager.T("取消"), 17f, UiKit.Accent, true);
        cancel.Gravity = GravityFlags.Center;
        cancel.Background = UiKit.Ripple(activity, Color.Transparent, 14f,
            Color.Argb(14, 0, 0, 0));
        cancel.Clickable = true;
        cancel.Focusable = true;
        cancel.Click += (s, e) => dialog.Dismiss();
        var cancelLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 52));
        cancelLp.TopMargin = UiKit.Dp(activity, 8);
        column.AddView(cancel, cancelLp);

        var shell = new FrameLayout(activity);
        shell.AddView(column, new FrameLayout.LayoutParams(
            width, ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | GravityFlags.CenterHorizontal));

        dialog.SetContentView(shell);
        dialog.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window.SetDimAmount(0.3f);
        dialog.Window.SetGravity(GravityFlags.Bottom);
        dialog.Window.AddFlags(WindowManagerFlags.LayoutNoLimits);
        dialog.Show();
        dialog.Window.SetLayout(ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent);
        dialog.Window.SetGravity(GravityFlags.Bottom);

        // 让出底部导航条，并把面板从屏幕下方推入。
        var navInset = UiKit.NavigationBarHeight(activity);
        column.SetPadding(0, 0, 0, navInset + UiKit.Dp(activity, 8));
        column.TranslationY = UiKit.Dp(activity, 56);
        column.Alpha = 0f;
        column.Animate().TranslationY(0f).Alpha(1f)
            .SetDuration(280)
            .SetInterpolator(new Android.Views.Animations.PathInterpolator(0.2f, 0.9f, 0.3f, 1f))
            .Start();
    }

    static View Divider(Context context)
    {
        var line = new View(context);
        line.SetBackgroundColor(UiKit.Stroke);
        line.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(context, 0.5f)));
        return line;
    }
}
