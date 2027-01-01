using Android.Widget;
using Android.App;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using SMAPIGameLoader.UI;
using System;

namespace SMAPIGameLoader.Ai
{
    internal static class AiConfirmDialog
    {
        public static void Show(Activity act, string title, string message, string okText, Action onOk, bool danger = false)
        {
            if (act == null || act.IsFinishing || act.IsDestroyed) return;
            try
            {
                var dlg = new Dialog(act);
                dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
                dlg.SetCanceledOnTouchOutside(true);

                var card = AiUiCommon.VBox(act);
                int pad = AiUiCommon.Dp(act, 20);
                card.SetPadding(pad, AiUiCommon.Dp(act, 18), pad, AiUiCommon.Dp(act, 18));
                card.Background = UiKit.RoundRect(act, Color.Rgb(251, 253, 255), 20f, UiKit.Stroke, 1f);

                card.AddView(AiUiCommon.Label(act, title ?? "", 17f, UiKit.TextMain, true));
                var msg = AiUiCommon.Label(act, message ?? "", 13f, UiKit.TextMuted, false);
                msg.SetLineSpacing(AiUiCommon.Dp(act, 2), 1.25f);
                card.AddView(msg, AiUiCommon.Lp(act, -1, -1, 0, 10, 0, 18));

                var row = AiUiCommon.HBox(act);
                row.SetGravity(GravityFlags.Right | GravityFlags.CenterVertical);

                var cancel = AiUiCommon.PillButton(act, AiUiCommon.Tr("取消"), false, 40f, 12.5f);
                cancel.Click += (s, e) => { try { dlg.Dismiss(); } catch { } };
                row.AddView(cancel, AiUiCommon.Lp(act, 88, 40, 0, 0, 10, 0));

                var ok = AiUiCommon.PillButton(act, string.IsNullOrEmpty(okText) ? AiUiCommon.Tr("确定") : okText, !danger, 40f, 12.5f);
                if (danger)
                {
                    ok.SetTextColor(Color.Rgb(210, 55, 55));
                    ok.Background = UiKit.RoundRect(act, Color.Rgb(255, 236, 236), 20f);
                }
                ok.Click += (s, e) =>
                {
                    try { dlg.Dismiss(); } catch { }
                    try { onOk?.Invoke(); } catch (Exception ex) { Console.WriteLine(ex); }
                };
                row.AddView(ok, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, AiUiCommon.Dp(act, 40)));
                card.AddView(row);

                dlg.SetContentView(card);
                dlg.Show();
                var w = dlg.Window;
                if (w != null)
                {
                    w.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                    w.SetDimAmount(0.38f);
                    w.AddFlags(WindowManagerFlags.DimBehind);
                    w.SetGravity(GravityFlags.Center);
                    w.SetLayout(Math.Min(AiUiCommon.Dp(act, 380), act.Resources.DisplayMetrics.WidthPixels - AiUiCommon.Dp(act, 48)),
                        ViewGroup.LayoutParams.WrapContent);
                }
                UiKit.AnimateDialogIn(card);
            }
            catch (Exception ex)
            {
                Console.WriteLine("AiConfirmDialog err: " + ex.Message);
            }
        }
    }
}
