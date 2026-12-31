using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
/// 白透液态玻璃面板。API 33+ 用 AGSL RuntimeShader 对底图做 SDF 圆角、
/// 边缘向内折射、RGB 色散和双瓣镜面高光；旧系统回退到半透明白 + 细亮边。
/// </summary>
internal sealed class LiquidGlassPanel : FrameLayout
{
    const string Agsl = @"
uniform shader uBackdrop;
uniform float2 uSize;
uniform float2 uOrigin;
uniform float2 uLight;
uniform float uRadius;
uniform float uBevel;
uniform float uRefract;
uniform float uDispersion;
uniform float uTint;
uniform float uSpec;
uniform float uBlur;

float sdRoundBox(float2 p, float2 b, float r) {
    float2 q = abs(p) - b + float2(r);
    return length(max(q, float2(0.0))) + min(max(q.x, q.y), 0.0) - r;
}

half3 blurSample(float2 uv) {
    float2 e = float2(uBlur);
    half3 c = uBackdrop.eval(uv).rgb * 0.227;
    c += uBackdrop.eval(uv + float2(e.x, 0.0)).rgb * 0.123;
    c += uBackdrop.eval(uv - float2(e.x, 0.0)).rgb * 0.123;
    c += uBackdrop.eval(uv + float2(0.0, e.y)).rgb * 0.123;
    c += uBackdrop.eval(uv - float2(0.0, e.y)).rgb * 0.123;
    c += uBackdrop.eval(uv + e).rgb * 0.070;
    c += uBackdrop.eval(uv - e).rgb * 0.070;
    c += uBackdrop.eval(uv + float2(e.x, -e.y)).rgb * 0.070;
    c += uBackdrop.eval(uv + float2(-e.x, e.y)).rgb * 0.070;
    return c;
}

half4 main(float2 fragCoord) {
    float2 halfSize = uSize * 0.5;
    float2 p = fragCoord - halfSize;
    float d = sdRoundBox(p, halfSize, uRadius);
    float cov = clamp(0.5 - d / 1.6, 0.0, 1.0);
    if (cov <= 0.003) {
        return half4(0.0);
    }

    float2 n = float2(
        sdRoundBox(p + float2(1.0, 0.0), halfSize, uRadius) -
        sdRoundBox(p - float2(1.0, 0.0), halfSize, uRadius),
        sdRoundBox(p + float2(0.0, 1.0), halfSize, uRadius) -
        sdRoundBox(p - float2(0.0, 1.0), halfSize, uRadius)
    );
    float nLen = length(n);
    n = nLen > 0.0001 ? n / nLen : float2(0.0, -1.0);

    float t = clamp(-d / max(uBevel, 1.0), 0.0, 1.0);
    float slope = (pow(1.0 + 4.0 * t, -2.0) - 0.04) / 0.96;

    // 沿法线向内采样：边缘压缩环 / 透镜感
    float2 offset = -n * slope * uRefract;
    float2 uv = uOrigin + fragCoord;
    half3 cR = blurSample(uv + offset * (1.0 - uDispersion * slope));
    half3 cG = blurSample(uv + offset);
    half3 cB = blurSample(uv + offset * (1.0 + uDispersion * slope));
    half3 col = half3(cR.r, cG.g, cB.b);

    half lum = dot(col, half3(0.2126, 0.7152, 0.0722));
    col = mix(half3(lum), col, 0.96);

    // 白透：只抬一点点白，不染色
    col = mix(col, half3(1.0), uTint);

    // 双瓣镜面亮线 + 内侧辉光
    float facing = dot(n, -uLight);
    float lobeF = pow(max(facing, 0.0), 4.5);
    float lobeB = pow(max(-facing, 0.0), 4.5);
    float bandW = clamp(uBevel * 0.30, 2.0, 9.0);
    float glowIn = clamp((-d - 1.0) / 2.0, 0.0, 1.0);
    float glow = glowIn * pow(clamp(1.0 - (-d - 3.0) / bandW, 0.0, 1.0), 1.5) * cov;
    float hair = clamp(1.0 - abs(d + 1.0) / 2.0, 0.0, 1.0) * cov;
    float spec = (hair * 0.72 * (lobeF + lobeB) + glow * 0.12 * lobeF) * uSpec;
    col += half3(spec);

    // 白透玻璃的斜面：边缘稍微乳白，内侧留一道很浅的暗线
    float edgeBand = 1.0 - smoothstep(0.0, 0.78, t);
    col = mix(col, half3(1.0), edgeBand * 0.055);
    col *= 1.0 - 0.035 * edgeBand;

    return half4(clamp(col, half3(0.0), half3(1.0)), cov * 0.985);
}
";

    readonly float density;

    RuntimeShader shader;
    BitmapShader backdropShader;
    bool attached;
    bool shaderFailed;

    public float RadiusDp { get; set; } = 26f;
    public float BevelDp { get; set; } = 22f;
    public float RefractDp { get; set; } = 38f;
    public float Dispersion { get; set; } = 0.14f;
    public float Tint { get; set; } = 0.045f;
    public float Spec { get; set; } = 1f;

    /// <summary>液态玻璃关闭时使用的实色；首页内层按钮可用浅灰绿区分层级。</summary>
    public Color FlatFill { get; set; } = UiKit.CardBg;
    /// <summary>毛玻璃采样半径，单位 dp；页面卡片可以比首页更雾一些。</summary>
    public float BlurDp { get; set; } = 1.6f;
    public bool TransparentShell { get; set; } = false;

    public LiquidGlassPanel(Context context) : base(context)
    {
        density = context.Resources.DisplayMetrics.Density;
        SetWillNotDraw(false);
        SetBackgroundColor(Color.Transparent);
        ClipToOutline = true;
        OutlineProvider = new RoundedOutlineProvider(this);
    }

    public void RefreshGlass()
    {
        Invalidate();
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        Invalidate();
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
    }

    void OnBackdropChanged()
    {
        // 底图换了，旧的 BitmapShader 还指向上一张位图，必须连同 shader 一起重建。
        shader = null;
        backdropShader = null;
        shaderFailed = false;
        RefreshGlass();
    }

    void OnScrollChanged(object sender, EventArgs e)
    {
        // 位置变了，uOrigin 必须按当前窗口位置更新；直接重绘即可。
        Invalidate();
    }

    void DrawFrostPanel(Canvas canvas)
    {
        float w = Width, h = Height;
        float r = Math.Min(w, h) * 0.5f;
        r = Math.Min(r, UiKit.Dp(Context, RadiusDp));
        int alpha = (int)Math.Max(84, Math.Min(152, 86 + Tint * 420));
        using (var p = new Paint(PaintFlags.AntiAlias))
        {
            p.Color = Color.Argb(alpha, 16, 34, 66);
            p.SetStyle(Paint.Style.Fill);
            canvas.DrawRoundRect(new RectF(0, 0, w, h), r, r, p);
            p.Color = Color.Argb(50, 205, 232, 255);
            p.SetStyle(Paint.Style.Stroke);
            p.StrokeWidth = Math.Max(1f, UiKit.Dp(Context, 0.8f));
            canvas.DrawRoundRect(new RectF(0.5f, 0.5f, w - 0.5f, h - 0.5f), r, r, p);
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (TransparentShell || Width <= 0 || Height <= 0)
            return;

        float w = Width, h = Height;
        float r = Math.Min(w, h) * 0.5f;
        r = Math.Min(r, UiKit.Dp(Context, RadiusDp));
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetStyle(Paint.Style.Fill);
        paint.Color = Color.Argb(242, 250, 253, 255);
        canvas.DrawRoundRect(new RectF(0, 0, w, h), r, r, paint);

        if (UiKit.ShowStrokes)
        {
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = Math.Max(1f, UiKit.Dp(Context, 1f));
            paint.Color = Color.Rgb(216, 229, 242);
            canvas.DrawRoundRect(new RectF(0.5f, 0.5f, w - 0.5f, h - 0.5f), r, r, paint);
        }
    }

    void DrawShader(Canvas canvas)
    {
        var w = Width;
        var h = Height;
        var location = new int[2];
        GetLocationInWindow(location);
        var radius = UiKit.Dp(Context, RadiusDp);
        var bevel = UiKit.Dp(Context, Math.Min(BevelDp, h / density * 0.22f));
        var refract = UiKit.Dp(Context, Math.Min(RefractDp, h / density * 0.32f));

        try
        {
            shader.SetFloatUniform("uSize", w, h);
            shader.SetFloatUniform("uOrigin", location[0], location[1]);
            shader.SetFloatUniform("uLight", -0.62f, -0.78f);
            shader.SetFloatUniform("uRadius", radius);
            shader.SetFloatUniform("uBevel", Math.Max(1f, bevel));
            shader.SetFloatUniform("uRefract", Math.Max(1f, refract));
            shader.SetFloatUniform("uDispersion", Dispersion);
            shader.SetFloatUniform("uTint", Tint);
            shader.SetFloatUniform("uSpec", Spec);
            shader.SetFloatUniform("uBlur", Math.Max(1f, BlurDp * density));

            using var paint = new Paint(PaintFlags.AntiAlias);
            // 关键：BitmapShader 默认是最近邻采样；不开启双线性过滤时，
            // 放大后的模糊图会出现一整行一整行的横向色带。
            paint.FilterBitmap = true;
            paint.SetShader(shader);
            canvas.DrawRect(0, 0, w, h, paint);
        }
        catch (Exception)
        {
            shaderFailed = true;
            shader = null;
            DrawFallback(canvas);
        }
    }

    void BuildShader()
    {
        try
        {
            shader = new RuntimeShader(Agsl);
            var source = LiquidBackdrop.BlurBitmap ?? LiquidBackdrop.Bitmap;
            backdropShader = new BitmapShader(source,
                Shader.TileMode.Clamp, Shader.TileMode.Clamp);
            // 预模糊图现在就是整屏分辨率；只有旧缓存/异常尺寸才需要矩阵映射。
            if (source.Width != LiquidBackdrop.Bitmap.Width ||
                source.Height != LiquidBackdrop.Bitmap.Height)
            {
                var matrix = new Matrix();
                matrix.SetScale(
                    LiquidBackdrop.Bitmap.Width / (float)Math.Max(1, source.Width),
                    LiquidBackdrop.Bitmap.Height / (float)Math.Max(1, source.Height));
                backdropShader.SetLocalMatrix(matrix);
            }
            shader.SetInputShader("uBackdrop", backdropShader);
            Console.WriteLine("LiquidGlass shader ready");
        }
        catch (Exception ex)
        {
            Console.WriteLine("LiquidGlass shader unavailable: " + ex);
            shader = null;
            shaderFailed = true;
        }
    }

    /// <summary>关闭液态玻璃时的旧版材质：不透明卡片白底 + 可选细描边。</summary>
    void DrawFlat(Canvas canvas)
    {
        var w = Width;
        var h = Height;
        var radius = UiKit.Dp(Context, RadiusDp);
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.Color = FlatFill;
        canvas.DrawRoundRect(new RectF(0, 0, w, h), radius, radius, paint);

        if (UiKit.ShowStrokes)
        {
            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = Math.Max(1f, UiKit.Dp(Context, 1f));
            paint.Color = UiKit.Stroke;
            canvas.DrawRoundRect(new RectF(0.5f, 0.5f, w - 0.5f, h - 0.5f),
                radius, radius, paint);
        }
    }

    void DrawFallback(Canvas canvas)
    {
        var w = Width;
        var h = Height;
        var radius = UiKit.Dp(Context, RadiusDp);
        var rect = new RectF(0, 0, w, h);

        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetShader(new LinearGradient(0, 0, 0, h,
            UiKit.Argb(Color.Argb(216, 255, 255, 255),
                Color.Argb(182, 255, 255, 255),
                Color.Argb(208, 255, 255, 255)),
            new[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp));
        canvas.DrawRoundRect(rect, radius, radius, paint);

        paint.SetShader(new LinearGradient(0, 0, 0, h,
            UiKit.Argb(Color.Argb(120, 255, 255, 255),
                Color.Argb(8, 255, 255, 255)),
            new[] { 0f, 1f }, Shader.TileMode.Clamp));
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = Math.Max(1f, density);
        canvas.DrawRoundRect(new RectF(0.5f, 0.5f, w - 0.5f, h - 0.5f),
            radius, radius, paint);
    }

    void DrawEdge(Canvas canvas)
    {
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = Math.Max(1f, density);
        paint.SetShader(new LinearGradient(0, 0, 0, Height,
            UiKit.Argb(Color.Argb(150, 255, 255, 255),
                Color.Argb(54, 255, 255, 255),
                Color.Argb(20, 255, 255, 255)),
            new[] { 0f, 0.42f, 1f }, Shader.TileMode.Clamp));
        var radius = UiKit.Dp(Context, RadiusDp);
        canvas.DrawRoundRect(new RectF(0.5f, 0.5f, Width - 0.5f, Height - 0.5f),
            radius, radius, paint);
    }

    sealed class RoundedOutlineProvider : ViewOutlineProvider
    {
        readonly LiquidGlassPanel owner;

        public RoundedOutlineProvider(LiquidGlassPanel owner) => this.owner = owner;

        public override void GetOutline(View view, Outline outline)
        {
            if (view.Width <= 0 || view.Height <= 0)
                return;
            outline.SetRoundRect(0, 0, view.Width, view.Height,
                UiKit.Dp(view.Context, owner.RadiusDp));
        }
    }
}
