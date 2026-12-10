using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.UI;
using System;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 自定义 20dp 圆角 API Key 弹窗。只在下载需要鉴权时出现，浏览和翻译不需要。
/// </summary>
internal sealed class NexusApiKeyDialog : Dialog
{
    readonly Activity _activity;
    readonly Action<string> _onSave;
    readonly LinearLayout _card;
    readonly EditText _input;
    readonly TextView _error;
    readonly TextView _save;

    public NexusApiKeyDialog(Activity activity, string initialKey, Action<string> onSave)
        : base(activity)
    {
        _activity = activity;
        _onSave = onSave;
        RequestWindowFeature((int)WindowFeatures.NoTitle);
        SetCanceledOnTouchOutside(true);

        _card = NexusStyle.Card(activity, 20f);
        _card.SetPadding(Dp(20), Dp(18), Dp(20), Dp(18));

        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var icon = NexusStyle.IconBadge(
            activity, Resource.Drawable.ic_nexus_key, NexusStyle.GreenBright,
            NexusStyle.GreenSoft, 36f);
        header.AddView(icon, new LinearLayout.LayoutParams(Dp(36), Dp(36)));
        var title = NexusStyle.Text(activity, "Nexus API Key", 18f, NexusStyle.TextMain, true);
        var titleLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleLp.LeftMargin = Dp(10);
        header.AddView(title, titleLp);
        var close = NexusStyle.TextButton(activity, "关闭", NexusStyle.TextMuted);
        close.Click += (s, e) => CloseWithAnimation();
        header.AddView(close);
        _card.AddView(header);

        var message = NexusStyle.Body(activity,
            "浏览、查看前置依赖和离线翻译都不需要 Key；下载时才需要个人 API Key。注意：Nexus 的 API 直链仅 Premium 账号可用，免费账号即使 Key 正确也会返回 403。Key 只保存在本机。",
            11.5f, NexusStyle.TextSub);
        message.SetPadding(Dp(46), Dp(6), 0, Dp(13));
        _card.AddView(message);

        _input = new EditText(activity);
        _input.SetSingleLine(true);
        _input.Hint = "粘贴 Nexus API Key";
        _input.SetTextSize(Android.Util.ComplexUnitType.Sp, 13.5f);
        _input.SetTextColor(NexusStyle.TextMain);
        _input.SetHintTextColor(NexusStyle.TextMuted);
        _input.SetPadding(Dp(13), Dp(11), Dp(13), Dp(11));
        _input.Background = UiKit.FieldBackground(activity, 14f);
        _input.InputType = Android.Text.InputTypes.ClassText;
        if (!string.IsNullOrWhiteSpace(initialKey))
            _input.Text = initialKey;
        _card.AddView(_input, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var tools = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        tools.SetPadding(Dp(2), Dp(6), 0, 0);
        var paste = NexusStyle.TextButton(activity, "粘贴", NexusStyle.GreenBright);
        paste.Click += (s, e) => PasteFromClipboard();
        tools.AddView(paste);
        if (!string.IsNullOrWhiteSpace(initialKey))
        {
            var clear = NexusStyle.TextButton(activity, "清除 Key", NexusStyle.Red);
            clear.Click += (s2, e2) =>
            {
                NexusApiKeyStore.Clear();
                CloseWithAnimation();
                _onSave?.Invoke("");
            };
            var clearLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            clearLp.LeftMargin = Dp(6);
            tools.AddView(clear, clearLp);
        }

        var getKey = NexusStyle.TextButton(activity, "获取 API Key", NexusStyle.TextSub);
        getKey.Click += (s, e) => OpenKeyPage();
        var toolsLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        toolsLp.LeftMargin = Dp(6);
        tools.AddView(getKey, toolsLp);
        _card.AddView(tools);

        _error = NexusStyle.Text(activity, "", 11f, NexusStyle.Red);
        _error.Visibility = ViewStates.Gone;
        _error.SetPadding(Dp(2), Dp(6), 0, 0);
        _card.AddView(_error);

        var actions = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        actions.SetGravity(GravityFlags.Right | GravityFlags.CenterVertical);
        actions.SetPadding(0, Dp(15), 0, 0);

        var cancel = NexusStyle.TextButton(activity, "取消", NexusStyle.TextSub);
        cancel.Click += (s, e) => CloseWithAnimation();
        var cancelLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, Dp(44));
        cancelLp.RightMargin = Dp(6);
        actions.AddView(cancel, cancelLp);

        _save = NexusStyle.GreenButton(activity, "保存并继续", 44f);
        _save.SetPadding(Dp(18), 0, Dp(18), 0);
        _save.Click += (s, e) => SaveAsync();
        actions.AddView(_save, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, Dp(44)));
        _card.AddView(actions);

        SetContentView(_card);
        UiKit.AnimateDialogIn(_card);
    }

    public void ConfigureWindow()
    {
        var window = Window;
        if (window == null) return;
        window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        window.SetDimAmount(0.38f);
        window.AddFlags(WindowManagerFlags.DimBehind);
        window.SetGravity(GravityFlags.Center);
        window.SetSoftInputMode(SoftInput.AdjustResize);
        var screenW = _activity.Resources.DisplayMetrics.WidthPixels;
        var width = Math.Min(Dp(420), screenW - Dp(40));
        window.SetLayout(width, ViewGroup.LayoutParams.WrapContent);
    }

    async void SaveAsync()
    {
        var key = (_input.Text ?? "").Trim();
        if (key.Length < 8)
        {
            _error.Text = "请输入有效的 Nexus API Key。";
            _error.Visibility = ViewStates.Visible;
            _input.RequestFocus();
            return;
        }

        _error.Visibility = ViewStates.Gone;
        _save.Enabled = false;
        _save.Text = "保存中…";
        await NexusApiKeyStore.SaveAsync(key);
        CloseWithAnimation();
        _onSave?.Invoke(key);
    }

    void PasteFromClipboard()
    {
        try
        {
            var manager = (ClipboardManager?)_activity.GetSystemService(Context.ClipboardService);
            var clip = manager?.PrimaryClip;
            if (clip != null && clip.ItemCount > 0)
            {
                var text = clip.GetItemAt(0)?.Text;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _input.Text = text.Trim();
                    _input.SetSelection(_input.Text.Length);
                }
            }
        }
        catch (Exception)
        {
            _error.Text = "读取剪贴板失败，请手动粘贴。";
            _error.Visibility = ViewStates.Visible;
        }
    }

    void OpenKeyPage()
    {
        try
        {
            var intent = new Intent(Intent.ActionView,
                Android.Net.Uri.Parse("https://www.nexusmods.com/users/myaccount?tab=api"));
            intent.AddFlags(ActivityFlags.NewTask);
            _activity.StartActivity(intent);
        }
        catch (Exception)
        {
            _error.Text = "没有找到可用浏览器，请手动打开 Nexus 账户页。";
            _error.Visibility = ViewStates.Visible;
        }
    }

    void CloseWithAnimation()
    {
        var imm = (InputMethodManager?)_activity.GetSystemService(Context.InputMethodService);
        imm?.HideSoftInputFromWindow(_input.WindowToken, 0);
        UiKit.AnimateDialogOut(_card, Dismiss);
    }

    int Dp(float value) => NexusStyle.Dp(_activity, value);
}
