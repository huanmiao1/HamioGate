using Android.Content;
using Android.Views;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// MiuShell 奶油白卡片与胶囊壳工厂。保留原接口签名，模组页/存档页全部业务直接复用。
/// </summary>
internal static class GlassSurfaces
{
    public static LiquidGlassPanel Panel(Context context, float radiusDp,
        float tint = 0.06f, float spec = 1.08f, float blurDp = 1.8f)
    {
        return new LiquidGlassPanel(context)
        {
            RadiusDp = radiusDp,
            TransparentShell = false,
            BevelDp = 0f,
            RefractDp = 0f,
            Tint = 0f,
            Spec = 0f,
            BlurDp = 0f
        };
    }

    /// <summary>带内容层的奶油白卡片。</summary>
    public static LiquidGlassPanel Card(Context context, float radiusDp,
        int padH, int padV, out LinearLayout content)
    {
        var panel = Panel(context, radiusDp);
        content = new LinearLayout(context) { Orientation = Orientation.Vertical };
        content.SetPadding(UiKit.Dp(context, padH), UiKit.Dp(context, padV),
            UiKit.Dp(context, padH), UiKit.Dp(context, padV));
        panel.AddView(content, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }

    /// <summary>轻量胶囊壳：保留子控件自身 MiuShell 圆角与水波纹，不叠双层背景。</summary>
    public static LiquidGlassPanel Wrap(Context context, View child,
        float radiusDp, float tint = 0.06f, float spec = 1.08f, bool fillWidth = true)
    {
        var panel = new LiquidGlassPanel(context)
        {
            RadiusDp = radiusDp,
            TransparentShell = true
        };
        // 透明外壳本身不绘制任何形状，绝不能用外壳圆角去裁剪子控件（否则会把按钮/胶囊四角裁断）
        panel.ClipToOutline = false;
        var childLp = new FrameLayout.LayoutParams(
            fillWidth ? ViewGroup.LayoutParams.MatchParent : ViewGroup.LayoutParams.WrapContent,
            ViewGroup.LayoutParams.MatchParent);
        panel.AddView(child, childLp);
        return panel;
    }
}
