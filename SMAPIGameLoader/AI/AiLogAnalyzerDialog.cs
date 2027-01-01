using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Method;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    internal sealed class AiLogAnalyzerDialog : Dialog
    {
        readonly Activity act;
        readonly MaxHeightScrollView scroll;
        readonly LinearLayout bodyHost;
        readonly LinearLayout bottomBar;
        readonly View rootCard;
        readonly TextView primaryBtn;
        readonly TextView closeBtn;

        CancellationTokenSource streamCts;
        bool closed;
        bool running;
        bool usePreviousLog;
        string currentRaw = "";
        AiSmapiLogSummary currentParsed = new AiSmapiLogSummary();
        StringBuilder streamText = new StringBuilder();
        int reasoningChars;
        TextView metaTv, localBoxText, aiStatusTv, aiTextTv, aiMetaTv, keyHintTv;
        LinearLayout localCard, aiCard, keyBanner;
        long lastUiRenderMs;
        bool uiRenderPending;

        public AiLogAnalyzerDialog(Activity act) : base(act)
        {
            this.act = act;
            RequestWindowFeature((int)WindowFeatures.NoTitle);
            SetCanceledOnTouchOutside(true);

            bool landscape = UiKit.IsLandscape(act);
            int screenH = act.Resources.DisplayMetrics.HeightPixels;
            int screenW = act.Resources.DisplayMetrics.WidthPixels;

            var card = AiUiCommon.VBox(act);
            rootCard = card;
            card.SetPadding(AiUiCommon.Dp(act, 16), AiUiCommon.Dp(act, 14),
                AiUiCommon.Dp(act, 16), AiUiCommon.Dp(act, 14));
            card.Background = UiKit.RoundRect(act, Color.Rgb(251, 253, 255), 20f, UiKit.Stroke, 1f);

            // Top row
            var topRow = AiUiCommon.HBox(act);
            topRow.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("SMAPI 日志分析"), 17f, UiKit.TextMain, true), AiUiCommon.WeightLp(act, 1f));
            closeBtn = AiUiCommon.Label(act, "✕", 16f, UiKit.TextMuted, true);
            closeBtn.Gravity = GravityFlags.Center;
            closeBtn.SetPadding(0, 0, AiUiCommon.Dp(act, 2), 0);
            closeBtn.Clickable = true;
            closeBtn.Click += (s, e) => { try { Dismiss(); } catch { } };
            topRow.AddView(closeBtn, new LinearLayout.LayoutParams(AiUiCommon.Dp(act, 32), AiUiCommon.Dp(act, 32)));
            card.AddView(topRow);

            card.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("本地规则诊断免费秒出 · AI 深度分析按需点击（不自动消耗 Token）"), 10.5f, UiKit.TextMuted, false),
                AiUiCommon.Lp(act, -1, -1, 0, 3, 0, 8));

            // Log selector row
            var tabsRow = AiUiCommon.HBox(act);
            var latestChip = AiUiCommon.Chip(act, AiUiCommon.Tr("SMAPI 当前日志"), !usePreviousLog, () => SwitchLog(false));
            var prevChip = AiUiCommon.Chip(act, AiUiCommon.Tr("SMAPI 上一次日志"), usePreviousLog, () => SwitchLog(true));
            latestChip.Tag = "latest";
            prevChip.Tag = "prev";
            tabsRow.AddView(latestChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 8) });
            tabsRow.AddView(prevChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            tabsRow.Id = View.GenerateViewId();
            card.AddView(tabsRow, AiUiCommon.MatchLp(act, 0, 0, 0, 8));

            // Scrollable content
            scroll = new MaxHeightScrollView(act) { MaxHeightPx = (int)(screenH * (landscape ? 0.50f : 0.54f)) };
            bodyHost = AiUiCommon.VBox(act);

            metaTv = AiUiCommon.Label(act, AiUiCommon.Tr("正在读取日志…"), 11f, UiKit.TextMuted, false);
            bodyHost.AddView(metaTv);

            // Local rule diagnosis card (always shown first)
            localCard = AiUiCommon.Card(act, 14f);
            localCard.Background = UiKit.RoundRect(act, Color.Rgb(249, 252, 255), 14f, Color.Rgb(218, 234, 245), 1f);
            localCard.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10));
            localCard.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("本地规则诊断（即时）"), 13f, UiKit.TextMain, true));
            localBoxText = AiUiCommon.Label(act, "", 11.5f, UiKit.TextMain, false);
            localBoxText.SetLineSpacing(AiUiCommon.Dp(act, 2), 1.22f);
            localCard.AddView(localBoxText, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));

            var localBtns = AiUiCommon.HBox(act);
            var copyCompact = AiUiCommon.Chip(act, AiUiCommon.Tr("复制精简日志"), false, () =>
            {
                if (string.IsNullOrEmpty(currentRaw)) { AiUiCommon.Toast(AiUiCommon.Tr("当前日志为空")); return; }
                AiUiCommon.CopyText(act, AiContextBuilder.CompactSmapiLog(currentRaw), AiUiCommon.Tr("已复制精简日志"));
            }, 10.5f);
            var copyFull = AiUiCommon.Chip(act, AiUiCommon.Tr("复制完整日志"), false, () =>
            {
                if (string.IsNullOrEmpty(currentRaw)) { AiUiCommon.Toast(AiUiCommon.Tr("当前日志为空")); return; }
                AiUiCommon.CopyText(act, currentRaw, AiUiCommon.Tr("已复制完整日志（超大会自动导出 txt）"));
            }, 10.5f);
            var deepseekWeb = AiUiCommon.Chip(act, AiUiCommon.Tr("交给 DeepSeek 网页分析"), true, () =>
            {
                if (string.IsNullOrEmpty(currentRaw)) { AiUiCommon.Toast(AiUiCommon.Tr("当前日志为空")); return; }
                string prompt = AiContextBuilder.BuildExternalLogPrompt(currentRaw);
                AiUiCommon.CopyText(act, prompt, AiUiCommon.Tr("已复制分析提示词与日志（超大已导出 txt）"));
                AiUiCommon.OpenExternal(act, "https://chat.deepseek.com/");
            }, 10.5f);
            var chipScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
            var chipRow = AiUiCommon.HBox(act);
            chipRow.AddView(copyCompact, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 6) });
            chipRow.AddView(copyFull, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 6) });
            chipRow.AddView(deepseekWeb, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            chipScroll.AddView(chipRow, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            localCard.AddView(chipScroll, AiUiCommon.MatchLp(act, 0, 10, 0, 0));
            bodyHost.AddView(localCard, AiUiCommon.MatchLp(act, 0, 8, 0, 0));

            // Key hint banner
            keyBanner = AiUiCommon.Card(act, 14f);
            keyBanner.Background = UiKit.RoundRect(act, Color.Rgb(249, 252, 255), 14f, Color.Rgb(218, 234, 245), 1f);
            keyBanner.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10));
            keyHintTv = AiUiCommon.Label(act, "", 11.5f, UiKit.TextMain, false);
            keyBanner.AddView(keyHintTv);
            var addModelChip = AiUiCommon.PillButton(act, AiUiCommon.Tr("去添加 / 管理模型"), true, 36f, 11.5f);
            addModelChip.Click += (s, e) =>
            {
                try
                {
                    Dismiss();
                    AiModelManagerPage.Open(act);
                }
                catch (Exception ex) { Console.WriteLine(ex); }
            };
            keyBanner.AddView(addModelChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 38)) { TopMargin = AiUiCommon.Dp(act, 8) });
            bodyHost.AddView(keyBanner, AiUiCommon.Lp(act, -1, -1, 0, 8, 0, 0));

            // AI analysis card
            aiCard = AiUiCommon.Card(act, 14f);
            aiCard.Background = UiKit.RoundRect(act, Color.Rgb(249, 252, 255), 14f, Color.Rgb(218, 234, 245), 1f);
            aiCard.SetPadding(AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 12), AiUiCommon.Dp(act, 10));
            var aiHeadRow = AiUiCommon.HBox(act);
            aiHeadRow.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("AI 深度分析"), 13f, UiKit.TextMain, true), AiUiCommon.WeightLp(act, 1f));
            aiStatusTv = AiUiCommon.Label(act, "", 10.5f, UiKit.TextMuted, false);
            aiHeadRow.AddView(aiStatusTv);
            aiCard.AddView(aiHeadRow);

            aiTextTv = AiUiCommon.Label(act, "", 12.5f, UiKit.TextMain, false);
            aiTextTv.SetLineSpacing(AiUiCommon.Dp(act, 3), 1.24f);
            aiTextTv.SetTextIsSelectable(false);
            aiTextTv.MovementMethod = LinkMovementMethod.Instance;
            aiCard.AddView(aiTextTv, AiUiCommon.Lp(act, -1, -1, 0, 8, 0, 0));

            aiMetaTv = AiUiCommon.Label(act, "", 10f, UiKit.TextMuted, false);
            aiMetaTv.Visibility = ViewStates.Gone;
            aiCard.AddView(aiMetaTv, AiUiCommon.Lp(act, -1, -1, 0, 8, 0, 0));

            var aiBtnRow = AiUiCommon.HBox(act);
            aiBtnRow.SetGravity(GravityFlags.Right | GravityFlags.CenterVertical);
            var stopBtn = AiUiCommon.Chip(act, AiUiCommon.Tr("停止生成"), false, () => StopStream(), 10.5f);
            stopBtn.Tag = "stop";
            var retryThinkOff = AiUiCommon.Chip(act, AiUiCommon.Tr("关闭思考重试"), false, () => StartAiAnalysis(true), 10.5f);
            retryThinkOff.Tag = "retryOff";
            var copyAiBtn = AiUiCommon.Chip(act, AiUiCommon.Tr("复制分析结果"), false, () =>
            {
                if (streamText.Length > 0) AiUiCommon.CopyText(act, streamText.ToString(), AiUiCommon.Tr("已复制 AI 分析结果"));
            }, 10.5f);
            copyAiBtn.Tag = "copyAi";

            aiBtnRow.AddView(retryThinkOff, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 6) });
            aiBtnRow.AddView(stopBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = AiUiCommon.Dp(act, 6) });
            aiBtnRow.AddView(copyAiBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            var aiBtnScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
            aiBtnScroll.AddView(aiBtnRow, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            aiCard.AddView(aiBtnScroll, AiUiCommon.MatchLp(act, 0, 8, 0, 0));

            bodyHost.AddView(aiCard, AiUiCommon.MatchLp(act, 0, 8, 0, 4));

            scroll.AddView(bodyHost, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            card.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Fixed bottom action bar
            bottomBar = AiUiCommon.HBox(act);
            bottomBar.SetPadding(0, AiUiCommon.Dp(act, 10), 0, 0);
            primaryBtn = AiUiCommon.PillButton(act, "AI 分析日志", true, 44f, 13f);
            primaryBtn.Click += (s, e) =>
            {
                if (running) StopStream();
                else if (!AiConfigStore.IsEnabled || !AiConfigStore.HasActiveKey)
                {
                    try
                    {
                        Dismiss();
                        AiModelManagerPage.Open(act);
                    }
                    catch { }
                }
                else StartAiAnalysis(false);
            };
            bottomBar.AddView(primaryBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 44)));
            card.AddView(bottomBar);

            SetContentView(card);
            Show();

            var w = Window;
            if (w != null)
            {
                w.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                w.SetDimAmount(0.40f);
                w.AddFlags(WindowManagerFlags.DimBehind);
                w.SetGravity(GravityFlags.Center);
                w.SetSoftInputMode(SoftInput.AdjustResize);
                int width = Math.Min(AiUiCommon.Dp(act, 620), screenW - AiUiCommon.Dp(act, 28));
                w.SetLayout(width, ViewGroup.LayoutParams.WrapContent);
            }
            UiKit.AnimateDialogIn(card);

            RefreshKeyBanner();
            RefreshButtons();
            UpdateTabChips();
            LoadLogAsync(false);
        }

        void UpdateTabChips()
        {
            // Rebuild chip styles by finding chips via tag
            var parent = (ViewGroup)scroll.Parent;
            void Find(View v)
            {
                if (v is TextView tv)
                {
                    if ("latest".Equals(tv.Tag)) RestyleChip(tv, !usePreviousLog, AiUiCommon.Tr("SMAPI 当前日志"));
                    if ("prev".Equals(tv.Tag)) RestyleChip(tv, usePreviousLog, AiUiCommon.Tr("SMAPI 上一次日志"));
                }
                if (v is ViewGroup vg) for (int i = 0; i < vg.ChildCount; i++) { var child = vg.GetChildAt(i); if (child != null) Find(child); }
            }
            try { Find(rootCard); } catch { }
        }

        static void RestyleChip(TextView tv, bool selected, string label)
        {
            tv.Text = AiUiCommon.Tr(label);
            tv.SetTextColor(selected ? Color.White : UiKit.TextMain);
            tv.Background = UiKit.RoundRect(tv.Context, selected ? UiKit.Accent : UiKit.AccentSoft, 14f,
                selected ? (Color?)null : UiKit.AccentBorder, 1f);
        }

        void SwitchLog(bool previous)
        {
            if (usePreviousLog == previous) return;
            StopStream();
            usePreviousLog = previous;
            UpdateTabChips();
            streamText.Clear();
            aiTextTv.Text = "";
            aiStatusTv.Text = "";
            aiMetaTv.Visibility = ViewStates.Gone;
            LoadLogAsync(true);
        }

        async void LoadLogAsync(bool keepSelection)
        {
            string path = usePreviousLog ? LogParser.PreviousSmapiLogPath : LogParser.SmapiLogPath;
            metaTv.Text = AiUiCommon.Tr("正在读取日志…");
            string raw = await Task.Run(() => ReadSharedFile(path)).ConfigureAwait(false);
            if (closed) return;

            AiSmapiLogSummary parsed = await Task.Run(() => AiContextBuilder.ParseSmapiLogLocal(raw)).ConfigureAwait(false);
            if (closed) return;
            act.RunOnUiThread(() =>
            {
                try
                {
                    if (closed) return;
                    currentRaw = raw ?? "";
                    currentParsed = parsed;
                    if (string.IsNullOrWhiteSpace(currentRaw))
                    {
                        metaTv.Text = $"未找到日志文件：{System.IO.Path.GetFileName(path)}\n（游戏还没启动过或该份日志尚未生成）";
                        localBoxText.Text = "本地诊断暂无数据：先运行一次星露谷物语生成 SMAPI 日志后再来看。";
                    }
                    else
                    {
                        string smapiV = string.IsNullOrEmpty(parsed.Smapi) ? "-" : parsed.Smapi;
                        string gameV = string.IsNullOrEmpty(parsed.Game) ? "-" : parsed.Game;
                        metaTv.Text = $"SMAPI {smapiV} · 游戏 {gameV} · 共 {parsed.TotalLines} 行 · 跳过 {parsed.Skipped} · 错误 {parsed.Errors.Count} · 警告 {parsed.Warnings.Count}";

                        var sb = new StringBuilder();
                        int shown = 0;
                        foreach (var e in parsed.Errors.Take(4))
                        {
                            sb.AppendLine($"[错误] {(string.IsNullOrEmpty(e.Mod) ? "" : e.Mod + "：")}{TrimLine(e.Message, 110)}");
                            shown++;
                        }
                        int warnShown = 0;
                        foreach (var w in parsed.Warnings)
                        {
                            if (shown >= 7 || warnShown >= 3) break;
                            string tag = w.Kind == "skip" ? "未加载" : "警告";
                            sb.AppendLine($"[{tag}] {(string.IsNullOrEmpty(w.Mod) ? "" : w.Mod + "：")}{TrimLine(w.Message, 110)}");
                            shown++; warnShown++;
                        }
                        if (shown == 0)
                            sb.Append("未发现 ERROR 或模组跳过记录，本次日志看起来很干净。");
                        else if (parsed.Errors.Count > 4 || parsed.Warnings.Count > warnShown)
                            sb.AppendLine($"…其余 {Math.Max(0, parsed.Errors.Count - 4) + Math.Max(0, parsed.Warnings.Count - warnShown)} 条可在「复制精简日志」查看。");
                        localBoxText.Text = sb.ToString();
                    }
                    RefreshButtons();
                }
                catch (Exception ex) { Console.WriteLine("Log UI err: " + ex); }
            });
        }

        static string TrimLine(string s, int n)
        {
            s = (s ?? "").Replace("\n", " ").Replace("\r", " ").Trim();
            return s.Length > n ? s.Substring(0, n) + "…" : s;
        }

        static string ReadSharedFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return "";
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                    return sr.ReadToEnd();
            }
            catch
            {
                return "";
            }
        }

        void RefreshKeyBanner()
        {
            bool has = AiConfigStore.IsEnabled && AiConfigStore.HasActiveKey;
            keyBanner.Visibility = has ? ViewStates.Gone : ViewStates.Visible;
            if (!AiConfigStore.IsEnabled)
                keyHintTv.Text = AiUiCommon.Tr("AI 助手当前处于关闭状态。上方本地规则诊断仍可正常使用；想开启 AI 分析请点击下方按钮到模型页开启。");
            else
                keyHintTv.Text = AiUiCommon.Tr("还没有可用的模型 API Key。上方本地规则诊断与复制日志完全免费可用；配置模型 Key 后即可一键让 AI 深入解释报错与给出修复步骤。");
        }

        void RefreshButtons()
        {
            if (closed || primaryBtn == null) return;
            primaryBtn.Enabled = true;
            if (running)
            {
                primaryBtn.Text = AiUiCommon.Tr("停止生成");
            }
            else if (!AiConfigStore.IsEnabled || !AiConfigStore.HasActiveKey)
            {
                primaryBtn.Text = AiUiCommon.Tr("配置模型以启用 AI 分析");
            }
            else
            {
                primaryBtn.Text = string.IsNullOrEmpty(streamText.ToString()) ? AiUiCommon.Tr("开始 AI 深度分析") : AiUiCommon.Tr("重新 AI 分析");
            }

            // Show/hide inner chips by tag
            if (aiCard != null)
            {
                void Walk(View v)
                {
                    if (v is TextView tv && tv.Tag != null)
                    {
                        string tag = tv.Tag.ToString();
                        if (tag == "stop") tv.Visibility = running ? ViewStates.Visible : ViewStates.Gone;
                        else if (tag == "copyAi") tv.Visibility = streamText.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
                        else if (tag == "retryOff")
                        {
                            bool showRetry = !running && (aiStatusTv.Text.Contains("超时") || aiStatusTv.Text.Contains("思考") || aiStatusTv.Text.Contains("失败")) && (aiStatusTv.Tag != null && aiStatusTv.Tag.ToString() == "canRetryOff");
                            tv.Visibility = showRetry ? ViewStates.Visible : ViewStates.Gone;
                        }
                    }
                    if (v is ViewGroup vg) for (int i = 0; i < vg.ChildCount; i++) { var c = vg.GetChildAt(i); if (c != null) Walk(c); }
                }
                try { Walk(aiCard); } catch { }
            }
        }

        void StopStream()
        {
            try { streamCts?.Cancel(); } catch { }
        }

        public override void Dismiss()
        {
            if (!closed)
            {
                closed = true;
                try { streamCts?.Cancel(); } catch { }
            }
            try { base.Dismiss(); } catch { }
        }

        async void StartAiAnalysis(bool forceNoThinking)
        {
            if (closed || running) return;
            if (!AiConfigStore.IsEnabled || !AiConfigStore.HasActiveKey)
            {
                RefreshKeyBanner();
                AiUiCommon.Toast(AiUiCommon.Tr("请先配置模型 API Key"));
                return;
            }
            if (string.IsNullOrWhiteSpace(currentRaw))
            {
                AiUiCommon.Toast(AiUiCommon.Tr("当前日志文件为空或不存在"));
                return;
            }

            var profile = AiConfigStore.ActiveProfile;
            string apiKey = AiConfigStore.GetKey(profile);
            if (string.IsNullOrEmpty(apiKey)) { AiUiCommon.Toast(AiUiCommon.Tr("请先在模型设置中填写 API Key")); return; }

            running = true;
            streamText.Clear();
            reasoningChars = 0;
            aiStatusTv.Tag = "";
            aiStatusTv.Text = AiUiCommon.Tr("准备请求模型…");
            aiTextTv.Text = "…";
            aiMetaTv.Visibility = ViewStates.Gone;
            RefreshButtons();

            streamCts?.Cancel();
            streamCts = new CancellationTokenSource();
            var token = streamCts.Token;

            var scan = await AiUiCommon.ScanModsAsync(act).ConfigureAwait(false);
            if (closed || token.IsCancellationRequested) { running = false; return; }

            string systemPrompt = AiContextBuilder.BuildLogSystemPrompt(scan, AiUiCommon.ReplyLangName());
            string userPrompt = AiContextBuilder.BuildLogUserPrompt(currentParsed, currentRaw);
            if (usePreviousLog) userPrompt = "（下面分析的是上一次运行日志 SMAPI-previous.txt）\n\n" + userPrompt;

            long startMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var options = new AiApiClient.ChatOptions
            {
                Messages = new System.Collections.Generic.List<AiChatMessage>
                {
                    new AiChatMessage("system", systemPrompt),
                    new AiChatMessage("user", userPrompt)
                },
                Stream = true,
                Temperature = 0.2,
                MaxTokens = 4096,
                TimeoutMs = AiLogic.ChatTimeoutMs,
                ThinkingOverride = forceNoThinking ? "off" : profile.Thinking,
                OnDelta = delta =>
                {
                    if (string.IsNullOrEmpty(delta) || closed || token.IsCancellationRequested) return;
                    lock (streamText)
                    {
                        streamText.Append(delta);
                    }
                    ScheduleStreamRender();
                },
                OnReasoning = r =>
                {
                    if (string.IsNullOrEmpty(r)) return;
                    int len = Interlocked.Add(ref reasoningChars, r.Length);
                    if (len % 200 < 40)
                    {
                        act.RunOnUiThread(() =>
                        {
                            try { if (!closed && running) aiStatusTv.Text = AiUiCommon.Tr("模型思考中（已输出思考 {0} 字）…", len); } catch { }
                        });
                    }
                }
            };

            AiChatResult res;
            try
            {
                res = await AiApiClient.ChatAsync(profile, apiKey, options, token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                res = new AiChatResult { Ok = false, Code = "network", Error = ex.Message };
            }

            string partial;
            lock (streamText) partial = streamText.ToString();
            if (res != null && !string.IsNullOrEmpty(res.Content) && res.Content.Length > partial.Length) partial = res.Content;
            string finalText = partial;

            act.RunOnUiThread(() =>
            {
                try
                {
                    if (closed) return;
                    running = false;
                    long elapsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - startMs;

                    if (res != null && res.Ok)
                    {
                        if (string.IsNullOrWhiteSpace(finalText)) finalText = AiUiCommon.Tr("模型返回了空内容，建议关闭思考后重试。");
                        aiTextTv.TextFormatted = AiMarkdownLite.Build(act, finalText);
                        aiStatusTv.Text = AiUiCommon.Tr("✓ 分析完成");
                        aiStatusTv.SetTextColor(UiKit.AccentDeep);
                    }
                    else
                    {
                        string errMsg = AiLogic.DescribeErrorForUi(res);
                        if (!string.IsNullOrWhiteSpace(finalText))
                            aiTextTv.TextFormatted = AiMarkdownLite.Build(act, finalText + "\n\n---\n" + (res != null && res.Aborted ? "（已手动停止）" : "⚠ " + errMsg));
                        else
                            aiTextTv.TextFormatted = AiMarkdownLite.Build(act, res != null && res.Aborted ? "（已停止生成）" : "⚠ " + errMsg);

                        aiStatusTv.Text = res != null && res.Aborted ? AiUiCommon.Tr("已停止") : AiUiCommon.Tr("分析未完成");
                        aiStatusTv.SetTextColor(res != null && res.Aborted ? UiKit.TextMuted : Color.Rgb(205, 55, 55));
                        bool canRetry = res != null && (res.Code == "thinking_timeout" || res.Code == "timeout" || profile.Thinking != "off");
                        aiStatusTv.Tag = canRetry ? "canRetryOff" : "";
                    }

                    var u = res?.Usage;
                    string usageLine = $"模型：{res?.Model ?? profile.Model} · 耗时 {elapsed / 1000.0:0.0}s";
                    if (u != null && u.TotalTokens > 0)
                    {
                        usageLine += $" · Token {u.TotalTokens}（入 {u.PromptTokens} / 出 {u.CompletionTokens}";
                        if (u.CacheHitTokens.HasValue) usageLine += $"，缓存命中 {u.CacheHitTokens.Value}";
                        usageLine += "）";
                    }
                    aiMetaTv.Text = usageLine;
                    aiMetaTv.Visibility = ViewStates.Visible;
                    RefreshButtons();
                }
                catch (Exception ex) { Console.WriteLine("Log final UI err: " + ex); }
            });
        }

        void ScheduleStreamRender()
        {
            if (uiRenderPending) return;
            long now = Environment.TickCount64;
            long wait = Math.Max(0, 110 - (now - lastUiRenderMs));
            uiRenderPending = true;
            Task.Run(async () =>
            {
                if (wait > 0) await Task.Delay((int)wait).ConfigureAwait(false);
                uiRenderPending = false;
                if (closed || !running) return;
                string snapshot;
                lock (streamText) snapshot = streamText.ToString();
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (closed) return;
                        aiTextTv.TextFormatted = AiMarkdownLite.Build(act, snapshot);
                        if (running) aiStatusTv.Text = $"AI 分析中…（{snapshot.Length} 字）";
                        lastUiRenderMs = Environment.TickCount64;
                    }
                    catch { }
                });
            });
        }
    }

    internal static class AiLogAnalyzerLauncher
    {
        public static void Show(Activity act)
        {
            if (act == null || act.IsFinishing || act.IsDestroyed) return;
            try { new AiLogAnalyzerDialog(act); }
            catch (Exception ex)
            {
                Console.WriteLine("Show AiLogAnalyzerDialog err: " + ex);
                AiUiCommon.Toast("打开日志分析失败：" + ex.Message);
            }
        }
    }
}
