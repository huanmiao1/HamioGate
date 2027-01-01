using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Method;
using Android.Text.Style;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using SMAPIGameLoader.Launcher;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.UI;
using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Ai
{
    public static class AiUiCommon
    {
        public static string Tr(string key, params object[] args)
        {
            try
            {
                if (args != null && args.Length > 0) return LanguageManager.T(key ?? "", args);
                return LanguageManager.T(key ?? "");
            }
            catch { return key ?? ""; }
        }

        public static string ReplyLangName() => AiLogic.ReplyLanguageName(LanguageManager.CurrentCode);

        public static int Dp(Context c, float dp) => UiKit.Dp(c, dp);

        public static string EnvironmentNote(Activity act)
        {
            string gameInfo = "Android 星露谷物语";
            try
            {
                foreach (var pkg in new[] { "com.chucklefish.stardewvalley", "com.chucklefish.stardewvalleysamsung" })
                {
                    try
                    {
                        var pi = act.PackageManager.GetPackageInfo(pkg, 0);
                        gameInfo = $"Android 星露谷物语（已安装 {pi.VersionName}）";
                        break;
                    }
                    catch { }
                }
            }
            catch { }
            return $"{gameInfo}，HamioGate 内置并锁定 SMAPI 内核 NRT {AiContextBuilder.LockedCoreVersion}";
        }

        public static Task<AiModScanResult> ScanModsAsync(Activity act)
        {
            string modsDir = ModTool.ModsDir;
            string env = act != null ? EnvironmentNote(act) : null;
            return Task.Run(() => AiContextBuilder.ScanMods(modsDir, env ?? ""));
        }

        public static TextView Label(Context c, string s, float sp, Color? color = null, bool bold = false)
        {
            return UiKit.Text(c, s ?? "", sp, color ?? UiKit.TextMain, bold);
        }

        public static TextView SectionLabel(Context c, string text)
        {
            return Label(c, Tr(text), 12f, UiKit.TextMuted, true);
        }

        public static TextView PillButton(Activity act, string text, bool primary, float heightDp = 38f, float sp = 12f)
        {
            var b = FrostKit.PillButton(act, text, primary, heightDp, sp);
            b.Gravity = GravityFlags.Center;
            return b;
        }

        public static TextView Chip(Activity act, string text, bool selected, Action onClick, float sp = 11f)
        {
            var tv = Label(act, Tr(text), sp, selected ? Color.White : UiKit.TextMain, selected);
            tv.Gravity = GravityFlags.Center;
            tv.SetSingleLine(true);
            tv.Ellipsize = TextUtils.TruncateAt.End;
            tv.SetMinHeight(Dp(act, 30));
            tv.SetPadding(Dp(act, 11), Dp(act, 5), Dp(act, 11), Dp(act, 5));
            tv.Background = UiKit.RoundRect(act,
                selected ? UiKit.Accent : UiKit.AccentSoft, 14f, selected ? (Color?)null : UiKit.AccentBorder, 1f);
            tv.Clickable = true;
            tv.Focusable = true;
            UiKit.Pressable(tv, 0.95f);
            tv.Click += (s, e) => { try { onClick?.Invoke(); } catch (Exception ex) { Console.WriteLine(ex); } };
            return tv;
        }

        public static TextView Tag(Activity act, string text, Color? bg = null, Color? fg = null, float sp = 9.5f)
        {
            var tv = Label(act, Tr(text), sp, fg ?? UiKit.AccentDeep, true);
            tv.Gravity = GravityFlags.Center;
            tv.SetSingleLine(true);
            tv.SetPadding(Dp(act, 7), Dp(act, 3), Dp(act, 7), Dp(act, 3));
            tv.Background = UiKit.RoundRect(act, bg ?? UiKit.AccentSoft, 8f);
            return tv;
        }

        public static EditText Edit(Activity act, string hint, string initial, float sp = 13f,
            bool singleLine = true, bool secret = false)
        {
            var et = new EditText(act);
            et.Hint = Tr(hint);
            et.Text = initial ?? "";
            et.SetTextSize(Android.Util.ComplexUnitType.Sp, sp);
            et.SetTextColor(UiKit.TextMain);
            et.SetHintTextColor(UiKit.TextMuted);
            et.SetPadding(Dp(act, 12), Dp(act, 10), Dp(act, 12), Dp(act, 10));
            et.Background = UiKit.FieldBackground(act, 12f);
            et.Gravity = singleLine ? GravityFlags.CenterVertical : GravityFlags.Top | GravityFlags.Start;
            et.SetSingleLine(singleLine);
            et.SetHorizontallyScrolling(singleLine);
            if (!singleLine) et.SetMaxLines(4);
            if (secret)
            {
                et.InputType = InputTypes.ClassText | InputTypes.TextVariationPassword;
                et.TransformationMethod = PasswordTransformationMethod.Instance;
            }
            else
            {
                et.InputType = singleLine ? InputTypes.ClassText | InputTypes.TextFlagNoSuggestions : InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences;
            }
            return et;
        }

        public static LinearLayout VBox(Context c, float padDp = 0f)
        {
            var box = new LinearLayout(c) { Orientation = Orientation.Vertical };
            if (padDp > 0) box.SetPadding(Dp(c, padDp), Dp(c, padDp), Dp(c, padDp), Dp(c, padDp));
            return box;
        }

        public static LinearLayout HBox(Context c)
        {
            var box = new LinearLayout(c) { Orientation = Orientation.Horizontal };
            box.SetGravity(GravityFlags.CenterVertical);
            return box;
        }

        public static LinearLayout Card(Activity act, float radiusDp = 16f)
        {
            var box = VBox(act);
            int p = Dp(act, 13);
            box.SetPadding(p, Dp(act, 12), p, Dp(act, 12));
            box.Background = FrostKit.RippleGlass(act, radiusDp, 242);
            return box;
        }

        public static View Divider(Activity act, float topMarginDp = 8f, float bottomMarginDp = 8f)
        {
            var v = new View(act);
            v.SetBackgroundColor(Color.Argb(36, 110, 135, 165));
            return v;
        }

        // Convention across all AI views: negative wDp/hDp (-1) means MatchParent (fill parent),
        // non-negative values are dp sizes. Pass explicit WrapContent LayoutParams for compact chips.
        public static LinearLayout.LayoutParams Lp(Context c, float wDp, float hDp, float leftDp = 0, float topDp = 0, float rightDp = 0, float bottomDp = 0)
        {
            int w = wDp < 0 ? ViewGroup.LayoutParams.MatchParent : Dp(c, wDp);
            int h = hDp < 0 ? ViewGroup.LayoutParams.WrapContent : Dp(c, hDp);
            var lp = new LinearLayout.LayoutParams(w, h);
            lp.SetMargins(Dp(c, leftDp), Dp(c, topDp), Dp(c, rightDp), Dp(c, bottomDp));
            return lp;
        }

        public static LinearLayout.LayoutParams MatchLp(Context c, float leftDp = 0, float topDp = 0, float rightDp = 0, float bottomDp = 0)
        {
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            lp.SetMargins(Dp(c, leftDp), Dp(c, topDp), Dp(c, rightDp), Dp(c, bottomDp));
            return lp;
        }

        public static LinearLayout.LayoutParams WrapLp(Context c, float leftDp = 0, float topDp = 0, float rightDp = 0, float bottomDp = 0)
        {
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            lp.SetMargins(Dp(c, leftDp), Dp(c, topDp), Dp(c, rightDp), Dp(c, bottomDp));
            return lp;
        }

        public static LinearLayout.LayoutParams WeightLp(Context c, float weight = 1f, float heightDp = -1f)
        {
            int h = heightDp < 0 ? ViewGroup.LayoutParams.WrapContent : Dp(c, heightDp);
            return new LinearLayout.LayoutParams(0, h, weight);
        }

        public static void Toast(string msg)
        {
            try { ToastNotifyTool.Notify(msg ?? "", ToastLength.Short); } catch { }
        }

        public static void HideKeyboard(Activity act, View focusView = null)
        {
            try
            {
                var imm = (InputMethodManager)act.GetSystemService(Context.InputMethodService);
                var target = focusView ?? act.CurrentFocus;
                if (target != null) imm.HideSoftInputFromWindow(target.WindowToken, 0);
            }
            catch { }
        }

        public static async void CopyText(Activity act, string text, string okMessage)
        {
            try
            {
                if (string.IsNullOrEmpty(text))
                {
                    Toast(Tr("没有可复制的内容"));
                    return;
                }
                okMessage = okMessage ?? Tr("已复制到剪贴板");
                if (Encoding.UTF8.GetByteCount(text) < 500_000)
                {
                    act?.RunOnUiThread(() =>
                    {
                        try
                        {
                            var cm = (Android.Content.ClipboardManager)act.GetSystemService(Context.ClipboardService);
                            cm.PrimaryClip = ClipData.NewPlainText("HamioGate AI", text);
                            Toast(okMessage);
                        }
                        catch { }
                    });
                }
                else
                {
                    await LogParser.CopyFullTextSmartAsync(text,
                        "HamioGate-AI-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt", okMessage);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("CopyText err: " + ex.Message);
                Toast(Tr("复制失败"));
            }
        }

        public static void OpenNexusDetail(Activity act, int modId)
        {
            if (act == null || modId <= 0) return;
            try
            {
                var intent = new Intent(act, typeof(NexusModDetailActivity));
                intent.PutExtra(NexusModDetailActivity.ExtraModId, modId);
                UiKit.PushActivity(act, intent);
            }
            catch (Exception ex)
            {
                Console.WriteLine("OpenNexusDetail err: " + ex.Message);
                OpenExternal(act, "https://www.nexusmods.com/stardewvalley/mods/" + modId);
            }
        }

        public static void OpenExternal(Activity act, string url)
        {
            if (act == null || string.IsNullOrWhiteSpace(url)) return;
            try
            {
                var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(url.Trim()));
                intent.AddFlags(ActivityFlags.NewTask);
                act.StartActivity(intent);
            }
            catch
            {
                Toast(Tr("没有找到可以打开该链接的应用"));
            }
        }

        public static void OpenLink(Activity act, string rawUrl)
        {
            if (act == null || string.IsNullOrWhiteSpace(rawUrl)) return;
            string url = rawUrl.Trim().Trim('<', '>');
            try
            {
                if (url.StartsWith("hgmod:", StringComparison.OrdinalIgnoreCase))
                {
                    string token = Regex.Replace(url, @"^hgmod:(//)?", "", RegexOptions.IgnoreCase);
                    AiModDetailDialog.Show(act, token);
                    return;
                }
                if (url.StartsWith("nexus:", StringComparison.OrdinalIgnoreCase))
                {
                    string tail = Regex.Replace(url, @"^nexus:(//)?", "", RegexOptions.IgnoreCase);
                    var m = Regex.Match(tail, @"(\d+)");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int id))
                    {
                        OpenNexusDetail(act, id);
                        return;
                    }
                }
                var nxMatch = Regex.Match(url, @"nexusmods\.com/stardewvalley/mods/(\d+)", RegexOptions.IgnoreCase);
                if (nxMatch.Success && int.TryParse(nxMatch.Groups[1].Value, out int nxId))
                {
                    OpenNexusDetail(act, nxId);
                    return;
                }
                if (Regex.IsMatch(url, @"^https?://", RegexOptions.IgnoreCase))
                {
                    OpenExternal(act, url);
                    return;
                }
                Toast(Tr("无法识别的链接"));
            }
            catch (Exception ex)
            {
                Console.WriteLine("OpenLink err: " + ex.Message);
                Toast(Tr("打开链接失败"));
            }
        }
    }

    internal sealed class AiLinkSpan : ClickableSpan
    {
        readonly Activity _act;
        readonly string _url;
        readonly Color _color;

        public AiLinkSpan(Activity act, string url, Color color)
        {
            _act = act; _url = url; _color = color;
        }

        public override void OnClick(View widget)
        {
            try { AiUiCommon.OpenLink(_act, _url); }
            catch (Exception ex) { Console.WriteLine("span click err: " + ex.Message); }
        }

        public override void UpdateDrawState(TextPaint ds)
        {
            base.UpdateDrawState(ds);
            ds.Color = _color;
            ds.UnderlineText = false;
        }
    }

    // Lightweight Markdown renderer for Android TextView:
    // supports headings, bold **x**, inline `code`, and [label](url) clickable links.
    public static class AiMarkdownLite
    {
        static readonly Regex InlineRe = new Regex(
            @"\[(?<lt>[^\]\r\n]+)\]\((?<lu>[^)\r\n]+)\)|\*\*(?<bt>[^*\r\n]+)\*\*|`(?<ct>[^`\r\n]+)`",
            RegexOptions.Compiled);

        public static SpannableStringBuilder Build(Activity act, string rawText)
        {
            var sb = new SpannableStringBuilder();
            string text = (rawText ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            text = Regex.Replace(text, @"\n{3,}", "\n\n");
            string[] lines = text.Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                bool heading = false;
                if (line.StartsWith("### ", StringComparison.Ordinal)) { line = line.Substring(4); heading = true; }
                else if (line.StartsWith("## ", StringComparison.Ordinal)) { line = line.Substring(3); heading = true; }
                else if (line.StartsWith("# ", StringComparison.Ordinal)) { line = line.Substring(2); heading = true; }
                else if (line.StartsWith("* ", StringComparison.Ordinal) && !line.StartsWith("**", StringComparison.Ordinal))
                    line = "- " + line.Substring(2);

                int lineStart = sb.Length();
                AppendInline(sb, act, line);
                int lineEnd = sb.Length();

                if (heading && lineEnd > lineStart)
                {
                    sb.SetSpan(new StyleSpan(TypefaceStyle.Bold), lineStart, lineEnd, SpanTypes.ExclusiveExclusive);
                    sb.SetSpan(new RelativeSizeSpan(1.12f), lineStart, lineEnd, SpanTypes.ExclusiveExclusive);
                }
                if (i < lines.Length - 1) sb.Append("\n");
            }
            return sb;
        }

        static void AppendInline(SpannableStringBuilder sb, Activity act, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            int pos = 0;
            foreach (Match m in InlineRe.Matches(text))
            {
                if (m.Index > pos) sb.Append(text.Substring(pos, m.Index - pos));

                if (m.Groups["lt"].Success)
                {
                    string label = m.Groups["lt"].Value;
                    string url = m.Groups["lu"].Value.Trim();
                    int start = sb.Length();
                    sb.Append(label);
                    int end = sb.Length();
                    sb.SetSpan(new AiLinkSpan(act, url, UiKit.AccentDeep), start, end, SpanTypes.ExclusiveExclusive);
                }
                else if (m.Groups["bt"].Success)
                {
                    string content = m.Groups["bt"].Value;
                    int start = sb.Length();
                    sb.Append(content);
                    int end = sb.Length();
                    sb.SetSpan(new StyleSpan(TypefaceStyle.Bold), start, end, SpanTypes.ExclusiveExclusive);
                }
                else if (m.Groups["ct"].Success)
                {
                    string content = m.Groups["ct"].Value;
                    int start = sb.Length();
                    sb.Append(content);
                    int end = sb.Length();
                    sb.SetSpan(new TypefaceSpan("monospace"), start, end, SpanTypes.ExclusiveExclusive);
                    sb.SetSpan(new ForegroundColorSpan(UiKit.AccentDeep), start, end, SpanTypes.ExclusiveExclusive);
                    sb.SetSpan(new BackgroundColorSpan(UiKit.AccentGhost), start, end, SpanTypes.ExclusiveExclusive);
                    sb.SetSpan(new RelativeSizeSpan(0.92f), start, end, SpanTypes.ExclusiveExclusive);
                }
                pos = m.Index + m.Length;
            }
            if (pos < text.Length) sb.Append(text.Substring(pos));
        }
    }
}
