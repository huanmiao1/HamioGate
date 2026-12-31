using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Net;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.UI;
using System;
using System.Threading.Tasks;
using Uri = Android.Net.Uri;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 自定义壁纸裁剪页：选择图片后进入，单指拖动、双指缩放选择需要的部分，
/// 支持屏幕比例、方形 1:1、原图比例，确认后保存裁剪区域为自定义壁纸。
/// </summary>
[Activity(
    Label = "裁剪壁纸",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    Exported = false
)]
public class WallpaperCropActivity : AppCompatActivity
{
    const string ExtraUri = "wallpaper_crop_source_uri";
    static string pendingSourceUriString;

    Bitmap sourceBitmap;
    CropCanvasView cropView;
    LinearLayout chipRow;
    ProgressBar loadingBar;
    TextView hintOrError;
    TextView confirmBtn;
    string ratioMode = "screen";
    bool saving;

    public static void StartForResult(Activity activity, Uri uri, int requestCode)
    {
        if (activity == null || uri == null)
            throw new ArgumentNullException();
        pendingSourceUriString = uri.ToString();
        var intent = new Intent(activity, typeof(WallpaperCropActivity));
        intent.PutExtra(ExtraUri, pendingSourceUriString);
        activity.StartActivityForResult(intent, requestCode);
    }

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        ThemeManager.ApplySaved(this);

        Window.SetStatusBarColor(Color.Rgb(248, 251, 254));
        Window.SetNavigationBarColor(Color.Rgb(248, 251, 254));
        Window.SetBackgroundDrawable(new ColorDrawable(Color.Rgb(248, 251, 254)));
        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller != null)
        {
            controller.AppearanceLightStatusBars = true;
            controller.AppearanceLightNavigationBars = true;
        }
        UiKit.ApplyStatusBarVisibility(this);

        BuildUi();
        LoadSourceImage();
    }

    void BuildUi()
    {
        bool land = UiKit.IsLandscape(this);
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetBackgroundColor(Color.Rgb(248, 251, 254));
        int topInset = UiKit.StatusBarHeight(this);
        root.SetPadding(0, topInset, 0, 0);

        // 顶栏：取消 | 标题 | 重置
        var topBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.SetPadding(UiKit.Dp(this, 10), UiKit.Dp(this, 6), UiKit.Dp(this, 10), UiKit.Dp(this, 4));

        var cancelBtn = UiKit.TextButton(this, LanguageManager.T("取消"), UiKit.TextGray);
        cancelBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 13f);
        cancelBtn.Click += (s, e) =>
        {
            if (saving) return;
            SetResult(Result.Canceled);
            Finish();
        };
        topBar.AddView(cancelBtn, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 76), UiKit.Dp(this, 40)));

        var title = UiKit.Text(this, LanguageManager.T("裁剪壁纸"), 16f, UiKit.TextMain, true);
        title.Gravity = GravityFlags.Center;
        topBar.AddView(title, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        var resetBtn = UiKit.TextButton(this, LanguageManager.T("重置"), UiKit.AccentDeep);
        resetBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 13f);
        resetBtn.Click += (s, e) =>
        {
            if (saving || cropView == null) return;
            ApplyRatioMode(ratioMode, true);
        };
        topBar.AddView(resetBtn, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 76), UiKit.Dp(this, 40)));

        root.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 裁剪画布区
        var canvasHost = new FrameLayout(this);
        canvasHost.SetBackgroundColor(Color.Rgb(238, 244, 250));
        cropView = new CropCanvasView(this);
        canvasHost.AddView(cropView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        loadingBar = new ProgressBar(this) { Indeterminate = true };
        loadingBar.IndeterminateDrawable?.SetColorFilter(UiKit.Accent, PorterDuff.Mode.SrcIn);
        var barLp = new FrameLayout.LayoutParams(
            UiKit.Dp(this, 44), UiKit.Dp(this, 44), GravityFlags.Center);
        canvasHost.AddView(loadingBar, barLp);

        root.AddView(canvasHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        // 提示文案
        hintOrError = UiKit.Text(this, LanguageManager.T("拖动调整位置，双指缩放选择范围"),
            land ? 10f : 11f, UiKit.TextMuted);
        hintOrError.Gravity = GravityFlags.Center;
        var hintLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        hintLp.TopMargin = UiKit.Dp(this, land ? 5 : 8);
        hintLp.BottomMargin = UiKit.Dp(this, land ? 4 : 6);
        root.AddView(hintOrError, hintLp);

        // 比例切换按钮
        chipRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        chipRow.SetGravity(GravityFlags.Center);
        chipRow.SetPadding(UiKit.Dp(this, 14), 0, UiKit.Dp(this, 14), 0);
        var chipLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        chipLp.BottomMargin = UiKit.Dp(this, land ? 4 : 8);
        root.AddView(chipRow, chipLp);
        RenderChips();

        // 底部确定按钮
        confirmBtn = UiKit.PrimaryButton(this, LanguageManager.T("确定"), land ? 42f : 48f);
        confirmBtn.SetTextSize(Android.Util.ComplexUnitType.Sp, 13f);
        confirmBtn.Click += async (s, e) => await ConfirmCropAsync();
        var btnLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, land ? 42 : 48));
        int sideMargin = land ? UiKit.Dp(this, 140) : UiKit.Dp(this, 20);
        btnLp.LeftMargin = sideMargin;
        btnLp.RightMargin = sideMargin;
        btnLp.BottomMargin = UiKit.Dp(this, land ? 8 : 12);
        btnLp.TopMargin = UiKit.Dp(this, 4);
        root.AddView(confirmBtn, btnLp);

        SetContentView(root);
    }

    void RenderChips()
    {
        chipRow.RemoveAllViews();
        (string mode, string label)[] items =
        {
            ("screen", LanguageManager.T("屏幕比例")),
            ("square", LanguageManager.T("方形 1:1")),
            ("original", LanguageManager.T("原图比例"))
        };

        for (int i = 0; i < items.Length; i++)
        {
            var (mode, label) = items[i];
            bool selected = mode == ratioMode;
            var chip = UiKit.Text(this, label, 11f,
                selected ? UiKit.AccentDeep : UiKit.TextGray, true);
            chip.Gravity = GravityFlags.Center;
            chip.SetSingleLine(true);
            chip.Background = UiKit.RoundRect(this,
                selected ? UiKit.AccentSoft : Color.White,
                12f, selected ? UiKit.AccentBorder : UiKit.Stroke, 1f);

            var lp = new LinearLayout.LayoutParams(
                0, UiKit.Dp(this, UiKit.IsLandscape(this) ? 34 : 38), 1f);
            if (i > 0) lp.LeftMargin = UiKit.Dp(this, 8);
            string capturedMode = mode;
            chip.Click += (s, e) =>
            {
                if (saving || cropView == null) return;
                ApplyRatioMode(capturedMode, true);
            };
            chipRow.AddView(chip, lp);
        }
    }

    float CurrentTargetAspect()
    {
        if (ratioMode == "square") return 1f;
        if (ratioMode == "original")
        {
            if (sourceBitmap != null && !sourceBitmap.IsRecycled && sourceBitmap.Height > 0)
                return sourceBitmap.Width / (float)sourceBitmap.Height;
            return 9f / 16f;
        }

        UiKit.RealScreenSize(this, out var sw, out var sh);
        return sh > 0 ? sw / (float)sh : 9f / 16f;
    }

    void ApplyRatioMode(string mode, bool resetTransform)
    {
        ratioMode = mode;
        RenderChips();
        if (cropView != null)
            cropView.SetAspectRatio(CurrentTargetAspect(), resetTransform);
    }

    void LoadSourceImage()
    {
        string uriString = Intent?.GetStringExtra(ExtraUri);
        if (string.IsNullOrEmpty(uriString))
            uriString = pendingSourceUriString;

        if (string.IsNullOrEmpty(uriString))
        {
            ShowLoadFailed();
            return;
        }

        var sourceUri = Uri.Parse(uriString);
        Task.Run(() =>
        {
            Bitmap decoded = null;
            Bitmap rotated = null;
            try
            {
                decoded = ThemeManager.DecodeBounded(this, sourceUri, 2600);
                if (decoded != null)
                    rotated = ThemeManager.ApplyExifRotation(this, sourceUri, decoded);
            }
            catch { }

            RunOnUiThread(() =>
            {
                if (IsFinishing || IsDestroyed)
                {
                    try { if (rotated != null && !rotated.IsRecycled) rotated.Recycle(); } catch { }
                    return;
                }

                if (rotated == null || rotated.IsRecycled)
                {
                    ShowLoadFailed();
                    return;
                }

                sourceBitmap = rotated;
                loadingBar.Visibility = ViewStates.Gone;
                hintOrError.Text = LanguageManager.T("拖动调整位置，双指缩放选择范围");
                ApplyRatioMode("screen", true);
            });
        });
    }

    void ShowLoadFailed()
    {
        try
        {
            loadingBar.Visibility = ViewStates.Gone;
            hintOrError.Text = LanguageManager.T("导入背景图片失败");
            confirmBtn.Enabled = false;
            confirmBtn.Alpha = 0.5f;
        }
        catch { }
    }

    async Task ConfirmCropAsync()
    {
        if (saving || cropView == null || sourceBitmap == null || sourceBitmap.IsRecycled)
            return;

        if (!cropView.TryGetCropSourceRect(out int left, out int top, out int width, out int height))
        {
            ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
            return;
        }

        saving = true;
        confirmBtn.Enabled = false;
        confirmBtn.Alpha = 0.6f;
        confirmBtn.Text = LanguageManager.T("确定");

        bool ok = await Task.Run(() =>
        {
            Bitmap cropped = null;
            try
            {
                cropped = Bitmap.CreateBitmap(sourceBitmap, left, top, width, height);
                if (cropped == null)
                    return false;
                return ThemeManager.SaveCroppedCustomBackground(this, cropped);
            }
            catch
            {
                return false;
            }
            finally
            {
                try
                {
                    if (cropped != null && !cropped.IsRecycled)
                        cropped.Recycle();
                }
                catch { }
            }
        });

        if (IsFinishing || IsDestroyed)
            return;

        if (ok)
        {
            SetResult(Result.Ok);
            Finish();
        }
        else
        {
            saving = false;
            confirmBtn.Enabled = true;
            confirmBtn.Alpha = 1f;
            ToastNotifyTool.Notify(LanguageManager.T("导入背景图片失败"));
        }
    }

    public override void OnBackPressed()
    {
        if (saving) return;
        SetResult(Result.Canceled);
        base.OnBackPressed();
    }

    protected override void OnDestroy()
    {
        try
        {
            if (sourceBitmap != null && !sourceBitmap.IsRecycled)
                sourceBitmap.Recycle();
        }
        catch { }
        sourceBitmap = null;
        base.OnDestroy();
    }

    sealed class CropCanvasView : View
    {
        readonly Context context;
        Bitmap bitmap;
        float cropAspect = 9f / 16f;
        readonly RectF frame = new RectF();

        float scale = 1f;
        float baseScale = 1f;
        float tx;
        float ty;

        bool pinching;
        int activePointerId = -1;
        float lastFocusX;
        float lastFocusY;
        float lastDist;

        readonly Paint bitmapPaint = new Paint(PaintFlags.FilterBitmap | PaintFlags.Dither | PaintFlags.AntiAlias);
        readonly Paint dimPaint = new Paint(PaintFlags.AntiAlias);
        readonly Paint borderPaint = new Paint(PaintFlags.AntiAlias);
        readonly Paint gridPaint = new Paint(PaintFlags.AntiAlias);
        readonly Paint cornerPaint = new Paint(PaintFlags.AntiAlias);
        readonly Paint bgPaint = new Paint(PaintFlags.AntiAlias);

        public CropCanvasView(Context context) : base(context)
        {
            this.context = context;
            Focusable = true;
            Clickable = true;

            bgPaint.SetStyle(Paint.Style.Fill);
            bgPaint.SetColor(Color.Rgb(238, 244, 250));

            dimPaint.SetStyle(Paint.Style.Fill);
            dimPaint.SetColor(Color.Argb(145, 15, 23, 32));

            borderPaint.SetStyle(Paint.Style.Stroke);
            borderPaint.StrokeWidth = Dp(2f);
            borderPaint.SetColor(Color.White);

            gridPaint.SetStyle(Paint.Style.Stroke);
            gridPaint.StrokeWidth = Math.Max(1f, Dp(0.8f));
            gridPaint.SetColor(Color.Argb(80, 255, 255, 255));

            cornerPaint.SetStyle(Paint.Style.Stroke);
            cornerPaint.StrokeWidth = Dp(3.2f);
            cornerPaint.StrokeCap = Paint.Cap.Square;
            cornerPaint.SetColor(UiKit.Accent);
        }

        float Dp(float dp) => dp * Resources.DisplayMetrics.Density;

        public void SetAspectRatio(float aspect, bool resetTransform)
        {
            if (aspect > 0.02f)
                cropAspect = aspect;
            RecomputeFrame(resetTransform);
            Invalidate();
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            RecomputeFrame(true);
        }

        void RecomputeFrame(bool resetTransform)
        {
            int w = Width, h = Height;
            if (w <= 0 || h <= 0)
                return;

            float mx = Dp(24f);
            float my = Dp(14f);
            float availW = Math.Max(Dp(40f), w - mx * 2f);
            float availH = Math.Max(Dp(40f), h - my * 2f);

            float ratio = cropAspect > 0.02f ? cropAspect : (w / (float)h);
            float fw = availW;
            float fh = fw / ratio;
            if (fh > availH)
            {
                fh = availH;
                fw = fh * ratio;
            }

            float left = (w - fw) * 0.5f;
            float top = (h - fh) * 0.5f;
            frame.Set(left, top, left + fw, top + fh);

            if (bitmap != null && !bitmap.IsRecycled && bitmap.Width > 0 && bitmap.Height > 0)
            {
                baseScale = Math.Max(fw / bitmap.Width, fh / bitmap.Height);
                if (resetTransform || scale < baseScale)
                {
                    scale = baseScale;
                    tx = frame.CenterX() - bitmap.Width * scale * 0.5f;
                    ty = frame.CenterY() - bitmap.Height * scale * 0.5f;
                }
                ClampTransform();
            }
        }

        void ClampTransform()
        {
            if (bitmap == null || bitmap.IsRecycled || bitmap.Width <= 0 || bitmap.Height <= 0)
                return;

            if (scale < baseScale) scale = baseScale;
            float imgW = bitmap.Width * scale;
            float imgH = bitmap.Height * scale;

            // 图片始终完整覆盖裁剪框，不留白边
            if (tx > frame.Left)
                tx = frame.Left;
            if (tx + imgW < frame.Right)
                tx = frame.Right - imgW;
            if (ty > frame.Top)
                ty = frame.Top;
            if (ty + imgH < frame.Bottom)
                ty = frame.Bottom - imgH;
        }

        public override bool OnTouchEvent(MotionEvent e)
        {
            if (e == null || bitmap == null || bitmap.IsRecycled)
                return false;

            int action = (int)e.Action & 0xff;
            int actionIndex = ((int)e.Action >> 8) & 0xff;

            switch ((MotionEventActions)action)
            {
                case MotionEventActions.Down:
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    pinching = false;
                    activePointerId = e.GetPointerId(0);
                    lastFocusX = e.GetX(0);
                    lastFocusY = e.GetY(0);
                    return true;

                case MotionEventActions.PointerDown:
                    if (e.PointerCount >= 2)
                    {
                        pinching = true;
                        float x0 = e.GetX(0), y0 = e.GetY(0);
                        float x1 = e.GetX(1), y1 = e.GetY(1);
                        lastFocusX = (x0 + x1) * 0.5f;
                        lastFocusY = (y0 + y1) * 0.5f;
                        lastDist = (float)Math.Sqrt((x0 - x1) * (x0 - x1) + (y0 - y1) * (y0 - y1));
                    }
                    return true;

                case MotionEventActions.Move:
                    if (pinching && e.PointerCount >= 2)
                    {
                        float x0 = e.GetX(0), y0 = e.GetY(0);
                        float x1 = e.GetX(1), y1 = e.GetY(1);
                        float midX = (x0 + x1) * 0.5f;
                        float midY = (y0 + y1) * 0.5f;
                        float dist = (float)Math.Sqrt((x0 - x1) * (x0 - x1) + (y0 - y1) * (y0 - y1));

                        tx += midX - lastFocusX;
                        ty += midY - lastFocusY;

                        if (lastDist > 8f && dist > 8f)
                        {
                            float factor = dist / lastDist;
                            float newScale = scale * factor;
                            float minScale = baseScale;
                            float maxScale = baseScale * 8f;
                            if (newScale < minScale) newScale = minScale;
                            if (newScale > maxScale) newScale = maxScale;
                            float applied = newScale / scale;
                            scale = newScale;
                            tx = midX - (midX - tx) * applied;
                            ty = midY - (midY - ty) * applied;
                        }

                        lastFocusX = midX;
                        lastFocusY = midY;
                        lastDist = dist;
                    }
                    else if (!pinching)
                    {
                        int idx = activePointerId >= 0 ? e.FindPointerIndex(activePointerId) : 0;
                        if (idx < 0 || idx >= e.PointerCount) idx = 0;
                        float cx = e.GetX(idx), cy = e.GetY(idx);
                        tx += cx - lastFocusX;
                        ty += cy - lastFocusY;
                        lastFocusX = cx;
                        lastFocusY = cy;
                    }
                    ClampTransform();
                    Invalidate();
                    return true;

                case MotionEventActions.PointerUp:
                    if (e.PointerCount <= 2)
                        pinching = false;
                    // 抬起一根手指后重新锚定剩余手指，避免画面跳动
                    int remainIdx = actionIndex == 0 ? 1 : 0;
                    if (remainIdx < e.PointerCount)
                    {
                        activePointerId = e.GetPointerId(remainIdx);
                        lastFocusX = e.GetX(remainIdx);
                        lastFocusY = e.GetY(remainIdx);
                    }
                    else
                    {
                        activePointerId = -1;
                    }
                    return true;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    pinching = false;
                    activePointerId = -1;
                    Parent?.RequestDisallowInterceptTouchEvent(false);
                    return true;
            }

            return base.OnTouchEvent(e);
        }

        public bool TryGetCropSourceRect(out int left, out int top, out int width, out int height)
        {
            left = top = width = height = 0;
            if (bitmap == null || bitmap.IsRecycled || scale <= 0f || frame.Width() <= 0f || frame.Height() <= 0f)
                return false;

            float srcLeft = Math.Max(0f, (frame.Left - tx) / scale);
            float srcTop = Math.Max(0f, (frame.Top - ty) / scale);
            float srcRight = Math.Min(bitmap.Width, (frame.Right - tx) / scale);
            float srcBottom = Math.Min(bitmap.Height, (frame.Bottom - ty) / scale);

            left = (int)Math.Floor(srcLeft);
            top = (int)Math.Floor(srcTop);
            left = Math.Max(0, Math.Min(left, bitmap.Width - 1));
            top = Math.Max(0, Math.Min(top, bitmap.Height - 1));

            width = (int)Math.Round(srcRight - left);
            height = (int)Math.Round(srcBottom - top);
            width = Math.Max(1, Math.Min(width, bitmap.Width - left));
            height = Math.Max(1, Math.Min(height, bitmap.Height - top));
            return true;
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (canvas == null)
                return;

            int w = Width, h = Height;
            canvas.DrawRect(0, 0, w, h, bgPaint);
            if (bitmap == null || bitmap.IsRecycled || frame.Width() <= 0f)
                return;

            var dst = new RectF(tx, ty, tx + bitmap.Width * scale, ty + bitmap.Height * scale);
            canvas.DrawBitmap(bitmap, null, dst, bitmapPaint);

            // 裁剪框外的暗色遮罩
            canvas.DrawRect(0, 0, w, frame.Top, dimPaint);
            canvas.DrawRect(0, frame.Bottom, w, h, dimPaint);
            canvas.DrawRect(0, frame.Top, frame.Left, frame.Bottom, dimPaint);
            canvas.DrawRect(frame.Right, frame.Top, w, frame.Bottom, dimPaint);

            // 九宫格参考线
            float oneThirdX = frame.Width() / 3f;
            float oneThirdY = frame.Height() / 3f;
            canvas.DrawLine(frame.Left + oneThirdX, frame.Top, frame.Left + oneThirdX, frame.Bottom, gridPaint);
            canvas.DrawLine(frame.Left + oneThirdX * 2f, frame.Top, frame.Left + oneThirdX * 2f, frame.Bottom, gridPaint);
            canvas.DrawLine(frame.Left, frame.Top + oneThirdY, frame.Right, frame.Top + oneThirdY, gridPaint);
            canvas.DrawLine(frame.Left, frame.Top + oneThirdY * 2f, frame.Right, frame.Top + oneThirdY * 2f, gridPaint);

            // 白色外框 + 强调色四角括线
            canvas.DrawRect(frame.Left, frame.Top, frame.Right, frame.Bottom, borderPaint);

            float corner = Math.Min(frame.Width(), frame.Height()) * 0.12f;
            // 左上
            canvas.DrawLine(frame.Left, frame.Top, frame.Left + corner, frame.Top, cornerPaint);
            canvas.DrawLine(frame.Left, frame.Top, frame.Left, frame.Top + corner, cornerPaint);
            // 右上
            canvas.DrawLine(frame.Right - corner, frame.Top, frame.Right, frame.Top, cornerPaint);
            canvas.DrawLine(frame.Right, frame.Top, frame.Right, frame.Top + corner, cornerPaint);
            // 左下
            canvas.DrawLine(frame.Left, frame.Bottom, frame.Left + corner, frame.Bottom, cornerPaint);
            canvas.DrawLine(frame.Left, frame.Bottom - corner, frame.Left, frame.Bottom, cornerPaint);
            // 右下
            canvas.DrawLine(frame.Right - corner, frame.Bottom, frame.Right, frame.Bottom, cornerPaint);
            canvas.DrawLine(frame.Right, frame.Bottom - corner, frame.Right, frame.Bottom, cornerPaint);
        }
    }
}
