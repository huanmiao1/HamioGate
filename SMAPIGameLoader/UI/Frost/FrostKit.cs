using System;
using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using Orientation = Android.Widget.Orientation;

namespace SMAPIGameLoader.UI;

/// <summary>
/// MiuShell 清爽设计系统（保留 FrostKit 原接口名以兼容版本/日志/整合包子页全部业务代码）：
/// 奶油白卡片 #F2FAFDFF + 1px #D8E5F2 细边、深墨文字、主题色浅蓝图标盒、天蓝渐变胶囊按钮、无阴影。
/// </summary>
internal static class FrostKit
{
    public static Color Ink => Color.Rgb(20, 22, 26);        // #14161A
    public static Color InkSub => Color.Rgb(100, 116, 139);  // #64748B
    public static Color InkMuted => Color.Rgb(138, 148, 163);// #8A94A3

    public static Color GlassEdge => Color.Rgb(216, 229, 242); // #D8E5F2
    public static Color AccentBright => UiKit.Accent;

    public static int Dp(Context c, float v) => UiKit.Dp(c, v);

    static ColorSurfaceKind SurfaceKindFor(Color? tintRgb)
    {
        if (!tintRgb.HasValue) return ColorSurfaceKind.Cream;
        var t = tintRgb.Value;
        int lum = (t.R * 299 + t.G * 587 + t.B * 114) / 1000;
        // 旧深色主题传入的蓝色 tint（如 Color.Rgb(44,104,182)）代表“选中/高亮态”，映射为主题浅蓝底；
        // 传入浅色的 tint 则保留轻微浅染感。
        if (lum < 170) return ColorSurfaceKind.Tinted;
        return ColorSurfaceKind.Cream;
    }

    enum ColorSurfaceKind { Cream, Tinted }

    public static GradientDrawable Glass(Context c, float radiusDp = 18f, int fillAlpha = 94, Color? tintRgb = null)
    {
        var kind = SurfaceKindFor(tintRgb);
        var d = new GradientDrawable();
        if (kind == ColorSurfaceKind.Tinted)
        {
            d.SetColor(UiKit.AccentSoft);
            d.SetStroke(Math.Max(1, Dp(c, 1f)), UiKit.AccentBorder);
        }
        else
        {
            // 奶油白卡片底，alpha 至少 238 防止文字叠影
            int alpha = Math.Max(238, fillAlpha);
            d.SetColor(Color.Argb(Math.Min(252, alpha), 250, 253, 255));
            d.SetStroke(Math.Max(1, Dp(c, 1f)), GlassEdge);
        }
        d.SetCornerRadius(Dp(c, radiusDp));
        return d;
    }

    public static Drawable RippleGlass(Context c, float radiusDp = 18f, int fillAlpha = 94, Color? tintRgb = null)
    {
        var content = Glass(c, radiusDp, fillAlpha, tintRgb);
        var mask = new GradientDrawable();
        mask.SetColor(Color.White);
        mask.SetCornerRadius(Dp(c, radiusDp));
        var a = UiKit.Accent;
        return new RippleDrawable(ColorStateList.ValueOf(Color.Argb(26, a.R, a.G, a.B)), content, mask);
    }

    public static Drawable RippleBright(Context c, float radiusDp = 26f)
    {
        var content = new GradientDrawable(GradientDrawable.Orientation.TopBottom,
            new[] { UiKit.AccentPillStart.ToArgb(), UiKit.AccentPillEnd.ToArgb() });
        content.SetCornerRadius(Dp(c, radiusDp));
        var mask = new GradientDrawable();
        mask.SetColor(Color.White);
        mask.SetCornerRadius(Dp(c, radiusDp));
        return new RippleDrawable(ColorStateList.ValueOf(Color.Argb(51, 255, 255, 255)), content, mask);
    }

    public static TextView Text(Context c, string s, float sp, Color? color = null, bool bold = false)
    {
        var tv = new TextView(c);
        tv.Text = s;
        tv.SetTextSize(ComplexUnitType.Sp, sp);
        tv.SetTextColor(color ?? Ink);
        tv.SetIncludeFontPadding(false);
        tv.SetLineSpacing(Dp(c, 1), 1.18f);
        if (bold) tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Normal);
        else tv.Typeface = Typeface.Create("sans-serif", TypefaceStyle.Normal);
        return tv;
    }

    public static FrameLayout IconBox(Context c, int iconRes, float sizeDp = 34f, bool lightTint = true)
    {
        var box = new FrameLayout(c);
        box.Background = UiKit.RoundRect(c, UiKit.AccentSoft, sizeDp * 0.30f, null, 0f);
        var iv = new ImageView(c);
        iv.SetImageResource(iconRes);
        iv.SetColorFilter(lightTint ? UiKit.Accent : InkSub, PorterDuff.Mode.SrcIn);
        int pad = Dp(c, sizeDp * 0.23f);
        iv.SetPadding(pad, pad, pad, pad);
        box.AddView(iv, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        box.LayoutParameters = new LinearLayout.LayoutParams(Dp(c, sizeDp), Dp(c, sizeDp));
        return box;
    }

    public static TextView PillButton(Context c, string text, bool primary = false,
        float heightDp = 40f, float sp = 12f, int leftIconRes = 0)
    {
        var tv = Text(c, LanguageManager.T(text), sp, primary ? Color.White : Ink, true);
        if (!primary) tv.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(Dp(c, 14), 0, Dp(c, 14), 0);
        // 关键：外层没给固定高度时（如整行主按钮）按 heightDp 撑起胶囊高度，避免缩成一条细线
        // 注意：TextView.SetMinHeight 只约束文本排版高度，WrapContent 测量时不会撑起视图，必须用 View.SetMinimumHeight。
        tv.SetMinHeight(Dp(c, heightDp));
        tv.SetMinimumHeight(Dp(c, heightDp));
        tv.SetSingleLine(true);
        tv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        tv.Clickable = true;
        tv.Focusable = true;
        tv.Background = primary ? RippleBright(c, heightDp / 2f) : RippleGlass(c, heightDp / 2f, 244);
        if (leftIconRes != 0)
        {
            var d = AndroidX.Core.Content.ContextCompat.GetDrawable(c, leftIconRes);
            if (d != null)
            {
                var dr = d.Mutate();
                int s = Dp(c, sp + 3f);
                dr.SetBounds(0, 0, s, s);
                dr.SetColorFilter(primary ? Color.White : UiKit.Accent, PorterDuff.Mode.SrcIn);
                tv.CompoundDrawablePadding = Dp(c, 5);
                tv.SetCompoundDrawables(dr, null, null, null);
            }
        }
        return tv;
    }

    public static LinearLayout GlassRow(Context c, string title, string subtitle, int iconRes,
        Action onClick, Action<LinearLayout> buildTrailing = null, float minHeightDp = 60f)
    {
        var row = new LinearLayout(c) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(c, 14), Dp(c, 10), Dp(c, 12), Dp(c, 10));
        row.Background = RippleGlass(c, 16f, 244);
        row.Clickable = true;
        row.Focusable = true;
        row.SetMinimumHeight(Dp(c, minHeightDp));

        if (iconRes != 0)
        {
            var ib = IconBox(c, iconRes, 38f);
            row.AddView(ib);
        }

        var col = new LinearLayout(c) { Orientation = Orientation.Vertical };
        col.SetPadding(iconRes != 0 ? Dp(c, 12) : 0, 0, Dp(c, 6), 0);
        if (!string.IsNullOrEmpty(title))
            col.AddView(Text(c, LanguageManager.T(title), 13.5f, Ink, true));
        if (!string.IsNullOrEmpty(subtitle))
        {
            var st = Text(c, LanguageManager.T(subtitle), 10.5f, InkSub);
            if (!string.IsNullOrEmpty(title)) st.SetPadding(0, Dp(c, 3), 0, 0);
            col.AddView(st);
        }
        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        if (buildTrailing != null)
        {
            var right = new LinearLayout(c) { Orientation = Orientation.Horizontal };
            right.SetGravity(GravityFlags.CenterVertical);
            buildTrailing(right);
            row.AddView(right, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }
        else if (onClick != null)
        {
            var chev = new ImageView(c);
            chev.SetImageResource(Resource.Drawable.ic_action_chevron);
            chev.SetColorFilter(Color.Rgb(164, 184, 208), PorterDuff.Mode.SrcIn);
            int s = Dp(c, 18);
            chev.LayoutParameters = new LinearLayout.LayoutParams(s, s);
            row.AddView(chev, new LinearLayout.LayoutParams(s, s));
        }

        if (onClick != null) row.Click += (s, e) => onClick();
        return row;
    }

    public static LinearLayout SoftNote(Context c, string text)
    {
        var box = new LinearLayout(c) { Orientation = Orientation.Vertical };
        box.SetPadding(Dp(c, 14), Dp(c, 10), Dp(c, 14), Dp(c, 10));
        box.Background = UiKit.RoundRect(c, UiKit.AccentSoft, 15f, null, 0f);
        box.AddView(Text(c, LanguageManager.T(text), 11.5f, InkSub));
        return box;
    }

    public static EditText FrostInput(Context c, string hint, bool numberOnly = false, string initial = null)
    {
        var et = new EditText(c);
        et.Text = initial ?? "";
        et.Hint = hint;
        et.SetTextColor(Ink);
        et.SetHintTextColor(InkMuted);
        et.SetTextSize(ComplexUnitType.Sp, 13.5f);
        et.SetSingleLine(true);
        if (numberOnly) et.InputType = InputTypes.ClassNumber;
        et.SetPadding(Dp(c, 13), 0, Dp(c, 13), 0);
        et.Background = RoundStroke(c, Color.Rgb(247, 250, 253), 12f);
        et.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(c, 44));
        return et;
    }

    static GradientDrawable RoundStroke(Context c, Color fill, float radiusDp)
    {
        var d = new GradientDrawable();
        d.SetColor(fill);
        d.SetCornerRadius(Dp(c, radiusDp));
        d.SetStroke(Dp(c, 1), GlassEdge);
        return d;
    }

    public static void StyleFrostSwitch(SwitchCompat sw)
    {
        var a = UiKit.Accent;
        sw.ThumbTintList = ColorStateList.ValueOf(Color.White);
        var states = new int[][]
        {
            new[] { Android.Resource.Attribute.StateChecked },
            new int[0]
        };
        sw.TrackTintList = new ColorStateList(states,
            new[] { Color.Argb(225, a.R, a.G, a.B).ToArgb(), Color.Rgb(208, 220, 234).ToArgb() });
    }

    public static void ShowInputDialog(Activity act, string title, string hint, string initial,
        bool numberOnly, Action<string> onConfirm)
    {
        if (act == null || act.IsFinishing) return;
        var dlg = new Dialog(act, Android.Resource.Style.ThemeTranslucentNoTitleBar);
        dlg.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));

        var card = new LinearLayout(act) { Orientation = Orientation.Vertical };
        card.SetPadding(Dp(act, 20), Dp(act, 20), Dp(act, 20), Dp(act, 18));
        card.Background = Glass(act, 24f, 252);
        card.Elevation = Dp(act, 10);

        card.AddView(Text(act, LanguageManager.T(title), 17f, Ink, true));

        var input = FrostInput(act, LanguageManager.T(hint), numberOnly, initial);
        var ilp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(act, 46));
        ilp.TopMargin = Dp(act, 14);
        card.AddView(input, ilp);

        var btnRow = new LinearLayout(act) { Orientation = Orientation.Horizontal };
        btnRow.SetGravity(GravityFlags.CenterVertical | GravityFlags.End);
        var cancel = PillButton(act, "取消", false, 38f, 12.5f);
        cancel.Click += (s, e) => dlg.Dismiss();
        var confirm = PillButton(act, "确定", true, 38f, 12.5f);
        confirm.Click += (s, e) =>
        {
            var value = input.Text ?? "";
            try { onConfirm?.Invoke(value); }
            catch (Exception ex) { Console.WriteLine("input confirm err: " + ex); }
            dlg.Dismiss();
        };
        var clp = new LinearLayout.LayoutParams(Dp(act, 88), Dp(act, 38));
        var flp = new LinearLayout.LayoutParams(Dp(act, 88), Dp(act, 38));
        flp.LeftMargin = Dp(act, 10);
        btnRow.AddView(cancel, clp);
        btnRow.AddView(confirm, flp);
        var brlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        brlp.TopMargin = Dp(act, 16);
        card.AddView(btnRow, brlp);

        ShowMiuDialog(act, dlg, card);
        input.RequestFocus();
    }

    public static void ShowConfirmDialog(Activity act, string title, string message,
        string confirmText, bool danger, Action onConfirm)
    {
        if (act == null || act.IsFinishing) return;
        var dlg = new Dialog(act, Android.Resource.Style.ThemeTranslucentNoTitleBar);
        dlg.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));

        var card = new LinearLayout(act) { Orientation = Orientation.Vertical };
        card.SetPadding(Dp(act, 20), Dp(act, 20), Dp(act, 20), Dp(act, 18));
        card.Background = Glass(act, 24f, 252);
        card.Elevation = Dp(act, 10);

        card.AddView(Text(act, LanguageManager.T(title), 17f, Ink, true));
        if (!string.IsNullOrEmpty(message))
        {
            var msg = Text(act, LanguageManager.T(message), 13f, InkSub);
            msg.SetLineSpacing(Dp(act, 2), 1.35f);
            var mlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            mlp.TopMargin = Dp(act, 10);
            card.AddView(msg, mlp);
        }

        var btnRow = new LinearLayout(act) { Orientation = Orientation.Horizontal };
        btnRow.SetGravity(GravityFlags.CenterVertical | GravityFlags.End);
        var cancel = PillButton(act, "取消", false, 38f, 12.5f);
        cancel.Click += (s, e) => dlg.Dismiss();
        var confirm = PillButton(act, confirmText ?? "确定", !danger, 38f, 12.5f);
        if (danger)
        {
            var dr = new GradientDrawable();
            dr.SetColor(Color.Rgb(250, 232, 232));
            dr.SetCornerRadius(Dp(act, 19f));
            dr.SetStroke(Dp(act, 1), Color.Rgb(244, 196, 196));
            var dangerMask = new GradientDrawable();
            dangerMask.SetColor(Color.White);
            dangerMask.SetCornerRadius(Dp(act, 19f));
            confirm.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(28, 214, 69, 69)), dr, dangerMask);
            confirm.SetTextColor(Color.Rgb(210, 58, 58));
        }
        confirm.Click += (s, e) =>
        {
            dlg.Dismiss();
            try { onConfirm?.Invoke(); }
            catch (Exception ex) { Console.WriteLine("confirm err: " + ex); }
        };
        var clp = new LinearLayout.LayoutParams(Dp(act, 92), Dp(act, 38));
        var flp = new LinearLayout.LayoutParams(Dp(act, 92), Dp(act, 38));
        flp.LeftMargin = Dp(act, 10);
        btnRow.AddView(cancel, clp);
        btnRow.AddView(confirm, flp);
        var brlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        brlp.TopMargin = Dp(act, 18);
        card.AddView(btnRow, brlp);

        ShowMiuDialog(act, dlg, card);
    }

    static void ShowMiuDialog(Activity act, Dialog dlg, View card)
    {
        var frame = new FrameLayout(act);
        frame.SetPadding(Dp(act, 28), Dp(act, 24), Dp(act, 28), Dp(act, 24));
        frame.SetBackgroundColor(Color.Transparent);
        int maxW = UiKit.IsLandscape(act) ? Dp(act, 460) : ViewGroup.LayoutParams.MatchParent;
        frame.AddView(card, new FrameLayout.LayoutParams(maxW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        frame.Click += (s, e) => { }; // 只拦截点击，不强制误触关闭
        dlg.Window?.SetDimAmount(0.14f);
        dlg.Window?.AddFlags(WindowManagerFlags.DimBehind);
        dlg.Window?.SetWindowAnimations(0);
        dlg.SetContentView(frame);
        card.Alpha = 0f;
        card.ScaleX = 0.94f;
        card.ScaleY = 0.94f;
        dlg.Show();
        dlg.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        card.Animate().Alpha(1f).ScaleX(1f).ScaleY(1f).SetDuration(220)
            .SetInterpolator(new PathInterpolator(0.22f, 1f, 0.36f, 1f)).Start();
    }
}
