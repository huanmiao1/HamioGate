using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    internal sealed class AiModelManagerController
    {
        readonly Activity act;
        readonly FrameLayout rootHost;
        readonly SwitchCompat masterSwitch;
        readonly TextView masterSub;
        readonly Action onClosed;

        // 布局状态：竖屏单栏（列表/表单切换）；横屏双栏（左列表 + 右常驻表单）
        bool layoutBuilt;
        bool isLandscape;
        LinearLayout listHost;
        LinearLayout bottomBar;
        ScrollView scroll;
        LinearLayout formHost;
        LinearLayout formBottomBar;
        ScrollView formScroll;

        bool disposed;
        bool suppressSwitchEvent;
        SoftInput prevSoftInputMode;

        // Form state
        bool formOpen;
        string editingId = "";
        AiPreset selectedPreset;
        string thinking = "off";
        LinearLayout presetChipsHost, modelChipsHost, thinkingChipsHost;
        EditText nameEdit, baseUrlEdit, modelEdit, keyEdit;
        TextView keyHintTv, formErrorTv, testStatusTv, testBtnTv;
        bool formTestRunning;
        CancellationTokenSource formTestCts;

        public AiModelManagerController(Activity act, Action onClosed, out View root)
        {
            this.act = act;
            this.onClosed = onClosed;
            selectedPreset = AiPresets.All[0];
            try { prevSoftInputMode = act.Window?.Attributes?.SoftInputMode ?? SoftInput.AdjustUnspecified; } catch { }
            try { act.Window?.SetSoftInputMode(SoftInput.AdjustResize); } catch { }

            var rootBox = new FrameLayout(act);
            rootHost = rootBox;

            // Master AI switch card lives in listHost (top of list view).
            masterSwitch = new SwitchCompat(act);
            UiKit.StyleSwitch(masterSwitch);
            masterSub = AiUiCommon.Label(act, "", 11f, UiKit.TextMuted, false);
            masterSwitch.CheckedChange += (s, e) =>
            {
                if (suppressSwitchEvent || disposed) return;
                AiConfigStore.SetEnabled(e.IsChecked);
                RefreshMasterSub();
            };

            root = rootBox;
            RefreshUi();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { formTestCts?.Cancel(); } catch { }
            AiUiCommon.HideKeyboard(act);
            try
            {
                if (act.Window != null) act.Window.SetSoftInputMode(prevSoftInputMode);
            }
            catch { }
            try { onClosed?.Invoke(); } catch { }
        }

        static void DetachFromParent(View v)
        {
            try
            {
                if (v != null && v.Parent is ViewGroup vg) vg.RemoveView(v);
            }
            catch { }
        }

        void RefreshMasterSub()
        {
            if (masterSub == null) return;
            masterSub.Text = AiConfigStore.IsEnabled
                ? AiUiCommon.Tr("已开启：可在对话中问答模组、前置与攻略，支持联网搜索")
                : AiUiCommon.Tr("已关闭：暂停 AI 回答；本地规则诊断与模型测试仍可使用");
        }

        /// <summary>按屏幕方向搭一次根布局：竖屏单栏（列表/表单互斥），横屏双栏（左列表 + 右常驻表单）。</summary>
        void EnsureLayout()
        {
            if (layoutBuilt) return;
            layoutBuilt = true;
            isLandscape = UiKit.IsLandscape(act);
            rootHost.RemoveAllViews();

            listHost = AiUiCommon.VBox(act);
            scroll = new ScrollView(act)
            {
                VerticalScrollBarEnabled = false,
                OverScrollMode = OverScrollMode.Never,
                FillViewport = true
            };
            scroll.AddView(listHost, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            bottomBar = AiUiCommon.HBox(act);

            if (!isLandscape)
            {
                bottomBar.SetPadding(0, AiUiCommon.Dp(act, 10), 0, 0);
                var rootBox = AiUiCommon.VBox(act);
                rootBox.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
                rootBox.AddView(bottomBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 58)));
                rootHost.AddView(rootBox, new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                return;
            }

            bottomBar.SetPadding(0, AiUiCommon.Dp(act, 6), 0, 0);
            formHost = AiUiCommon.VBox(act);
            formScroll = new ScrollView(act)
            {
                VerticalScrollBarEnabled = false,
                OverScrollMode = OverScrollMode.Never,
                FillViewport = true
            };
            formScroll.AddView(formHost, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            formBottomBar = AiUiCommon.HBox(act);
            formBottomBar.SetPadding(0, AiUiCommon.Dp(act, 6), 0, 0);

            // 左列：启用开关 + 已保存模型列表 + 「+ 添加模型」
            var leftCol = AiUiCommon.VBox(act);
            leftCol.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            leftCol.AddView(bottomBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 50)));

            // 右列：编辑 / 新增表单 + 「取消 / 保存并使用」
            var rightCol = AiUiCommon.VBox(act);
            rightCol.SetPadding(AiUiCommon.Dp(act, 12), 0, 0, 0);
            rightCol.AddView(formScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
            rightCol.AddView(formBottomBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 50)));

            var row = new LinearLayout(act) { Orientation = Orientation.Horizontal };
            row.AddView(leftCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
            row.AddView(rightCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1.05f));
            rootHost.AddView(row, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        public void RefreshUi()
        {
            if (disposed) return;
            try
            {
                EnsureLayout();
                if (isLandscape)
                {
                    RenderListPane(false);
                    RenderFormPane();
                }
                else if (!formOpen)
                {
                    if (RenderListPane(true)) RenderFormPane();
                }
                else
                {
                    RenderFormPane();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("AiModelManager RefreshUi err: " + ex);
            }
        }

        /// <summary>只重绘模型列表窗格（横屏点卡片切换当前模型时不动右侧表单，避免正在输入的内容被清空）。</summary>
        void RefreshListPaneOnly()
        {
            if (disposed) return;
            try
            {
                EnsureLayout();
                if (isLandscape) RenderListPane(false);
                else RefreshUi();
            }
            catch (Exception ex)
            {
                Console.WriteLine("AiModelManager RefreshListPane err: " + ex);
            }
        }

        bool RenderListPane(bool allowAutoOpen)
        {
            listHost.RemoveAllViews();
            bottomBar.RemoveAllViews();

            // Master switch card
            var swCard = AiUiCommon.Card(act, 16f);
            var swRow = AiUiCommon.HBox(act);
            var swCol = AiUiCommon.VBox(act);
            swCol.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("启用 AI 助手"), 14f, UiKit.TextMain, true));
            // masterSub / masterSwitch 是跨次渲染复用的视图：先从上一次渲染的父容器摘下来，
            // 否则 AddView 会抛 “The specified child already has a parent”，RefreshUi 吞掉异常后整页变空白。
            DetachFromParent(masterSub);
            DetachFromParent(masterSwitch);
            swCol.AddView(masterSub);
            swRow.AddView(swCol, AiUiCommon.WeightLp(act, 1f));
            suppressSwitchEvent = true;
            masterSwitch.Checked = AiConfigStore.IsEnabled;
            suppressSwitchEvent = false;
            RefreshMasterSub();
            swRow.AddView(masterSwitch, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            swCard.AddView(swRow);
            listHost.AddView(swCard, AiUiCommon.MatchLp(act, 0, 0, 0, 10));

            var profiles = AiConfigStore.Profiles;
            var active = AiConfigStore.ActiveProfile;

            var headerRow = AiUiCommon.HBox(act);
            headerRow.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("已保存模型") + $"（{profiles.Count}/{AiLogic.MaxProfiles}）"), AiUiCommon.WeightLp(act, 1f));
            if (profiles.Count > 0)
                headerRow.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("点卡片切换当前模型"), 10.5f, UiKit.AccentDeep, false));
            listHost.AddView(headerRow, AiUiCommon.MatchLp(act, 2, 4, 2, 8));

            if (profiles.Count == 0)
            {
                var empty = AiUiCommon.Card(act, 16f);
                empty.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("还没有添加模型"), 14f, UiKit.TextMain, true));
                var sub = AiUiCommon.Label(act,
                    AiUiCommon.Tr("预设 DeepSeek 官方接口（deepseek-flash / deepseek-v4-pro），选「自定义」可接入任意 OpenAI 兼容中转。添加 API Key 后即可对话；不添加 Key 也能直接用本地规则检查缺失前置与日志。"),
                    12f, UiKit.TextMuted, false);
                sub.SetLineSpacing(AiUiCommon.Dp(act, 2), 1.25f);
                empty.AddView(sub, AiUiCommon.Lp(act, -1, -1, 0, 8, 0, 0));
                listHost.AddView(empty, AiUiCommon.Lp(act, -1, -1, 0, 0, 0, 8));
                if (allowAutoOpen && !isLandscape)
                {
                    // 竖屏首次进入且没有模型时，自动打开添加表单（横屏右侧表单常驻，不需要）
                    formOpen = true;
                    editingId = "";
                    selectedPreset = AiPresets.All[0];
                    thinking = "off";
                    return true;
                }
                return false;
            }

            foreach (var p in profiles)
            {
                bool isActive = active != null && p.Id == active.Id;
                var card = AiUiCommon.Card(act, 16f);
                card.Clickable = true;
                card.Background = UiKit.RoundRect(act, isActive ? UiKit.AccentSoft : Color.Rgb(249, 252, 255), 16f,
                    isActive ? UiKit.AccentBorder : Color.Rgb(218, 234, 245), 1f);
                UiKit.Pressable(card, 0.98f);

                string capturedId = p.Id;
                card.Click += (s, e) =>
                {
                    try
                    {
                        AiConfigStore.SetActive(capturedId);
                        RefreshListPaneOnly();
                        AiUiCommon.Toast(AiUiCommon.Tr("已切换当前模型"));
                    }
                    catch { }
                };

                var topRow = AiUiCommon.HBox(act);
                topRow.AddView(AiUiCommon.Label(act, p.DisplayLabel, 14.5f, UiKit.TextMain, true), AiUiCommon.WeightLp(act, 1f));
                if (isActive)
                {
                    topRow.AddView(AiUiCommon.Tag(act, AiUiCommon.Tr("当前使用"), UiKit.Accent, Color.White, 9.5f));
                }
                card.AddView(topRow, AiUiCommon.MatchLp(act));

                string detail = p.Model + (p.Thinking != "off" ? "  ·  " + AiLogic.ThinkingLabel(p.Thinking) : "");
                card.AddView(AiUiCommon.Label(act, detail, 11.5f, UiKit.AccentDeep, false), AiUiCommon.MatchLp(act, 0, 5, 0, 0));
                card.AddView(AiUiCommon.Label(act, p.BaseUrl, 10.5f, UiKit.TextMuted, false), AiUiCommon.Lp(act, -1, -1, 0, 3, 0, 0));

                string keyLine = p.HasKey ? (string.IsNullOrEmpty(p.KeyHint) ? AiUiCommon.Tr("API Key 已保存") : "Key " + p.KeyHint) : AiUiCommon.Tr("未填写 API Key");
                card.AddView(AiUiCommon.Label(act, keyLine, 10.5f, p.HasKey ? UiKit.TextMuted : Color.Rgb(200, 80, 40), false),
                    AiUiCommon.Lp(act, -1, -1, 0, 4, 0, 0));

                var statusTv = AiUiCommon.Label(act, "", 11f, UiKit.TextMuted, false);
                statusTv.Visibility = ViewStates.Gone;
                card.AddView(statusTv, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));

                var btnRow = AiUiCommon.HBox(act);
                btnRow.SetGravity(GravityFlags.CenterVertical);
                btnRow.SetPadding(0, AiUiCommon.Dp(act, 8), 0, 0);
                int btnH = AiUiCommon.Dp(act, 34);
                int btnGap = AiUiCommon.Dp(act, 8);

                var testBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("测试"), false, 34f, 11f);
                testBtn.Click += async (s, e) =>
                {
                    if (!testBtn.Enabled) return;
                    testBtn.Enabled = false;
                    testBtn.Text = AiUiCommon.Tr("测试中…");
                    statusTv.Visibility = ViewStates.Visible;
                    statusTv.Text = AiUiCommon.Tr("正在连接模型…");
                    statusTv.SetTextColor(UiKit.TextMuted);
                    try
                    {
                        string key = AiConfigStore.GetKey(p);
                        var res = await AiApiClient.TestProfileAsync(p.BaseUrl, p.Model, key, CancellationToken.None).ConfigureAwait(false);
                        act.RunOnUiThread(() =>
                        {
                            try
                            {
                                if (disposed || statusTv == null) return;
                                testBtn.Enabled = true;
                                testBtn.Text = AiUiCommon.Tr("测试");
                                statusTv.Visibility = ViewStates.Visible;
                                if (res.Ok)
                                {
                                    statusTv.Text = $"✓ {res.LatencyMs}ms · 回复：{res.Reply}";
                                    statusTv.SetTextColor(UiKit.AccentDeep);
                                }
                                else
                                {
                                    statusTv.Text = "✗ " + (res.Error ?? AiUiCommon.Tr("连接失败"));
                                    statusTv.SetTextColor(Color.Rgb(205, 60, 60));
                                }
                            }
                            catch { }
                        });
                    }
                    catch (Exception ex)
                    {
                        act.RunOnUiThread(() =>
                        {
                            try
                            {
                                testBtn.Enabled = true;
                                testBtn.Text = AiUiCommon.Tr("测试");
                                statusTv.Visibility = ViewStates.Visible;
                                statusTv.Text = ex.Message;
                                statusTv.SetTextColor(Color.Rgb(205, 60, 60));
                            }
                            catch { }
                        });
                    }
                };
                btnRow.AddView(testBtn, new LinearLayout.LayoutParams(0, btnH, 1f));

                var editBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("编辑"), false, 34f, 11f);
                editBtn.Click += (s, e) =>
                {
                    OpenFormFor(p);
                };
                btnRow.AddView(editBtn, new LinearLayout.LayoutParams(0, btnH, 1f) { LeftMargin = btnGap });

                var delBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("删除"), false, 34f, 11f);
                delBtn.SetTextColor(Color.Rgb(200, 60, 60));
                delBtn.Click += (s, e) =>
                {
                    string delId = p.Id;
                    AiConfirmDialog.Show(act, AiUiCommon.Tr("删除模型"), $"确定删除「{p.DisplayLabel}」的模型配置吗？本机保存的该模型 API Key 也会一并清除。",
                        AiUiCommon.Tr("删除"), async () =>
                        {
                            await AiConfigStore.DeleteProfileAsync(delId);
                            act.RunOnUiThread(() =>
                            {
                                if (disposed) return;
                                try
                                {
                                    bool wasEditing = editingId == delId;
                                    if (wasEditing)
                                    {
                                        formOpen = false;
                                        editingId = "";
                                        selectedPreset = AiPresets.All[0];
                                        thinking = "off";
                                    }
                                    EnsureLayout();
                                    if (isLandscape)
                                    {
                                        RenderListPane(false);
                                        if (wasEditing) RenderFormPane();
                                    }
                                    else
                                    {
                                        RefreshUi();
                                    }
                                }
                                catch (Exception ex) { Console.WriteLine("AiModelManager delete err: " + ex); }
                            });
                        }, danger: true);
                };
                btnRow.AddView(delBtn, new LinearLayout.LayoutParams(0, btnH, 1f) { LeftMargin = btnGap });

                card.AddView(btnRow, AiUiCommon.MatchLp(act));
                listHost.AddView(card, AiUiCommon.MatchLp(act, 0, 0, 0, 10));
            }

            var addBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("+ 添加模型"), true, 44f, 13f);
            addBtn.Click += (s, e) =>
            {
                OpenFormFor(null);
            };
            bottomBar.AddView(addBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, AiUiCommon.Dp(act, 44)));
            return false;
        }

        void OpenFormFor(AiProfile p)
        {
            EnsureLayout();
            formOpen = true;
            editingId = p?.Id ?? "";
            thinking = p != null ? AiLogic.NormalizeThinking(p.Thinking) : "off";
            if (p != null)
                selectedPreset = AiPresets.All.FirstOrDefault(x => x.Id == p.Provider)
                    ?? AiPresets.All.FirstOrDefault(x => x.Id == AiPresets.GuessProvider(p.BaseUrl))
                    ?? AiPresets.Find("custom");
            else
                selectedPreset = AiPresets.All[0];
            formTestRunning = false;
            AiUiCommon.HideKeyboard(act);
            if (isLandscape)
            {
                RenderFormPane();
                formScroll.Post(() => { try { formScroll.ScrollTo(0, 0); } catch { } });
            }
            else
            {
                RefreshUi();
                scroll.Post(() => { try { scroll.ScrollTo(0, 0); } catch { } });
            }
        }

        void RenderFormPane()
        {
            var host = isLandscape ? formHost : listHost;
            var bottom = isLandscape ? formBottomBar : bottomBar;
            if (host == null || bottom == null)
            {
                Console.WriteLine("AiModelManager RenderFormPane: host missing");
                return;
            }
            host.RemoveAllViews();
            bottom.RemoveAllViews();
            formTestCts?.Cancel();
            formTestCts = new CancellationTokenSource();

            bool isEdit = !string.IsNullOrEmpty(editingId);
            AiProfile existing = isEdit ? AiConfigStore.Profiles.FirstOrDefault(x => x.Id == editingId) : null;

            var formCard = AiUiCommon.Card(act, 16f);
            formCard.Background = UiKit.RoundRect(act, Color.Argb(244, 252, 253, 255), 16f, UiKit.Stroke, 1f);

            formCard.AddView(AiUiCommon.Label(act,
                isEdit ? AiUiCommon.Tr("编辑模型") : AiUiCommon.Tr("添加 AI 模型"), 15.5f, UiKit.TextMain, true));

            // Preset chips
            formCard.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("选择服务商预设（自动填接口地址与模型）")), AiUiCommon.Lp(act, -1, -1, 0, 12, 0, 6));
            var presetScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
            presetChipsHost = AiUiCommon.HBox(act);
            presetScroll.AddView(presetChipsHost, new HorizontalScrollView.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            formCard.AddView(presetScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Name
            formCard.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("名称（可自定义）")), AiUiCommon.Lp(act, -1, -1, 0, 12, 0, 5));
            nameEdit = AiUiCommon.Edit(act, "例如：DeepSeek 日常", existing?.Name ?? selectedPreset.Label, 13f);
            formCard.AddView(nameEdit, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Base URL
            formCard.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("接口地址（Base URL）")), AiUiCommon.Lp(act, -1, -1, 0, 12, 0, 5));
            baseUrlEdit = AiUiCommon.Edit(act, "https://api.deepseek.com", existing?.BaseUrl ?? selectedPreset.BaseUrl, 13f);
            formCard.AddView(baseUrlEdit, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Model
            formCard.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("模型名称（Model）")), AiUiCommon.Lp(act, -1, -1, 0, 12, 0, 5));
            modelEdit = AiUiCommon.Edit(act, "deepseek-flash", existing?.Model ?? selectedPreset.DefaultModel, 13f);
            formCard.AddView(modelEdit, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var modelScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
            modelChipsHost = AiUiCommon.HBox(act);
            modelScroll.AddView(modelChipsHost, new HorizontalScrollView.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            formCard.AddView(modelScroll, AiUiCommon.Lp(act, -1, -1, 0, 6, 0, 0));

            // API Key
            formCard.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("API Key")), AiUiCommon.Lp(act, -1, -1, 0, 12, 0, 5));
            var keyRow = AiUiCommon.HBox(act);
            keyEdit = AiUiCommon.Edit(act, "粘贴 API Key（sk-...）", "", 13f, true, true);
            keyRow.AddView(keyEdit, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            bool showSecret = false;
            var toggleBtn = AiUiCommon.Label(act, AiUiCommon.Tr("显示"), 11.5f, UiKit.AccentDeep, true);
            toggleBtn.Gravity = GravityFlags.Center;
            toggleBtn.SetPadding(AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 10), AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 10));
            toggleBtn.Clickable = true;
            toggleBtn.Click += (s, e) =>
            {
                showSecret = !showSecret;
                int pos = keyEdit.SelectionStart;
                if (showSecret)
                {
                    keyEdit.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationVisiblePassword;
                    keyEdit.TransformationMethod = null;
                    toggleBtn.Text = AiUiCommon.Tr("隐藏");
                }
                else
                {
                    keyEdit.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword;
                    keyEdit.TransformationMethod = Android.Text.Method.PasswordTransformationMethod.Instance;
                    toggleBtn.Text = AiUiCommon.Tr("显示");
                }
                try { if (pos >= 0) keyEdit.SetSelection(Math.Min(pos, (keyEdit.Text ?? "").Length)); } catch { }
            };
            keyRow.AddView(toggleBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

            var pasteBtn = AiUiCommon.Label(act, AiUiCommon.Tr("粘贴"), 11.5f, UiKit.AccentDeep, true);
            pasteBtn.Gravity = GravityFlags.Center;
            pasteBtn.SetPadding(AiUiCommon.Dp(act, 8), AiUiCommon.Dp(act, 10), 0, AiUiCommon.Dp(act, 10));
            pasteBtn.Clickable = true;
            pasteBtn.Click += (s, e) =>
            {
                try
                {
                    var cm = (Android.Content.ClipboardManager)act.GetSystemService(Context.ClipboardService);
                    var clip = cm?.PrimaryClip;
                    if (clip != null && clip.ItemCount > 0)
                    {
                        string txt = clip.GetItemAt(0)?.Text ?? clip.GetItemAt(0)?.CoerceToText(act)?.ToString() ?? "";
                        if (!string.IsNullOrWhiteSpace(txt))
                        {
                            keyEdit.Text = txt.Trim();
                            keyEdit.SetSelection(keyEdit.Text.Length);
                        }
                    }
                }
                catch { AiUiCommon.Toast(AiUiCommon.Tr("读取剪贴板失败")); }
            };
            keyRow.AddView(pasteBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            formCard.AddView(keyRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            string existingHint = existing != null && existing.HasKey ? $"已保存 Key（{existing.KeyHint}），不修改请留空。Key 仅保存在本机。" : "Key 仅保存在本机（优先 Android 加密存储）。";
            keyHintTv = AiUiCommon.Label(act, existingHint, 10.5f, UiKit.TextMuted, false);
            formCard.AddView(keyHintTv, AiUiCommon.Lp(act, -1, -1, 0, 5, 0, 0));

            // Thinking mode
            formCard.AddView(AiUiCommon.SectionLabel(act, AiUiCommon.Tr("思考模式（默认关闭思考，回复更快、Token 更省）")), AiUiCommon.Lp(act, -1, -1, 0, 12, 0, 6));
            var thinkScroll = new HorizontalScrollView(act) { HorizontalScrollBarEnabled = false };
            thinkingChipsHost = AiUiCommon.HBox(act);
            thinkScroll.AddView(thinkingChipsHost, new HorizontalScrollView.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            formCard.AddView(thinkScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            // Test row
            var testRow = AiUiCommon.HBox(act);
            testRow.SetGravity(GravityFlags.CenterVertical);
            testRow.SetPadding(0, AiUiCommon.Dp(act, 14), 0, 0);
            testBtnTv = AiUiCommon.PillButton(act, AiUiCommon.Tr("测试连接"), false, 38f, 12f);
            testBtnTv.Click += (s, e) => RunFormTest(existing);
            testRow.AddView(testBtnTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, AiUiCommon.Dp(act, 38)));
            testStatusTv = AiUiCommon.Label(act, "", 11f, UiKit.TextMuted, false);
            testStatusTv.SetLineSpacing(AiUiCommon.Dp(act, 1), 1.2f);
            var tsLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = AiUiCommon.Dp(act, 10) };
            testRow.AddView(testStatusTv, tsLp);
            formCard.AddView(testRow, AiUiCommon.MatchLp(act));

            formErrorTv = AiUiCommon.Label(act, "", 11.5f, Color.Rgb(205, 55, 55), false);
            formErrorTv.Visibility = ViewStates.Gone;
            formCard.AddView(formErrorTv, AiUiCommon.MatchLp(act, 0, 10, 0, 0));

            host.AddView(formCard, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            { BottomMargin = AiUiCommon.Dp(act, 8) });

            // Bottom fixed bar
            var cancelBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("取消"), false, 44f, 13f);
            cancelBtn.Click += (s, e) =>
            {
                editingId = "";
                AiUiCommon.HideKeyboard(act);
                if (isLandscape)
                {
                    // 横屏右侧表单常驻：取消 = 清空恢复为「添加 AI 模型」
                    selectedPreset = AiPresets.All[0];
                    thinking = "off";
                    formTestRunning = false;
                    RenderFormPane();
                    formScroll.Post(() => { try { formScroll.ScrollTo(0, 0); } catch { } });
                }
                else
                {
                    formOpen = false;
                    RenderListPane(allowAutoOpen: false);
                }
            };
            bottom.AddView(cancelBtn, new LinearLayout.LayoutParams(0, AiUiCommon.Dp(act, 44), 1f));

            var saveBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("保存并使用"), true, 44f, 13f);
            saveBtn.Click += async (s, e) => await SaveFormAsync();
            bottom.AddView(saveBtn, new LinearLayout.LayoutParams(0, AiUiCommon.Dp(act, 44), 2.2f) { LeftMargin = AiUiCommon.Dp(act, 10) });

            RenderPresetChips();
            RenderModelChips();
            RenderThinkingChips();
        }

        void RenderPresetChips()
        {
            presetChipsHost.RemoveAllViews();
            for (int i = 0; i < AiPresets.All.Length; i++)
            {
                var preset = AiPresets.All[i];
                bool sel = preset.Id == selectedPreset.Id;
                var chip = AiUiCommon.Chip(act, preset.Label, sel, () =>
                {
                    selectedPreset = preset;
                    if (preset.Id != "custom" || string.IsNullOrWhiteSpace(baseUrlEdit.Text))
                        baseUrlEdit.Text = preset.BaseUrl;
                    if (preset.Id != "custom")
                    {
                        modelEdit.Text = preset.DefaultModel;
                        if (string.IsNullOrWhiteSpace(nameEdit.Text) || AiPresets.All.Any(x => x.Label == nameEdit.Text))
                            nameEdit.Text = preset.Label;
                    }
                    RenderPresetChips();
                    RenderModelChips();
                });
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                { RightMargin = AiUiCommon.Dp(act, 8) };
                presetChipsHost.AddView(chip, lp);
            }
        }

        void RenderModelChips()
        {
            modelChipsHost.RemoveAllViews();
            if (selectedPreset.Models == null || selectedPreset.Models.Length == 0)
            {
                modelChipsHost.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("自定义模型名，按服务商文档填写"), 10.5f, UiKit.TextMuted, false));
                return;
            }
            foreach (var m in selectedPreset.Models)
            {
                bool sel = string.Equals(modelEdit.Text?.Trim(), m, StringComparison.Ordinal);
                var chip = AiUiCommon.Chip(act, m, sel, () =>
                {
                    modelEdit.Text = m;
                    RenderModelChips();
                }, 10.5f);
                modelChipsHost.AddView(chip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                { RightMargin = AiUiCommon.Dp(act, 6) });
            }
        }

        void RenderThinkingChips()
        {
            thinkingChipsHost.RemoveAllViews();
            (string key, string label)[] modes =
            {
                ("off", AiUiCommon.Tr("关闭思考（推荐）")), ("low", AiUiCommon.Tr("轻度思考")), ("high", AiUiCommon.Tr("深度思考")), ("max", AiUiCommon.Tr("最高强度"))
            };
            foreach (var (key, label) in modes)
            {
                string k = key;
                bool sel = thinking == k;
                var chip = AiUiCommon.Chip(act, label, sel, () =>
                {
                    thinking = k;
                    RenderThinkingChips();
                });
                thinkingChipsHost.AddView(chip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                { RightMargin = AiUiCommon.Dp(act, 8) });
            }
        }

        async void RunFormTest(AiProfile existing)
        {
            if (formTestRunning || disposed) return;
            string baseUrl = baseUrlEdit.Text?.Trim() ?? "";
            string model = modelEdit.Text?.Trim() ?? "";
            string apiKey = keyEdit.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(apiKey) && existing != null) apiKey = AiConfigStore.GetKey(existing);

            string invalid = AiLogic.ValidateFields(AiLogic.SanitizeBaseUrl(baseUrl), model);
            if (!string.IsNullOrEmpty(invalid)) { ShowFormError(invalid); return; }
            if (string.IsNullOrEmpty(apiKey)) { ShowFormError(AiUiCommon.Tr("请先填写 API Key 再测试连接")); return; }

            formTestRunning = true;
            ShowFormError("");
            testBtnTv.Enabled = false;
            testBtnTv.Text = AiUiCommon.Tr("测试中…");
            testStatusTv.Text = AiUiCommon.Tr("正在发送测试请求…");
            testStatusTv.SetTextColor(UiKit.TextMuted);

            var token = formTestCts.Token;
            try
            {
                var res = await AiApiClient.TestProfileAsync(baseUrl, model, apiKey, token).ConfigureAwait(false);
                if (disposed || token.IsCancellationRequested) return;
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed || testBtnTv == null) return;
                        formTestRunning = false;
                        testBtnTv.Enabled = true;
                        testBtnTv.Text = AiUiCommon.Tr("测试连接");
                        if (res.Ok)
                        {
                            testStatusTv.Text = $"✓ 连接正常（{res.LatencyMs}ms）\n回复：{res.Reply}";
                            testStatusTv.SetTextColor(UiKit.AccentDeep);
                        }
                        else
                        {
                            testStatusTv.Text = "✗ " + (res.Error ?? AiUiCommon.Tr("连接失败"));
                            testStatusTv.SetTextColor(Color.Rgb(205, 55, 55));
                        }
                    }
                    catch { }
                });
            }
            catch (Exception ex)
            {
                formTestRunning = false;
                AiUiCommon.Toast("测试失败：" + ex.Message);
            }
        }

        async Task SaveFormAsync()
        {
            if (disposed) return;
            if (!isLandscape && !formOpen) return;
            string name = nameEdit.Text?.Trim() ?? "";
            string baseUrl = baseUrlEdit.Text?.Trim() ?? "";
            string model = modelEdit.Text?.Trim() ?? "";
            string apiKey = keyEdit.Text?.Trim() ?? "";
            ShowFormError("");
            try
            {
                var (ok, error, prof) = await AiConfigStore.SaveProfileAsync(
                    editingId, name, selectedPreset.Id, baseUrl, model, apiKey, thinking, false, true);
                act.RunOnUiThread(() =>
                {
                    try
                    {
                        if (disposed) return;
                        if (!ok)
                        {
                            ShowFormError(error);
                            return;
                        }
                        AiUiCommon.HideKeyboard(act);
                        editingId = "";
                        if (isLandscape)
                        {
                            // 横屏：左侧列表刷新，右侧表单重置为新的「添加 AI 模型」
                            selectedPreset = AiPresets.All[0];
                            thinking = "off";
                            formTestRunning = false;
                            RenderListPane(false);
                            RenderFormPane();
                            formScroll.Post(() => { try { formScroll.ScrollTo(0, 0); } catch { } });
                        }
                        else
                        {
                            formOpen = false;
                            RefreshUi();
                        }
                        AiUiCommon.Toast("已保存并设为当前模型：" + prof.DisplayLabel);
                    }
                    catch (Exception ex) { Console.WriteLine(ex); }
                });
            }
            catch (Exception ex)
            {
                ShowFormError(ex.Message);
            }
        }

        void ShowFormError(string err)
        {
            if (formErrorTv == null) return;
            if (string.IsNullOrEmpty(err))
            {
                formErrorTv.Visibility = ViewStates.Gone;
                formErrorTv.Text = "";
            }
            else
            {
                formErrorTv.Visibility = ViewStates.Visible;
                formErrorTv.Text = err;
            }
        }
    }

    internal static class AiModelManagerPage
    {
        public static void Open(Activity act, Action onClosed = null)
        {
            if (act == null) return;
            AiModelManagerController ctrl = null;
            SlicerMotion.PushCustomPage(act,
                AiUiCommon.Tr("AI 模型"),
                AiUiCommon.Tr("多模型切换 · 思考档位 · Key 仅存本机"),
                () =>
                {
                    ctrl = new AiModelManagerController(act, onClosed, out var view);
                    return view;
                },
                null,
                () => { ctrl?.Dispose(); });
        }
    }
}
