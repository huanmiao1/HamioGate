using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Net;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.AppCompat.App;
using SMAPIGameLoader.Lan;
using SMAPIGameLoader.UI;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 手机对手机联机：创建房间的人固定 10.126.126.1，同时负责在游戏里开世界；
/// 加入者从 10.126.126.2 顺序尝试到 .254。
/// </summary>
[Activity(Label = "联机", Theme = "@style/AppTheme",
    ScreenOrientation = ScreenOrientation.Unspecified,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = Android.Content.PM.ConfigChanges.Orientation | Android.Content.PM.ConfigChanges.ScreenSize | Android.Content.PM.ConfigChanges.ScreenLayout
        | Android.Content.PM.ConfigChanges.UiMode | Android.Content.PM.ConfigChanges.SmallestScreenSize | Android.Content.PM.ConfigChanges.Density | Android.Content.PM.ConfigChanges.Keyboard | Android.Content.PM.ConfigChanges.KeyboardHidden)]
public class LanRoomActivity : AppCompatActivity
{
    const int RequestVpn = 7201;
    public const string ExtraDialog = "lan_dialog_mode";

    EditText roomInput;
    EditText secretInput;
    EditText hostInput;
    TextView localIpBlock;
    TextView localIpValue;
    SegmentedBar modeBar;
    LinearLayout hostIpBlock;
    TextView startButton;
    TextView stateValue;
    TextView roleValue;
    TextView roomValue;
    TextView ipValue;
    TextView tunValue;
    TextView hostIpValue;
    TextView memberValue;
    TextView diagValue;
    TextView relayValue;
    TextView portValue;
    TextView selfTestValue;
    TextView errorValue;
    TextView selfTestButton;
    TextView gameHostValue;
    TextView gameHostButton;
    TextView hint;
    TextView inviteValue;
    TextView copyInviteButton;
    LinearLayout memberList;

    bool createRoom;
    bool suppressMode;
    string memberSignature = "";
    string pendingRoom;
    string pendingSecret;
    string pendingHost;
    string pendingDirect = "";
    bool pendingCreateRoom;
    protected bool VpnPromptActive;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ThemeManager.ApplySaved(this);
        if (!DialogMode)
        {
            // 联机页和首页/下载页共用同一张 Window 壁纸，卡片才有东西可透。
            Window.SetStatusBarColor(Color.Transparent);
            Window.SetNavigationBarColor(Color.Transparent);
            Window.SetBackgroundDrawable(UiKit.PageBackground(this, true));
            AndroidX.Core.View.WindowCompat.SetDecorFitsSystemWindows(Window, false);
            // 横屏沉浸：状态栏收起，顶部下滑临时呼出。
            UiKit.ApplyStatusBarVisibility(this);
        }
        BuildUi();
        var saved = LanRoomStore.Load();
        hostInput.Text = string.IsNullOrWhiteSpace(saved.Hostname)
            ? Android.OS.Build.Model
            : saved.Hostname;
        LanController.Changed += OnLanChanged;
        LanController.RestoreIfActive(this);
        RefreshUi();
    }

    /// <summary>游戏内弹窗模式：同一套联机内容，不套 Activity 的整页宽度限制。</summary>
    protected bool DialogMode => Intent?.GetBooleanExtra(ExtraDialog, false) == true;

    protected override void OnResume()
    {
        base.OnResume();
        if (!DialogMode)
            UiKit.ApplyStatusBarVisibility(this);
    }

    protected override void OnDestroy()
    {
        LanController.Changed -= OnLanChanged;
        base.OnDestroy();
    }

    void BuildUi()
    {
        var scroll = new ScrollView(this)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = true
        };
        scroll.Background = UiKit.PageBackground(this);

        var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
        // 部分 ROM 在 setContentView 之前拿不到 status_bar_height，会返回 0，
        // 这里至少留 24dp，避免标题和状态栏叠在一起。
        // 横屏状态栏已隐藏，顶栏直接贴住屏幕顶部；竖屏/弹窗仍避开状态栏。
        var topPadding = DialogMode
            ? Dp(16)
            : UiKit.IsLandscape(this)
                ? Dp(10)
                : Math.Max(UiKit.StatusBarHeight(this), Dp(24)) + Dp(8);
        page.SetPadding(Dp(18), topPadding, Dp(18), DialogMode ? Dp(18) : Dp(24));
        scroll.AddView(page, new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 旧版顶栏：文字返回 + 18sp 标题，不用大号 iOS 标题。
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        // 玻璃面板有 18dp 圆角并 ClipToOutline；内部必须留出水平内边距，
        // 否则“返回”和右侧 EasyTier 胶囊会被圆角切掉。
        bar.SetPadding(Dp(10), Dp(4), Dp(10), Dp(4));
        var back = NexusStyle.IconButton(this, Resource.Drawable.ic_action_back,
            NexusStyle.TextMain, 38f, "返回");
        back.Click += (s, e) => Finish();
        bar.AddView(back, new LinearLayout.LayoutParams(Dp(38), Dp(38)));

        var title = NexusStyle.Text(this, LanguageManager.T("联机"), 18f, NexusStyle.TextMain, true);
        title.SetPadding(Dp(10), 0, 0, 0);
        bar.AddView(title, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        bar.AddView(NexusStyle.Pill(this, "EasyTier 2.6.4"));
        var barGlass = GlassSurfaces.Panel(this, 18f, 0.12f, 1.04f);
        barGlass.AddView(bar, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var barLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        barLp.BottomMargin = Dp(10);
        page.AddView(barGlass, barLp);

        var sub = NexusStyle.Text(this,
            "手机对手机联机。创建房间的人负责在星露谷里开世界；其他人加入后，游戏里填 10.126.126.1。",
            11.5f, NexusStyle.TextMuted);
        sub.SetLineSpacing(0f, 1.35f);
        sub.SetPadding(0, Dp(6), 0, Dp(12));
        page.AddView(sub);
        sub.Visibility = ViewStates.Gone;
        hint = sub;

        // 创建 / 加入
        modeBar = new SegmentedBar(this, new[] { "创建房间", "加入房间" }, 36f, 12f);
        modeBar.SetSelected(0, false);
        createRoom = true;
        modeBar.SelectionChanged += index =>
        {
            if (suppressMode) return;
            createRoom = index == 0;
            RefreshMode();
        };
        var modeGlass = GlassSurfaces.Wrap(this, modeBar, 19f, 0.055f, 1.02f);
        var modeLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(38));
        modeLp.TopMargin = Dp(10);
        page.AddView(modeGlass, modeLp);

        // 房间信息
        var cardPanel = GlassSurfaces.Card(this, 20f, 16, 14, out var card);
        var cardLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        cardLp.TopMargin = Dp(12);
        page.AddView(cardPanel, cardLp);

        card.AddView(UiKit.Overline(this, LanguageManager.T("ROOM SETUP")));
        card.AddView(NexusStyle.SectionTitle(this, "房间信息"));
        roomInput = AddField(card, "房间名", "1–64 字，不能有空格");
        secretInput = AddField(card, "密码", "6–64 字，不能有空格", true);
        hostInput = AddField(card, "设备名", "只用于显示，1–32 字");

        hostIpBlock = new LinearLayout(this) { Orientation = Orientation.Vertical };
        hostIpBlock.Visibility = ViewStates.Gone;
        var hostIpLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        hostIpLp.TopMargin = Dp(10);
        card.AddView(hostIpBlock, hostIpLp);
        hostIpBlock.AddView(NexusStyle.Text(this, "游戏连接地址（所有手机填这个）",
            10.5f, NexusStyle.TextMuted, true));
        var hostIpRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        hostIpRow.SetGravity(GravityFlags.CenterVertical);
        var hostIp = NexusStyle.Text(this, LanRules.HostIp, 15f,
            NexusStyle.GreenBright, true);
        hostIp.SetTextIsSelectable(true);
        hostIpRow.AddView(hostIp, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        var copyHostIp = NexusStyle.OutlinedButton(this, "复制", 34f);
        copyHostIp.Click += (s, e) => CopyText("房主 IP", LanRules.HostIp);
        hostIpRow.AddView(copyHostIp, new LinearLayout.LayoutParams(Dp(58), Dp(34)));
        hostIpBlock.AddView(hostIpRow);

        localIpBlock = NexusStyle.Text(this, "本机 Wi-Fi IP（仅排查，不用填）",
            10.5f, NexusStyle.TextMuted, true);
        localIpBlock.SetPadding(0, Dp(10), 0, 0);
        hostIpBlock.AddView(localIpBlock);
        localIpValue = NexusStyle.Text(this, LanNetworkInfo.GetLocalIpv4(this), 15f,
            NexusStyle.TextSub, true);
        localIpValue.SetTextIsSelectable(true);
        localIpValue.Click += (s2, e2) => CopyText("本机 Wi-Fi IP", localIpValue.Text);
        hostIpBlock.AddView(localIpValue);
        localIpBlock.Visibility = ViewStates.Gone;
        localIpValue.Visibility = ViewStates.Gone;

        var fillTip = NexusStyle.Text(this,
            "创建房间的人先在星露谷里开合作世界；其他人加入房间后，游戏里只填 10.126.126.1。",
            10f, NexusStyle.TextMuted);
        fillTip.SetLineSpacing(0f, 1.3f);
        fillTip.SetPadding(0, Dp(6), 0, 0);
        card.AddView(fillTip);
        fillTip.Visibility = ViewStates.Gone;

        var paste = NexusStyle.OutlinedButton(this, "粘贴邀请文本", 40f);
        paste.Click += (s, e) => PasteInvite();
        var pasteLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(40));
        pasteLp.TopMargin = Dp(10);
        card.AddView(paste, pasteLp);
        paste.Visibility = ViewStates.Gone;

        startButton = NexusStyle.GreenButton(this, "加入房间", 48f);
        var startLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(48));
        startLp.TopMargin = Dp(12);
        card.AddView(startButton, startLp);
        startButton.Click += (s, e) => OnPrimaryClicked();

        // 状态
        var statusPanel = GlassSurfaces.Card(this, 20f, 16, 14, out var statusCard);
        var statusLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        statusLp.TopMargin = Dp(12);
        page.AddView(statusPanel, statusLp);

        statusCard.AddView(UiKit.Overline(this, LanguageManager.T("CONNECTION")));
        statusCard.AddView(NexusStyle.SectionTitle(this, "连接状态"));
        roleValue = AddStatusRow(statusCard, "身份");
        stateValue = AddStatusRow(statusCard, "连接");
        roomValue = AddStatusRow(statusCard, "房间名");
        ipValue = AddStatusRow(statusCard, "本机虚拟 IP");
        tunValue = AddStatusRow(statusCard, "TUN 数据面");
        hostIpValue = AddStatusRow(statusCard, "游戏连接地址");
        memberValue = AddStatusRow(statusCard, "成员数");
        gameHostValue = AddStatusRow(statusCard, "游戏主机");
        relayValue = AddStatusRow(statusCard, "中继");
        portValue = AddStatusRow(statusCard, "游戏端口");
        selfTestValue = AddStatusRow(statusCard, "联机自检");
        diagValue = AddStatusRow(statusCard, "节点/数据");
        errorValue = AddStatusRow(statusCard, "错误原因");
        errorValue.SetTextColor(UiKit.Danger);
        errorValue.Visibility = ViewStates.Gone;

        // 只保留“连接状态”和“成员数”；其余诊断/地址行隐藏，底层代码继续工作。
        HideStatusRow(roleValue);
        HideStatusRow(roomValue);
        HideStatusRow(ipValue);
        HideStatusRow(tunValue);
        HideStatusRow(hostIpValue);
        HideStatusRow(gameHostValue);
        HideStatusRow(relayValue);
        HideStatusRow(portValue);
        HideStatusRow(selfTestValue);
        HideStatusRow(diagValue);
        HideStatusRow(errorValue);

        gameHostButton = NexusStyle.OutlinedButton(this,
            "申报：本机正在游戏里开世界", 38f);
        var gameHostLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        gameHostLp.TopMargin = Dp(8);
        statusCard.AddView(gameHostButton, gameHostLp);
        gameHostButton.Visibility = ViewStates.Gone;
        gameHostButton.Click += (_, _) =>
        {
            var next = !LanController.LocalGameHost;
            LanController.SetLocalGameHost(this, next);
            Toast.MakeText(this, next
                ? "已标记本机在游戏里开世界；游戏端口 24642 由游戏直接监听"
                : "已取消游戏主机标记", ToastLength.Short)?.Show();
            RefreshUi();
        };

        var diagButton = NexusStyle.OutlinedButton(this, "复制联机诊断（配置 + 原始状态）", 38f);
        var diagLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        diagLp.TopMargin = Dp(8);
        statusCard.AddView(diagButton, diagLp);
        diagButton.Visibility = ViewStates.Gone;
        diagButton.Click += (_, _) => CopyLanDiagnostics();

        selfTestButton = NexusStyle.OutlinedButton(this, "联机自检：房主开启 / 加入者测试", 38f);
        var selfTestLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        selfTestLp.TopMargin = Dp(8);
        statusCard.AddView(selfTestButton, selfTestLp);
        selfTestButton.Visibility = ViewStates.Gone;
        selfTestButton.Click += (_, _) => OnSelfTestClicked();

        // 成员列表
        var memberPanel = GlassSurfaces.Card(this, 20f, 16, 14, out var memberCard);
        var memberLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        memberLp.TopMargin = Dp(12);
        page.AddView(memberPanel, memberLp);

        var memberHeader = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        memberHeader.SetGravity(GravityFlags.CenterVertical);
        var memberTitle = new LinearLayout(this) { Orientation = Orientation.Vertical };
        memberTitle.AddView(UiKit.Overline(this, LanguageManager.T("MEMBERS")));
        memberTitle.AddView(NexusStyle.SectionTitle(this, "房间成员"));
        memberHeader.AddView(memberTitle, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        memberCard.AddView(memberHeader);

        memberList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        memberCard.AddView(memberList);

        var inviteRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var inviteLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        inviteLp.TopMargin = Dp(8);
        memberCard.AddView(inviteRow, inviteLp);
        inviteValue = NexusStyle.Text(this, "", 10.5f, NexusStyle.TextMuted);
        inviteValue.SetTextIsSelectable(true);
        inviteRow.AddView(inviteValue);
        copyInviteButton = NexusStyle.OutlinedButton(this, "复制邀请（房间名 + 密码）", 36f);
        var copyInviteLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Dp(36));
        copyInviteLp.TopMargin = Dp(6);
        inviteRow.AddView(copyInviteButton, copyInviteLp);
        copyInviteButton.Click += (s, e) => CopyInvite();

        // 说明
        var tipsPanel = GlassSurfaces.Card(this, 20f, 16, 13, out var tips);
        var tipsLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        tipsLp.TopMargin = Dp(12);
        page.AddView(tipsPanel, tipsLp);
        tips.Visibility = ViewStates.Gone;
        tips.AddView(NexusStyle.SectionTitle(this, "说明"));
        var tipText = NexusStyle.Text(this,
            "• 这版只做手机对手机：创建房间的人固定 10.126.126.1，也负责在游戏里开世界。\n" +
            "• 加入者使用 10.126.126.2–254，不需要改 IP；游戏里统一填 10.126.126.1。\n" +
            "• 房主先开好合作世界并停在游戏里，再加入者连接；不要把房主切回 HamioGate 后台。\n" +
            "• EasyTier 只提供虚拟网络；游戏本身要支持直连 IP。",
            11f, NexusStyle.TextMuted);
        tipText.SetLineSpacing(0f, 1.4f);
        tipText.SetPadding(0, Dp(6), 0, 0);
        tips.AddView(tipText);

        if (DialogMode)
        {
            // 弹窗模式：整页透明，host 里放一层可点击关闭的暗色遮罩 + 居中卡片。
            // 卡片高度按“整块屏幕的 90%”算，不再依赖 floating dialog 的窗口高度。
            var host = new FrameLayout(this);
            var scrim = new View(this);
            scrim.SetBackgroundColor(Color.Argb(100, 0, 0, 0));
            scrim.Clickable = true;
            scrim.Click += (_, _) => Finish();
            host.AddView(scrim, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

            var metrics = Resources.DisplayMetrics;
            var screenW = metrics.WidthPixels;
            var screenH = metrics.HeightPixels;
            if (screenH > screenW)
                (screenW, screenH) = (screenH, screenW);
            var cardW = Math.Min((int)(screenW * 0.72f), Dp(900));
            var cardH = Math.Min((int)(screenH * 0.90f), Dp(900));
            cardW = Math.Min(cardW, screenW - Dp(32));
            cardH = Math.Min(cardH, screenH - Dp(32));

            // 外层圆角壳负责裁切，避免整页背景把方角露出来。
            var shell = new FrameLayout(this);
            shell.Background = UiKit.RoundRect(this, Color.Transparent, 22f, UiKit.Stroke, 1f);
            shell.OutlineProvider = new RoundOutlineProvider(Dp(22));
            shell.ClipToOutline = true;
            shell.SetPadding(Dp(1), Dp(1), Dp(1), Dp(1));
            shell.AddView(scroll, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            host.AddView(shell, new FrameLayout.LayoutParams(
                Math.Max(cardW, Dp(280)), Math.Max(cardH, Dp(260)), GravityFlags.Center));
            SetContentView(host);
        }
        else if (UiKit.IsLandscape(this))
        {
            // 横屏不要让输入框拉满 900dp；收到 780dp 的居中版心，左右留白自然对称。
            var host = new FrameLayout(this);
            var widthDp = Math.Min(UiKit.ScreenWidthDp(this) - 24, 780);
            var lp = new FrameLayout.LayoutParams(
                Dp(widthDp), ViewGroup.LayoutParams.MatchParent);
            lp.Gravity = GravityFlags.CenterHorizontal;
            host.AddView(scroll, lp);
            SetContentView(host);
        }
        else
        {
            SetContentView(UiKit.Constrain(this, scroll));
        }
        RefreshMode();
    }

    EditText AddField(LinearLayout parent, string label, string placeholder, bool password = false)
    {
        var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var lp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(10);
        parent.AddView(wrap, lp);

        wrap.AddView(NexusStyle.Text(this, label, 10.5f, NexusStyle.TextMuted, true));

        var input = new EditText(this)
        {
            Hint = LanguageManager.T(placeholder),
            TextSize = 14f,
            InputType = password
                ? InputTypes.ClassText | InputTypes.TextVariationPassword
                : InputTypes.ClassText
        };
        input.SetSingleLine(true);
        input.SetTextColor(NexusStyle.TextMain);
        input.SetHintTextColor(NexusStyle.TextMuted);
        input.Background = ThemeManager.LiquidGlassEnabled
            ? NexusStyle.RoundRect(this, Color.Argb(150, 255, 255, 255), 12f,
                Color.Argb(185, 255, 255, 255), 1f)
            : NexusStyle.RoundRect(this, UiKit.Surface, 12f, UiKit.Stroke, 1f);
        input.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        var inputLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        inputLp.TopMargin = Dp(5);
        wrap.AddView(input, inputLp);
        return input;
    }

    TextView AddStatusRow(LinearLayout card, string label)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var rowLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        rowLp.TopMargin = Dp(9);
        card.AddView(row, rowLp);

        row.AddView(NexusStyle.Text(this, label, 11.5f, NexusStyle.TextMuted),
            new LinearLayout.LayoutParams(Dp(96), ViewGroup.LayoutParams.WrapContent));

        var value = NexusStyle.Text(this, "-", 12f, NexusStyle.TextMain, true);
        value.SetTextIsSelectable(true);
        row.AddView(value, new LinearLayout.LayoutParams(0,
            ViewGroup.LayoutParams.WrapContent, 1f));
        return value;
    }

    void HideStatusRow(TextView value)
    {
        if (value?.Parent is View row)
            row.Visibility = ViewStates.Gone;
    }

    void RefreshMode()
    {
        if (hostIpBlock == null) return;

        if (LanController.InRoom)
            createRoom = LanController.IsHost;

        hostIpBlock.Visibility = ViewStates.Gone;
        localIpBlock.Visibility = ViewStates.Gone;
        localIpValue.Visibility = ViewStates.Gone;
        modeBar.Alpha = LanController.InRoom ? 0.55f : 1f;
        modeBar.Enabled = !LanController.InRoom;
        suppressMode = true;
        modeBar.SetSelected(createRoom ? 0 : 1, false);
        suppressMode = false;

        var active = LanController.InRoom;
        roomInput.Enabled = !active;
        secretInput.Enabled = !active;
        hostInput.Enabled = !active;

        if (active)
        {
            startButton.Text = LanguageManager.T(LanController.IsHost ? "解散房间" : "离开房间");
            startButton.Background = NexusStyle.RoundRect(this,
                NexusStyle.RedSoft, 14f);
            startButton.SetTextColor(UiKit.Danger);
        }
        else
        {
            startButton.Text = LanguageManager.T(createRoom ? "创建房间" : "加入房间");
            startButton.Background = UiKit.Ripple(this, NexusStyle.GreenBright, 14f,
                Color.Argb(45, 255, 255, 255));
            startButton.SetTextColor(Color.White);
        }
    }

    void PasteInvite()
    {
        var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
        var text = clipboard?.PrimaryClip?.GetItemAt(0)?.Text ?? "";
        if (string.IsNullOrWhiteSpace(text))
        {
            Toast.MakeText(this, LanguageManager.T("剪贴板是空的"), ToastLength.Short).Show();
            return;
        }

        if (!LanRules.TryParseInvite(text, out var room, out var secret))
        {
            Toast.MakeText(this, LanguageManager.T("没认出邀请格式，应为：房间名：xxx　密码：yyy"), ToastLength.Long).Show();
            return;
        }

        roomInput.Text = room;
        secretInput.Text = secret;
        Toast.MakeText(this, LanguageManager.T("已填入房间名和密码"), ToastLength.Short).Show();
    }

    void OnPrimaryClicked()
    {
        if (LanController.InRoom)
        {
            LanController.Stop(this);
            RefreshUi();
            return;
        }

        var room = roomInput.Text?.Trim() ?? "";
        var secret = secretInput.Text ?? "";
        var host = hostInput.Text?.Trim() ?? "";

        if (!LanRules.IsValidRoomName(room))
        {
            Toast.MakeText(this, LanguageManager.T("房间名 1–64 个字符，且不能包含空格"), ToastLength.Long).Show();
            return;
        }
        if (!LanRules.IsValidSecret(secret))
        {
            Toast.MakeText(this, LanguageManager.T("密码 6–64 个字符，且不能包含空格"), ToastLength.Long).Show();
            return;
        }
        if (!LanRules.IsValidHostname(host))
        {
            Toast.MakeText(this, LanguageManager.T("设备名 1–32 个字符，且不能包含空格"), ToastLength.Long).Show();
            return;
        }
        // 这版不再暴露 Wi-Fi 直连地址，统一走 EasyTier 公共节点。
        var direct = "";
        HideKeyboard();
        LanRoomStore.SaveDraft(host);

        pendingRoom = room;
        pendingSecret = secret;
        pendingHost = host;
        pendingDirect = direct;
        pendingCreateRoom = createRoom;

        var prepare = VpnService.Prepare(this);
        if (prepare != null)
        {
            VpnPromptActive = true;
            StartActivityForResult(prepare, RequestVpn);
            return;
        }
        BeginJoin();
    }

    void BeginJoin()
    {
        if (string.IsNullOrEmpty(pendingRoom)) return;
        LanController.Start(this, pendingRoom, pendingSecret, pendingHost, pendingCreateRoom, pendingDirect);
        RefreshUi();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != RequestVpn) return;
        VpnPromptActive = false;

        if (resultCode == Result.Ok)
            BeginJoin();
        else
            Toast.MakeText(this, LanguageManager.T("没有 VPN 授权，无法建立 TUN，也就进不了房间"), ToastLength.Long).Show();
    }

    void OnLanChanged() => RunOnUiThread(RefreshUi);

    void RefreshUi()
    {
        var state = LanController.State;
        var active = LanController.InRoom;
        var isHost = LanController.IsHost;

        if (active)
        {
            if (string.IsNullOrEmpty(roomInput.Text)) roomInput.Text = LanController.Room;
            if (string.IsNullOrEmpty(secretInput.Text)) secretInput.Text = LanController.Secret;
            if (string.IsNullOrEmpty(hostInput.Text)) hostInput.Text = LanController.Hostname;
        }

        if (active && createRoom != isHost)
        {
            createRoom = isHost;
            RefreshMode();
        }

        roleValue.Text = active ? LanguageManager.T(isHost ? "房主 / 游戏主机（.1）" : "成员") : "-";
        stateValue.Text = LanguageManager.T(state switch
        {
            LanState.Idle => "未连接",
            LanState.Starting => "连接中",
            LanState.Running => "连接中",
            LanState.Connected => "已连接",
            LanState.Error => "未连接",
            _ => "未连接"
        });
        stateValue.SetTextColor(state switch
        {
            LanState.Connected => NexusStyle.GreenBright,
            LanState.Error => UiKit.Danger,
            LanState.Starting or LanState.Running => NexusStyle.Amber,
            _ => NexusStyle.TextMain
        });

        roomValue.Text = string.IsNullOrEmpty(LanController.Room) ? "-" : LanController.Room;
        ipValue.Text = string.IsNullOrEmpty(LanController.Ip) ? "-" : LanController.Ip;
        if (!active)
        {
            tunValue.Text = "-";
            tunValue.SetTextColor(NexusStyle.TextMain);
        }
        else if (!string.IsNullOrEmpty(LanController.TunError))
        {
            var tunError = LanController.TunError;
            if (tunError.Length > 46) tunError = tunError.Substring(0, 46) + "…";
            tunValue.Text = LanguageManager.T("挂载失败：{0}", tunError);
            tunValue.SetTextColor(UiKit.Danger);
        }
        else if (LanController.TunReady)
        {
            tunValue.Text = string.IsNullOrEmpty(LanController.TunName)
                ? LanguageManager.T("已挂载")
                : LanguageManager.T("已挂载") + "（" + LanController.TunName + "）";
            tunValue.SetTextColor(NexusStyle.GreenBright);
        }
        else
        {
            tunValue.Text = LanguageManager.T("等待挂载（fd {0}）", LanVpnService.TunFdValue);
            tunValue.SetTextColor(NexusStyle.TextMuted);
        }
        hostIpValue.Text = LanRules.HostIp;
        if (!active)
            memberValue.Text = "-";
        else
            memberValue.Text = LanguageManager.T("{0} 人", LanController.MembersCount);
        gameHostValue.Text = !active ? "-"
            : LanguageManager.T("房主（{0}）", LanRules.HostIp);
        gameHostButton.Text = LanguageManager.T(LanController.LocalGameHost
            ? "取消：本机不是游戏主机"
            : "申报：本机正在游戏里开世界");
        relayValue.Text = !active ? "-"
            : LanguageManager.T(LanController.RelayConnected ? "已连接公共中继" : "未连上中继");
        portValue.Text = !active ? "-" : LanController.GamePortText;
        portValue.SetTextColor(active ? NexusStyle.GreenBright : NexusStyle.TextMuted);
        selfTestValue.Text = !active ? "-" : LanSelfTest.LastMessage;
        selfTestValue.SetTextColor(active && LanSelfTest.IsRunning
            ? NexusStyle.GreenBright
            : NexusStyle.TextMuted);
        diagValue.Text = active
            ? "peers " + LanController.LastPeerCount + " · " +
              LanguageManager.T("其他成员") + " " + LanController.LastMemberCount
            : "-";
        if (selfTestButton != null)
            selfTestButton.Visibility = ViewStates.Gone;

        var error = LanController.Error;
        if (string.IsNullOrWhiteSpace(error) && active && !isHost)
        {
            // 加入者视角：房间必须有节点占住 10.126.126.1，否则填 .1 必然连不上。
            var hostPresent = LanController.Members.Any(m => m.Ip == LanRules.HostIp);
            if (!hostPresent && LanController.MembersCount > 1)
            {
                error = LanguageManager.T("这个房间没有房主：没有任何节点占用 10.126.126.1。请让创建房间的手机保持在线。");
            }
        }
        errorValue.Text = error;
        errorValue.Visibility = string.IsNullOrWhiteSpace(error) ? ViewStates.Gone : ViewStates.Visible;

        hint.Text = "EasyTier 2.6.4 · " + LanguageManager.T(active
            ? (isHost
                ? "房间已建立。你先在星露谷里开合作世界，其他人加入房间后填 10.126.126.1。"
                : "已加入房间。游戏里填 10.126.126.1，等房主开好世界后加入。")
            : (createRoom
                ? "创建房间的人负责开世界，固定使用 10.126.126.1。"
                : "加入房主的房间。游戏里填 10.126.126.1。"));

        inviteValue.Text = active && !string.IsNullOrEmpty(LanController.InviteText)
            ? LanController.InviteText
            : LanguageManager.T("房间建立后会在这里生成邀请文本。");
        copyInviteButton.Visibility = active ? ViewStates.Visible : ViewStates.Gone;

        RefreshMembers(active);
        RefreshMode();
    }

    string FirstOtherIp()
    {
        foreach (var member in LanController.Members)
        {
            if (!member.IsSelf && !string.IsNullOrEmpty(member.Ip)) return member.Ip;
        }
        return "未知";
    }

    void OnSelfTestClicked()
    {
        if (!LanController.InRoom)
        {
            Toast.MakeText(this, LanguageManager.T("先创建或加入房间"), ToastLength.Short)?.Show();
            return;
        }
        if (!LanController.TunReady)
        {
            Toast.MakeText(this, LanguageManager.T("TUN 还没挂载成功，等状态显示“数据面已挂载”再试"), ToastLength.Long)?.Show();
            return;
        }

        if (LanController.IsHost)
        {
            if (LanSelfTest.IsRunning)
            {
                LanSelfTest.Stop();
                Toast.MakeText(this, LanguageManager.T("已停止联机自检服务"), ToastLength.Short)?.Show();
            }
            else
            {
                var message = LanSelfTest.StartHost();
                Toast.MakeText(this, message, ToastLength.Long)?.Show();
            }
            RefreshUi();
            return;
        }

        selfTestButton.Enabled = false;
        selfTestButton.Text = LanguageManager.T("正在测试…");
        Task.Run(() =>
        {
            var error = LanSelfTest.ProbeGuest();
            RunOnUiThread(() =>
            {
                selfTestButton.Enabled = true;
                Toast.MakeText(this,
                    error ?? LanSelfTest.LastMessage,
                    error == null ? ToastLength.Short : ToastLength.Long)?.Show();
                RefreshUi();
            });
        });
    }

    void CopyLanDiagnostics()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("HamioGate 联机诊断");
        sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("角色: " + (LanController.IsHost ? "房主" : "加入者") +
                      "  状态: " + LanController.State);
        sb.AppendLine("房间: " + LanController.Room + "  本机IP: " + LanController.Ip +
                      "  房主地址: " + (string.IsNullOrEmpty(LanController.HostAddress) ? "（未填）" : LanController.HostAddress));
        sb.AppendLine("TUN: " + (LanController.TunReady ? "已挂载 " + LanController.TunName : "未挂载 " + LanController.TunError));
        sb.AppendLine("中继: " + LanController.RelayConnected);
        sb.AppendLine("中继(实际写入): " + string.Join(",", LanController.RelayPeers));
        sb.AppendLine("自动发现的主机: " + (LanController.DiscoveredHosts.Length == 0 ? "（无）" : string.Join(",", LanController.DiscoveredHosts)));
        sb.AppendLine("peers: " + LanController.LastPeerCount + "  其他成员: " + LanController.LastMemberCount);
        sb.AppendLine("手机 Wi-Fi IP: " + (string.IsNullOrEmpty(LanController.LocalWifiIp)
            ? "（没取到）" : LanController.LocalWifiIp));
        sb.AppendLine("游戏端口: " + LanController.GamePortText);
        sb.AppendLine("联机自检: " + (LanSelfTest.IsRunning ? "运行中 · " : "未运行 · ") +
                      LanSelfTest.LastMessage);
        sb.AppendLine("游戏主机标记: " + (LanController.LocalGameHost ? "是" : "否"));
        sb.AppendLine("错误: " + LanController.Error);
        sb.AppendLine("--- EasyTier 原始状态 ---");
        var raw = LanController.LastSnapshotJson ?? "";
        sb.AppendLine(raw.Length > 40000 ? raw.Substring(0, 40000) : raw);
        try
        {
            var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
            if (clipboard != null)
                clipboard.PrimaryClip = ClipData.NewPlainText("HamioGate 联机诊断", sb.ToString());
            Toast.MakeText(this, LanguageManager.T("联机诊断已复制"), ToastLength.Short)?.Show();
        }
        catch { }
    }

    void RefreshMembers(bool active)
    {
        var members = LanController.Members;
        var signature = active
            ? string.Join("|", members.Select(m => m.Ip + ":" + m.Hostname + ":" +
                m.IsHost + ":" + m.IsSelf + ":" + m.Connected)) +
              "|gameHost=" + LanController.LocalGameHost
            : "idle";
        if (signature == memberSignature) return;
        memberSignature = signature;

        memberList.RemoveAllViews();
        if (!active || members.Count == 0)
        {
            var empty = NexusStyle.Text(this,
                active ? "等待成员加入…" : "启动房间后显示成员。",
                11f, NexusStyle.TextMuted);
            empty.SetPadding(0, Dp(8), 0, Dp(2));
            memberList.AddView(empty);
            return;
        }

        foreach (var member in members)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(0, Dp(8), 0, Dp(8));

            var dot = new View(this);
            dot.Background = NexusStyle.RoundRect(this,
                member.Connected ? NexusStyle.GreenBright : NexusStyle.TextMuted, 4f);
            row.AddView(dot, new LinearLayout.LayoutParams(Dp(6), Dp(6)));

            var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var textLp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WrapContent, 1f);
            textLp.LeftMargin = Dp(9);
            row.AddView(texts, textLp);

            var name = string.IsNullOrWhiteSpace(member.Hostname)
                ? "未命名设备"
                : member.Hostname;
            var role = member.RoleText;
            // 手机版固定：网络房主就是开世界的人。
            if (member.IsHost)
                role += " · 游戏主机";
            texts.AddView(NexusStyle.Text(this, name + " · " + role,
                12f, NexusStyle.TextMain, true));
            var ip = NexusStyle.Text(this, member.Ip, 11f,
                member.IsHost ? NexusStyle.GreenBright : NexusStyle.TextSub);
            ip.SetTextIsSelectable(true);
            ip.SetPadding(0, Dp(2), 0, 0);
            texts.AddView(ip);

            var copy = NexusStyle.TextButton(this, "复制");
            var memberName = string.IsNullOrWhiteSpace(member.Hostname)
                ? "成员"
                : member.Hostname;
            copy.Click += (s, e) => CopyText(memberName + " IP", member.Ip);
            row.AddView(copy, new LinearLayout.LayoutParams(Dp(48),
                ViewGroup.LayoutParams.WrapContent));

            memberList.AddView(row);

            var divider = new View(this);
            divider.SetBackgroundColor(UiKit.Stroke);
            memberList.AddView(divider, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(0.5f))));
        }
    }

    void CopyInvite()
    {
        var text = LanController.InviteText;
        if (string.IsNullOrWhiteSpace(text))
        {
            var room = roomInput.Text?.Trim() ?? "";
            var secret = secretInput.Text ?? "";
            if (!string.IsNullOrEmpty(room) && !string.IsNullOrEmpty(secret))
                text = "房间名：" + room + "　密码：" + secret;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            Toast.MakeText(this, LanguageManager.T("房间还没建立"), ToastLength.Short).Show();
            return;
        }
        CopyText("房间邀请", text);
    }

    void CopyText(string label, string text)
    {
        var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
        clipboard.PrimaryClip = ClipData.NewPlainText(label, text);
        Toast.MakeText(this, LanguageManager.T("已复制：{0}", LanguageManager.T(label)), ToastLength.Short).Show();
    }

    void HideKeyboard()
    {
        var manager = (InputMethodManager)GetSystemService(InputMethodService);
        manager?.HideSoftInputFromWindow(roomInput.WindowToken, 0);
    }

    int Dp(float value) => UiKit.Dp(this, value);

    sealed class RoundOutlineProvider : ViewOutlineProvider
    {
        readonly int _radius;
        public RoundOutlineProvider(int radius) => _radius = radius;
        public override void GetOutline(View view, Outline outline)
        {
            outline.SetRoundRect(0, 0, view.Width, view.Height, _radius);
        }
    }
}
