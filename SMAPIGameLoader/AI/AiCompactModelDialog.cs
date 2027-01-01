using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using SMAPIGameLoader.UI;
using System;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    /// <summary>
    /// 游戏内悬浮窗用的紧凑模型管理弹窗（独立 Dialog 窗口，不跳启动器页面，返回键只关弹窗）。
    /// </summary>
    internal static class AiCompactModelDialog
    {
        public static void Show(Activity act)
        {
            if (act == null || act.IsFinishing || act.IsDestroyed) return;
            try { new CompactController(act).Show(); }
            catch (Exception ex)
            {
                Console.WriteLine("AiCompactModelDialog Show err: " + ex);
                try { AiUiCommon.Toast(AiUiCommon.Tr("打开模型设置失败：") + ex.Message); } catch { }
            }
        }

        sealed class CompactDialog : Dialog
        {
            public CompactDialog(Activity act, int themeId) : base(act, themeId) { }

            public override void Dismiss()
            {
                try
                {
                    var w = Window;
                    if (w != null)
                    {
                        var imm = (InputMethodManager)Context.GetSystemService(Context.InputMethodService);
                        imm?.HideSoftInputFromWindow(w.DecorView.WindowToken, 0);
                    }
                }
                catch { }
                base.Dismiss();
            }
        }

        sealed class CompactController
        {
            readonly Activity act;
            readonly CompactDialog dlg;
            readonly LinearLayout bodyBox;
            readonly LinearLayout formBox;
            readonly EditText nameEdit, baseUrlEdit, modelEdit, keyEdit;
            readonly TextView errorTv, saveBtn;
            readonly int winW, winH;
            string editingId;

            static int Dp(Activity a, float v) => UiKit.Dp(a, v);

            public CompactController(Activity act)
            {
                this.act = act;
                int themeId = act.Resources.GetIdentifier("GameAiOverlayDialogTheme", "style", act.PackageName);
                if (themeId == 0) themeId = (int)Android.Resource.Style.ThemeMaterialLightNoActionBar;
                dlg = new CompactDialog(act, themeId);
                dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
                dlg.SetCancelable(true);
                dlg.SetCanceledOnTouchOutside(true);

                UiKit.RealScreenSize(act, out int screenW, out int screenH);
                winW = Math.Max(Dp(act, 280), Math.Min(screenW - Dp(act, 32), Dp(act, 620)));
                winH = Math.Max(Dp(act, 240), Math.Min(screenH - Dp(act, 24), Dp(act, 380)));

                var card = AiUiCommon.VBox(act);
                card.Background = UiKit.RoundRect(act, Color.Rgb(251, 253, 255), 20f, Color.Rgb(186, 222, 248), 1f);
                card.ClipToOutline = true;

                // Header
                var header = AiUiCommon.HBox(act);
                header.SetGravity(GravityFlags.CenterVertical);
                header.SetPadding(Dp(act, 14), 0, Dp(act, 8), 0);
                header.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("模型管理"), 15f, UiKit.TextMain, true));
                var sub = AiUiCommon.Label(act, AiUiCommon.Tr("Key 仅存本机"), 10.5f, UiKit.TextMuted, false);
                header.AddView(sub, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(act, 8) });
                var closeBtn = AiUiCommon.Label(act, "✕", 16f, UiKit.TextMuted, true);
                closeBtn.Gravity = GravityFlags.Center;
                closeBtn.Clickable = true;
                closeBtn.Click += (s, e) => { try { dlg.Dismiss(); } catch { } };
                header.AddView(closeBtn, new LinearLayout.LayoutParams(Dp(act, 34), Dp(act, 34)));
                card.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(act, 44)));

                var divider = new View(act);
                divider.SetBackgroundColor(UiKit.Stroke);
                card.AddView(divider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(act, 1))));

                // Body scroll
                var scroll = new ScrollView(act)
                {
                    VerticalScrollBarEnabled = false,
                    OverScrollMode = OverScrollMode.Never,
                    FillViewport = false
                };
                bodyBox = AiUiCommon.VBox(act);
                bodyBox.SetPadding(Dp(act, 14), Dp(act, 10), Dp(act, 14), Dp(act, 12));
                scroll.AddView(bodyBox, new ScrollView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                card.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

                // Footer
                var footer = AiUiCommon.HBox(act);
                footer.SetGravity(GravityFlags.CenterVertical);
                footer.SetPadding(Dp(act, 14), Dp(act, 8), Dp(act, 14), Dp(act, 8));
                footer.Background = UiKit.RoundRect(act, Color.Rgb(248, 252, 255), 0f);

                var cancelBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("取消"), false, 40f, 12.5f);
                cancelBtn.Gravity = GravityFlags.Center;
                cancelBtn.Click += (s, e) => { try { dlg.Dismiss(); } catch { } };
                footer.AddView(cancelBtn, new LinearLayout.LayoutParams(0, Dp(act, 40), 1f) { RightMargin = Dp(act, 8) });

                saveBtn = AiUiCommon.PillButton(act, AiUiCommon.Tr("保存并使用"), true, 40f, 12.5f);
                saveBtn.Gravity = GravityFlags.Center;
                saveBtn.Click += (s, e) => _ = SaveAsync();
                footer.AddView(saveBtn, new LinearLayout.LayoutParams(0, Dp(act, 40), 2f));
                card.AddView(footer, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(act, 58)));

                // Persistent form fields (never recreated on list re-render, so typed text is kept)
                formBox = AiUiCommon.VBox(act);
                var formTitle = AiUiCommon.Label(act, AiUiCommon.Tr("模型参数（OpenAI 兼容接口）"), 12f, UiKit.TextMain, true);
                formBox.AddView(formTitle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(act, 12) });

                var presetRow = AiUiCommon.HBox(act);
                var deepseekChip = AiUiCommon.Chip(act, "DeepSeek", true, () =>
                {
                    baseUrlEdit.Text = "https://api.deepseek.com";
                    modelEdit.Text = "deepseek-flash";
                    if (string.IsNullOrWhiteSpace(nameEdit.Text)) nameEdit.Text = "DeepSeek";
                }, 11f);
                presetRow.AddView(deepseekChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(act, 32)) { RightMargin = Dp(act, 8) });
                var newBtn = AiUiCommon.Chip(act, AiUiCommon.Tr("清空重填"), false, () =>
                {
                    editingId = null;
                    nameEdit.Text = "";
                    baseUrlEdit.Text = "https://api.deepseek.com";
                    modelEdit.Text = "deepseek-flash";
                    keyEdit.Text = "";
                    keyEdit.Hint = AiUiCommon.Tr("API Key（sk-...）");
                    RenderBody();
                }, 11f);
                presetRow.AddView(newBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(act, 32)));
                formBox.AddView(presetRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(act, 34)) { TopMargin = Dp(act, 6) });

                nameEdit = MakeEdit(AiUiCommon.Tr("名称（选填，如：DeepSeek）"), "");
                baseUrlEdit = MakeEdit(AiUiCommon.Tr("接口地址，如 https://api.deepseek.com"), "https://api.deepseek.com");
                modelEdit = MakeEdit(AiUiCommon.Tr("模型名，如 deepseek-flash"), "deepseek-flash");
                keyEdit = MakeEdit(AiUiCommon.Tr("API Key（sk-...）"), "", secret: true);
                AddField(formBox, nameEdit);
                AddField(formBox, baseUrlEdit);
                AddField(formBox, modelEdit);
                AddField(formBox, keyEdit);

                formBox.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("支持 DeepSeek 及其他 OpenAI 兼容接口；填好 Key 后点下方「保存并使用」。"),
                    10.5f, UiKit.TextMuted, false), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                { TopMargin = Dp(act, 6) });

                errorTv = AiUiCommon.Label(act, "", 11f, Color.Rgb(192, 62, 52), false);
                errorTv.Visibility = ViewStates.Gone;
                bodyBox.AddView(errorTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                { TopMargin = Dp(act, 6) });
                bodyBox.AddView(formBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(act, 2) });

                dlg.SetContentView(card);
            }

            EditText MakeEdit(string hint, string initial, bool secret = false)
            {
                var et = AiUiCommon.Edit(act, hint, initial, 12.5f, true, secret);
                et.Background = UiKit.RoundRect(act, Color.White, 11f, UiKit.Stroke, 1f);
                et.Gravity = GravityFlags.CenterVertical;
                et.SetPadding(Dp(act, 11), 0, Dp(act, 11), 0);
                return et;
            }

            static void AddField(LinearLayout parent, View v)
            {
                parent.AddView(v, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(parent.Context as Activity, 42)) { TopMargin = Dp(parent.Context as Activity, 6) });
            }

            public void Show()
            {
                dlg.Show();
                var w = dlg.Window;
                if (w != null)
                {
                    w.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
                    w.ClearFlags(WindowManagerFlags.DimBehind | WindowManagerFlags.Fullscreen);
                    w.AddFlags(WindowManagerFlags.DimBehind | WindowManagerFlags.NotTouchModal);
                    w.SetDimAmount(0.26f);
                    w.SetGravity(GravityFlags.Center);
                    w.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateUnspecified);
                    w.DecorView.SetPadding(0, 0, 0, 0);
                    w.SetLayout(winW, winH);
                }
                RenderBody();
            }

            void RenderBody()
            {
                try
                {
                    // Keep persistent formBox and errorTv safe during rebuild
                    if (formBox.Parent is ViewGroup fp) fp.RemoveView(formBox);
                    if (errorTv.Parent is ViewGroup ep) ep.RemoveView(errorTv);
                    bodyBox.RemoveAllViews();

                    var toggleRow = AiUiCommon.HBox(act);
                    toggleRow.SetGravity(GravityFlags.CenterVertical);
                    toggleRow.SetPadding(Dp(act, 11), Dp(act, 8), Dp(act, 11), Dp(act, 8));
                    toggleRow.Background = UiKit.RoundRect(act, UiKit.SurfaceSoft, 12f, UiKit.Stroke, 1f);
                    var tw = AiUiCommon.VBox(act);
                    tw.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("启用 AI 对话问答"), 12.5f, UiKit.TextMain, true));
                    tw.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("关闭后仍可本地自检；游戏侧边栏悬浮球开关独立控制"), 10f, UiKit.TextMuted, false),
                        new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(act, 2) });
                    toggleRow.AddView(tw, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

                    bool enabled = AiConfigStore.IsEnabled;
                    var tBtn = AiUiCommon.Chip(act, AiUiCommon.Tr(enabled ? "开" : "关"), enabled, () =>
                    {
                        AiConfigStore.SetEnabled(!AiConfigStore.IsEnabled);
                        RenderBody();
                    }, 12f);
                    toggleRow.AddView(tBtn, new LinearLayout.LayoutParams(Dp(act, 62), Dp(act, 34)) { LeftMargin = Dp(act, 8) });
                    bodyBox.AddView(toggleRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                    var listHead = AiUiCommon.HBox(act);
                    listHead.SetGravity(GravityFlags.CenterVertical);
                    var lh = AiUiCommon.Label(act, AiUiCommon.Tr("已添加模型（点行切换）"), 11.5f, UiKit.TextMuted, true);
                    listHead.AddView(lh, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                    var addChip = AiUiCommon.Chip(act, AiUiCommon.Tr("新增模型"), editingId == null, () =>
                    {
                        editingId = null;
                        nameEdit.Text = "";
                        baseUrlEdit.Text = "https://api.deepseek.com";
                        modelEdit.Text = "deepseek-flash";
                        keyEdit.Text = "";
                        keyEdit.Hint = AiUiCommon.Tr("API Key（sk-...）");
                        RenderBody();
                    }, 10.5f);
                    listHead.AddView(addChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(act, 30)));
                    bodyBox.AddView(listHead, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                    { TopMargin = Dp(act, 10) });

                    var profiles = AiConfigStore.Profiles;
                    var active = AiConfigStore.ActiveProfile;
                    if (profiles.Count == 0)
                    {
                        bodyBox.AddView(AiUiCommon.Label(act, AiUiCommon.Tr("还没有添加模型，在下方填好接口和 Key 保存即可。"), 11f, UiKit.TextMuted, false),
                            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(act, 6) });
                    }

                    foreach (var p in profiles)
                    {
                        var copy = p;
                        bool sel = active != null && active.Id == copy.Id;
                        bool editing = editingId == copy.Id;
                        var row = AiUiCommon.HBox(act);
                        row.SetGravity(GravityFlags.CenterVertical);
                        row.SetPadding(Dp(act, 10), Dp(act, 7), Dp(act, 10), Dp(act, 7));
                        row.Background = UiKit.RoundRect(act, sel ? UiKit.AccentSoft : UiKit.SurfaceSoft, 12f,
                            sel ? UiKit.AccentBorder : UiKit.Stroke, 1f);
                        row.Clickable = true;

                        var col = AiUiCommon.VBox(act);
                        string title = copy.DisplayLabel + (editing ? "  · " + AiUiCommon.Tr("编辑中") : "");
                        col.AddView(AiUiCommon.Label(act, title, 12f, UiKit.TextMain, true));
                        bool hasKey = AiConfigStore.GetKey(copy).Length > 0;
                        col.AddView(AiUiCommon.Label(act, copy.Model + (hasKey ? " · " + AiUiCommon.Tr("已有 Key") : " · " + AiUiCommon.Tr("未填 Key")),
                            10f, UiKit.TextMuted, false));
                        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

                        if (sel)
                        {
                            row.AddView(AiUiCommon.Tag(act, AiUiCommon.Tr("当前"), UiKit.Accent, Color.White, 9.5f),
                                new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = Dp(act, 6) });
                        }
                        var editChip = AiUiCommon.Chip(act, AiUiCommon.Tr("编辑"), editing, () => LoadIntoForm(copy), 10f);
                        row.AddView(editChip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(act, 30)) { LeftMargin = Dp(act, 8) });
                        row.Click += (s, e) =>
                        {
                            try
                            {
                                AiConfigStore.SetActive(copy.Id);
                                RenderBody();
                            }
                            catch { }
                        };
                        bodyBox.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                        { TopMargin = Dp(act, 6) });
                    }

                    bodyBox.AddView(errorTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                    { TopMargin = Dp(act, 6) });
                    bodyBox.AddView(formBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(act, 2) });
                }
                catch (Exception ex)
                {
                    Console.WriteLine("AiCompactModelDialog RenderBody err: " + ex.Message);
                }
            }

            void LoadIntoForm(AiProfile p)
            {
                if (p == null) return;
                editingId = p.Id;
                nameEdit.Text = p.Name ?? "";
                baseUrlEdit.Text = p.BaseUrl ?? "";
                modelEdit.Text = p.Model ?? "";
                keyEdit.Text = "";
                keyEdit.Hint = AiConfigStore.GetKey(p).Length > 0
                    ? AiUiCommon.Tr("API Key（已保存，留空保持不变）")
                    : AiUiCommon.Tr("API Key（sk-...）");
                RenderBody();
            }

            async Task SaveAsync()
            {
                if (!saveBtn.Enabled) return;
                string name = nameEdit.Text?.Trim() ?? "";
                string baseUrl = baseUrlEdit.Text?.Trim() ?? "";
                string model = modelEdit.Text?.Trim() ?? "";
                string key = keyEdit.Text?.Trim() ?? "";
                string id = editingId;
                string thinking = "off";
                foreach (var p in AiConfigStore.Profiles)
                    if (p.Id == id) { thinking = p.Thinking ?? "off"; break; }

                saveBtn.Enabled = false;
                saveBtn.Text = AiUiCommon.Tr("保存中…");
                errorTv.Visibility = ViewStates.Gone;
                try
                {
                    var (ok, error, prof) = await AiConfigStore.SaveProfileAsync(id, name, "", baseUrl, model, key, thinking, false, true);
                    act.RunOnUiThread(() =>
                    {
                        try
                        {
                            saveBtn.Enabled = true;
                            saveBtn.Text = AiUiCommon.Tr("保存并使用");
                            if (!ok)
                            {
                                string msg = string.IsNullOrEmpty(error) ? AiUiCommon.Tr("保存失败") : error;
                                errorTv.Text = msg;
                                errorTv.Visibility = ViewStates.Visible;
                                AiUiCommon.Toast(msg);
                                return;
                            }
                            AiConfigStore.SetEnabled(true);
                            AiUiCommon.Toast(AiUiCommon.Tr("模型已保存并启用，直接输入问题即可"));
                            try { dlg.Dismiss(); } catch { }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine("Save model ui err: " + ex.Message);
                        }
                    });
                }
                catch (Exception ex)
                {
                    try
                    {
                        act.RunOnUiThread(() =>
                        {
                            saveBtn.Enabled = true;
                            saveBtn.Text = AiUiCommon.Tr("保存并使用");
                            errorTv.Text = ex.Message;
                            errorTv.Visibility = ViewStates.Visible;
                        });
                    }
                    catch { }
                }
            }
        }
    }
}
