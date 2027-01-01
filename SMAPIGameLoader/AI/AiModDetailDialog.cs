using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using System;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    internal static class AiModDetailDialog
    {
        public static void Show(Activity act, string token)
        {
            if (act == null || token == null) return;
            Task.Run(async () =>
            {
                try
                {
                    var scan = await AiUiCommon.ScanModsAsync(act).ConfigureAwait(false);
                    act.RunOnUiThread(() =>
                    {
                        try { ShowOnUi(act, scan, token); }
                        catch (Exception ex)
                        {
                            Console.WriteLine("ModDetail ShowOnUi err: " + ex);
                            AiUiCommon.Toast("打开模组详情失败：" + ex.Message);
                        }
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine("ModDetail scan err: " + ex);
                }
            });
        }

        static void ShowOnUi(Activity act, AiModScanResult scan, string token)
        {
            if (act == null || act.IsFinishing || act.IsDestroyed) return;
            string cleanToken = token.Trim();
            var m = scan.FindByToken(cleanToken);
            if (m == null && cleanToken.Contains("%"))
            {
                try
                {
                    string dec = Uri.UnescapeDataString(cleanToken);
                    m = scan.FindByToken(dec);
                }
                catch { }
            }
            if (m == null)
            {
                AiUiCommon.Toast(AiUiCommon.Tr("未在本地找到该模组（可能已删除或改名）：") + cleanToken);
                return;
            }

            var dlg = new Dialog(act);
            dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
            dlg.SetCanceledOnTouchOutside(true);

            bool landscape = UiKit.IsLandscape(act);
            int screenH = act.Resources.DisplayMetrics.HeightPixels;
            int screenW = act.Resources.DisplayMetrics.WidthPixels;

            var card = AiUiCommon.VBox(act);
            card.SetPadding(AiUiCommon.Dp(act, 18), AiUiCommon.Dp(act, 16),
                AiUiCommon.Dp(act, 18), AiUiCommon.Dp(act, 16));
            card.Background = UiKit.RoundRect(act, Color.Rgb(251, 253, 255), 20f, UiKit.Stroke, 1f);

            // Header
            var header = AiUiCommon.HBox(act);
            var titleBox = AiUiCommon.VBox(act);
            var titleTv = AiUiCommon.Label(act, m.DisplayName, 17f, UiKit.TextMain, true);
            titleTv.SetMaxLines(2);
            titleBox.AddView(titleTv);
            var subTv = AiUiCommon.Label(act, $"v{(string.IsNullOrEmpty(m.Version) ? "?" : m.Version)}" +
                (string.IsNullOrEmpty(m.UniqueId) ? "" : "  ·  " + m.UniqueId), 11f, UiKit.TextMuted, false);
            titleBox.AddView(subTv, AiUiCommon.Lp(act, -1, -1, 0, 3, 0, 0));
            header.AddView(titleBox, AiUiCommon.WeightLp(act, 1f));

            var stateTag = AiUiCommon.Tag(act,
                m.Error.Length > 0 ? AiUiCommon.Tr("异常") : (m.Enabled ? AiUiCommon.Tr("启用") : AiUiCommon.Tr("停用")),
                m.Error.Length > 0 ? Color.Rgb(255, 235, 235) : (m.Enabled ? UiKit.AccentSoft : UiKit.SurfaceSoft),
                m.Error.Length > 0 ? Color.Rgb(210, 55, 55) : (m.Enabled ? UiKit.AccentDeep : UiKit.TextMuted), 10f);
            var stateLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            { RightMargin = AiUiCommon.Dp(act, 8) };
            stateLp.Gravity = GravityFlags.Top;
            header.AddView(stateTag, stateLp);

            var closeTv = AiUiCommon.Label(act, "✕", 17f, UiKit.TextMuted, true);
            closeTv.Gravity = GravityFlags.Center;
            closeTv.Background = UiKit.RoundRect(act, UiKit.SurfaceSoft, 15f);
            closeTv.Clickable = true;
            closeTv.Click += (s, e) => { try { dlg.Dismiss(); } catch { } };
            header.AddView(closeTv, new LinearLayout.LayoutParams(AiUiCommon.Dp(act, 30), AiUiCommon.Dp(act, 30)));
            card.AddView(header);

            // Scrollable body
            var scroll = new MaxHeightScrollView(act)
            {
                MaxHeightPx = (int)(screenH * (landscape ? 0.46f : 0.52f))
            };
            var body = AiUiCommon.VBox(act);
            body.SetPadding(0, AiUiCommon.Dp(act, 12), 0, AiUiCommon.Dp(act, 4));

            string metaLine = "目录：" + m.Folder;
            if (m.NexusId > 0) metaLine += $"\nNexus ID：{m.NexusId}";
            if (!string.IsNullOrWhiteSpace(m.Author)) metaLine += "\n作者：" + m.Author;
            body.AddView(AiUiCommon.Label(act, metaLine, 11.5f, UiKit.TextMuted, false));

            if (m.Error.Length > 0)
            {
                var errTv = AiUiCommon.Label(act, "manifest.json 解析异常：\n" + m.Error, 11.5f, Color.Rgb(200, 40, 40), false);
                errTv.SetPadding(AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 8));
                errTv.Background = UiKit.RoundRect(act, Color.Rgb(255, 240, 240), 10f);
                body.AddView(errTv, AiUiCommon.Lp(act, -1, -1, 0, 10, 0, 0));
            }

            if (!string.IsNullOrWhiteSpace(m.Description))
            {
                string desc = m.Description.Length > 360 ? m.Description.Substring(0, 360) + "…" : m.Description;
                body.AddView(AiUiCommon.Label(act, desc, 12.5f, UiKit.TextMain, false), AiUiCommon.Lp(act, -1, -1, 0, 10, 0, 0));
            }

            if (m.Missing.Count > 0)
            {
                var missBox = AiUiCommon.VBox(act);
                missBox.SetPadding(AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 8));
                missBox.Background = UiKit.RoundRect(act, Color.Rgb(255, 246, 238), 12f);
                missBox.AddView(AiUiCommon.Label(act, $"缺失/异常前置 {m.Missing.Count} 项", 12f, Color.Rgb(190, 90, 20), true));
                foreach (var dep in m.Missing)
                {
                    string nx = dep.NexusId.Length > 0 ? $"（Nexus {dep.NexusId}）" : "";
                    var t = AiUiCommon.Label(act, $"· {dep.DisplayName}{nx}{dep.Note}", 11.5f, UiKit.TextMain, false);
                    missBox.AddView(t, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));
                }
                body.AddView(missBox, AiUiCommon.Lp(act, -1, -1, 0, 10, 0, 0));
            }

            // Dependencies list
            body.AddView(AiUiCommon.SectionLabel(act, $"依赖（{m.Dependencies.Count}）"), AiUiCommon.Lp(act, -1, -1, 0, 14, 0, 6));
            if (m.Dependencies.Count == 0)
            {
                body.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("该模组没有声明前置依赖。"), 11.5f, UiKit.TextMuted, false));
            }
            else
            {
                foreach (var d in m.Dependencies)
                {
                    var row = AiUiCommon.HBox(act);
                    row.SetPadding(0, AiUiCommon.Dp(act, 5), 0, AiUiCommon.Dp(act, 5));
                    string reqLabel = d.IsRequired ? "" : "（可选）";
                    string minLabel = string.IsNullOrEmpty(d.MinVersion) ? "" : $" ≥v{d.MinVersion}";
                    var left = AiUiCommon.VBox(act);
                    left.AddView(AiUiCommon.Label(act, d.DisplayName + reqLabel, 12.5f, UiKit.TextMain, true));
                    left.AddView(AiUiCommon.Label(act, d.UniqueId + minLabel, 10f, UiKit.TextMuted, false));
                    row.AddView(left, AiUiCommon.WeightLp(act, 1f));

                    string stText; Color stBg, stFg;
                    if (!d.InstalledAny)
                    {
                        stText = AiUiCommon.Tr("未安装"); stBg = Color.Rgb(255, 235, 235); stFg = Color.Rgb(210, 50, 50);
                    }
                    else if (!d.InstalledEnabled)
                    {
                        stText = AiUiCommon.Tr("已停用"); stBg = Color.Rgb(255, 244, 222); stFg = Color.Rgb(190, 115, 20);
                    }
                    else if (!d.IsRequired)
                    {
                        stText = "已装(可选)"; stBg = UiKit.SurfaceSoft; stFg = UiKit.TextMuted;
                    }
                    else
                    {
                        stText = AiUiCommon.Tr("已安装"); stBg = UiKit.AccentSoft; stFg = UiKit.AccentDeep;
                    }
                    var tag = AiUiCommon.Tag(act, stText, stBg, stFg, 9.5f);
                    var tagLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                    { LeftMargin = AiUiCommon.Dp(act, 6) };

                    if (!d.InstalledEnabled && int.TryParse(d.NexusId, out int depNx) && depNx > 0)
                    {
                        var goBtn = AiUiCommon.Tag(act, AiUiCommon.Tr("去下载"), UiKit.Accent, Color.White, 9.5f);
                        goBtn.Clickable = true;
                        goBtn.Click += (s, e) => { try { AiUiCommon.OpenNexusDetail(act, depNx); } catch { } };
                        row.AddView(goBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                        { RightMargin = AiUiCommon.Dp(act, 6) });
                    }
                    row.AddView(tag, tagLp);
                    body.AddView(row);
                }
            }

            scroll.AddView(body, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            card.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Fixed bottom actions (outside ScrollView -> never clipped in landscape)
            var actions = AiUiCommon.HBox(act);
            actions.SetPadding(0, AiUiCommon.Dp(act, 14), 0, 0);

            var manageBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("模组页管理"), m.NexusId <= 0, 44f, 12.5f);
            manageBtn.Click += (s, e) =>
            {
                try
                {
                    dlg.Dismiss();
                    if (act is SMAPIGameLoader.Launcher.LauncherActivity la)
                    {
                        SlicerMotion.CloseStackImmediate();
                        la.SwitchToTab(1);
                    }
                    else
                    {
                        AiUiCommon.Toast(AiUiCommon.Tr("请回启动器的「模组」页查看与管理"));
                    }
                }
                catch (Exception ex) { Console.WriteLine(ex); }
            };
            actions.AddView(manageBtn, new LinearLayout.LayoutParams(0, AiUiCommon.Dp(act, 44), 1f));

            if (m.NexusId > 0)
            {
                var nxBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("Nexus 详情页"), true, 44f, 12.5f);
                var nxLp = new LinearLayout.LayoutParams(0, AiUiCommon.Dp(act, 44), 1f)
                { LeftMargin = AiUiCommon.Dp(act, 10) };
                nxBtn.Click += (s, e) => { try { AiUiCommon.OpenNexusDetail(act, m.NexusId); } catch { } };
                actions.AddView(nxBtn, nxLp);
            }

            card.AddView(actions);

            dlg.SetContentView(card);
            dlg.Show();
            var window = dlg.Window;
            if (window != null)
            {
                window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                window.SetDimAmount(0.38f);
                window.AddFlags(WindowManagerFlags.DimBehind);
                window.SetGravity(GravityFlags.Center);
                window.SetSoftInputMode(SoftInput.AdjustResize);
                int width = Math.Min(AiUiCommon.Dp(act, 540), screenW - AiUiCommon.Dp(act, 32));
                window.SetLayout(width, ViewGroup.LayoutParams.WrapContent);
            }
            UiKit.AnimateDialogIn(card);
        }
    }
}
