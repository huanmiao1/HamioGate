using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Net;
using Android.Views;
using Uri = Android.Net.Uri;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using System;
using System.Collections.Generic;

namespace SMAPIGameLoader.UI;

/// <summary>
///     自绘主题设置：语言、背景图片、背景色、强调色、应用/取消。
///     语言与背景图片都和主题设置放在一起，不在主页单独占一行。
/// </summary>
internal static class ThemePickerDialog
{
    public const int BackgroundImageRequestCode = 0x5448;
    static Action<Uri> pendingBackgroundImport;

    public static bool HandleActivityResult(int requestCode, Result resultCode, Intent data)
    {
        if (requestCode != BackgroundImageRequestCode)
            return false;

        var callback = pendingBackgroundImport;
        pendingBackgroundImport = null;
        if (resultCode == Result.Ok && data?.Data != null && callback != null)
            callback(data.Data);
        return true;
    }

    public static void Show(Activity activity)
    {
        var backgroundId = ThemeManager.BackgroundId;
        var accentId = ThemeManager.AccentId;
        var language = LanguageManager.Current;
        var showStrokesNow = ThemeManager.ShowStrokes;
        var showGlassNow = ThemeManager.LiquidGlassEnabled;
        var showFloatingNow = ThemeManager.IsGameDrawerEnabled(activity);

        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        var landscapeForPadding = UiKit.IsLandscape(activity);
        root.SetPadding(UiKit.Dp(activity, 16),
            UiKit.Dp(activity, landscapeForPadding ? 12 : 14),
            UiKit.Dp(activity, 16),
            UiKit.Dp(activity, landscapeForPadding ? 9 : 11));
        // 旧版居中圆角卡片，不做 iOS 底部面板。
        root.Background = UiKit.RoundRect(activity, UiKit.Surface, 20f, UiKit.Stroke);

        var header = new LinearLayout(activity);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);
        var titleCol = new LinearLayout(activity);
        titleCol.Orientation = Orientation.Vertical;
        header.AddView(titleCol, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        titleCol.AddView(UiKit.Text(activity, LanguageManager.T("主题设置"), 16f, UiKit.TextMain, true));
        var subtitle = UiKit.Text(activity, LanguageManager.T("语言、背景与强调色，应用后立即生效"), 9.5f, UiKit.TextMuted);
        subtitle.SetPadding(0, UiKit.Dp(activity, 3), 0, 0);
        titleCol.AddView(subtitle);
        root.AddView(header);

        // 界面细节：两个总开关固定在顶部，避免被下方语言/色板挤出可视区域。
        var strokeRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        strokeRow.SetGravity(GravityFlags.CenterVertical);
        strokeRow.SetPadding(UiKit.Dp(activity, 12),
            UiKit.Dp(activity, landscapeForPadding ? 6 : 8),
            UiKit.Dp(activity, 6), UiKit.Dp(activity, landscapeForPadding ? 6 : 8));
        strokeRow.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);
        var strokeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        strokeLp.TopMargin = UiKit.Dp(activity, landscapeForPadding ? 6 : 10);
        root.AddView(strokeRow, strokeLp);

        var strokeTexts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        strokeRow.AddView(strokeTexts, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        strokeTexts.AddView(UiKit.Text(activity, LanguageManager.T("显示卡片描边"),
            11.5f, UiKit.TextMain, true));
        var strokeHint = UiKit.Text(activity, LanguageManager.T("给卡片和输入框加细边框，默认关闭"),
            9f, UiKit.TextMuted);
        strokeHint.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        strokeTexts.AddView(strokeHint);

        var strokeSwitch = new SwitchCompat(activity) { Checked = showStrokesNow };
        UiKit.StyleSwitch(strokeSwitch);
        strokeRow.AddView(strokeSwitch);

        var glassRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        glassRow.SetGravity(GravityFlags.CenterVertical);
        glassRow.SetPadding(UiKit.Dp(activity, 12),
            UiKit.Dp(activity, landscapeForPadding ? 6 : 8),
            UiKit.Dp(activity, 6), UiKit.Dp(activity, landscapeForPadding ? 6 : 8));
        glassRow.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);
        var glassLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        glassLp.TopMargin = UiKit.Dp(activity, landscapeForPadding ? 6 : 8);
        root.AddView(glassRow, glassLp);

        var glassTexts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        glassRow.AddView(glassTexts, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        glassTexts.AddView(UiKit.Text(activity, LanguageManager.T("液态玻璃"),
            11.5f, UiKit.TextMain, true));
        var glassHint = UiKit.Text(activity, LanguageManager.T("开启白透液态玻璃，关闭回到旧版白色卡片"),
            9f, UiKit.TextMuted);
        glassHint.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        glassTexts.AddView(glassHint);

        var glassSwitch = new SwitchCompat(activity) { Checked = showGlassNow };
        UiKit.StyleSwitch(glassSwitch);
        glassRow.AddView(glassSwitch);

        var floatingRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        floatingRow.SetGravity(GravityFlags.CenterVertical);
        floatingRow.SetPadding(UiKit.Dp(activity, 12),
            UiKit.Dp(activity, landscapeForPadding ? 6 : 8),
            UiKit.Dp(activity, 6), UiKit.Dp(activity, landscapeForPadding ? 6 : 8));
        floatingRow.Background = UiKit.RoundRect(activity, UiKit.Surface, 14f, UiKit.Stroke);
        var floatingLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        floatingLp.TopMargin = UiKit.Dp(activity, landscapeForPadding ? 6 : 8);
        root.AddView(floatingRow, floatingLp);

        var floatingTexts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        floatingRow.AddView(floatingTexts, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        floatingTexts.AddView(UiKit.Text(activity, LanguageManager.T("游戏内侧滑菜单"),
            11.5f, UiKit.TextMain, true));
        var floatingHint = UiKit.Text(activity,
            LanguageManager.T("在游戏屏幕左边缘向右滑，打开侧滑菜单"),
            9f, UiKit.TextMuted);
        floatingHint.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        floatingTexts.AddView(floatingHint);

        var gameDrawerSwitch = new SwitchCompat(activity) { Checked = showFloatingNow };
        UiKit.StyleSwitch(gameDrawerSwitch);
        floatingRow.AddView(gameDrawerSwitch);

        var landscape = landscapeForPadding;
        var scroll = new ScrollView(activity);
        scroll.VerticalScrollBarEnabled = false;
        scroll.FillViewport = false;
        var content = new LinearLayout(activity);
        content.Orientation = landscape ? Orientation.Horizontal : Orientation.Vertical;
        scroll.AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var leftColumn = new LinearLayout(activity);
        leftColumn.Orientation = Orientation.Vertical;
        var rightColumn = new LinearLayout(activity);
        rightColumn.Orientation = Orientation.Vertical;
        var bgGrid = new LinearLayout(activity);
        var accentGrid = new LinearLayout(activity);

        if (landscape)
        {
            var leftLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1.08f);
            content.AddView(leftColumn, leftLp);
            var rightLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 0.92f);
            rightLp.LeftMargin = UiKit.Dp(activity, 14);
            content.AddView(rightColumn, rightLp);
        }
        else
        {
            content.AddView(leftColumn, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            content.AddView(rightColumn, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        // ---------- 语言 ----------
        var langHeader = new LinearLayout(activity);
        langHeader.Orientation = Orientation.Horizontal;
        langHeader.SetGravity(GravityFlags.CenterVertical);
        var langIcon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_language, 24f);
        langHeader.AddView(langIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 24), UiKit.Dp(activity, 24)));
        var langTitle = UiKit.Text(activity, LanguageManager.T("语言"), 11f, UiKit.TextMain, true);
        langTitle.SetPadding(UiKit.Dp(activity, 8), 0, 0, 0);
        langHeader.AddView(langTitle);
        leftColumn.AddView(langHeader);

        var languageHint = UiKit.Text(activity, LanguageManager.T("应用后切换界面语言"), 9f, UiKit.TextMuted);
        languageHint.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 4));
        leftColumn.AddView(languageHint);

        var languageGrid = new LinearLayout(activity);
        languageGrid.Orientation = Orientation.Vertical;
        leftColumn.AddView(languageGrid);

        var preview = new LinearLayout(activity);
        preview.Orientation = Orientation.Horizontal;
        preview.SetGravity(GravityFlags.CenterVertical);
        preview.SetPadding(UiKit.Dp(activity, landscape ? 10 : 12), UiKit.Dp(activity, landscape ? 6 : 8),
            UiKit.Dp(activity, 10), UiKit.Dp(activity, landscape ? 6 : 8));

        var previewTexts = new LinearLayout(activity);
        previewTexts.Orientation = Orientation.Vertical;
        preview.AddView(previewTexts, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        previewTexts.AddView(UiKit.Text(activity, LanguageManager.T("预览"), 8.5f, UiKit.TextMuted, true));

        var previewTitle = UiKit.Text(activity, LanguageManager.T("HamioGate"), 12f, UiKit.TextMain, true);
        previewTitle.SetPadding(0, UiKit.Dp(activity, 1), 0, 0);
        previewTexts.AddView(previewTitle);

        var previewNames = UiKit.Text(activity, LanguageManager.T(""), 9.5f, UiKit.TextGray);
        previewNames.SetPadding(0, UiKit.Dp(activity, 1), 0, 0);
        previewTexts.AddView(previewNames);

        var previewButton = UiKit.Text(activity, LanguageManager.T("进入游戏"), 9.5f, Color.White, true);
        previewButton.Gravity = GravityFlags.Center;
        previewButton.SetPadding(UiKit.Dp(activity, 11), 0, UiKit.Dp(activity, 11), 0);
        preview.AddView(previewButton, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, landscape ? 24 : 28)));

        var previewLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        previewLp.TopMargin = UiKit.Dp(activity, landscape ? 7 : 10);
        previewLp.BottomMargin = UiKit.Dp(activity, landscape ? 7 : 10);
        leftColumn.AddView(preview, previewLp);

        // ---------- 自定义背景图片 ----------
        var customCard = new LinearLayout(activity);
        customCard.Orientation = Orientation.Vertical;
        customCard.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, 8),
            UiKit.Dp(activity, 10), UiKit.Dp(activity, 8));
        customCard.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 14f, UiKit.Stroke);

        var customRow = new LinearLayout(activity);
        customRow.Orientation = Orientation.Horizontal;
        customRow.SetGravity(GravityFlags.CenterVertical);
        customCard.AddView(customRow);

        var customThumb = new ImageView(activity);
        customThumb.SetScaleType(ImageView.ScaleType.CenterInside);
        customThumb.Background = UiKit.RoundRect(activity, UiKit.Surface, 12f, UiKit.Stroke);
        customRow.AddView(customThumb, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 48), UiKit.Dp(activity, 48)));

        var customTexts = new LinearLayout(activity);
        customTexts.Orientation = Orientation.Vertical;
        var customTextLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        customTextLp.LeftMargin = UiKit.Dp(activity, 9);
        customRow.AddView(customTexts, customTextLp);
        customTexts.AddView(UiKit.Text(activity, LanguageManager.T("自定义背景"), 10.5f, UiKit.TextMain, true));
        var customHint = UiKit.Text(activity, LanguageManager.T("选择图片作为页面背景"), 9f, UiKit.TextMuted);
        customHint.SetPadding(0, UiKit.Dp(activity, 2), 0, 0);
        customTexts.AddView(customHint);

        var customActions = new LinearLayout(activity);
        customActions.Orientation = Orientation.Horizontal;
        customActions.SetGravity(GravityFlags.End);
        var actionLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        actionLp.TopMargin = UiKit.Dp(activity, 5);
        customCard.AddView(customActions, actionLp);

        var importImage = UiKit.TextButton(activity, LanguageManager.T("导入图片"), UiKit.AccentDeep);
        importImage.SetTextSize(Android.Util.ComplexUnitType.Sp, 9.5f);
        importImage.SetPadding(UiKit.Dp(activity, 9), 0, UiKit.Dp(activity, 9), 0);
        importImage.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 10f, UiKit.AccentBorder);
        customActions.AddView(importImage, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 30)));

        var removeImage = UiKit.TextButton(activity, LanguageManager.T("移除"), UiKit.TextGray);
        removeImage.SetTextSize(Android.Util.ComplexUnitType.Sp, 9.5f);
        removeImage.SetPadding(UiKit.Dp(activity, 9), 0, UiKit.Dp(activity, 9), 0);
        var removeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, 30));
        removeLp.LeftMargin = UiKit.Dp(activity, 4);
        customActions.AddView(removeImage, removeLp);

        var customLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        customLp.BottomMargin = UiKit.Dp(activity, landscape ? 8 : 10);
        leftColumn.AddView(customCard, customLp);

        void PickBackground()
        {
            pendingBackgroundImport = uri =>
            {
                try
                {
                    if (ThemeManager.ImportCustomBackground(activity, uri))
                    {
                        ThemeManager.Apply(ThemeManager.BackgroundId, ThemeManager.AccentId);
                        Render();
                        ToastNotifyTool.Notify(LanguageManager.T("背景图片已导入"));
                    }
                    else
                    {
                        ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
                    }
                }
                catch
                {
                    ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
                }
            };

            var intent = new Intent(Intent.ActionOpenDocument);
            intent.SetType("image/*");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            try
            {
                activity.StartActivityForResult(intent, BackgroundImageRequestCode);
            }
            catch
            {
                pendingBackgroundImport = null;
                ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
            }
        }

        importImage.Click += (s, e) => PickBackground();
        customThumb.Clickable = true;
        customThumb.Click += (s, e) => PickBackground();
        removeImage.Click += (s, e) =>
        {
            ThemeManager.RemoveCustomBackground(activity);
            ThemeManager.Apply(ThemeManager.BackgroundId, ThemeManager.AccentId);
            Render();
        };

        var bgColumn = landscape ? rightColumn : leftColumn;
        var bgLabel = UiKit.Text(activity, LanguageManager.T("背景色"), 11f, UiKit.TextMain, true);
        bgColumn.AddView(bgLabel);
        var bgHint = UiKit.Text(activity, LanguageManager.T("页面和卡片的基础底色"), 9f, UiKit.TextMuted);
        bgHint.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 4));
        bgColumn.AddView(bgHint);

        bgGrid.Orientation = Orientation.Vertical;
        bgColumn.AddView(bgGrid);

        var accentLabel = UiKit.Text(activity, LanguageManager.T("强调色"), 11f, UiKit.TextMain, true);
        if (landscape)
            accentLabel.SetPadding(0, UiKit.Dp(activity, 12), 0, 0);
        else
            accentLabel.SetPadding(0, UiKit.Dp(activity, 10), 0, 0);
        rightColumn.AddView(accentLabel);
        var accentHint = UiKit.Text(activity, LanguageManager.T("按钮、图标和选中状态"), 9f, UiKit.TextMuted);
        accentHint.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 4));
        rightColumn.AddView(accentHint);

        accentGrid.Orientation = Orientation.Vertical;
        rightColumn.AddView(accentGrid);

        var scrollLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f);
        scrollLp.TopMargin = UiKit.Dp(activity, landscape ? 6 : 10);
        root.AddView(scroll, scrollLp);

        var footer = new LinearLayout(activity);
        footer.Orientation = Orientation.Horizontal;
        footer.SetGravity(GravityFlags.CenterVertical | GravityFlags.End);
        var footerHeight = landscape ? 38 : 42;
        var footerLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, footerHeight));
        footerLp.TopMargin = UiKit.Dp(activity, landscape ? 6 : 8);
        root.AddView(footer, footerLp);

        var spacer = new View(activity);
        footer.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));

        var cancel = UiKit.TextButton(activity, LanguageManager.T("取消"), UiKit.TextGray);
        cancel.SetTextSize(Android.Util.ComplexUnitType.Sp, 11f);
        footer.AddView(cancel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, footerHeight)));

        var apply = UiKit.PrimaryButton(activity, LanguageManager.T("应用"), footerHeight);
        apply.SetTextSize(Android.Util.ComplexUnitType.Sp, 11.5f);
        var applyLp = new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 104), UiKit.Dp(activity, footerHeight));
        applyLp.LeftMargin = UiKit.Dp(activity, 6);
        footer.AddView(apply, applyLp);

        UiKit.RealScreenSize(activity, out var screenWidth, out var screenHeight);
        // 比上一版再收一圈：横屏留出更大的桌面边缘，竖屏不再贴满整块屏幕。
        var width = landscape
            ? Math.Min(screenWidth - UiKit.Dp(activity, 64), UiKit.Dp(activity, 640))
            : Math.Min(screenWidth - UiKit.Dp(activity, 64), UiKit.Dp(activity, 460));
        // 固定窗口高度，body 用 weight 填满剩余空间；底部按钮/色板始终留在屏幕内。
        var dialogHeight = Math.Min(screenHeight - UiKit.Dp(activity, 96),
            UiKit.Dp(activity, landscape ? 460 : 620));
        var shell = new FrameLayout(activity);
        shell.AddView(root, new FrameLayout.LayoutParams(
            width, dialogHeight, GravityFlags.Center));

        var dialog = new Dialog(activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dialog.SetContentView(shell);
        dialog.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window.SetDimAmount(0.32f);
        dialog.Window.SetGravity(GravityFlags.Center);
        dialog.DismissEvent += (s, e) => pendingBackgroundImport = null;

        void RenderLanguages()
        {
            languageGrid.RemoveAllViews();
            for (var start = 0; start < LanguageManager.Options.Length; start += 2)
            {
                var row = new LinearLayout(activity);
                row.Orientation = Orientation.Horizontal;
                row.SetGravity(GravityFlags.Center);
                var rowLp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                rowLp.TopMargin = UiKit.Dp(activity, start == 0 ? 0 : 5);
                languageGrid.AddView(row, rowLp);

                for (var offset = 0; offset < 2; offset++)
                {
                    var index = start + offset;
                    if (index >= LanguageManager.Options.Length)
                    {
                        row.AddView(new View(activity), new LinearLayout.LayoutParams(0, 1, 1f));
                        continue;
                    }

                    var option = LanguageManager.Options[index];
                    var selected = option.Language == language;
                    var chip = UiKit.Text(activity, option.NativeName, 9.5f,
                        selected ? UiKit.AccentDeep : UiKit.TextGray, true);
                    chip.Gravity = GravityFlags.Center;
                    chip.SetPadding(UiKit.Dp(activity, 8), 0, UiKit.Dp(activity, 8), 0);
                    chip.Background = UiKit.RoundRect(activity,
                        selected ? UiKit.AccentSoft : UiKit.Surface,
                        11f, selected ? UiKit.AccentBorder : UiKit.Stroke, 1f);
                    chip.Clickable = true;
                    chip.Focusable = true;
                    chip.Click += (s, e) =>
                    {
                        language = option.Language;
                        RenderLanguages();
                    };
                    if (offset == 0)
                    {
                        var chipLp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 33), 1f);
                        chipLp.RightMargin = UiKit.Dp(activity, 5);
                        row.AddView(chip, chipLp);
                    }
                    else
                    {
                        row.AddView(chip, new LinearLayout.LayoutParams(
                            0, UiKit.Dp(activity, 33), 1f));
                    }
                }
            }
        }

        void Render()
        {
            var bgOption = FindBackground(backgroundId);
            var accentOption = FindAccent(accentId);
            var customSuffix = ThemeManager.HasCustomBackground ? " · " + LanguageManager.T("自定义") : "";
            previewNames.Text = LanguageManager.Translate(bgOption.Name) + " · "
                + LanguageManager.Translate(accentOption.Name) + customSuffix;
            preview.Background = UiKit.RoundRect(activity, bgOption.Bg, 14f,
                UiKit.Stroke, 1f);
            previewButton.Background = UiKit.RoundRect(activity, accentOption.Accent, 10f);

            if (ThemeManager.HasCustomBackground && ThemeManager.CustomBackgroundBitmap != null)
            {
                customThumb.SetColorFilter(null);
                customThumb.SetImageBitmap(ThemeManager.CustomBackgroundBitmap);
                customHint.Text = LanguageManager.T("已使用自定义背景") + " · " +
                                  ThemeManager.CustomBackgroundBitmap.Width + "×" +
                                  ThemeManager.CustomBackgroundBitmap.Height;
                removeImage.Visibility = ViewStates.Visible;
            }
            else
            {
                customThumb.SetImageResource(Resource.Drawable.ic_action_image);
                customThumb.SetColorFilter(UiKit.TextMuted, PorterDuff.Mode.SrcIn);
                customHint.Text = LanguageManager.T("选择图片作为页面背景");
                removeImage.Visibility = ViewStates.Gone;
            }

            bgGrid.RemoveAllViews();
            AddColorGrid(activity, bgGrid, ThemeManager.Backgrounds, backgroundId, true, id =>
            {
                backgroundId = id;
                Render();
            }, landscape);

            accentGrid.RemoveAllViews();
            AddAccentGrid(activity, accentGrid, accentId, id =>
            {
                accentId = id;
                Render();
            }, landscape);
        }

        Render();
        RenderLanguages();
        dialog.Show();

        dialog.Window.SetGravity(GravityFlags.Center);
        dialog.Window.SetLayout(width, ViewGroup.LayoutParams.WrapContent);
        UiKit.CenterDialogWindow(dialog, root, Math.Max(UiKit.Dp(activity, 280), width));
        UiKit.AnimateDialogIn(root);

        cancel.Click += (s, e) => UiKit.HideDialogWithAnimation(dialog, root);
        apply.Click += (s, e) =>
        {
            UiKit.AnimateDialogOut(root, () =>
            {
                ThemeManager.SaveAndApply(activity, backgroundId, accentId,
                    strokeSwitch.Checked, glassSwitch.Checked, gameDrawerSwitch.Checked);
                if (language != LanguageManager.Current)
                    LanguageManager.SetLanguage(activity, language);
                dialog.Dismiss();
                activity.Recreate();
            });
        };
    }

    static ThemeBackgroundOption FindBackground(string id)
    {
        foreach (var option in ThemeManager.Backgrounds)
            if (option.Id == id)
                return option;
        return ThemeManager.Backgrounds[0];
    }

    static ThemeAccentOption FindAccent(string id)
    {
        foreach (var option in ThemeManager.Accents)
            if (option.Id == id)
                return option;
        return ThemeManager.Accents[0];
    }

    static void AddColorGrid(Activity activity, LinearLayout parent,
        List<ThemeBackgroundOption> options,
        string selectedId, bool background, Action<string> onSelect,
        bool compact = false)
    {
        for (var start = 0; start < options.Count; start += 4)
        {
            var row = new LinearLayout(activity);
            row.Orientation = Orientation.Horizontal;
            row.SetGravity(GravityFlags.Center);
            for (var offset = 0; offset < 4; offset++)
            {
                var index = start + offset;
                if (index >= options.Count)
                {
                    row.AddView(new View(activity), new LinearLayout.LayoutParams(0, 1, 1f));
                    continue;
                }

                var option = options[index];
                var item = BuildItem(activity, option.Name, option.Bg,
                    option.Id == selectedId, background, () => onSelect(option.Id), compact);
                row.AddView(item, new LinearLayout.LayoutParams(0,
                    ViewGroup.LayoutParams.WrapContent, 1f));
            }
            parent.AddView(row);
        }
    }

    static void AddAccentGrid(Activity activity, LinearLayout parent,
        string selectedId, Action<string> onSelect, bool compact = false)
    {
        var options = ThemeManager.Accents;
        for (var start = 0; start < options.Count; start += 4)
        {
            var row = new LinearLayout(activity);
            row.Orientation = Orientation.Horizontal;
            row.SetGravity(GravityFlags.Center);
            for (var offset = 0; offset < 4; offset++)
            {
                var index = start + offset;
                if (index >= options.Count)
                {
                    row.AddView(new View(activity), new LinearLayout.LayoutParams(0, 1, 1f));
                    continue;
                }

                var option = options[index];
                var item = BuildItem(activity, option.Name, option.Accent,
                    option.Id == selectedId, false, () => onSelect(option.Id), compact);
                row.AddView(item, new LinearLayout.LayoutParams(0,
                    ViewGroup.LayoutParams.WrapContent, 1f));
            }
            parent.AddView(row);
        }
    }

    static LinearLayout BuildItem(Activity activity, string name, Color color,
        bool selected, bool background, Action onClick, bool compact = false)
    {
        var item = new LinearLayout(activity);
        item.Orientation = Orientation.Vertical;
        item.SetGravity(GravityFlags.Center);
        var pad = compact ? 2 : 3;
        var verticalPad = compact ? 3 : 5;
        item.SetPadding(UiKit.Dp(activity, pad), UiKit.Dp(activity, verticalPad),
            UiKit.Dp(activity, pad), UiKit.Dp(activity, verticalPad));
        item.Clickable = true;
        item.Focusable = true;

        var swatch = new View(activity);
        swatch.Background = UiKit.RoundRect(activity, color, 17f,
            selected ? UiKit.Accent : UiKit.Stroke, selected ? 2f : 1f);
        var swatchSize = compact ? 28 : 34;
        item.AddView(swatch, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, swatchSize), UiKit.Dp(activity, swatchSize)));

        var label = UiKit.Text(activity, LanguageManager.T(name), compact ? 8.5f : 9f,
            selected ? UiKit.AccentDeep : UiKit.TextGray, true);
        label.Gravity = GravityFlags.Center;
        var labelLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        labelLp.TopMargin = UiKit.Dp(activity, compact ? 3 : 4);
        item.AddView(label, labelLp);

        item.Click += (s, e) => onClick();
        return item;
    }
}
