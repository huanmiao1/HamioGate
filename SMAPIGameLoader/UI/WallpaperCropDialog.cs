using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Net;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Path = System.IO.Path;
using ComplexUnitType = Android.Util.ComplexUnitType;
using Android.Views;
using Android.Widget;
using Uri = Android.Net.Uri;

namespace SMAPIGameLoader.UI;

internal static class AppCrashLogger
{
    static int installed;
    static readonly object fileLock = new object();

    public static void EnsureInstalled(Context context)
    {
        try
        {
            if (System.Threading.Interlocked.Exchange(ref installed, 1) != 0) return;
            AndroidEnvironment.UnhandledExceptionRaiser += (s, e) =>
            {
                try
                {
                    Write(context, "last_crash.txt", "AndroidUnhandled", e.Exception);
                    Android.Util.Log.Error("HamioGateCrash", "Unhandled: " + (e.Exception?.ToString() ?? "null"));
                }
                catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    var ex = e.ExceptionObject as Exception;
                    Write(context, "last_crash.txt", "DomainUnhandled", ex);
                    Android.Util.Log.Error("HamioGateCrash", "Domain: " + (ex?.ToString() ?? e.ExceptionObject?.ToString() ?? "null"));
                }
                catch { }
            };
        }
        catch { }
    }

    public static void LogCaught(Context context, string scene, Exception ex)
    {
        try
        {
            if (context == null || ex == null) return;
            Android.Util.Log.Error("HamioGateCrop", scene + ": " + ex);
            Write(context, "last_crop_error.txt", scene, ex);
        }
        catch { }
    }

    static void Write(Context context, string fileName, string scene, Exception ex)
    {
        try
        {
            if (context?.FilesDir == null) return;
            string dir = Path.Combine(context.FilesDir.AbsolutePath, "crash_logs");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + scene + "]\n" + (ex?.ToString() ?? "null") + "\n";
            lock (fileLock)
            {
                File.WriteAllText(Path.Combine(dir, fileName), text);
            }
        }
        catch { }
    }
}

internal static class WallpaperCropDialog
{
    public static bool Show(Activity activity, Uri sourceUri, Action onImported, Action onFallbackToDirectImport)
    {
        try
        {
            if (activity == null || sourceUri == null) return false;
            AppCrashLogger.EnsureInstalled(activity);

            var dialog = new Dialog(activity);
            dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
            dialog.SetCancelable(true);

            var rootFrame = new FrameLayout(activity);
            rootFrame.SetPadding(Dp(activity, 14f), Dp(activity, UiKit.IsLandscape(activity) ? 12f : UiKit.StatusBarHeight(activity) / Math.Max(1f, activity.Resources.DisplayMetrics.Density) + 10f), Dp(activity, 14f), Dp(activity, 14f));

            var card = new LinearLayout(activity);
            card.Orientation = Orientation.Vertical;
            card.SetGravity(GravityFlags.CenterHorizontal);
            int cardBg = Color.Argb(252, 250, 253, 255);
            card.Background = RoundedBox(cardBg, UiKit.Dp(activity, 24f), true);
            rootFrame.AddView(card, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent, GravityFlags.Center));

            // 顶栏：取消 / 标题 / 重置
            var topBar = new LinearLayout(activity);
            topBar.Orientation = Orientation.Horizontal;
            topBar.SetGravity(GravityFlags.CenterVertical);
            bool isLand = UiKit.IsLandscape(activity);
            topBar.SetPadding(Dp(activity, 14f), Dp(activity, isLand ? 4f : 8f), Dp(activity, 14f), 0);
            card.AddView(topBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, isLand ? 42f : 52f)));

            var cancelBtn = MakeBtn(activity, LanguageManager.T("取消"), UiKit.TextMuted, Color.Rgb(243, 248, 252), 14f);
            cancelBtn.Gravity = GravityFlags.Center;
            var cancelLp = new LinearLayout.LayoutParams(Dp(activity, 78f), Dp(activity, 38f));
            cancelLp.RightMargin = Dp(activity, 4f);
            topBar.AddView(cancelBtn, cancelLp);

            var titleView = UiKit.Text(activity, LanguageManager.T("裁剪壁纸"), 17f, UiKit.TextMain, true);
            titleView.Gravity = GravityFlags.Center;
            titleView.SetMaxLines(1);
            topBar.AddView(titleView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            var resetBtn = MakeBtn(activity, LanguageManager.T("重置"), UiKit.AccentDeep, UiKit.AccentSoft, 14f);
            resetBtn.Gravity = GravityFlags.Center;
            var resetLp = new LinearLayout.LayoutParams(Dp(activity, 78f), Dp(activity, 38f));
            resetLp.LeftMargin = Dp(activity, 4f);
            topBar.AddView(resetBtn, resetLp);

            // 中间画布区
            var stage = new FrameLayout(activity);
            var cropView = new WallpaperCropCanvasView(activity);
            stage.AddView(cropView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

            var loadingBar = new ProgressBar(activity) { Indeterminate = true };
            loadingBar.IndeterminateDrawable?.SetColorFilter(UiKit.Accent, PorterDuff.Mode.SrcIn);
            stage.AddView(loadingBar, new FrameLayout.LayoutParams(Dp(activity, 44f), Dp(activity, 44f), GravityFlags.Center));

            var loadFailedText = UiKit.Text(activity, LanguageManager.T("导入背景图片失败"), 14f, UiKit.TextMuted, false);
            loadFailedText.Gravity = GravityFlags.Center;
            loadFailedText.Visibility = ViewStates.Gone;
            var lfLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
            stage.AddView(loadFailedText, lfLp);

            card.AddView(stage, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

            // 比例 chips
            var chipsRow = new LinearLayout(activity);
            chipsRow.Orientation = Orientation.Horizontal;
            chipsRow.SetGravity(GravityFlags.Center);
            chipsRow.SetPadding(Dp(activity, 12f), Dp(activity, 10f), Dp(activity, 12f), 0);

            string ratioMode = "screen";
            bool saving = false;
            void RenderChips()
            {
                try
                {
                    chipsRow.RemoveAllViews();
                    string[] modes = { "screen", "square", "original" };
                    string[] labels = { LanguageManager.T("屏幕比例"), LanguageManager.T("方形 1:1"), LanguageManager.T("原图比例") };
                    for (int i = 0; i < modes.Length; i++)
                    {
                        string mode = modes[i];
                        bool selected = ratioMode == mode;
                        var chip = MakeBtn(activity, labels[i], selected ? Color.White : UiKit.TextMuted, selected ? UiKit.Accent : Color.Rgb(242, 247, 252), 13f);
                        chip.Gravity = GravityFlags.Center;
                        chip.Enabled = cropView.HasBitmap && !saving;
                        chip.Alpha = chip.Enabled ? 1f : 0.55f;
                        var lp = new LinearLayout.LayoutParams(0, Dp(activity, 38f), 1f);
                        if (i > 0) lp.LeftMargin = Dp(activity, 8f);
                        chipsRow.AddView(chip, lp);
                        chip.Click += (s, e) =>
                        {
                            try
                            {
                                if (saving || !cropView.HasBitmap) return;
                                ratioMode = mode;
                                cropView.SetRatioMode(ratioMode);
                                RenderChips();
                            }
                            catch (Exception ex) { AppCrashLogger.LogCaught(activity, "CropRatioChip", ex); }
                        };
                    }
                }
                catch (Exception ex) { AppCrashLogger.LogCaught(activity, "RenderCropChips", ex); }
            }

            if (!isLand)
            {
                card.AddView(chipsRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, 56f)));

                var hintView = UiKit.Text(activity, LanguageManager.T("拖动调整位置，双指缩放选择范围"), 12.5f, UiKit.TextMuted, false);
                hintView.Gravity = GravityFlags.Center;
                card.AddView(hintView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, 28f)));
            }

            // 底部操作栏：横屏把比例选择与确定合并到同一行，给画布留出足够高度
            var bottomBar = new LinearLayout(activity);
            bottomBar.Orientation = Orientation.Horizontal;
            bottomBar.SetGravity(GravityFlags.CenterVertical);
            bottomBar.SetPadding(Dp(activity, 16f), Dp(activity, isLand ? 4f : 6f), Dp(activity, 16f), Dp(activity, isLand ? 10f : 16f));
            var confirmBtn = UiKit.PrimaryButton(activity, LanguageManager.T("确定"), 44f);
            confirmBtn.Enabled = false;
            confirmBtn.Alpha = 0.55f;
            if (isLand)
            {
                chipsRow.SetPadding(0, 0, Dp(activity, 8f), 0);
                bottomBar.AddView(chipsRow, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                bottomBar.AddView(confirmBtn, new LinearLayout.LayoutParams(Dp(activity, 116f), Dp(activity, 42f)));
                card.AddView(bottomBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, 58f)));
            }
            else
            {
                bottomBar.AddView(confirmBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, 44f)));
                card.AddView(bottomBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, 68f)));
            }

            dialog.SetContentView(rootFrame);
            dialog.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
            dialog.Window?.SetDimAmount(0.42f);
            dialog.Window?.SetGravity(GravityFlags.Center);
            dialog.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);

            Bitmap sourceBitmap = null;
            bool closed = false;
            bool fallbackDispatched = false;

            void CleanupSource()
            {
                try
                {
                    try { cropView.ClearBitmap(); } catch { }
                    var bmp = sourceBitmap;
                    sourceBitmap = null;
                    if (bmp != null && !bmp.IsRecycled) bmp.Recycle();
                }
                catch { }
            }

            void SafeDismiss()
            {
                if (closed) return;
                closed = true;
                CleanupSource();
                try { dialog.Dismiss(); } catch { }
            }

            void DispatchFallback(Exception cause)
            {
                if (fallbackDispatched || closed) return;
                fallbackDispatched = true;
                if (cause != null) AppCrashLogger.LogCaught(activity, "CropLoadFallback", cause);
                SafeDismiss();
                try { onFallbackToDirectImport?.Invoke(); } catch (Exception ex) { AppCrashLogger.LogCaught(activity, "CropFallbackImport", ex); }
            }

            dialog.DismissEvent += (s, e) =>
            {
                if (closed) return;
                closed = true;
                CleanupSource();
            };

            cancelBtn.Click += (s, e) => { try { SafeDismiss(); } catch { } };
            resetBtn.Click += (s, e) => { try { cropView.ResetTransform(); } catch (Exception ex) { AppCrashLogger.LogCaught(activity, "CropReset", ex); } };

            confirmBtn.Click += (s, e) =>
            {
                try
                {
                    if (closed || sourceBitmap == null || sourceBitmap.IsRecycled || !cropView.TryGetCropSourceRect(out int l, out int t, out int w, out int h))
                    {
                        Toast.MakeText(activity, LanguageManager.T("导入背景图片失败"), ToastLength.Short)?.Show();
                        return;
                    }

                    // 独立拷贝出裁剪区域（子位图，绝不回收源图，避免共享像素崩溃），随后在后台压缩保存。
                    Bitmap cropped = null;
                    try
                    {
                        cropped = Bitmap.CreateBitmap(sourceBitmap, l, t, w, h);
                    }
                    catch (Exception exCreate)
                    {
                        AppCrashLogger.LogCaught(activity, "CreateCropSubBitmap", exCreate);
                        Toast.MakeText(activity, LanguageManager.T("导入背景图片失败"), ToastLength.Short)?.Show();
                        return;
                    }
                    if (cropped == null)
                    {
                        Toast.MakeText(activity, LanguageManager.T("导入背景图片失败"), ToastLength.Short)?.Show();
                        return;
                    }

                    saving = true;
                    dialog.SetCancelable(false);
                    confirmBtn.Enabled = false;
                    confirmBtn.Alpha = 0.55f;
                    cancelBtn.Enabled = false;
                    RenderChips();

                    var ctx = activity.ApplicationContext ?? activity;
                    _ = Task.Run(() =>
                    {
                        byte[] pngBytes = null;
                        Exception error = null;
                        try
                        {
                            using (var ms = new MemoryStream())
                            {
                                cropped.Compress(Bitmap.CompressFormat.Png, 100, ms);
                                pngBytes = ms.ToArray();
                            }
                        }
                        catch (Exception ex) { error = ex; }
                        finally
                        {
                            try { if (!cropped.IsRecycled) cropped.Recycle(); } catch { }
                        }

                        try
                        {
                            activity.RunOnUiThread(() =>
                            {
                                try
                                {
                                    saving = false;
                                    bool ok = false;
                                    if (pngBytes != null && pngBytes.Length > 0 && !closed)
                                    {
                                        try { ok = ThemeManager.SaveCroppedPngBytes(ctx, pngBytes); }
                                        catch (Exception exSave) { AppCrashLogger.LogCaught(activity, "SaveCroppedPngUi", exSave); }
                                    }

                                    try { dialog.SetCancelable(true); } catch { }
                                    try { cancelBtn.Enabled = true; } catch { }

                                    if (ok && !closed)
                                    {
                                        SafeDismiss();
                                        try { onImported?.Invoke(); } catch (Exception ex) { AppCrashLogger.LogCaught(activity, "AfterWallpaperImport", ex); }
                                    }
                                    else if (!closed)
                                    {
                                        if (error != null) AppCrashLogger.LogCaught(activity, "CompressCropPng", error);
                                        Toast.MakeText(activity, LanguageManager.T("导入背景图片失败"), ToastLength.Short)?.Show();
                                        try { confirmBtn.Enabled = true; confirmBtn.Alpha = 1f; } catch { }
                                        RenderChips();
                                    }
                                }
                                catch (Exception exUi) { AppCrashLogger.LogCaught(activity, "AfterCropSaveUi", exUi); }
                            });
                        }
                        catch (Exception exPost) { AppCrashLogger.LogCaught(activity, "PostCropResult", exPost); }
                    });
                }
                catch (Exception ex) { AppCrashLogger.LogCaught(activity, "ConfirmCropClick", ex); }
            };

            dialog.Show();
            dialog.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            dialog.Window?.SetGravity(GravityFlags.Center);

            RenderChips();

            _ = Task.Run(() =>
            {
                Bitmap decoded = null;
                Exception loadErr = null;
                try
                {
                    decoded = DecodeSourceForCrop(activity, sourceUri, 2200);
                    if (decoded != null)
                        decoded = ThemeManager.ApplyExifRotation(activity, sourceUri, decoded);
                }
                catch (Exception ex)
                {
                    loadErr = ex;
                    decoded = null;
                }

                try
                {
                    activity.RunOnUiThread(() =>
                    {
                        try
                        {
                            if (closed) { return; }
                            if (decoded == null)
                            {
                                loadingBar.Visibility = ViewStates.Gone;
                                DispatchFallback(loadErr);
                                return;
                            }
                            sourceBitmap = decoded;
                            loadingBar.Visibility = ViewStates.Gone;
                            cropView.SetBitmap(decoded);
                            cropView.SetRatioMode(ratioMode);
                            loadFailedText.Visibility = ViewStates.Gone;
                            confirmBtn.Enabled = true;
                            confirmBtn.Alpha = 1f;
                            RenderChips();
                        }
                        catch (Exception exUi)
                        {
                            loadingBar.Visibility = ViewStates.Gone;
                            DispatchFallback(exUi);
                        }
                    });
                }
                catch (Exception exPost) { AppCrashLogger.LogCaught(activity, "PostCropLoadResult", exPost); }
            });

            return true;
        }
        catch (Exception ex)
        {
            AppCrashLogger.LogCaught(activity, "WallpaperCropDialog.Show", ex);
            return false;
        }
    }

    internal static Bitmap DecodeSourceForCrop(Context context, Uri uri, int maxSide)
    {
        if (context == null || uri == null) return null;
        Bitmap decoded = null;
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            using (var s1 = context.ContentResolver?.OpenInputStream(uri))
            {
                if (s1 == null) return null;
                BitmapFactory.DecodeStream(s1, null, bounds);
            }

            int sample = 1;
            int w = Math.Max(1, bounds.OutWidth);
            int h = Math.Max(1, bounds.OutHeight);
            while (w / (sample * 2) >= maxSide || h / (sample * 2) >= maxSide ||
                   (long)(w / (sample * 2)) * (h / (sample * 2)) > 9000000L)
                sample *= 2;

            var opts = new BitmapFactory.Options
            {
                InSampleSize = sample,
                InPreferredConfig = Bitmap.Config.Argb8888
            };

            using (var s2 = context.ContentResolver?.OpenInputStream(uri))
            {
                if (s2 == null) return null;
                decoded = BitmapFactory.DecodeStream(s2, null, opts);
            }
            return decoded;
        }
        catch (Exception ex)
        {
            AppCrashLogger.LogCaught(context, "DecodeSourceForCrop", ex);
            try { if (decoded != null && !decoded.IsRecycled) decoded.Recycle(); } catch { }
            return null;
        }
    }

    static int Dp(Context c, float v) => UiKit.Dp(c, v);

    static TextView MakeBtn(Context c, string text, Color fg, Color bg, float sp)
    {
        var tv = UiKit.TextButton(c, text, fg);
        tv.SetTextSize(ComplexUnitType.Sp, sp);
        tv.TextAlignment = TextAlignment.Center;
        tv.Background = UiKit.RoundRect(c, bg, 12f, null);
        return tv;
    }

    static GradientDrawable RoundedBox(int bg, int radius, bool stroke)
    {
        var d = new GradientDrawable();
        d.SetColor(bg);
        d.SetCornerRadius(radius);
        if (stroke && UiKit.ShowStrokes)
            d.SetStroke(Math.Max(1, radius / 12), UiKit.AccentBorder);
        else
            d.SetStroke(0, Color.Transparent);
        return d;
    }
}

internal sealed class WallpaperCropCanvasView : View
{
    readonly float density;
    Bitmap bitmap;
    string ratioMode = "screen";

    float frameLeft, frameTop, frameW, frameH;
    float baseScale = 1f, scale = 1f, offsetX, offsetY;
    float maxScale = 8f;
    readonly Paint bgPaint = new Paint();
    readonly Paint maskPaint = new Paint();
    readonly Paint linePaint = new Paint(PaintFlags.AntiAlias);
    readonly Paint borderPaint = new Paint(PaintFlags.AntiAlias);
    readonly Matrix drawMatrix = new Matrix();
    readonly Matrix inverseMatrix = new Matrix();
    readonly float[] mappedPts = new float[8];
    readonly float[] srcPts = new float[8];

    bool dragging;
    bool pinching;
    float lastX, lastY, lastSpan;
    bool initializedFit;

    public bool HasBitmap => bitmap != null && !bitmap.IsRecycled;

    public WallpaperCropCanvasView(Context context) : base(context)
    {
        density = context.Resources.DisplayMetrics.Density;
        SetWillNotDraw(false);
        bgPaint.SetStyle(Paint.Style.Fill);
        bgPaint.Color = Color.Rgb(236, 243, 250);
        maskPaint.SetStyle(Paint.Style.Fill);
        maskPaint.Color = Color.Argb(150, 14, 28, 42);
        linePaint.SetStyle(Paint.Style.Stroke);
        linePaint.StrokeWidth = Math.Max(1f, density);
        linePaint.Color = Color.Argb(95, 255, 255, 255);
        borderPaint.SetStyle(Paint.Style.Stroke);
        borderPaint.StrokeWidth = Math.Max(2f, 2f * density);
        borderPaint.Color = Color.White;
    }

    public void SetBitmap(Bitmap bmp)
    {
        try
        {
            bitmap = bmp;
            initializedFit = false;
            ResetTransform();
            Invalidate();
        }
        catch (Exception ex) { AppCrashLogger.LogCaught(Context, "CropView.SetBitmap", ex); }
    }

    public void ClearBitmap()
    {
        try
        {
            bitmap = null;
            initializedFit = false;
            Invalidate();
        }
        catch { }
    }

    public void SetRatioMode(string mode)
    {
        try
        {
            ratioMode = string.IsNullOrEmpty(mode) ? "screen" : mode;
            if (!initializedFit || frameW <= 0f) ResetTransform();
            RecomputeFrame(false);
            ClampTransform();
            Invalidate();
        }
        catch (Exception ex) { AppCrashLogger.LogCaught(Context, "CropView.SetRatioMode", ex); }
    }

    public void ResetTransform()
    {
        try
        {
            RecomputeFrame(true);
            offsetX = 0f;
            offsetY = 0f;
            scale = baseScale;
            ClampTransform();
            Invalidate();
        }
        catch (Exception ex) { AppCrashLogger.LogCaught(Context, "CropView.ResetTransform", ex); }
    }

    float CurrentAspect()
    {
        if (ratioMode == "square") return 1f;
        if (ratioMode == "original")
        {
            if (HasBitmap && bitmap.Height > 0)
                return Math.Clamp(bitmap.Width / (float)bitmap.Height, 0.5f, 2.2f);
            return 1.5f;
        }
        float w = Math.Max(1f, Resources.DisplayMetrics.WidthPixels);
        float h = Math.Max(1f, Resources.DisplayMetrics.HeightPixels);
        return Math.Clamp(w / h, 0.42f, 2.3f);
    }

    void RecomputeFrame(bool forceInitial)
    {
        float w = Width, h = Height;
        if (w <= 0f || h <= 0f) return;
        float pad = 22f * density;
        float availW = Math.Max(16f, w - pad * 2f);
        float availH = Math.Max(16f, h - pad * 2f);
        float aspect = CurrentAspect();
        float fw = availW, fh = fw / aspect;
        if (fh > availH)
        {
            fh = availH;
            fw = fh * aspect;
        }
        frameLeft = (w - fw) / 2f;
        frameTop = (h - fh) / 2f;
        frameW = fw;
        frameH = fh;

        if (HasBitmap)
        {
            baseScale = Math.Max(frameW / bitmap.Width, frameH / bitmap.Height);
            if (!initializedFit || forceInitial)
            {
                scale = baseScale;
                offsetX = 0f;
                offsetY = 0f;
                initializedFit = true;
            }
            maxScale = baseScale * 8f;
        }
    }

    void ClampTransform()
    {
        if (!HasBitmap || frameW <= 0f || frameH <= 0f) return;
        scale = Math.Clamp(scale, baseScale, Math.Max(baseScale, maxScale));
        float drawW = bitmap.Width * scale;
        float drawH = bitmap.Height * scale;
        float cx = frameLeft + frameW / 2f + offsetX;
        float cy = frameTop + frameH / 2f + offsetY;
        float halfW = drawW / 2f, halfH = drawH / 2f;
        float minCx = frameLeft + frameW - halfW;
        float maxCx = frameLeft + halfW;
        float minCy = frameTop + frameH - halfH;
        float maxCy = frameTop + halfH;
        cx = minCx <= maxCx ? Math.Clamp(cx, minCx, maxCx) : frameLeft + frameW / 2f;
        cy = minCy <= maxCy ? Math.Clamp(cy, minCy, maxCy) : frameTop + frameH / 2f;
        offsetX = cx - (frameLeft + frameW / 2f);
        offsetY = cy - (frameTop + frameH / 2f);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        try
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            RecomputeFrame(!initializedFit);
            ClampTransform();
        }
        catch (Exception ex) { AppCrashLogger.LogCaught(Context, "CropView.OnSizeChanged", ex); }
    }

    public override bool OnTouchEvent(MotionEvent e)
    {
        try
        {
            if (!HasBitmap || frameW <= 0f || e == null) return true;
            int action = (int)e.ActionMasked;
            switch (action)
            {
                case (int)MotionEventActions.Down:
                    dragging = true;
                    pinching = false;
                    lastX = e.GetX();
                    lastY = e.GetY();
                    Parent?.RequestDisallowInterceptTouchEvent(true);
                    return true;
                case (int)MotionEventActions.PointerDown:
                    if (e.PointerCount >= 2)
                    {
                        pinching = true;
                        dragging = false;
                        lastSpan = SpanOf(e);
                        lastX = (e.GetX(0) + e.GetX(1)) / 2f;
                        lastY = (e.GetY(0) + e.GetY(1)) / 2f;
                    }
                    return true;
                case (int)MotionEventActions.Move:
                    if (e.PointerCount >= 2)
                    {
                        float span = SpanOf(e);
                        float mx = (e.GetX(0) + e.GetX(1)) / 2f;
                        float my = (e.GetY(0) + e.GetY(1)) / 2f;
                        if (pinching && lastSpan > 1f && span > 1f)
                        {
                            float ratio = span / lastSpan;
                            float oldScale = scale;
                            float newScale = Math.Clamp(scale * ratio, baseScale, Math.Max(baseScale, maxScale));
                            float applied = newScale / Math.Max(0.0001f, oldScale);
                            offsetX = mx - (mx - offsetX) * applied;
                            offsetY = my - (my - offsetY) * applied;
                            scale = newScale;
                        }
                        else
                        {
                            offsetX += mx - lastX;
                            offsetY += my - lastY;
                        }
                        lastSpan = span;
                        lastX = mx;
                        lastY = my;
                        pinching = true;
                        ClampTransform();
                        Invalidate();
                    }
                    else if (dragging)
                    {
                        float x = e.GetX(), y = e.GetY();
                        offsetX += x - lastX;
                        offsetY += y - lastY;
                        lastX = x;
                        lastY = y;
                        ClampTransform();
                        Invalidate();
                    }
                    return true;
                case (int)MotionEventActions.PointerUp:
                    if (e.PointerCount - 1 >= 1)
                    {
                        int idx = e.ActionIndex == 0 ? 1 : 0;
                        try
                        {
                            lastX = e.GetX(idx);
                            lastY = e.GetY(idx);
                        }
                        catch
                        {
                            lastX = frameLeft + frameW / 2f;
                            lastY = frameTop + frameH / 2f;
                        }
                        dragging = true;
                        pinching = false;
                    }
                    return true;
                case (int)MotionEventActions.Up:
                case (int)MotionEventActions.Cancel:
                    dragging = false;
                    pinching = false;
                    return true;
            }
            return true;
        }
        catch (Exception ex)
        {
            AppCrashLogger.LogCaught(Context, "CropView.OnTouchEvent", ex);
            dragging = false;
            pinching = false;
            return true;
        }
    }

    static float SpanOf(MotionEvent e)
    {
        try
        {
            if (e == null || e.PointerCount < 2) return 0f;
            float dx = e.GetX(0) - e.GetX(1);
            float dy = e.GetY(0) - e.GetY(1);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
        catch { return 0f; }
    }

    protected override void OnDraw(Canvas canvas)
    {
        int save = -1;
        try
        {
            if (canvas == null) return;
            save = canvas.Save();
            float w = Width, h = Height;
            canvas.DrawRect(0, 0, w, h, bgPaint);
            if (!HasBitmap || frameW <= 0f || frameH <= 0f)
                return;

            float drawW = bitmap.Width * scale;
            float drawH = bitmap.Height * scale;
            float cx = frameLeft + frameW / 2f + offsetX;
            float cy = frameTop + frameH / 2f + offsetY;
            drawMatrix.Reset();
            drawMatrix.PostScale(scale, scale);
            drawMatrix.PostTranslate(cx - drawW / 2f, cy - drawH / 2f);
            canvas.DrawBitmap(bitmap, drawMatrix, null);

            // 四周暗色遮罩，突出裁剪框
            canvas.DrawRect(0, 0, w, frameTop, maskPaint);
            canvas.DrawRect(0, frameTop + frameH, w, h, maskPaint);
            canvas.DrawRect(0, frameTop, frameLeft, frameTop + frameH, maskPaint);
            canvas.DrawRect(frameLeft + frameW, frameTop, w, frameTop + frameH, maskPaint);

            float thirdW = frameW / 3f, thirdH = frameH / 3f;
            canvas.DrawLine(frameLeft + thirdW, frameTop, frameLeft + thirdW, frameTop + frameH, linePaint);
            canvas.DrawLine(frameLeft + thirdW * 2f, frameTop, frameLeft + thirdW * 2f, frameTop + frameH, linePaint);
            canvas.DrawLine(frameLeft, frameTop + thirdH, frameLeft + frameW, frameTop + thirdH, linePaint);
            canvas.DrawLine(frameLeft, frameTop + thirdH * 2f, frameLeft + frameW, frameTop + thirdH * 2f, linePaint);
            canvas.DrawRect(frameLeft, frameTop, frameLeft + frameW, frameTop + frameH, borderPaint);
        }
        catch (Exception ex)
        {
            AppCrashLogger.LogCaught(Context, "CropView.OnDraw", ex);
        }
        finally
        {
            if (canvas != null && save >= 0)
            {
                try { canvas.RestoreToCount(save); } catch { }
            }
        }
    }

    public bool TryGetCropSourceRect(out int left, out int top, out int width, out int height)
    {
        left = top = width = height = 0;
        try
        {
            if (!HasBitmap || frameW <= 0f || frameH <= 0f) return false;
            drawMatrix.Reset();
            float drawW = bitmap.Width * scale;
            float drawH = bitmap.Height * scale;
            float cx = frameLeft + frameW / 2f + offsetX;
            float cy = frameTop + frameH / 2f + offsetY;
            drawMatrix.PostScale(scale, scale);
            drawMatrix.PostTranslate(cx - drawW / 2f, cy - drawH / 2f);
            if (!drawMatrix.Invert(inverseMatrix)) return false;

            srcPts[0] = frameLeft; srcPts[1] = frameTop;
            srcPts[2] = frameLeft + frameW; srcPts[3] = frameTop;
            srcPts[4] = frameLeft; srcPts[5] = frameTop + frameH;
            srcPts[6] = frameLeft + frameW; srcPts[7] = frameTop + frameH;
            inverseMatrix.MapPoints(mappedPts, srcPts);

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 8; i += 2)
            {
                minX = Math.Min(minX, mappedPts[i]); maxX = Math.Max(maxX, mappedPts[i]);
                minY = Math.Min(minY, mappedPts[i + 1]); maxY = Math.Max(maxY, mappedPts[i + 1]);
            }

            left = Math.Clamp((int)Math.Floor(minX), 0, Math.Max(0, bitmap.Width - 1));
            top = Math.Clamp((int)Math.Floor(minY), 0, Math.Max(0, bitmap.Height - 1));
            int right = Math.Clamp((int)Math.Ceiling(maxX), left + 1, bitmap.Width);
            int bottom = Math.Clamp((int)Math.Ceiling(maxY), top + 1, bitmap.Height);
            width = Math.Max(1, right - left);
            height = Math.Max(1, bottom - top);
            return left >= 0 && top >= 0 && left + width <= bitmap.Width && top + height <= bitmap.Height;
        }
        catch (Exception ex)
        {
            AppCrashLogger.LogCaught(Context, "TryGetCropSourceRect", ex);
            return false;
        }
    }
}
