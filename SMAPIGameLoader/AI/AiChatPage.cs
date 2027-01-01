using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Method;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    internal sealed class AiChatController
    {
        readonly Activity act;
        readonly List<AiChatTurn> turns;
        readonly ScrollView chatScroll;
        readonly LinearLayout messagesHost;
        readonly LinearLayout noticeHost;
        readonly LinearLayout toolStripHost;
        readonly TextView modelChipTv;
        readonly TextView webChipTv;
        readonly EditText inputEdit;
        readonly TextView sendBtnTv;
        readonly LinearLayout rootView;

        AiModScanResult lastScan;
        bool disposed;
        bool busy;
        volatile bool stopRequested;
        CancellationTokenSource currentCts;
        string currentRequestId = "";
        AiChatTurn activeBotTurn;
        TextView activeStreamingTextTv;
        TextView activeStreamingStatusTv;
        bool streamPaintPending;
        long lastStreamPaintMs;
        SoftInput prevSoftInputMode;
        readonly bool compactOverlay;
        readonly Window hostWindow;
        View toolScrollView;

        public AiChatController(Activity act, List<AiChatTurn> initialTurns, out View root, bool compactOverlay = false, Window hostWindow = null)
        {
            this.act = act;
            this.compactOverlay = compactOverlay;
            this.hostWindow = hostWindow ?? act.Window;
            turns = initialTurns ?? new List<AiChatTurn>();
            try { prevSoftInputMode = this.hostWindow?.Attributes?.SoftInputMode ?? SoftInput.AdjustUnspecified; } catch { }
            try { this.hostWindow?.SetSoftInputMode(SoftInput.AdjustResize); } catch { }

            rootView = AiUiCommon.VBox(act);
            bool landscape = UiKit.IsLandscape(act);

            // Messages list takes remaining height above composer.
            messagesHost = AiUiCommon.VBox(act);
            messagesHost.SetPadding(0, AiUiCommon.Dp(act, 2), 0, AiUiCommon.Dp(act, 10));
            chatScroll = new ScrollView(act)
            {
                VerticalScrollBarEnabled = false,
                OverScrollMode = OverScrollMode.Never,
                FillViewport = false
            };
            chatScroll.AddView(messagesHost, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Notice banner above composer (AI disabled / missing Key / missing dependency).
            noticeHost = AiUiCommon.VBox(act);

            // Tool strip chips: portrait / compact overlay = one horizontal scrollable row; landscape page = vertical sidebar column.
            bool horizStrip = compactOverlay || !landscape;
            toolStripHost = horizStrip ? AiUiCommon.HBox(act) : AiUiCommon.VBox(act);

            modelChipTv = AiUiCommon.Chip(act, AiUiCommon.Tr("模型"), false, ShowModelPickerDialog, 10.5f);
            webChipTv = AiUiCommon.Chip(act, AiUiCommon.Tr("联网"), AiConfigStore.WebSearchEnabled, () =>
            {
                AiConfigStore.SetWebSearch(!AiConfigStore.WebSearchEnabled);
                RefreshToolStripState();
                RefreshNoticeBanner();
            }, 10.5f);

            void AddChip(View v)
            {
                if (!horizStrip)
                {
                    toolStripHost.AddView(v, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 34))
                    { BottomMargin = AiUiCommon.Dp(act, 6) });
                }
                else
                {
                    var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent,
                        compactOverlay ? AiUiCommon.Dp(act, 30) : ViewGroup.LayoutParams.WrapContent)
                    { RightMargin = AiUiCommon.Dp(act, 6) };
                    toolStripHost.AddView(v, lp);
                }
            }
            AddChip(modelChipTv);
            AddChip(webChipTv);
            AddChip(AiUiCommon.Chip(act, AiUiCommon.Tr("自检·缺失前置"), false, () => RunLocalSelfCheck("missing"), 10.5f));
            AddChip(AiUiCommon.Chip(act, AiUiCommon.Tr("自检·异常重复"), false, () => RunLocalSelfCheck("issues"), 10.5f));
            AddChip(AiUiCommon.Chip(act, AiUiCommon.Tr("自检·模组概览"), false, () => RunLocalSelfCheck("overview"), 10.5f));
            AddChip(AiUiCommon.Chip(act, AiUiCommon.Tr("SMAPI 日志分析"), false, () => AiLogAnalyzerLauncher.Show(act), 10.5f));
            AddChip(AiUiCommon.Chip(act, AiUiCommon.Tr("模型管理"), false, () => OpenModelManager(), 10.5f));
            AddChip(AiUiCommon.Chip(act, AiUiCommon.Tr("清空"), false, ConfirmClearChat, 10.5f));

            // Composer row
            var composer = AiUiCommon.HBox(act);
            composer.SetGravity(GravityFlags.Bottom);
            inputEdit = new EditText(act)
            {
                Background = UiKit.FieldBackground(act, 21f),
                Hint = AiUiCommon.Tr("问模组、缺前置、报错、礼物攻略…"),
                Gravity = GravityFlags.Top | GravityFlags.Start
            };
            inputEdit.SetTextSize(Android.Util.ComplexUnitType.Sp, 13.5f);
            inputEdit.SetTextColor(UiKit.TextMain);
            inputEdit.SetHintTextColor(UiKit.TextMuted);
            inputEdit.SetSingleLine(false);
            inputEdit.SetMaxLines(4);
            inputEdit.SetMinHeight(AiUiCommon.Dp(act, 42));
            inputEdit.SetPadding(AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 10));
            inputEdit.InputType = Android.Text.InputTypes.ClassText |
                Android.Text.InputTypes.TextFlagMultiLine | Android.Text.InputTypes.TextFlagCapSentences;

            if (compactOverlay)
            {
                inputEdit.SetSingleLine(true);
                inputEdit.Gravity = GravityFlags.CenterVertical;
                inputEdit.SetPadding(AiUiCommon.Dp(act, 13), 0, AiUiCommon.Dp(act, 13), 0);
                inputEdit.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagCapSentences;
                inputEdit.ImeOptions = Android.Views.InputMethods.ImeAction.Send;
                inputEdit.EditorAction += (s, e) =>
                {
                    try
                    {
                        if (e.ActionId == Android.Views.InputMethods.ImeAction.Send ||
                            e.ActionId == Android.Views.InputMethods.ImeAction.Done)
                        {
                            SendFromInput();
                            e.Handled = true;
                        }
                    }
                    catch { }
                };
            }

            var inputLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
            { RightMargin = AiUiCommon.Dp(act, 8), Height = ViewGroup.LayoutParams.WrapContent };
            composer.AddView(inputEdit, inputLp);

            sendBtnTv = AiUiCommon.PillButton(act, AiUiCommon.Tr("发送"), true, 42f, 12.5f);
            sendBtnTv.Gravity = GravityFlags.Center;
            sendBtnTv.Click += (s, e) =>
            {
                if (busy) StopCurrent();
                else SendFromInput();
            };
            var sendLp = new LinearLayout.LayoutParams(AiUiCommon.Dp(act, 64), AiUiCommon.Dp(act, 42));
            composer.AddView(sendBtnTv, sendLp);

            if (compactOverlay)
            {
                messagesHost.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 4),
                    AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 8));
                var toolScroll = new HorizontalScrollView(act)
                {
                    HorizontalScrollBarEnabled = false,
                    OverScrollMode = OverScrollMode.Never
                };
                toolScrollView = toolScroll;
                toolScroll.AddView(toolStripHost, new HorizontalScrollView.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                rootView.AddView(chatScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
                rootView.AddView(noticeHost, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                rootView.AddView(toolScroll, AiUiCommon.Lp(act, -1, -1, 10, 2, 10, 4));
                rootView.AddView(composer, AiUiCommon.Lp(act, -1, -1, 10, 0, 10, 10));
            }
            else if (!landscape)
            {
                var toolScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
                toolScroll.AddView(toolStripHost, new HorizontalScrollView.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                rootView.AddView(chatScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
                rootView.AddView(noticeHost, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                rootView.AddView(toolScroll, AiUiCommon.Lp(act, -1, -1, 0, 2, 0, 6));
                rootView.AddView(composer, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
            else
            {
                // 横屏双栏：左侧对话消息，右侧快捷工具 + 输入框。
                var bodyRow = new LinearLayout(act) { Orientation = Orientation.Horizontal };

                var leftCol = AiUiCommon.VBox(act);
                leftCol.AddView(chatScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
                leftCol.AddView(noticeHost, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                bodyRow.AddView(leftCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));

                var sideCard = AiUiCommon.VBox(act);
                sideCard.SetPadding(AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 10));
                sideCard.Background = UiKit.RoundRect(act, Color.Argb(236, 250, 253, 255), 16f, Color.Rgb(216, 232, 245), 1f);

                var toolScroll = new ScrollView(act)
                {
                    VerticalScrollBarEnabled = false,
                    OverScrollMode = OverScrollMode.Never
                };
                toolScroll.AddView(toolStripHost, new ScrollView.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                sideCard.AddView(toolScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
                sideCard.AddView(composer, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                { TopMargin = AiUiCommon.Dp(act, 8) });

                var sideLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 0.5f)
                { LeftMargin = AiUiCommon.Dp(act, 10) };
                bodyRow.AddView(sideCard, sideLp);

                rootView.AddView(bodyRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            }

            // Keep messages pinned near bottom when keyboard resizes the list.
            int lastRootH = 0;
            rootView.ViewTreeObserver.GlobalLayout += (s, e) =>
            {
                if (disposed) return;
                try
                {
                    int h = rootView.Height;
                    if (lastRootH != 0 && h < lastRootH - AiUiCommon.Dp(act, 40) && inputEdit.IsFocused)
                        ScrollToBottom(true);
                    lastRootH = h;
                }
                catch { }
            };

            root = rootView;

            RefreshToolStripState();
            RefreshNoticeBanner();
            RenderAllMessages();
            ScrollToBottom(true);

            // Pre-scan mods once in background so first AI request doesn't block.
            _ = Task.Run(async () =>
            {
                try { lastScan = await AiUiCommon.ScanModsAsync(act).ConfigureAwait(false); }
                catch { }
            });

            AiConfigStore.Changed += OnConfigChanged;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { AiConfigStore.Changed -= OnConfigChanged; } catch { }
            try { stopRequested = true; currentCts?.Cancel(); if (!string.IsNullOrEmpty(currentRequestId)) AiApiClient.AbortRequest(currentRequestId); } catch { }
            AiUiCommon.HideKeyboard(act, inputEdit);
            try { AiConfigStore.SaveHistory(turns); } catch { }
            try { if (hostWindow != null) hostWindow.SetSoftInputMode(prevSoftInputMode); } catch { }
        }

        public void OverlayOnHidden()
        {
            try
            {
                AiUiCommon.HideKeyboard(act, inputEdit);
                if (!disposed) AiConfigStore.SaveHistory(turns);
            }
            catch { }
        }

        public void OverlayOnShown()
        {
            try
            {
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed) return;
                        RefreshToolStripState();
                        RefreshNoticeBanner();
                        RefreshComposerState();
                        ScrollToBottom(false);
                    }
                    catch { }
                });
            }
            catch { }
        }

        public void SetCompactToolsVisible(bool visible)
        {
            if (!compactOverlay || toolScrollView == null) return;
            var next = visible ? ViewStates.Visible : ViewStates.Gone;
            if (toolScrollView.Visibility != next)
            {
                toolScrollView.Visibility = next;
                toolScrollView.RequestLayout();
            }
        }

        void OnConfigChanged()
        {
            act.RunOnUiThread(() =>
            {
                try
                {
                    if (disposed) return;
                    RefreshToolStripState();
                    RefreshNoticeBanner();
                }
                catch { }
            });
        }

        void RefreshToolStripState()
        {
            if (modelChipTv == null) return;
            var prof = AiConfigStore.ActiveProfile;
            string label = prof != null ? prof.DisplayLabel : AiUiCommon.Tr("未添加模型");
            if (label.Length > 14) label = label.Substring(0, 14) + "…";
            modelChipTv.Text = AiUiCommon.Tr("模型") + "：" + label + " ▾";
            bool hasKey = prof != null && AiConfigStore.GetKey(prof).Length > 0;
            modelChipTv.SetTextColor(hasKey ? UiKit.AccentDeep : Color.Rgb(190, 95, 30));
            modelChipTv.Background = UiKit.RoundRect(act, hasKey ? UiKit.AccentSoft : Color.Rgb(255, 244, 228), 14f, UiKit.AccentBorder, 1f);

            bool ws = AiConfigStore.WebSearchEnabled;
            webChipTv.Text = ws ? AiUiCommon.Tr("联网 ✓") : AiUiCommon.Tr("联网 关");
            webChipTv.SetTextColor(ws ? Color.White : UiKit.TextMuted);
            webChipTv.Background = UiKit.RoundRect(act, ws ? UiKit.Accent : UiKit.SurfaceSoft, 14f);
        }

        void RefreshNoticeBanner()
        {
            if (noticeHost == null || disposed) return;
            noticeHost.RemoveAllViews();
            var prof = AiConfigStore.ActiveProfile;
            bool enabled = AiConfigStore.IsEnabled;
            bool hasKey = enabled && prof != null && AiConfigStore.GetKey(prof).Length > 0;

            if (!enabled || !hasKey)
            {
                var box = AiUiCommon.VBox(act);
                int p = AiUiCommon.Dp(act, compactOverlay ? 9 : 11);
                box.SetPadding(p, AiUiCommon.Dp(act, compactOverlay ? 5 : 8), p, AiUiCommon.Dp(act, compactOverlay ? 5 : 8));
                box.Background = UiKit.RoundRect(act, enabled ? Color.Rgb(255, 248, 232) : UiKit.SurfaceSoft, 14f,
                    enabled ? Color.Rgb(238, 205, 130) : (Color?)null, 1f);

                string msg = !enabled
                    ? AiUiCommon.Tr(compactOverlay
                        ? "AI 对话已关闭，可点右侧开启。"
                        : "AI 助手已关闭。可点右侧开启，或直接用下方「自检 / 日志分析」本地功能（无需模型 Key）。")
                    : (compactOverlay
                        ? "还没添加带 Key 的模型，点下方「去添加模型」添加后即可对话问攻略。"
                        : "还没添加带 API Key 的模型。本地自检与日志诊断免费可用；添加 Key 后即可 AI 对话与联网问答。");
                box.AddView(AiUiCommon.Label(act, msg, compactOverlay ? 10.5f : 11f, UiKit.TextMain, false));

                var btnRow = AiUiCommon.HBox(act);
                btnRow.SetGravity(GravityFlags.Right | GravityFlags.CenterVertical);
                if (!enabled)
                {
                    var openBtn = AiUiCommon.Chip(act, AiUiCommon.Tr("开启 AI"), true, () => AiConfigStore.SetEnabled(true), compactOverlay ? 10f : 10.5f);
                    btnRow.AddView(openBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                    { RightMargin = AiUiCommon.Dp(act, 6) });
                }
                var goBtn = AiUiCommon.Chip(act, prof == null ? AiUiCommon.Tr("去添加模型") : AiUiCommon.Tr("管理 / 配置模型"), enabled, OpenModelManager, compactOverlay ? 10f : 10.5f);
                btnRow.AddView(goBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                box.AddView(btnRow, AiUiCommon.Lp(act, -1, -1, 0, compactOverlay ? 4 : 6, 0, 0));

                noticeHost.AddView(box, AiUiCommon.Lp(act, -1, -1, compactOverlay ? 10 : 0, 2, compactOverlay ? 10 : 0, compactOverlay ? 2 : 0));
            }
        }

        void OpenModelManager()
        {
            if (disposed) return;
            if (compactOverlay)
            {
                AiCompactModelDialog.Show(act);
                return;
            }
            AiModelManagerPage.Open(act, () =>
            {
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed) return;
                        RefreshToolStripState();
                        RefreshNoticeBanner();
                        RefreshComposerState();
                    }
                    catch { }
                });
            });
        }

        void ShowModelPickerDialog()
        {
            if (act.IsFinishing || act.IsDestroyed) return;
            try
            {
                var dlg = new Dialog(act);
                dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
                dlg.SetCanceledOnTouchOutside(true);

                int screenW = act.Resources.DisplayMetrics.WidthPixels;
                int screenH = act.Resources.DisplayMetrics.HeightPixels;
                bool landscape = UiKit.IsLandscape(act);

                var card = AiUiCommon.VBox(act);
                int p = AiUiCommon.Dp(act, 16);
                card.SetPadding(p, AiUiCommon.Dp(act, 14), p, AiUiCommon.Dp(act, 14));
                card.Background = UiKit.RoundRect(act, Color.Rgb(251, 253, 255), 20f, UiKit.Stroke, 1f);

                var topRow = AiUiCommon.HBox(act);
                topRow.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("切换当前模型"), 16f, UiKit.TextMain, true), AiUiCommon.WeightLp(act, 1f));
                var closeTv = AiUiCommon.Label(act, "✕", 15f, UiKit.TextMuted, true);
                closeTv.Gravity = GravityFlags.Center;
                closeTv.Clickable = true;
                closeTv.Click += (s, e) => { try { dlg.Dismiss(); } catch { } };
                topRow.AddView(closeTv, new LinearLayout.LayoutParams(AiUiCommon.Dp(act, 32), AiUiCommon.Dp(act, 32)));
                card.AddView(topRow);

                var scroll = new MaxHeightScrollView(act) { MaxHeightPx = (int)(screenH * (landscape ? 0.48f : 0.52f)) };
                var list = AiUiCommon.VBox(act);
                var profiles = AiConfigStore.Profiles;
                var active = AiConfigStore.ActiveProfile;

                if (profiles.Count == 0)
                {
                    list.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("还没有添加模型，点击下方添加。"), 12.5f, UiKit.TextMuted, false),
                        AiUiCommon.Lp(act, -1, -1, 4, 10, 4, 10));
                }
                foreach (var prof in profiles)
                {
                    var pCopy = prof;
                    bool sel = active != null && active.Id == prof.Id;
                    var row = AiUiCommon.HBox(act);
                    row.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10));
                    row.Background = UiKit.RoundRect(act, sel ? UiKit.AccentSoft : UiKit.SurfaceSoft, 14f,
                        sel ? UiKit.AccentBorder : (Color?)null, 1f);

                    var col = AiUiCommon.VBox(act);
                    col.AddView(AiUiCommon.Label(act, prof.DisplayLabel, 13.5f, UiKit.TextMain, true));
                    col.AddView(AiUiCommon.Label(act, $"{prof.Model} · {(AiConfigStore.GetKey(prof).Length > 0 ? "已有 Key" : "未填 Key")} · 思考:{AiLogic.ThinkingLabel(prof.Thinking)}",
                        10.5f, UiKit.TextMuted, false));
                    row.AddView(col, AiUiCommon.WeightLp(act, 1f));
                    if (sel) row.AddView(AiUiCommon.Tag(act, AiUiCommon.Tr("当前"), UiKit.Accent, Color.White, 10f));

                    row.Clickable = true;
                    row.Click += (s, e) =>
                    {
                        AiConfigStore.SetActive(pCopy.Id);
                        try { dlg.Dismiss(); } catch { }
                        RefreshToolStripState();
                        RefreshNoticeBanner();
                        AiUiCommon.Toast("已切换到模型：" + pCopy.DisplayLabel);
                    };
                    list.AddView(row, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));
                }
                scroll.AddView(list);
                card.AddView(scroll);

                var manageBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("+ 添加模型 / 模型管理"), true, 42f, 12.5f);
                manageBtn.Click += (s, e) =>
                {
                    try
                    {
                        dlg.Dismiss();
                        OpenModelManager();
                    }
                    catch { }
                };
                card.AddView(manageBtn, AiUiCommon.Lp(act, -1, 42, 0, 12, 0, 0));

                dlg.SetContentView(card);
                dlg.Show();
                var w = dlg.Window;
                if (w != null)
                {
                    w.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                    w.SetDimAmount(0.36f);
                    w.AddFlags(WindowManagerFlags.DimBehind);
                    w.SetGravity(GravityFlags.Center);
                    w.SetLayout(Math.Min(AiUiCommon.Dp(act, 460), screenW - AiUiCommon.Dp(act, 40)), ViewGroup.LayoutParams.WrapContent);
                }
                UiKit.AnimateDialogIn(card);
            }
            catch (Exception ex)
            {
                Console.WriteLine("ModelPicker err: " + ex.Message);
            }
        }

        void ConfirmClearChat()
        {
            if (busy) { AiUiCommon.Toast("正在生成回复，请先点「停止」再清空"); return; }
            if (turns.Count == 0) { AiUiCommon.Toast("对话已经是空的"); return; }
            AiConfirmDialog.Show(act, AiUiCommon.Tr("清空当前对话？"), AiUiCommon.Tr("将清空本页聊天记录（不会影响已保存的模型和 API Key）。"),
                AiUiCommon.Tr("清空"), () =>
                {
                    turns.Clear();
                    AiConfigStore.SaveHistory(turns);
                    if (!disposed) RenderAllMessages();
                }, danger: true);
        }

        // ================= Rendering =================

        void RenderAllMessages()
        {
            if (disposed || messagesHost == null) return;
            messagesHost.RemoveAllViews();
            if (turns.Count == 0)
            {
                RenderWelcomeCard();
                return;
            }
            foreach (var t in turns)
            {
                if (t == null) continue;
                messagesHost.AddView(BuildTurnView(t), AiUiCommon.MatchLp(act, 0, 0, 0, 10));
            }
        }

        void RenderWelcomeCard()
        {
            var card = AiUiCommon.Card(act, 18f);
            card.SetPadding(AiUiCommon.Dp(act, 15), AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 15), AiUiCommon.Dp(act, 14));
            card.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("你好，我是 HamioGate AI 助手"), 16f, UiKit.TextMain, true));
            var desc = AiUiCommon.Label(act,
                AiUiCommon.Tr("可以帮你查模组用法和缺失前置、推荐好用的星露谷模组、解答 NPC 礼物喜好和游戏攻略，还能联网搜索资料、自动分析 SMAPI 报错日志。\n回答里提到的本地模组（蓝色链接）点一下就能看详情与缺失依赖，推荐模组可直接打开内置 Nexus 页面。"),
                12f, UiKit.TextMuted, false);
            desc.SetLineSpacing(AiUiCommon.Dp(act, 2), 1.25f);
            card.AddView(desc, AiUiCommon.Lp(act, -1, -1, 0, 8, 0, 10));

            card.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("免费本地能力（无需 API Key，立即可用）")));

            var row1 = AiUiCommon.HBox(act);
            row1.SetGravity(GravityFlags.Start);
            var c1 = AiUiCommon.Chip(act, AiUiCommon.Tr("检查缺失前置"), true, () => RunLocalSelfCheck("missing"), 11.5f);
            var c2 = AiUiCommon.Chip(act, AiUiCommon.Tr("模组异常与重复"), false, () => RunLocalSelfCheck("issues"), 11.5f);
            var c3 = AiUiCommon.Chip(act, AiUiCommon.Tr("模组数量概览"), false, () => RunLocalSelfCheck("overview"), 11.5f);
            row1.AddView(c1, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 6) });
            row1.AddView(c2, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 6) });
            row1.AddView(c3);
            card.AddView(row1, AiUiCommon.Lp(act, -1, -1, 0, 8, 0, 10));

            card.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("AI 对话试试问（需先配置模型 Key）")));

            (string label, string prompt)[] examples =
            {
                (AiUiCommon.Tr("阿比盖尔最喜欢什么礼物？"), "星露谷物语 阿比盖尔 最喜欢的礼物"),
                (AiUiCommon.Tr("帮我看看当前模组有什么冲突或缺前置"), "帮我检查当前模组列表，看看缺什么前置或有什么冲突"),
                (AiUiCommon.Tr("推荐几个好用的功能模组并说明作用"), "给我推荐 5 个星露谷物语实用功能模组（例如自动化、内容扩展），附 Nexus ID 或详情链接并说明各自作用"),
                (AiUiCommon.Tr("SMAPI 报错怎么分析？"), "__OPEN_LOG_DIALOG__")
            };
            foreach (var (label, prompt) in examples)
            {
                string p = prompt;
                var chip = AiUiCommon.Chip(act, label, false, () =>
                {
                    if (p == "__OPEN_LOG_DIALOG__") { AiLogAnalyzerLauncher.Show(act); return; }
                    if (!AiConfigStore.IsEnabled || !AiConfigStore.HasActiveKey)
                    {
                        inputEdit.Text = p;
                        AiUiCommon.Toast(AiUiCommon.Tr("请先添加带 API Key 的模型后再发送"));
                        return;
                    }
                    SendText(p);
                }, 11f);
                card.AddView(chip, AiUiCommon.Lp(act, -1, 36, 0, 8, 0, 0));
            }

            var logBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("打开 SMAPI 日志 AI 分析"), false, 40f, 12f);
            logBtn.Click += (s, e) => AiLogAnalyzerLauncher.Show(act);
            card.AddView(logBtn, AiUiCommon.Lp(act, -1, 40, 0, 10, 0, 0));

            messagesHost.AddView(card, AiUiCommon.Lp(act, -1, -1, 0, 0, 0, 4));
        }

        View BuildTurnView(AiChatTurn turn)
        {
            bool isUser = turn.Role == "user";
            if (isUser)
            {
                var row = AiUiCommon.HBox(act);
                row.SetGravity(GravityFlags.End);
                row.AddView(new View(act), new LinearLayout.LayoutParams(0, 1, 1f));
                var bubble = new TextView(act);
                bubble.Text = turn.Content ?? "";
                bubble.SetTextSize(Android.Util.ComplexUnitType.Sp, 13.5f);
                bubble.SetTextColor(Color.White);
                bubble.SetLineSpacing(AiUiCommon.Dp(act, 2), 1.22f);
                bubble.SetPadding(AiUiCommon.Dp(act, 13), AiUiCommon.Dp(act, 9), AiUiCommon.Dp(act, 13), AiUiCommon.Dp(act, 9));
                bubble.Background = UiKit.RoundRect(act, UiKit.Accent, 18f);
                bubble.SetMaxWidth((int)(act.Resources.DisplayMetrics.WidthPixels * 0.80f));
                bubble.LongClick += (s, e) =>
                {
                    AiUiCommon.CopyText(act, turn.Content, AiUiCommon.Tr("已复制问题"));
                    e.Handled = true;
                };
                row.AddView(bubble, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                return row;
            }

            // Assistant card
            var card = AiUiCommon.Card(act, 18f);
            card.SetPadding(AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 11));
            card.Background = UiKit.RoundRect(act, Color.Rgb(249, 252, 255), 18f, Color.Rgb(216, 232, 245), 1f);

            // Local report above text (facts first)
            if (turn.Local != null && turn.Local.Sections != null && turn.Local.Sections.Any(s => s.Available))
            {
                var localHost = AiUiCommon.VBox(act);
                BuildLocalReportInto(localHost, turn.Local);
                card.AddView(localHost, AiUiCommon.MatchLp(act));
            }

            // Search sources
            if (turn.Search != null)
            {
                var searchHost = AiUiCommon.VBox(act);
                BuildSearchBoxInto(searchHost, turn.Search);
                card.AddView(searchHost, AiUiCommon.MatchLp(act, 0, turn.Local != null ? 8 : 0, 0, 0));
            }

            bool isActiveStream = busy && ReferenceEquals(activeBotTurn, turn);
            if (!string.IsNullOrEmpty(turn.Content) || isActiveStream)
            {
                var bodyTv = AiUiCommon.Label(act, turn.Content, 13.5f, UiKit.TextMain, false);
                bodyTv.SetLineSpacing(AiUiCommon.Dp(act, 3), 1.26f);
                bodyTv.SetTextIsSelectable(false);
                bodyTv.MovementMethod = LinkMovementMethod.Instance;
                if (!string.IsNullOrEmpty(turn.Content)) bodyTv.TextFormatted = AiMarkdownLite.Build(act, turn.Content);
                else bodyTv.Text = "…";
                bodyTv.LongClick += (s, e) =>
                {
                    AiUiCommon.CopyText(act, turn.Content, AiUiCommon.Tr("已复制回答"));
                    e.Handled = true;
                };
                bodyTv.SetSingleLine(false);
                card.AddView(bodyTv, AiUiCommon.MatchLp(act, 0, 8, 0, 0));
                if (isActiveStream) activeStreamingTextTv = bodyTv;
            }

            if (isActiveStream)
            {
                var stTv = AiUiCommon.Label(act, AiUiCommon.Tr("正在思考与生成…"), 10.5f, UiKit.AccentDeep, false);
                card.AddView(stTv, AiUiCommon.MatchLp(act, 0, 6, 0, 0));
                activeStreamingStatusTv = stTv;
            }

            string errTextToShow = turn.Error ?? "";
            if (!isActiveStream && string.IsNullOrWhiteSpace(turn.Content) && turn.Local == null && string.IsNullOrWhiteSpace(errTextToShow))
            {
                // Legacy empty assistant turn saved before empty-reply protection: show actionable notice instead of blank space.
                errTextToShow = AiUiCommon.Tr("上次没有收到模型正文（接口可能返回为空或中断了），可点击下方「重试」重新生成。");
            }
            bool hasErrText = !string.IsNullOrWhiteSpace(errTextToShow);

            if (hasErrText && !isActiveStream)
            {
                var errBox = AiUiCommon.VBox(act);
                errBox.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10));
                errBox.Background = UiKit.RoundRect(act, Color.Rgb(255, 242, 242), 14f, Color.Rgb(250, 210, 210), 1f);

                var errLabel = AiUiCommon.Label(act,
                    (turn.Aborted ? AiUiCommon.Tr("已停止生成") : ("⚠ " + errTextToShow)),
                    12f, turn.Aborted ? UiKit.TextMuted : Color.Rgb(185, 38, 38), false);
                errLabel.SetSingleLine(false);
                errLabel.SetTextIsSelectable(true);
                errLabel.SetLineSpacing(AiUiCommon.Dp(act, 2), 1.22f);
                errBox.AddView(errLabel, AiUiCommon.MatchLp(act));

                var errScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
                var errRow = AiUiCommon.HBox(act);
                void AddErrChip(View chip)
                {
                    errRow.AddView(chip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                    { RightMargin = AiUiCommon.Dp(act, 6) });
                }

                if (!turn.LocalOnlyReply)
                {
                    var retryMain = AiUiCommon.Chip(act, AiUiCommon.Tr("重试"), !turn.Aborted, () => RetryTurn(turn, false), 10.5f);
                    AddErrChip(retryMain);
                }

                bool canRetryNoThink = !turn.Aborted
                    && turn.ErrorCode != "no_key" && turn.ErrorCode != "auth" && turn.ErrorCode != "quota"
                    && (turn.ErrorCode == "thinking_timeout" || turn.ErrorCode == "timeout"
                        || turn.ErrorCode == "empty_content" || turn.ErrorCode == "empty_response"
                        || turn.ErrorCode == "bad_request" || errTextToShow.Contains("超时") || errTextToShow.Contains("思考"));
                if (canRetryNoThink)
                {
                    var retryOff = AiUiCommon.Chip(act, AiUiCommon.Tr("关闭思考重试"), false, () => RetryTurn(turn, true), 10.5f);
                    AddErrChip(retryOff);
                }

                if (!turn.Aborted)
                {
                    var openSettings = AiUiCommon.Chip(act, AiUiCommon.Tr("模型设置"), false, OpenModelManager, 10.5f);
                    AddErrChip(openSettings);
                }

                var copyErrBtn = AiUiCommon.Chip(act, AiUiCommon.Tr("复制错误"), false, () =>
                {
                    AiUiCommon.CopyText(act, errTextToShow, AiUiCommon.Tr("已复制错误信息"));
                }, 10.5f);
                AddErrChip(copyErrBtn);

                errScroll.AddView(errRow, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                errBox.AddView(errScroll, AiUiCommon.MatchLp(act, 0, 9, 0, 0));
                card.AddView(errBox, AiUiCommon.MatchLp(act, 0, 8, 0, 0));
            }

            // Footer actions (hidden while this bubble is actively streaming)
            if (!isActiveStream)
            {
                var foot = AiUiCommon.HBox(act);
                foot.SetGravity(GravityFlags.Start | GravityFlags.CenterVertical);

                bool hasCopy = !string.IsNullOrEmpty(turn.Content) || turn.Local != null;
                if (hasCopy)
                {
                    var copyTv = AiUiCommon.Label(act, AiUiCommon.Tr("复制"), 11f, UiKit.AccentDeep, true);
                    copyTv.SetPadding(0, AiUiCommon.Dp(act, 4), AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 4));
                    copyTv.Clickable = true;
                    copyTv.Click += (s, e) =>
                    {
                        string text = !string.IsNullOrEmpty(turn.Content) ? turn.Content : (turn.Local?.ToPlainText() ?? "");
                        AiUiCommon.CopyText(act, text, AiUiCommon.Tr("已复制"));
                    };
                    foot.AddView(copyTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                }

                if (!hasErrText && !turn.LocalOnlyReply)
                {
                    var retryTv = AiUiCommon.Label(act, AiUiCommon.Tr("重试"), 11f, UiKit.TextMuted, false);
                    retryTv.SetPadding(AiUiCommon.Dp(act, 4), AiUiCommon.Dp(act, 4), AiUiCommon.Dp(act, 14), AiUiCommon.Dp(act, 4));
                    retryTv.Clickable = true;
                    retryTv.Click += (s, e) => RetryTurn(turn, false);
                    foot.AddView(retryTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                }

                var metaSb = new StringBuilder();
                if (turn.LocalOnlyReply) metaSb.Append(AiUiCommon.Tr("本地规则（免费）"));
                else if (!string.IsNullOrEmpty(turn.Model)) metaSb.Append(turn.Model);
                if (hasErrText && !turn.Aborted) metaSb.Append(metaSb.Length > 0 ? " · 失败" : AiUiCommon.Tr("失败"));
                if (turn.ElapsedMs > 0) metaSb.Append($" · {turn.ElapsedMs / 1000.0:0.0}s");
                if (!hasErrText)
                {
                    if (turn.ReasoningChars > 0) metaSb.Append($" · 思考 {turn.ReasoningChars} 字");
                    if (turn.Usage != null && turn.Usage.TotalTokens > 0)
                    {
                        metaSb.Append($" · {turn.Usage.TotalTokens} tok");
                        if (turn.Usage.CacheHitTokens.HasValue && turn.Usage.CacheHitTokens.Value > 0)
                            metaSb.Append($"(命中缓存 {turn.Usage.CacheHitTokens.Value})");
                    }
                }
                if (metaSb.Length > 0)
                {
                    var metaTv = AiUiCommon.Label(act, metaSb.ToString(), 9.5f, UiKit.TextMuted, false);
                    metaTv.SetSingleLine(true);
                    metaTv.Ellipsize = TextUtils.TruncateAt.End;
                    var metaLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = AiUiCommon.Dp(act, 6) };
                    foot.AddView(metaTv, metaLp);
                }

                card.AddView(foot, AiUiCommon.MatchLp(act, 0, 8, 0, 0));
            }
            return card;
        }

        // ---------- Local report cards ----------

        void BuildLocalReportInto(LinearLayout host, AiLocalReport local)
        {
            if (local == null || local.Sections == null) return;
            foreach (var sec in local.Sections)
            {
                if (sec == null || !sec.Available) continue;
                if (sec.Type == "missing") BuildMissingCard(host, sec);
                else if (sec.Type == "issues") BuildIssuesCard(host, sec);
                else if (sec.Type == "overview") BuildOverviewCard(host, sec);
            }
        }

        void BuildMissingCard(LinearLayout host, AiLocalSection sec)
        {
            var box = AiUiCommon.VBox(act);
            box.SetPadding(AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 9), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 9));
            bool clean = sec.MissingRows.Count == 0;
            box.Background = UiKit.RoundRect(act,
                clean ? UiKit.AccentSoft : Color.Rgb(255, 245, 236), 12f);

            var head = AiUiCommon.HBox(act);
            head.AddView(AiUiCommon.Label(act,
                clean ? AiUiCommon.Tr("✓ 未发现缺失的必需前置") : AiUiCommon.Tr("缺失必需前置（{0} 项）", sec.MissingRows.Count),
                12.5f, clean ? UiKit.AccentDeep : Color.Rgb(185, 85, 15), true), AiUiCommon.WeightLp(act, 1f));
            var localTag = AiUiCommon.Tag(act, AiUiCommon.Tr("本地实扫"), null, null, 9f);
            head.AddView(localTag);
            box.AddView(head, AiUiCommon.MatchLp(act));

            if (!clean)
            {
                bool expanded = false;
                LinearLayout rowsHost = null;
                TextView toggleTv = null;

                void RenderRows()
                {
                    rowsHost.RemoveAllViews();
                    int limit = expanded ? sec.MissingRows.Count : Math.Min(5, sec.MissingRows.Count);
                    for (int i = 0; i < limit; i++)
                    {
                        var row = sec.MissingRows[i];
                        var item = AiUiCommon.VBox(act);
                        item.SetPadding(AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 7), AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 7));
                        item.Background = UiKit.RoundRect(act, Color.Argb(235, 255, 255, 255), 10f);

                        var top = AiUiCommon.HBox(act);
                        string ver = string.IsNullOrEmpty(row.MinVersion) ? "" : $"（需 ≥ v{row.MinVersion}）";
                        string dis = string.IsNullOrEmpty(row.DisabledNote) ? "" : $" {row.DisabledNote}";
                        var nameTv = AiUiCommon.Label(act, row.Name + ver, 12f, UiKit.TextMain, true);
                        top.AddView(nameTv, AiUiCommon.WeightLp(act, 1f));

                        if (int.TryParse(row.NexusId, out int nx) && nx > 0)
                        {
                            var dlChip = AiUiCommon.Chip(act, $"Nexus #{nx} ↗", true, () => AiUiCommon.OpenNexusDetail(act, nx), 9.5f);
                            top.AddView(dlChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                        }
                        item.AddView(top);

                        if (!string.IsNullOrEmpty(row.DisabledNote))
                            item.AddView(AiUiCommon.Label(act, "注意：" + row.DisabledNote.Trim('（', '）') + "，需在模组页启用而不是重新下载", 10.5f, Color.Rgb(180, 105, 20), false),
                                AiUiCommon.Lp(act, -1, -1, 0, 3, 0, 0));

                        // Mods requiring it: clickable chips opening local mod details
                        if (row.Mods != null && row.Mods.Count > 0)
                        {
                            item.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("需要它的模组（点击看详情）："), 10f, UiKit.TextMuted, false),
                                AiUiCommon.Lp(act, -1, -1, 0, 5, 0, 2));
                            var modWrap = AiUiCommon.VBox(act);
                            for (int mIdx = 0; mIdx < Math.Min(4, row.Mods.Count); mIdx++)
                            {
                                var ml = row.Mods[mIdx];
                                string folderToken = ml.Folder;
                                var chip = AiUiCommon.Chip(act, ml.Name + " ›", false, () => AiUiCommon.OpenLink(act, "hgmod://" + folderToken), 10f);
                                chip.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
                                modWrap.AddView(chip, AiUiCommon.Lp(act, -1, -1, 0, 2, 0, 2));
                            }
                            if (row.Mods.Count > 4)
                                modWrap.AddView(AiUiCommon.Label(act, $"等 {row.Mods.Count} 个模组", 10f, UiKit.TextMuted, false));
                            item.AddView(modWrap);
                        }

                        rowsHost.AddView(item, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));
                    }

                    if (sec.MissingRows.Count > 5 && toggleTv != null)
                    {
                        toggleTv.Text = expanded ? AiUiCommon.Tr("收起") : AiUiCommon.Tr("展开其余 {0} 项", sec.MissingRows.Count - 5);
                    }
                }

                rowsHost = AiUiCommon.VBox(act);
                box.AddView(rowsHost, AiUiCommon.MatchLp(act));
                RenderRows();

                if (sec.MissingRows.Count > 5)
                {
                    toggleTv = AiUiCommon.Label(act, AiUiCommon.Tr("展开其余 {0} 项", sec.MissingRows.Count - 5), 10.5f, UiKit.AccentDeep, true);
                    toggleTv.SetPadding(0, AiUiCommon.Dp(act, 6), 0, 0);
                    toggleTv.Clickable = true;
                    toggleTv.Click += (s, e) => { expanded = !expanded; RenderRows(); };
                    box.AddView(toggleTv);
                }
            }
            else
            {
                box.AddView(AiUiCommon.Label(act, "本机扫描：所有已启用模组的必需前置均已安装并启用（版本要求也会校验）。",
                    10.5f, UiKit.TextMuted, false), AiUiCommon.Lp(act, -1, -1, 0, 4, 0, 0));
            }

            host.AddView(box, AiUiCommon.MatchLp(act, 0, 0, 0, 4));
        }

        void BuildIssuesCard(LinearLayout host, AiLocalSection sec)
        {
            var box = AiUiCommon.VBox(act);
            box.SetPadding(AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 9), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 9));
            int count = sec.Broken.Count + sec.Dups.Count;
            box.Background = UiKit.RoundRect(act, count == 0 ? UiKit.SurfaceSoft : Color.Rgb(255, 242, 242), 12f);
            box.AddView(AiUiCommon.Label(act,
                count == 0 ? AiUiCommon.Tr("✓ 未发现模组解析异常或 UniqueID 重复") : AiUiCommon.Tr("模组异常与重复（{0} 项）", count),
                12f, count == 0 ? UiKit.TextMain : Color.Rgb(190, 50, 50), true));

            int shown = 0;
            foreach (var b in sec.Broken.Concat(sec.Dups))
            {
                if (shown >= 6)
                {
                    box.AddView(AiUiCommon.Label(act, $"…其余 {count - 6} 项省略，可在模组页查看", 10f, UiKit.TextMuted, false),
                        AiUiCommon.Lp(act, -1, -1, 0, 5, 0, 0));
                    break;
                }
                var item = AiUiCommon.VBox(act);
                item.SetPadding(AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 5), AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 5));
                string folder = b.Folder;
                var linkTv = AiUiCommon.Label(act, b.Name + " ›", 11.5f, UiKit.AccentDeep, true);
                linkTv.Clickable = true;
                linkTv.Click += (s, e) => AiUiCommon.OpenLink(act, "hgmod://" + folder);
                item.AddView(linkTv);
                item.AddView(AiUiCommon.Label(act, b.Problem, 10.5f, UiKit.TextMuted, false), AiUiCommon.Lp(act, -1, -1, 0, 2, 0, 0));
                box.AddView(item, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));
                shown++;
            }

            if (sec.ExtraNotes != null && sec.ExtraNotes.Count > 0)
            {
                foreach (var note in sec.ExtraNotes.Take(6))
                {
                    box.AddView(AiUiCommon.Label(act, "· " + note, 10.5f, Color.Rgb(175, 105, 30), false),
                        AiUiCommon.Lp(act, -1, -1, 0, 4, 0, 0));
                }
            }
            host.AddView(box, AiUiCommon.MatchLp(act, 0, 0, 0, 4));
        }

        void BuildOverviewCard(LinearLayout host, AiLocalSection sec)
        {
            var box = AiUiCommon.VBox(act);
            box.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 11), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 11));
            box.Background = UiKit.RoundRect(act, Color.Rgb(244, 249, 253), 14f, Color.Rgb(226, 238, 247), 1f);

            var titleTv = AiUiCommon.Label(act, AiUiCommon.Tr("模组目录概览（实时扫描 Mods 目录）"), 12.5f, UiKit.TextMain, true);
            titleTv.SetSingleLine(false);
            box.AddView(titleTv, AiUiCommon.MatchLp(act));

            var statRow = AiUiCommon.HBox(act);
            statRow.SetGravity(GravityFlags.CenterVertical);
            (string label, int val, Color col)[] stats =
            {
                (AiUiCommon.Tr("模组总数"), sec.Total, UiKit.TextMain),
                (AiUiCommon.Tr("已启用"), sec.Enabled, UiKit.AccentDeep),
                (AiUiCommon.Tr("已停用"), sec.Disabled, UiKit.TextMuted),
                (AiUiCommon.Tr("缺失前置"), sec.MissingCount, sec.MissingCount > 0 ? Color.Rgb(195, 75, 20) : UiKit.AccentDeep)
            };
            foreach (var st in stats)
            {
                var cell = AiUiCommon.VBox(act);
                cell.SetGravity(GravityFlags.CenterHorizontal);
                var numTv = AiUiCommon.Label(act, st.val.ToString(), 18f, st.col, true);
                numTv.Gravity = GravityFlags.Center;
                numTv.SetSingleLine(true);
                cell.AddView(numTv, AiUiCommon.MatchLp(act));

                var labTv = AiUiCommon.Label(act, st.label, 10f, UiKit.TextMuted, false);
                labTv.Gravity = GravityFlags.Center;
                labTv.SetSingleLine(true);
                cell.AddView(labTv, AiUiCommon.MatchLp(act, 0, 3, 0, 0));

                statRow.AddView(cell, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
                { LeftMargin = AiUiCommon.Dp(act, 2), RightMargin = AiUiCommon.Dp(act, 2) });
            }
            box.AddView(statRow, AiUiCommon.MatchLp(act, 0, 10, 0, 2));

            if (sec.BrokenCount > 0)
                box.AddView(AiUiCommon.Label(act, $"另有 {sec.BrokenCount} 个目录的 manifest.json 无法读取。", 10.5f, Color.Rgb(190, 60, 50), false),
                    AiUiCommon.MatchLp(act, 0, 4, 0, 0));

            if (sec.ExtraNotes != null)
            {
                foreach (var note in sec.ExtraNotes.Take(4))
                    box.AddView(AiUiCommon.Label(act, "· " + note, 10.5f, UiKit.TextMuted, false), AiUiCommon.MatchLp(act, 0, 4, 0, 0));
            }

            var goModPage = AiUiCommon.Chip(act, AiUiCommon.Tr("前往模组页查看与管理 ›"), false, () =>
            {
                if (act is SMAPIGameLoader.Launcher.LauncherActivity la)
                {
                    SlicerMotion.CloseStackImmediate();
                    la.SwitchToTab(1);
                }
                else
                {
                    AiUiCommon.Toast(AiUiCommon.Tr("请回启动器的「模组」页查看与管理"));
                }
            }, 10.5f);
            var goModLp = AiUiCommon.WrapLp(act, 0, 10, 0, 0);
            goModLp.Height = AiUiCommon.Dp(act, 30);
            box.AddView(goModPage, goModLp);
            host.AddView(box, AiUiCommon.MatchLp(act, 0, 0, 0, 4));
        }

        // ---------- Search sources card ----------

        void BuildSearchBoxInto(LinearLayout host, AiSearchState search)
        {
            var wrap = AiUiCommon.VBox(act);
            bool expanded = false;

            void Render()
            {
                wrap.RemoveAllViews();
                if (search.State == "searching")
                {
                    wrap.AddView(AiUiCommon.Label(act, "🔍 正在 7 引擎 + Wiki 联网搜索中…", 11f, UiKit.AccentDeep, true));
                    return;
                }
                if (search.State == "fail" || search.Results == null || search.Results.Count == 0)
                {
                    string err = string.IsNullOrEmpty(search.Error) ? AiUiCommon.Tr("未获取到搜索结果") : search.Error;
                    wrap.AddView(AiUiCommon.Label(act, "联网未拿到结果（" + err + "），将由模型基于自身知识回答。", 10.5f, UiKit.TextMuted, false), AiUiCommon.MatchLp(act));
                    return;
                }

                var header = AiUiCommon.HBox(act);
                string engineInfo = string.IsNullOrEmpty(search.Engine) ? AiUiCommon.Tr("多引擎搜索") : search.Engine;
                var headerLabel = AiUiCommon.Label(act, $"🌐 已联网参考（{engineInfo} · {search.Results.Count} 条来源）" +
                    (search.Cached ? " · 缓存" : "") + (expanded ? " ▴" : " ▾"),
                    10.5f, UiKit.AccentDeep, true);
                headerLabel.SetSingleLine(false);
                header.AddView(headerLabel, AiUiCommon.WeightLp(act, 1f));
                header.Clickable = true;
                header.Click += (s, e) => { expanded = !expanded; Render(); };
                wrap.AddView(header, AiUiCommon.MatchLp(act));

                if (expanded)
                {
                    var list = AiUiCommon.VBox(act);
                    list.SetPadding(0, AiUiCommon.Dp(act, 6), 0, 0);
                    for (int i = 0; i < Math.Min(8, search.Results.Count); i++)
                    {
                        var r = search.Results[i];
                        string url = r.Url;
                        var row = AiUiCommon.VBox(act);
                        row.SetPadding(AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 5), AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 5));
                        row.Background = UiKit.RoundRect(act, UiKit.SurfaceSoft, 10f);
                        string src = string.IsNullOrEmpty(r.Source) ? "" : $"[{r.Source}] ";
                        row.AddView(AiUiCommon.Label(act, $"{i + 1}. {src}{r.Title}", 11f, UiKit.AccentDeep, true));
                        if (!string.IsNullOrEmpty(r.Snippet))
                        {
                            string sn = r.Snippet.Length > 90 ? r.Snippet.Substring(0, 90) + "…" : r.Snippet;
                            row.AddView(AiUiCommon.Label(act, sn, 10f, UiKit.TextMuted, false), AiUiCommon.Lp(act, -1, -1, 0, 2, 0, 0));
                        }
                        row.Clickable = true;
                        row.Click += (s, e) => AiUiCommon.OpenExternal(act, url);
                        list.AddView(row, AiUiCommon.Lp(act, -1, -1, 0, 0, 0, 5));
                    }
                    wrap.AddView(list, AiUiCommon.MatchLp(act, 0, 6, 0, 0));
                }
            }
            Render();
            host.AddView(wrap, AiUiCommon.MatchLp(act));
        }

        // ================= Local self-check (works without Key) =================

        async void RunLocalSelfCheck(string kind)
        {
            if (disposed) return;
            string label = kind == "missing" ? AiUiCommon.Tr("自检：检查缺失前置") : (kind == "issues" ? AiUiCommon.Tr("自检：模组异常与重复") : AiUiCommon.Tr("自检：模组数量概览"));
            try
            {
                // 扫描放到线程池；ConfigureAwait(false) 之后续体跑在后台线程，
                // 而 turns / 渲染 / 滚动 / 历史保存都必须回到 UI 线程（否则偶发 “Only the original thread that created a view hierarchy can touch its views”）。
                var scan = await AiUiCommon.ScanModsAsync(act).ConfigureAwait(false);
                if (disposed) return;

                var report = new AiLocalReport();
                AiLocalSection sec = kind == "missing" ? AiContextBuilder.BuildMissingSection(scan)
                    : (kind == "issues" ? AiContextBuilder.BuildIssuesSection(scan) : AiContextBuilder.BuildOverviewSection(scan));
                report.Sections.Add(sec);

                string summary = kind == "missing"
                    ? (sec.MissingRows.Count == 0
                        ? $"已扫描 {scan.EnabledCount} 个已启用模组：没有缺失或停用的必需前置。下面是扫描结果。"
                        : $"已扫描 {scan.EnabledCount} 个已启用模组：发现 {sec.MissingRows.Count} 项缺失/停用/版本异常的必需前置，点开「Nexus」可直接进详情页下载，点模组名可看详情。")
                    : (kind == "issues"
                        ? $"本地规则诊断完成：共扫描到 {scan.Items.Count} 个模组条目，解析异常 {sec.Broken.Count} 项、重复 UniqueID {sec.Dups.Count} 项（下方为详情）。"
                        : $"当前生效模组目录共 {sec.Total} 个模组：启用 {sec.Enabled}、停用 {sec.Disabled}。");

                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed) return;
                        lastScan = scan;
                        var userTurn = new AiChatTurn { Role = "user", Content = label, Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                        var botTurn = new AiChatTurn
                        {
                            Role = "assistant",
                            Content = summary,
                            Local = report,
                            Model = "本地规则",
                            LocalOnlyReply = true,
                            Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                        };
                        turns.Add(userTurn);
                        turns.Add(botTurn);
                        if (turns.Count > 80) turns.RemoveRange(0, turns.Count - 60);
                        AiConfigStore.SaveHistory(turns);
                        RenderAllMessages();
                        ScrollToBottom(true);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("RunLocalSelfCheck UI err: " + ex);
                        AiUiCommon.Toast("本地扫描失败：" + ex.Message);
                    }
                });
            }
            catch (Exception ex)
            {
                try { act.RunOnUiThread(() => AiUiCommon.Toast("本地扫描失败：" + ex.Message)); }
                catch { }
            }
        }

        // ================= Send / Stream / Retry =================

        void SendFromInput()
        {
            string text = inputEdit.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(text)) return;
            if (SendText(text))
            {
                inputEdit.Text = "";
                AiUiCommon.HideKeyboard(act, inputEdit);
            }
        }

        // Returns true if accepted (cleared from input).
        public bool SendText(string text)
        {
            text = (text ?? "").Trim();
            if (string.IsNullOrEmpty(text) || disposed) return false;
            if (busy) { AiUiCommon.Toast(AiUiCommon.Tr("AI 正在回复，请稍候或先点「停止」")); return false; }
            if (!AiConfigStore.IsEnabled)
            {
                AiUiCommon.Toast(AiUiCommon.Tr("AI 助手已关闭，可在上方横幅重新开启"));
                RefreshNoticeBanner();
                return false;
            }
            var prof = AiConfigStore.ActiveProfile;
            if (prof == null || AiConfigStore.GetKey(prof).Length == 0)
            {
                AiUiCommon.Toast(AiUiCommon.Tr("先添加一个带 API Key 的模型（也可直接用下方本地自检）"));
                RefreshNoticeBanner();
                return false;
            }

            var userTurn = new AiChatTurn { Role = "user", Content = text, Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            turns.Add(userTurn);
            _ = RunAssistantForTextAsync(userTurn, text, prof, null, true);
            return true;
        }

        void RetryTurn(AiChatTurn botTurn, bool forceNoThinking)
        {
            if (busy || disposed) return;
            int idx = turns.IndexOf(botTurn);
            if (idx < 0) return;
            AiChatTurn userTurn = null;
            for (int i = idx - 1; i >= 0; i--)
            {
                if (turns[i].Role == "user") { userTurn = turns[i]; break; }
            }
            if (userTurn == null) { AiUiCommon.Toast("找不到对应的问题，请重新输入"); return; }
            var prof = AiConfigStore.ActiveProfile;
            if (prof == null || AiConfigStore.GetKey(prof).Length == 0)
            {
                AiUiCommon.Toast(AiUiCommon.Tr("请先在模型设置中配置 API Key"));
                return;
            }
            if (!AiConfigStore.IsEnabled) { AiUiCommon.Toast(AiUiCommon.Tr("AI 助手已在设置中关闭")); return; }

            // Remove the old assistant turn and any turns after it (branch rewrite) so history stays clean.
            turns.RemoveRange(idx, turns.Count - idx);
            _ = RunAssistantForTextAsync(userTurn, userTurn.Content, prof, forceNoThinking ? "off" : null, true);
        }

        void StopCurrent()
        {
            if (!busy) return;
            stopRequested = true;
            if (sendBtnTv != null)
            {
                sendBtnTv.Text = AiUiCommon.Tr("停止中…");
                sendBtnTv.Enabled = false;
            }
            try { currentCts?.Cancel(); } catch { }
            try { if (!string.IsNullOrEmpty(currentRequestId)) AiApiClient.AbortRequest(currentRequestId); } catch { }
        }

        void RefreshComposerState()
        {
            if (sendBtnTv == null) return;
            sendBtnTv.Enabled = true;
            sendBtnTv.Text = busy ? AiUiCommon.Tr("停止") : AiUiCommon.Tr("发送");
            sendBtnTv.Background = UiKit.RoundRect(act,
                busy ? Color.Rgb(235, 95, 85) : UiKit.Accent, 21f);
            sendBtnTv.SetTextColor(Color.White);
        }

        async Task RunAssistantForTextAsync(AiChatTurn userTurn, string text, AiProfile prof, string thinkingOverride, bool allowSearch)
        {
            busy = true;
            stopRequested = false;
            string reqId = "chat_" + Guid.NewGuid().ToString("N").Substring(0, 14);
            currentRequestId = reqId;
            currentCts = new CancellationTokenSource();
            var token = currentCts.Token;

            var botTurn = new AiChatTurn
            {
                Role = "assistant",
                Content = "",
                Local = null,
                Model = prof.Model,
                Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            bool wantSearch = allowSearch && AiConfigStore.WebSearchEnabled && AiContextBuilder.ShouldWebSearch(text);
            if (wantSearch)
            {
                botTurn.Search = new AiSearchState { State = "searching", Query = text };
            }
            activeBotTurn = botTurn;
            turns.Add(botTurn);

            RefreshComposerState();
            act.RunOnUiThread(() =>
            {
                try { if (!disposed) { RenderAllMessages(); ScrollToBottom(true); } } catch { }
            });

            // 1) Fresh local scan + local rule report (fast, pure facts).
            var scan = await AiUiCommon.ScanModsAsync(act).ConfigureAwait(false);
            if (disposed) { runningCleanup(null); return; }
            lastScan = scan;
            botTurn.Local = AiContextBuilder.BuildLocalReport(scan, text);
            act.RunOnUiThread(() =>
            {
                try
                {
                    if (disposed) return;
                    RenderAllMessages();
                    ScrollToBottom(false);
                }
                catch { }
            });

            // 2) Optional web search (with instant cancel support via Task.WhenAny).
            if (wantSearch)
            {
                AiWebSearchResult sres = null;
                try
                {
                    var searchTask = AiWebSearch.SearchAsync(text, 8, 9000);
                    var cancelTask = Task.Delay(Timeout.Infinite, token);
                    var done = await Task.WhenAny(searchTask, cancelTask).ConfigureAwait(false);
                    if (done == cancelTask)
                    {
                        // User pressed Stop while searching.
                        botTurn.Search.State = "fail";
                        botTurn.Search.Error = AiUiCommon.Tr("已停止生成");
                        botTurn.Error = AiUiCommon.Tr("已停止生成");
                        botTurn.Aborted = true;
                        runningCleanup(null);
                        return;
                    }
                    sres = await searchTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    botTurn.Search.State = "fail";
                    botTurn.Search.Error = AiUiCommon.Tr("已停止生成");
                    botTurn.Error = AiUiCommon.Tr("已停止生成");
                    botTurn.Aborted = true;
                    runningCleanup(null);
                    return;
                }
                catch (Exception ex)
                {
                    botTurn.Search.State = "fail";
                    botTurn.Search.Error = ex.Message;
                }

                if (stopRequested || token.IsCancellationRequested)
                {
                    botTurn.Search.State = "fail";
                    botTurn.Search.Error = AiUiCommon.Tr("已停止生成");
                    botTurn.Error = AiUiCommon.Tr("已停止生成");
                    botTurn.Aborted = true;
                    runningCleanup(null);
                    return;
                }

                if (sres != null && sres.Ok && sres.Results != null && sres.Results.Count > 0)
                {
                    botTurn.Search = new AiSearchState
                    {
                        State = "done",
                        Query = sres.Query,
                        Engine = sres.Engine,
                        Cached = sres.Cached,
                        TookMs = sres.TookMs,
                        Results = sres.Results.Take(8).ToList()
                    };
                }
                else
                {
                    botTurn.Search = new AiSearchState
                    {
                        State = "fail",
                        Query = text,
                        Error = sres?.Error ?? "没有拿到搜索结果"
                    };
                }
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed) return;
                        // Re-render only search card cleanly before streaming starts
                        RenderAllMessages();
                    }
                    catch { }
                });
            }

            // 3) Build API messages preserving byte-for-byte user prefixes (prompt caching friendly).
            string apiContent = (text.Length > 4000 ? text.Substring(0, 4000) : text) + AiContextBuilder.BuildSearchContext(botTurn.Search);
            userTurn.ApiContent = apiContent;

            int botIdx = turns.IndexOf(botTurn);
            var history = turns.Take(botIdx < 0 ? turns.Count : botIdx)
                .Where(m => !m.LocalOnlyReply)
                .TakeLast(60)
                .ToList();

            string langName = AiUiCommon.ReplyLangName();
            string systemPrompt = AiContextBuilder.BuildChatSystemPrompt(scan, langName);
            var apiMessages = new List<AiChatMessage> { new AiChatMessage("system", systemPrompt) };
            foreach (var m in history)
            {
                if (m.Role == "user")
                {
                    string c = string.IsNullOrEmpty(m.ApiContent) ? m.Content : m.ApiContent;
                    if (!string.IsNullOrEmpty(c)) apiMessages.Add(new AiChatMessage("user", c.Substring(0, Math.Min(12000, c.Length))));
                }
                else if (m.Role == "assistant" && !string.IsNullOrEmpty(m.Content))
                {
                    apiMessages.Add(new AiChatMessage("assistant", m.Content.Substring(0, Math.Min(8000, m.Content.Length))));
                }
            }

            string currentModel = prof.Model;
            var options = new AiApiClient.ChatOptions
            {
                RequestId = reqId,
                Messages = apiMessages,
                Stream = true,
                Temperature = 0.3,
                TimeoutMs = AiLogic.ChatTimeoutMs,
                FirstContentTimeoutMs = AiLogic.FirstContentTimeoutMs(AiLogic.NormalizeThinking(thinkingOverride ?? prof.Thinking)),
                ThinkingOverride = thinkingOverride,
                OnDelta = delta =>
                {
                    if (string.IsNullOrEmpty(delta) || stopRequested || token.IsCancellationRequested) return;
                    lock (botTurn) { botTurn.Content += delta; }
                    ScheduleStreamPaint(botTurn);
                },
                OnReasoning = r =>
                {
                    if (string.IsNullOrEmpty(r)) return;
                    int chars = 0;
                    lock (botTurn) { botTurn.ReasoningChars += r.Length; chars = botTurn.ReasoningChars; }
                    if (chars % 150 < 30) PaintReasoningStatus(botTurn, chars);
                }
            };

            AiChatResult res;
            try
            {
                res = await AiApiClient.ChatAsync(prof, AiConfigStore.GetKey(prof), options, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                res = new AiChatResult { Ok = false, Aborted = true, Code = "aborted", Error = "已取消" };
            }
            catch (Exception ex)
            {
                res = new AiChatResult { Ok = false, Code = "network", Error = ex.Message };
            }

            string partialContent;
            lock (botTurn) partialContent = botTurn.Content;
            if (!string.IsNullOrEmpty(res.Content) && res.Content.Length > partialContent.Length)
                partialContent = res.Content;

            runningCleanup(() =>
            {
                botTurn.Content = partialContent ?? "";
                botTurn.ElapsedMs = res.ElapsedMs;
                if (res.Aborted)
                {
                    if (string.IsNullOrEmpty(botTurn.Content))
                    {
                        botTurn.Error = AiUiCommon.Tr("已停止生成");
                        botTurn.Aborted = true;
                    }
                }
                else if (res.Ok)
                {
                    if (!string.IsNullOrEmpty(res.Content)) botTurn.Content = res.Content;
                    if (string.IsNullOrWhiteSpace(botTurn.Content))
                    {
                        botTurn.Error = "模型没有返回正文内容，可点击下方「重试」或「关闭思考重试」。";
                        botTurn.ErrorCode = "empty_response";
                    }
                    else
                    {
                        botTurn.Model = res.Model ?? prof.Model;
                        botTurn.Usage = res.Usage;
                        botTurn.ReasoningChars = res.ReasoningChars > 0 ? res.ReasoningChars : botTurn.ReasoningChars;
                    }
                }
                else
                {
                    botTurn.Error = AiLogic.DescribeErrorForUi(res);
                    if (string.IsNullOrWhiteSpace(botTurn.Error))
                        botTurn.Error = "AI 请求失败（未返回具体原因），请点「重试」或检查模型设置。";
                    botTurn.ErrorCode = res.Code ?? "";
                }
            });
        }

        void runningCleanup(Action applyFinal)
        {
            try
            {
                applyFinal?.Invoke();
            }
            catch { }
            busy = false;
            stopRequested = false;
            activeBotTurn = null;
            activeStreamingTextTv = null;
            activeStreamingStatusTv = null;
            currentRequestId = "";
            try { currentCts?.Dispose(); } catch { }
            currentCts = null;
            AiConfigStore.SaveHistory(turns);

            act.RunOnUiThread(() =>
            {
                try
                {
                    if (disposed) return;
                    RefreshComposerState();
                    RenderAllMessages();
                    ScrollToBottom(false);
                }
                catch (Exception ex) { Console.WriteLine("chat final render err: " + ex); }
            });
        }

        void ScheduleStreamPaint(AiChatTurn botTurn)
        {
            if (streamPaintPending) return;
            long now = Environment.TickCount64;
            long wait = Math.Max(0, 110 - (now - lastStreamPaintMs));
            streamPaintPending = true;
            Task.Run(async () =>
            {
                if (wait > 0) await Task.Delay((int)wait).ConfigureAwait(false);
                streamPaintPending = false;
                if (disposed) return;
                string snapshot;
                int rchars;
                lock (botTurn) { snapshot = botTurn.Content; rchars = botTurn.ReasoningChars; }
                if (snapshot.Length == 0) return;

                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed) return;
                        if (!ReferenceEquals(activeBotTurn, botTurn)) return;
                        bool pin = IsNearBottom();
                        if (activeStreamingTextTv != null)
                            activeStreamingTextTv.TextFormatted = AiMarkdownLite.Build(act, snapshot);
                        if (activeStreamingStatusTv != null)
                            activeStreamingStatusTv.Text = $"AI 正在回复…（{snapshot.Length} 字" +
                                (rchars > 0 ? $" · 思考 {rchars} 字" : "") + "）";
                        lastStreamPaintMs = Environment.TickCount64;
                        if (pin) ScrollToBottom(false);
                    }
                    catch { }
                });
            });
        }

        void PaintReasoningStatus(AiChatTurn botTurn, int chars)
        {
            act.RunOnUiThread(() =>
            {
                try
                {
                    if (disposed || !ReferenceEquals(activeBotTurn, botTurn)) return;
                    if (string.IsNullOrEmpty(botTurn.Content) && activeStreamingStatusTv != null)
                        activeStreamingStatusTv.Text = AiUiCommon.Tr("模型思考中（已输出思考 {0} 字，正文稍候流出）…", chars);
                }
                catch { }
            });
        }

        bool IsNearBottom()
        {
            try
            {
                return chatScroll.Height + chatScroll.ScrollY >= messagesHost.Height - AiUiCommon.Dp(act, 180);
            }
            catch { return true; }
        }

        void ScrollToBottom(bool force)
        {
            try
            {
                if (disposed || chatScroll == null) return;
                bool pin = force || IsNearBottom();
                if (!pin) return;
                chatScroll.Post(() =>
                {
                    try
                    {
                        if (disposed || chatScroll == null) return;
                        chatScroll.ScrollTo(0, messagesHost.Height + AiUiCommon.Dp(act, 200));
                    }
                    catch { }
                });
            }
            catch { }
        }
    }

    internal static class AiChatPage
    {
        public static void Open(Activity act)
        {
            if (act == null || act.IsFinishing || act.IsDestroyed) return;
            Task.Run(() =>
            {
                var history = AiConfigStore.LoadHistorySync();
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (act.IsFinishing || act.IsDestroyed) return;
                        AiChatController ctrl = null;
                        SlicerMotion.PushCustomPage(act,
                            AiUiCommon.Tr("AI 助手"),
                            AiUiCommon.Tr("模组问答 · 前置自检 · 联网搜索 · 日志分析"),
                            () =>
                            {
                                ctrl = new AiChatController(act, history, out var view);
                                return view;
                            },
                            topBarActions =>
                            {
                                var manage = AiUiCommon.Label(act, AiUiCommon.Tr("模型"), 11.5f, UiKit.AccentDeep, true);
                                manage.Gravity = GravityFlags.Center;
                                manage.SetPadding(AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 6), AiUiCommon.Dp(act, 6), AiUiCommon.Dp(act, 6));
                                manage.Background = UiKit.RoundRect(act, UiKit.AccentSoft, 14f);
                                manage.Clickable = true;
                                manage.Click += (s, e) =>
                                {
                                    try { AiModelManagerPage.Open(act); } catch { }
                                };
                                topBarActions.AddView(manage, new LinearLayout.LayoutParams(
                                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                            },
                            () => { ctrl?.Dispose(); });
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("Open AiChatPage err: " + ex);
                        AiUiCommon.Toast("打开 AI 页面失败：" + ex.Message);
                    }
                });
            });
        }
    }
}
