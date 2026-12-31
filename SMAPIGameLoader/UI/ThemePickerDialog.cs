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
    static long lastPickBackgroundMs;

    public static bool HandleActivityResult(int requestCode, Result resultCode, Intent data)
    {
        if (requestCode != BackgroundImageRequestCode)
            return false;

        try
        {
            var callback = pendingBackgroundImport;
            pendingBackgroundImport = null;
            if (resultCode == Result.Ok && data?.Data != null && callback != null)
                callback(data.Data);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("HamioGateCrop", "HandleThemeResult: " + ex);
        }
        return true;
    }

    public static void Show(Activity activity)
    {
        try { AppCrashLogger.EnsureInstalled(activity); } catch { }
        var backgroundId = ThemeManager.BackgroundId;
        var accentId = ThemeManager.AccentId;
        var language = LanguageManager.Current;
        var showStrokesNow = ThemeManager.ShowStrokes;
        var showGlassNow = ThemeManager.LiquidGlassEnabled;
        var showFloatingNow = ThemeManager.IsGameDrawerEnabled(activity);

        var root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        var landscapeForPadding = UiKit.IsLandscape(activity);
        root.SetPadding(UiKit.Dp(activity, landscapeForPadding ? 18 : 16),
            UiKit.Dp(activity, landscapeForPadding ? 10 : 14),
            UiKit.Dp(activity, landscapeForPadding ? 18 : 16),
            UiKit.Dp(activity, landscapeForPadding ? 10 : 11));
        // 旧版居中圆角卡片，不做 iOS 底部面板。
        root.Background = UiKit.RoundRect(activity, Color.Rgb(250, 253, 255), 24f, UiKit.Stroke);

        var header = new LinearLayout(activity);
        header.Orientation = Orientation.Horizontal;
        header.SetGravity(GravityFlags.CenterVertical);
        var titleCol = new LinearLayout(activity);
        titleCol.Orientation = Orientation.Vertical;
        header.AddView(titleCol, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        titleCol.AddView(UiKit.Text(activity, LanguageManager.T("主题设置"), landscapeForPadding ? 15f : 16f, UiKit.TextMain, true));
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
        strokeRow.Background = UiKit.RoundRect(activity, Color.Rgb(243, 248, 252), 14f, UiKit.Stroke);
        strokeRow.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, landscapeForPadding ? 5 : 8),
            UiKit.Dp(activity, 8), UiKit.Dp(activity, landscapeForPadding ? 5 : 8));
        strokeRow.Background = null;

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
        glassRow.Background = UiKit.RoundRect(activity, Color.Rgb(243, 248, 252), 14f, UiKit.Stroke);
        glassRow.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, landscapeForPadding ? 5 : 8),
            UiKit.Dp(activity, 8), UiKit.Dp(activity, landscapeForPadding ? 5 : 8));
        glassRow.Background = null;

        var glassTexts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        glassRow.AddView(glassTexts, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));
        glassTexts.AddView(UiKit.Text(activity, LanguageManager.T("壁纸柔光保护"),
            11.5f, UiKit.TextMain, true));
        var glassHint = UiKit.Text(activity, LanguageManager.T("开启叠柔白纱让壁纸更护眼；关闭壁纸更清透（不影响卡片质感）"),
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
        floatingRow.Background = UiKit.RoundRect(activity, Color.Rgb(243, 248, 252), 14f, UiKit.Stroke);
        floatingRow.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, landscapeForPadding ? 5 : 8),
            UiKit.Dp(activity, 8), UiKit.Dp(activity, landscapeForPadding ? 5 : 8));
        floatingRow.Background = null;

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

        // 合并为一张紧凑开关卡，放入滚动区左栏，不再占满弹窗顶部固定高度
        foreach (var sr in new[] { strokeRow, glassRow, floatingRow })
        {
            sr.Clickable = true;
            sr.SetMinimumHeight(0);
        }
        strokeRow.Click += (s, e) => strokeSwitch.Checked = !strokeSwitch.Checked;
        glassRow.Click += (s, e) => glassSwitch.Checked = !glassSwitch.Checked;
        floatingRow.Click += (s, e) => gameDrawerSwitch.Checked = !gameDrawerSwitch.Checked;
        // 副标题在窄栏内单行省略，保持三行紧凑等高
        foreach (var hint in new[] { strokeHint, glassHint, floatingHint })
        {
            hint.SetSingleLine(true);
            hint.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        }

        var switchesCard = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        switchesCard.Background = UiKit.RoundRect(activity, Color.Rgb(243, 248, 252), 14f, UiKit.Stroke);
        switchesCard.AddView(strokeRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        AddSwitchDivider(activity, switchesCard);
        switchesCard.AddView(glassRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        AddSwitchDivider(activity, switchesCard);
        switchesCard.AddView(floatingRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var switchesCardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        switchesCardLp.BottomMargin = UiKit.Dp(activity, landscapeForPadding ? 8 : 10);
        // switchesCard 稍后统一加入 leftColumn


        var landscape = landscapeForPadding;
        var leftColumn = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var rightColumn = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var bgGrid = new LinearLayout(activity);
        var accentGrid = new LinearLayout(activity);
        leftColumn.AddView(switchesCard, switchesCardLp);

        View bodyContainer;
        if (landscape)
        {
            // 横屏双栏各自独立滚动：左栏（开关/背景/预览）稳定停留，右栏（语言/配色）顺滑滚动，互不遮挡
            var bodyRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var leftScroll = new ScrollView(activity)
            {
                VerticalScrollBarEnabled = false,
                OverScrollMode = OverScrollMode.Never,
                FillViewport = false
            };
            leftScroll.AddView(leftColumn, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            bodyRow.AddView(leftScroll, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));

            var rightScroll = new ScrollView(activity)
            {
                VerticalScrollBarEnabled = false,
                OverScrollMode = OverScrollMode.Never,
                FillViewport = false
            };
            rightScroll.AddView(rightColumn, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            bodyRow.AddView(rightScroll, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f)
            { LeftMargin = UiKit.Dp(activity, 14) });
            bodyContainer = bodyRow;
        }
        else
        {
            var scroll = new ScrollView(activity)
            {
                VerticalScrollBarEnabled = false,
                OverScrollMode = OverScrollMode.Never,
                FillViewport = false
            };
            var content = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            content.AddView(leftColumn, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            content.AddView(rightColumn, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            scroll.AddView(content, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            bodyContainer = scroll;
        }

        // ---------- 语言 ----------
        var langHeader = new LinearLayout(activity);
        langHeader.Orientation = Orientation.Horizontal;
        langHeader.SetGravity(GravityFlags.CenterVertical);
        var langIcon = UiKit.LineIconBadge(activity, Resource.Drawable.ic_action_language, 24f);
        langHeader.AddView(langIcon, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, landscape ? 22 : 24), UiKit.Dp(activity, landscape ? 22 : 24)));
        var langTitle = UiKit.Text(activity, LanguageManager.T("语言"), 11f, UiKit.TextMain, true);
        langTitle.SetPadding(UiKit.Dp(activity, 8), 0, 0, 0);
        langHeader.AddView(langTitle);
        var langHost = landscape ? rightColumn : leftColumn;
        langHost.AddView(langHeader);

        var languageHint = UiKit.Text(activity, LanguageManager.T("应用后切换界面语言"), 9f, UiKit.TextMuted);
        languageHint.SetPadding(0, UiKit.Dp(activity, landscape ? 1 : 2), 0, UiKit.Dp(activity, 4));
        langHost.AddView(languageHint);

        var languageGrid = new LinearLayout(activity);
        languageGrid.Orientation = Orientation.Vertical;
        langHost.AddView(languageGrid);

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
        // preview 与 customCard 在下方按横竖屏顺序统一加入

        // ---------- 自定义背景图片 ----------
        var customCard = new LinearLayout(activity);
        customCard.Orientation = landscape ? Orientation.Horizontal : Orientation.Vertical;
        customCard.SetGravity(landscape ? GravityFlags.CenterVertical : GravityFlags.Top);
        customCard.SetPadding(UiKit.Dp(activity, 10), UiKit.Dp(activity, landscape ? 6 : 8),
            UiKit.Dp(activity, landscape ? 8 : 10), UiKit.Dp(activity, landscape ? 6 : 8));
        customCard.Background = UiKit.RoundRect(activity, UiKit.SurfaceSoft, 14f, UiKit.Stroke);

        var customRow = new LinearLayout(activity);
        customRow.Orientation = Orientation.Horizontal;
        customRow.SetGravity(GravityFlags.CenterVertical);
        customCard.AddView(customRow);

        var customThumb = new ImageView(activity);
        customThumb.SetScaleType(ImageView.ScaleType.CenterInside);
        customThumb.Background = UiKit.RoundRect(activity, UiKit.Surface, 12f, UiKit.Stroke);
        customRow.AddView(customThumb, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, landscape ? 36 : 48), UiKit.Dp(activity, landscape ? 36 : 48)));

        var customTexts = new LinearLayout(activity);
        customTexts.Orientation = Orientation.Vertical;
        var customTextLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        customTextLp.LeftMargin = UiKit.Dp(activity, landscape ? 8 : 9);
        if (landscape) customTextLp.RightMargin = UiKit.Dp(activity, 4);
        customRow.AddView(customTexts, customTextLp);
        customTexts.AddView(UiKit.Text(activity, LanguageManager.T("自定义背景"), 10.5f, UiKit.TextMain, true));
        var customHint = UiKit.Text(activity, LanguageManager.T("选择图片后裁剪作为页面背景"), 9f, UiKit.TextMuted);
        customHint.SetPadding(0, UiKit.Dp(activity, landscape ? 1 : 2), 0, 0);
        if (landscape) { customHint.SetSingleLine(true); customHint.Ellipsize = Android.Text.TextUtils.TruncateAt.End; }
        customTexts.AddView(customHint);

        var customActions = new LinearLayout(activity);
        customActions.Orientation = Orientation.Horizontal;
        customActions.SetGravity(GravityFlags.CenterVertical | GravityFlags.End);
        LinearLayout.LayoutParams actionLp;
        if (landscape)
        {
            actionLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            actionLp.LeftMargin = UiKit.Dp(activity, 6);
        }
        else
        {
            actionLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            actionLp.TopMargin = UiKit.Dp(activity, 5);
        }
        customCard.AddView(customActions, actionLp);

        var importImage = UiKit.TextButton(activity, LanguageManager.T("导入图片"), UiKit.AccentDeep);
        importImage.SetTextSize(Android.Util.ComplexUnitType.Sp, 9.5f);
        importImage.SetPadding(UiKit.Dp(activity, 8), 0, UiKit.Dp(activity, 8), 0);
        importImage.Background = UiKit.RoundRect(activity, UiKit.AccentSoft, 10f, UiKit.AccentBorder);
        customActions.AddView(importImage, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, landscape ? 28 : 30)));

        var removeImage = UiKit.TextButton(activity, LanguageManager.T("移除"), UiKit.TextGray);
        removeImage.SetTextSize(Android.Util.ComplexUnitType.Sp, 9.5f);
        removeImage.SetPadding(UiKit.Dp(activity, 9), 0, UiKit.Dp(activity, 9), 0);
        var removeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(activity, landscape ? 28 : 30));
        removeLp.LeftMargin = UiKit.Dp(activity, 4);
        customActions.AddView(removeImage, removeLp);

        var customLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        if (landscape)
        {
            customLp.TopMargin = UiKit.Dp(activity, 2);
            customLp.BottomMargin = 0;
            leftColumn.AddView(customCard, customLp);
            previewLp.TopMargin = UiKit.Dp(activity, 8);
            previewLp.BottomMargin = 0;
            leftColumn.AddView(preview, previewLp);
        }
        else
        {
            leftColumn.AddView(preview, previewLp);
            customLp.BottomMargin = UiKit.Dp(activity, 10);
            leftColumn.AddView(customCard, customLp);
        }

        void PickBackground()
        {
            long nowMs = Java.Lang.JavaSystem.CurrentTimeMillis();
            if (nowMs - lastPickBackgroundMs < 700) return;
            lastPickBackgroundMs = nowMs;

            AppCrashLogger.EnsureInstalled(activity);

            void ApplyImportedUi()
            {
                try
                {
                    ThemeManager.Apply(ThemeManager.BackgroundId, ThemeManager.AccentId);
                    Render();
                    ToastNotifyTool.Notify(LanguageManager.T("背景图片已导入"));
                }
                catch (Exception ex)
                {
                    AppCrashLogger.LogCaught(activity, "AfterBackgroundAppliedUi", ex);
                }
            }

            void ImportDirectlyWithGuard(Uri uri)
            {
                try
                {
                    if (ThemeManager.ImportCustomBackground(activity, uri))
                        ApplyImportedUi();
                    else
                        ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
                }
                catch (Exception ex)
                {
                    AppCrashLogger.LogCaught(activity, "DirectImportBackground", ex);
                    ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
                }
            }

            pendingBackgroundImport = uri =>
            {
                pendingBackgroundImport = null;
                bool cropShown = false;
                try
                {
                    cropShown = WallpaperCropDialog.Show(activity, uri, ApplyImportedUi,
                        () => ImportDirectlyWithGuard(uri));
                }
                catch (Exception ex)
                {
                    AppCrashLogger.LogCaught(activity, "OpenCropDialog", ex);
                    cropShown = false;
                }
                if (!cropShown)
                    ImportDirectlyWithGuard(uri);
            };

            try
            {
                var intent = new Intent(Intent.ActionOpenDocument);
                intent.SetType("image/*");
                intent.AddFlags(ActivityFlags.GrantReadUriPermission);
                activity.StartActivityForResult(intent, BackgroundImageRequestCode);
            }
            catch (Exception ex)
            {
                pendingBackgroundImport = null;
                AppCrashLogger.LogCaught(activity, "LaunchImagePicker", ex);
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
        var bgHint = UiKit.Text(activity, LanguageManager.T("页面和卡片的基础底色"), 9f, UiKit.TextMuted);
        if (landscape)
        {
            bgColumn.AddView(BuildInlineLabelRow(activity, bgLabel, bgHint, 10f));
        }
        else
        {
            bgColumn.AddView(bgLabel);
            bgHint.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 4));
            bgColumn.AddView(bgHint);
        }

        bgGrid.Orientation = Orientation.Vertical;
        bgColumn.AddView(bgGrid);

        var accentLabel = UiKit.Text(activity, LanguageManager.T("强调色"), 11f, UiKit.TextMain, true);
        var accentHint = UiKit.Text(activity, LanguageManager.T("按钮、图标和选中状态"), 9f, UiKit.TextMuted);
        if (landscape)
        {
            rightColumn.AddView(BuildInlineLabelRow(activity, accentLabel, accentHint, 10f));
        }
        else
        {
            accentLabel.SetPadding(0, UiKit.Dp(activity, 10), 0, 0);
            rightColumn.AddView(accentLabel);
            accentHint.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 4));
            rightColumn.AddView(accentHint);
        }

        accentGrid.Orientation = Orientation.Vertical;
        rightColumn.AddView(accentGrid);

        var bodyLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f);
        bodyLp.TopMargin = UiKit.Dp(activity, landscape ? 8 : 8);
        root.AddView(bodyContainer, bodyLp);

        var footer = new LinearLayout(activity);
        footer.Orientation = Orientation.Horizontal;
        footer.SetGravity(GravityFlags.CenterVertical | GravityFlags.End);
        var footerHeight = landscape ? 36 : 42;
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
        // 横屏给足高度（屏幕高减 20dp 安全边距）与宽度，双栏各自滚动，底部按钮永不遮挡内容。
        var width = landscape
            ? Math.Min(screenWidth - UiKit.Dp(activity, 32), UiKit.Dp(activity, 880))
            : Math.Min(screenWidth - UiKit.Dp(activity, 48), UiKit.Dp(activity, 440));
        var dialogHeight = landscape
            ? Math.Max(UiKit.Dp(activity, 260), Math.Min(screenHeight - UiKit.Dp(activity, 20), UiKit.Dp(activity, 540)))
            : Math.Max(UiKit.Dp(activity, 320), Math.Min(screenHeight - UiKit.Dp(activity, 64), UiKit.Dp(activity, 680)));

        var dialog = new Dialog(activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dialog.SetContentView(root);
        dialog.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window.SetDimAmount(0.32f);
        dialog.Window.SetGravity(GravityFlags.Center);
        dialog.DismissEvent += (s, e) => { pendingBackgroundImport = null; };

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
                rowLp.TopMargin = UiKit.Dp(activity, start == 0 ? 0 : (landscape ? 4 : 5));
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
                        var chipLp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, landscape ? 28 : 33), 1f);
                        chipLp.RightMargin = UiKit.Dp(activity, 5);
                        row.AddView(chip, chipLp);
                    }
                    else
                    {
                        row.AddView(chip, new LinearLayout.LayoutParams(
                            0, UiKit.Dp(activity, landscape ? 28 : 33), 1f));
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
                customHint.Text = LanguageManager.T("选择图片后裁剪作为页面背景");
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

        var wlp = dialog.Window.Attributes;
        wlp.Width = width;
        wlp.Height = dialogHeight;
        wlp.Gravity = GravityFlags.Center;
        wlp.X = 0;
        wlp.Y = 0;
        dialog.Window.Attributes = wlp;
        dialog.Window.SetLayout(width, dialogHeight);
        dialog.Window.SetGravity(GravityFlags.Center);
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

    static void AddSwitchDivider(Activity activity, LinearLayout parent)
    {
        var line = new View(activity);
        line.SetBackgroundColor(Color.Rgb(226, 235, 245));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(activity, 0.5f)));
        lp.LeftMargin = UiKit.Dp(activity, 12);
        lp.RightMargin = UiKit.Dp(activity, 12);
        parent.AddView(line, lp);
    }

    static LinearLayout BuildInlineLabelRow(Activity activity, TextView label, TextView hint, float topMarginDp)
    {
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(label, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        var hp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        hp.LeftMargin = UiKit.Dp(activity, 8);
        row.AddView(hint, hp);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = UiKit.Dp(activity, topMarginDp);
        lp.BottomMargin = UiKit.Dp(activity, 5);
        row.LayoutParameters = lp;
        return row;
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
        int cols = compact ? 6 : 4;
        for (var start = 0; start < options.Count; start += cols)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.Center);
            var rowLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent);
            rowLp.TopMargin = UiKit.Dp(activity, start == 0 ? 0 : (compact ? 4 : 0));
            for (var offset = 0; offset < cols; offset++)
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
            parent.AddView(row, rowLp);
        }
    }

    static void AddAccentGrid(Activity activity, LinearLayout parent,
        string selectedId, Action<string> onSelect, bool compact = false)
    {
        var options = ThemeManager.Accents;
        int cols = compact ? 6 : 4;
        for (var start = 0; start < options.Count; start += cols)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.Center);
            var rowLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent);
            rowLp.TopMargin = UiKit.Dp(activity, start == 0 ? 0 : (compact ? 4 : 0));
            for (var offset = 0; offset < cols; offset++)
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
            parent.AddView(row, rowLp);
        }
    }

    static LinearLayout BuildItem(Activity activity, string name, Color color,
        bool selected, bool background, Action onClick, bool compact = false)
    {
        var item = new LinearLayout(activity);
        item.Orientation = Orientation.Vertical;
        item.SetGravity(GravityFlags.Center);
        var pad = compact ? 1 : 3;
        var verticalPad = compact ? 2 : 5;
        item.SetPadding(UiKit.Dp(activity, pad), UiKit.Dp(activity, verticalPad),
            UiKit.Dp(activity, pad), UiKit.Dp(activity, verticalPad));
        item.Clickable = true;
        item.Focusable = true;

        var swatch = new View(activity);
        swatch.Background = UiKit.RoundRect(activity, color, compact ? 7f : 17f,
            selected ? UiKit.Accent : UiKit.Stroke, selected ? 2f : 1f);
        var swatchSize = compact ? 24 : 34;
        item.AddView(swatch, new LinearLayout.LayoutParams(
            UiKit.Dp(activity, swatchSize), UiKit.Dp(activity, swatchSize)));

        var label = UiKit.Text(activity, LanguageManager.T(name), compact ? 8f : 9f,
            selected ? UiKit.AccentDeep : UiKit.TextGray, true);
        label.Gravity = GravityFlags.Center;
        label.SetSingleLine(true);
        label.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        var labelLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        labelLp.TopMargin = UiKit.Dp(activity, compact ? 2 : 4);
        item.AddView(label, labelLp);

        item.Click += (s, e) => onClick();
        return item;
    }
}
