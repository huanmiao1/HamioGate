using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using SMAPIGameLoader.Tool;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Path = System.IO.Path;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 下载完成后的安装目标选择器：
/// 列表模式选合集/Mods 根目录，文件模式逐级进入任意子文件夹。
/// </summary>
[Activity(
    Label = "安装到 Mods",
    Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    Exported = false
)]
public class ModInstallTargetActivity : AppCompatActivity
{
    public const string ExtraZipPath = "hamiogate.install.zip";
    public const string ExtraTitle = "hamiogate.install.title";
    public const string ExtraRecordId = "hamiogate.install.record_id";
    public const string ExtraPickOnly = "hamiogate.install.pick_only";
    public const string ExtraTargetPath = "hamiogate.install.target_path";
    public const string ExtraDirectUrl = "hamiogate.install.direct_url";
    public const string ExtraDirectFileName = "hamiogate.install.direct_name";
    public const string ExtraDirectTitle = "hamiogate.install.direct_title";
    public const string ExtraDirectReferer = "hamiogate.install.direct_referer";
    public const string ExtraDirectUserAgent = "hamiogate.install.direct_ua";
    public const string ExtraSourceName = "hamiogate.install.source_name";
    public const string ExtraTranslationTarget = "hamiogate.install.translation_target";
    public const string ExtraInstallMode = "hamiogate.install.mode";
    public const string ModeTranslation = "translation";
    public const string ModeNormal = "normal";

    string zipPath;
    string title;
    string recordId;
    bool pickOnly;
    string directUrl;
    string directFileName;
    string directTitle;
    string directReferer;
    string directUserAgent;
    string sourceName;
    bool translationMode;
    bool translationAutoDetected;
    string installMode;
    string currentDir;
    LinearLayout body;
    TextView pathView;
    TextView headerTitle;
    TextView headerSub;
    TextView introText;
    LinearLayout introCard;
    TextView modeSwitch;
    SegmentedBar modeBar;
    bool installing;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LanguageManager.Initialize(this);
        ThemeManager.ApplySaved(this);
        ActivityTool.Init(this);

        zipPath = Intent?.GetStringExtra(ExtraZipPath) ?? "";
        title = Intent?.GetStringExtra(ExtraTitle) ?? "";
        recordId = Intent?.GetStringExtra(ExtraRecordId) ?? "";
        pickOnly = Intent?.GetBooleanExtra(ExtraPickOnly, false) ?? false;
        directUrl = Intent?.GetStringExtra(ExtraDirectUrl) ?? "";
        directFileName = Intent?.GetStringExtra(ExtraDirectFileName) ?? "";
        directTitle = Intent?.GetStringExtra(ExtraDirectTitle) ?? "";
        directReferer = Intent?.GetStringExtra(ExtraDirectReferer) ?? "";
        directUserAgent = Intent?.GetStringExtra(ExtraDirectUserAgent) ?? "";
        sourceName = Intent?.GetStringExtra(ExtraSourceName) ?? "";
        if (string.IsNullOrWhiteSpace(sourceName)) sourceName = directFileName;
        if (string.IsNullOrWhiteSpace(title)) title = directTitle;
        installMode = Intent?.GetStringExtra(ExtraInstallMode) ?? "";
        currentDir = VersionManager.LiveModsDir;
        // 下载弹窗里手动选过“这是翻译模组”/“这不是翻译模组”时以手动为准；
        // 否则名字带 Chinese/French/German/汉化… 或包内只有 i18n 时自动识别。
        translationAutoDetected = string.IsNullOrWhiteSpace(installMode);
        translationMode = !translationAutoDetected
            ? installMode.Equals(ModeTranslation, StringComparison.OrdinalIgnoreCase)
            : TranslationPack.LooksLikeTranslationArchive(zipPath, title, sourceName);
        if (string.IsNullOrWhiteSpace(directUrl) &&
            !pickOnly && (!File.Exists(zipPath) ||
            !zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            Toast.MakeText(this, LanguageManager.T("安装文件不存在，或不是 ZIP。"),
                ToastLength.Long).Show();
            Finish();
            return;
        }

        BuildScreen();
        ApplyInstallMode(resetFolder: true);
    }

    void BuildScreen()
    {
        Window.SetStatusBarColor(Color.Transparent);
        Window.SetNavigationBarColor(Color.Transparent);
        WindowCompat.SetDecorFitsSystemWindows(Window, false);
        var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (controller != null)
        {
            controller.AppearanceLightStatusBars = true;
            controller.AppearanceLightNavigationBars = true;
        }
        UiKit.ApplyStatusBarVisibility(this);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.Background = UiKit.PageBackground(this);
        var topInset = UiKit.IsLandscape(this) ? 0 : UiKit.StatusBarHeight(this);
        root.SetPadding(0, topInset, 0, 0);

        var topBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.SetPadding(UiKit.Dp(this, 10), 0, UiKit.Dp(this, 10), 0);
        topBar.SetBackgroundColor(UiKit.Surface);

        var back = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_back, 38f, false);
        back.Clickable = true;
        back.Focusable = true;
        back.Click += (s, e) => Finish();
        topBar.AddView(back, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 38), UiKit.Dp(this, 38)));

        var titleCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = UiKit.Dp(this, 10);
        topBar.AddView(titleCol, titleLp);
        headerTitle = UiKit.Text(this, "", 16.5f, UiKit.TextMain, true);
        headerTitle.SetSingleLine(true);
        headerTitle.Ellipsize = TextUtils.TruncateAt.End;
        titleCol.AddView(headerTitle);
        headerSub = UiKit.Text(this, "", 11f, UiKit.TextMuted);
        headerSub.SetSingleLine(true);
        headerSub.Ellipsize = TextUtils.TruncateAt.End;
        titleCol.AddView(headerSub);
        root.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 56)));

        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(UiKit.Dp(this, 18), UiKit.Dp(this, 8),
            UiKit.Dp(this, 18), UiKit.NavigationBarHeight(this) + UiKit.Dp(this, 20));

        var intro = UiKit.Card(this, 16f);
        intro.SetPadding(UiKit.Dp(this, 14), UiKit.Dp(this, 12),
            UiKit.Dp(this, 14), UiKit.Dp(this, 12));
        introText = UiKit.Text(this, "", 13f, UiKit.TextMuted);
        intro.AddView(introText);
        introCard = intro;
        content.AddView(intro, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 普通安装 / 翻译安装随时可手动纠正，避免文件名把“Chinese New Year”这类
        // 正常 Mod 误判成翻译包，也避免文件名没有语言词的真翻译包进错流程。
        modeSwitch = UiKit.TonalButton(this, "", 38f);
        modeSwitch.SetSingleLine(true);
        modeSwitch.Click += (s, e) =>
        {
            translationMode = !translationMode;
            translationAutoDetected = false;
            ApplyInstallMode(resetFolder: true);
        };
        var switchLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 38));
        switchLp.TopMargin = UiKit.Dp(this, 9);
        content.AddView(modeSwitch, switchLp);

        modeBar = new SegmentedBar(this,
            new[] { LanguageManager.T("合集 / 列表"), LanguageManager.T("文件模式") }, 36f, 13f);
        var modeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 36));
        modeLp.TopMargin = UiKit.Dp(this, 12);
        modeLp.BottomMargin = UiKit.Dp(this, 8);
        modeBar.SelectionChanged += index =>
        {
            if (index == 0) BuildListMode(); else BuildFileMode();
        };
        content.AddView(modeBar, modeLp);

        var scroll = new ScrollView(this);
        scroll.VerticalScrollBarEnabled = false;
        body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll.AddView(body, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        content.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        root.AddView(content, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);
    }

    void ApplyInstallMode(bool resetFolder)
    {
        if (resetFolder) currentDir = VersionManager.LiveModsDir;
        headerTitle.Text = LanguageManager.T(translationMode
            ? "选择要翻译的 Mod 文件夹"
            : pickOnly ? "选择安装位置" : "安装到 Mods");
        headerSub.Text = translationMode
            ? LanguageManager.T(translationAutoDetected
                ? "已识别为翻译包 · 进入目标 Mod 文件夹"
                : "已手动切换为翻译模组")
            : string.IsNullOrWhiteSpace(title)
                ? LanguageManager.T("选择合集或文件夹") : title;
        if (introCard != null)
            introCard.Visibility = translationMode ? ViewStates.Gone : ViewStates.Visible;
        introText.Text = translationMode
            ? ""
            : LanguageManager.T(pickOnly
                ? "先选择合集或文件夹；ZIP 下载完成后会自动安装到这里。"
                : "选择安装位置后，ZIP 会解压到该合集或文件夹；只支持 ZIP。");
        modeSwitch.Text = LanguageManager.T(translationMode ? "这不是翻译模组" : "这是翻译模组");
        if (modeBar != null)
            modeBar.Visibility = translationMode ? ViewStates.Gone : ViewStates.Visible;
        if (translationMode) BuildFileMode();
        else BuildListMode();
    }

    void BuildListMode()
    {
        body.RemoveAllViews();
        pathView = null;
        var root = VersionManager.LiveModsDir;
        Directory.CreateDirectory(root);

        body.AddView(UiKit.Text(this,
            LanguageManager.T(pickOnly ? "安装到 Mods 根目录" : "安装到 Mods 根目录"),
            15f, UiKit.TextMain, true));
        var rootCard = TargetCard(LanguageManager.T("Mods 根目录"),
            LanguageManager.T("直接放在当前版本的 Mods 下，不进入任何合集。"), root);
        body.AddView(rootCard, TargetLp());

        var collections = Directory.GetDirectories(root)
            .Where(x => !IsIgnored(Path.GetFileName(x)))
            .OrderBy(x => Path.GetFileName(x), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (collections.Count == 0)
        {
            body.AddView(UiKit.Text(this,
                LanguageManager.T("还没有合集。可以用下方按钮新建一个，或直接装到 Mods 根目录。"),
                11f, UiKit.TextMuted));
        }
        foreach (var dir in collections)
        {
            var count = 0;
            try
            {
                count = Directory.EnumerateFiles(dir, "manifest.json",
                    SearchOption.AllDirectories).Count();
            }
            catch { }
            var card = TargetCard(Path.GetFileName(dir),
                LanguageManager.T("合集 · {0} 个 Mod", count), dir);
            body.AddView(card, TargetLp());
        }

        var newBtn = UiKit.ActionPill(this, LanguageManager.T("新建合集"), true);
        newBtn.Click += (s, e) => ShowNewFolderDialog(root);
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 38));
        lp.TopMargin = UiKit.Dp(this, 8);
        body.AddView(newBtn, lp);
    }

    void BuildFileMode()
    {
        body.RemoveAllViews();
        if (string.IsNullOrWhiteSpace(currentDir) ||
            !currentDir.StartsWith(VersionManager.LiveModsDir,
                StringComparison.OrdinalIgnoreCase))
            currentDir = VersionManager.LiveModsDir;

        var pathCard = UiKit.Card(this, 14f);
        pathCard.SetPadding(UiKit.Dp(this, 12), UiKit.Dp(this, 10),
            UiKit.Dp(this, 12), UiKit.Dp(this, 10));
        var pathRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        pathRow.SetGravity(GravityFlags.CenterVertical);
        pathView = UiKit.Text(this, RelativePath(currentDir), 11.5f,
            UiKit.AccentDeep, true);
        pathView.SetSingleLine(true);
        pathView.Ellipsize = TextUtils.TruncateAt.Start;
        pathRow.AddView(pathView, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var up = UiKit.ActionPill(this, LanguageManager.T("上级"), false);
        up.Click += (s, e) =>
        {
            var root = VersionManager.LiveModsDir;
            if (string.Equals(currentDir, root, StringComparison.OrdinalIgnoreCase)) return;
            var parent = Directory.GetParent(currentDir)?.FullName;
            if (parent != null && parent.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                currentDir = parent;
                BuildFileMode();
            }
        };
        pathRow.AddView(up, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 30)));
        pathCard.AddView(pathRow);
        body.AddView(pathCard, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var atRoot = string.Equals(Path.GetFullPath(currentDir),
            Path.GetFullPath(VersionManager.LiveModsDir), StringComparison.OrdinalIgnoreCase);
        if (!(translationMode && atRoot))
        {
            var install = UiKit.PrimaryButton(this,
                LanguageManager.T(translationMode ? "覆盖安装到当前文件夹"
                    : pickOnly ? "使用当前文件夹" : "安装到当前文件夹"), 44f);
            install.Click += (s, e) => ChooseTarget(currentDir);
            var installLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiKit.Dp(this, 44));
            installLp.TopMargin = UiKit.Dp(this, 10);
            body.AddView(install, installLp);
        }
        else
        {
            var tip = UiKit.Card(this, 14f);
            tip.SetPadding(UiKit.Dp(this, 13), UiKit.Dp(this, 11),
                UiKit.Dp(this, 13), UiKit.Dp(this, 11));
            tip.AddView(UiKit.Text(this,
                LanguageManager.T("先进入要汉化的 Mod 文件夹，再点“覆盖安装”"), 13f,
                UiKit.TextMuted));
            var tipLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            tipLp.TopMargin = UiKit.Dp(this, 10);
            body.AddView(tip, tipLp);
        }

        var dirs = Directory.GetDirectories(currentDir)
            .Where(x => !IsIgnored(Path.GetFileName(x)))
            .OrderBy(x => Path.GetFileName(x), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var hint = UiKit.Text(this,
            translationMode
                ? dirs.Count == 0
                    ? LanguageManager.T("当前文件夹没有子文件夹。确认这里是目标 Mod 文件夹后再覆盖。")
                    : LanguageManager.T("点文件夹继续进入，直到原 Mod 的根目录（有 manifest.json 这一层）。")
                : dirs.Count == 0
                    ? LanguageManager.T("当前文件夹没有子文件夹，可以直接安装到这里。")
                    : LanguageManager.T("点文件夹进入下一级，或直接安装到当前文件夹。"),
            10.5f, UiKit.TextMuted);
        hint.SetPadding(0, UiKit.Dp(this, 10), 0, UiKit.Dp(this, 4));
        body.AddView(hint);

        foreach (var dir in dirs)
        {
            var isMod = File.Exists(Path.Combine(dir, "manifest.json"));
            var card = TargetCard(Path.GetFileName(dir),
                LanguageManager.T(translationMode
                    ? isMod ? "Mod 文件夹 · 含 manifest.json" : "文件夹 · 可继续进入"
                    : "文件夹"), dir, false);
            card.Click += (s, e) =>
            {
                currentDir = dir;
                BuildFileMode();
            };
            body.AddView(card, TargetLp());
        }

        if (!translationMode)
        {
            var newBtn = UiKit.ActionPill(this, LanguageManager.T("新建文件夹"), false);
            newBtn.Click += (s, e) => ShowNewFolderDialog(currentDir);
            var newLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiKit.Dp(this, 38));
            newLp.TopMargin = UiKit.Dp(this, 8);
            body.AddView(newBtn, newLp);
        }
    }

    LinearLayout TargetCard(string name, string subtitle, string target, bool install = true)
    {
        var card = UiKit.Card(this, 14f);
        card.SetPadding(UiKit.Dp(this, 13), UiKit.Dp(this, 11),
            UiKit.Dp(this, 13), UiKit.Dp(this, 11));
        card.Clickable = true;
        card.Focusable = true;

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var icon = UiKit.LineIconBadge(this, Resource.Drawable.ic_action_layers, 30f, false);
        row.AddView(icon, new LinearLayout.LayoutParams(
            UiKit.Dp(this, 30), UiKit.Dp(this, 30)));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var nameView = UiKit.Text(this, name, 15f, UiKit.TextMain, true);
        col.AddView(nameView);
        var subView = UiKit.Text(this, subtitle, 12f, UiKit.TextMuted);
        subView.SetPadding(0, UiKit.Dp(this, 3), 0, 0);
        col.AddView(subView);
        var colLp = new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f);
        colLp.LeftMargin = UiKit.Dp(this, 9);
        row.AddView(col, colLp);
        row.AddView(UiKit.LineIcon(this, Resource.Drawable.ic_action_chevron, 20f,
            UiKit.TextMuted), new LinearLayout.LayoutParams(
            UiKit.Dp(this, 20), UiKit.Dp(this, 20)));
        card.AddView(row);
        if (install)
            card.Click += (s, e) => ChooseTarget(target);
        return card;
    }

    LinearLayout.LayoutParams TargetLp()
    {
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = UiKit.Dp(this, 7);
        return lp;
    }

    void ChooseTarget(string target)
    {
        if (!string.IsNullOrWhiteSpace(directUrl))
        {
            StartDirectDownload(target);
            return;
        }
        if (pickOnly)
        {
            var data = new Intent();
            data.PutExtra(ExtraTargetPath, target);
            data.PutExtra(ExtraTranslationTarget, translationMode);
            SetResult(Result.Ok, data);
            Finish();
            return;
        }
        ConfirmInstall(target);
    }

    void StartDirectDownload(string target)
    {
        try
        {
            var record = NexusDownloadStore.Add(
                string.IsNullOrWhiteSpace(directTitle) ? directFileName : directTitle,
                directFileName, directUrl, -1, true, true, false,
                target, "", directFileName, directUserAgent, "", directReferer,
                translationMode);
            if (!NexusDownloadEngine.Start(this, record))
                throw new IOException("下载任务没有启动。");
            Toast.MakeText(this,
                LanguageManager.T(translationMode
                    ? "已开始下载，完成后自动覆盖到所选 Mod 文件夹。"
                    : "已开始下载，完成后自动安装到所选合集。"),
                ToastLength.Long).Show();
            SetResult(Result.Ok);
            Finish();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, LanguageManager.T("开始下载失败：{0}", ex.Message),
                ToastLength.Long).Show();
        }
    }

    void ConfirmInstall(string target)
    {
        if (installing) return;
        var label = RelativePath(target);
        if (translationMode)
        {
            DialogTool.Show(LanguageManager.T("覆盖安装翻译"),
                LanguageManager.T("把翻译包内容覆盖到：{0}？\n同名文件会替换（覆盖前自动备份），没有的文件按原路径加入。", label),
                LanguageManager.T("覆盖安装"), LanguageManager.T("取消"),
                () => InstallAsync(target), () => { });
            return;
        }
        DialogTool.Show(LanguageManager.T("安装到 Mods"),
            LanguageManager.T("把 ZIP 安装到：{0}？", label),
            LanguageManager.T("安装"), LanguageManager.T("取消"),
            () => InstallAsync(target), () => { });
    }

    async void InstallAsync(string target)
    {
        if (installing) return;
        installing = true;
        var progress = new ProgressDialog(this);
        progress.SetMessage(LanguageManager.T(translationMode ? "正在覆盖翻译文件…" : "正在解压并安装…"));
        progress.SetCancelable(false);
        progress.Show();
        try
        {
            var result = translationMode
                ? await ModZipImportService.ImportTranslationAsync(zipPath, target, title)
                : await ModZipImportService.ImportAsync(zipPath, target, default, title);
            progress.Dismiss();
            if (!string.IsNullOrWhiteSpace(recordId))
            {
                var record = NexusDownloadStore.Find(recordId);
                if (record != null)
                {
                    record.Status = NexusDownloadStatus.Installed;
                    record.Error = "";
                    NexusDownloadStore.Update(record);
                }
            }
            var dialog = new Android.App.AlertDialog.Builder(this)
                .SetTitle(LanguageManager.T(translationMode ? "翻译已覆盖" : "安装完成"))
                .SetMessage(result.Message)
                .SetPositiveButton(LanguageManager.T("完成"), (s, e) =>
                {
                    SetResult(Result.Ok);
                    Finish();
                })
                .Create();
            dialog.Show();
        }
        catch (Exception ex)
        {
            progress.Dismiss();
            Toast.MakeText(this, LanguageManager.T("安装失败：{0}", ex.Message),
                ToastLength.Long).Show();
        }
        finally
        {
            installing = false;
        }
    }

    void ShowNewFolderDialog(string parent)
    {
        var input = new EditText(this);
        input.Hint = LanguageManager.T("文件夹名称");
        input.SetSingleLine(true);
        var dialog = new Android.App.AlertDialog.Builder(this)
            .SetTitle(LanguageManager.T("新建文件夹"))
            .SetView(input)
            .SetPositiveButton(LanguageManager.T("创建"), (s, e) =>
            {
                var name = input.Text?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(name)) return;
                foreach (var c in Path.GetInvalidFileNameChars())
                    name = name.Replace(c, '_');
                try
                {
                    var dir = Path.Combine(parent, name);
                    Directory.CreateDirectory(dir);
                    if (parent == VersionManager.LiveModsDir) BuildListMode();
                    else { currentDir = parent; BuildFileMode(); }
                }
                catch (Exception ex)
                {
                    Toast.MakeText(this, ex.Message, ToastLength.Long).Show();
                }
            })
            .SetNegativeButton(LanguageManager.T("取消"), (s, e) => { })
            .Create();
        dialog.Show();
    }

    string RelativePath(string path)
    {
        var rel = Path.GetRelativePath(VersionManager.LiveModsDir, path);
        return rel == "." ? "/Mods" : "/Mods/" + rel.Replace('\\', '/');
    }

    static bool IsIgnored(string name)
        => name.StartsWith(".") && !name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
           || name == "__MACOSX" || name == ".git";
}
