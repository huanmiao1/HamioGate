using Android.Content;
using Android.Views;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 模组页、存档页复用的玻璃表面工厂。所有面板采样同一张主题/自定义背景，
/// 与首页和底部导航使用同一套透明白液态玻璃参数。
/// </summary>
internal static class GlassSurfaces
{
    public static LiquidGlassPanel Panel(Context context, float radiusDp,
        float tint = 0.06f, float spec = 1.08f, float blurDp = 1.8f)
    {
        return new LiquidGlassPanel(context)
        {
            RadiusDp = radiusDp,
            BevelDp = Math.Min(radiusDp, 20f),
            RefractDp = Math.Min(radiusDp * 1.35f, 34f),
            Dispersion = 0.14f,
            Tint = TintForBackground(tint),
            Spec = spec,
            BlurDp = blurDp
        };
    }

    /// <summary>自定义背景信息量更大，白雾要更浓一点，保证文字可读。</summary>
    static float TintForBackground(float tint)
        => tint + (ThemeManager.HasCustomBackground ? 0.16f : 0.0f);

    /// <summary>带内容层的玻璃卡片，内容层保留原来的 LinearLayout 用法。</summary>
    public static LiquidGlassPanel Card(Context context, float radiusDp,
        int padH, int padV, out LinearLayout content)
    {
        var panel = Panel(context, radiusDp, 0.11f, 1.08f, 2.2f);
        content = new LinearLayout(context) { Orientation = Orientation.Vertical };
        content.SetPadding(UiKit.Dp(context, padH), UiKit.Dp(context, padV),
            UiKit.Dp(context, padH), UiKit.Dp(context, padV));
        panel.AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    /// <summary>把已有的按钮/胶囊控件包进玻璃壳，控件自身背景清空。</summary>
    public static LiquidGlassPanel Wrap(Context context, View child,
        float radiusDp, float tint = 0.06f, float spec = 1.08f, bool fillWidth = true)
    {
        var panel = Panel(context, radiusDp, tint, spec, 1.6f);
        child.Background = null;
        var childLp = new FrameLayout.LayoutParams(
            fillWidth ? ViewGroup.LayoutParams.MatchParent : ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.MatchParent);
        panel.AddView(child, childLp);
        return panel;
    }
}
