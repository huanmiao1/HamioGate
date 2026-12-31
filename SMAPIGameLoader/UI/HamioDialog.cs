using Android.App;
using Android.Content;
using ColorStateList = Android.Content.Res.ColorStateList;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using System;

namespace SMAPIGameLoader.UI;

/// <summary>
///     统一的自绘圆角对话框。替代系统 AlertDialog，避免直角白框破坏整体视觉。
/// </summary>
internal sealed class HamioDialog : Dialog
{
    readonly Activity activity;
    readonly FrameLayout shell;
    readonly LinearLayout root;
    readonly LinearLayout body;
    readonly MaxHeightScrollView bodyScroll;
    readonly LinearLayout buttonRow;
    readonly LinearLayout titleRow;
    readonly TextView titleView;
    readonly ProgressBar progressBar;
    TextView messageView;
    ScrollView messageScroll;
    bool dismissing;
    bool ownScrolling;
    bool wideMode;

    public HamioDialog(Activity activity) : base(activity)
    {
        this.activity = activity;
        RequestWindowFeature((int)WindowFeatures.NoTitle);

        shell = new FrameLayout(activity);
        root = new LinearLayout(activity);
        root.Orientation = Orientation.Vertical;
        // iOS 弹窗：14 圆角、居中标题、正文 13pt，按钮是整行平铺的蓝色文字。
        root.SetPadding(UiKit.Dp(activity, 22), UiKit.Dp(activity, 22),
            UiKit.Dp(activity, 22), 0);
        root.Background = UiKit.RoundRect(activity, Color.Rgb(250, 253, 255), 24f, UiKit.Stroke);
        root.ClipToOutline = true;
        root.Elevation = UiKit.Dp(activity, 4);

        titleRow = new LinearLayout(activity);
        titleRow.Orientation = Orientation.Horizontal;
        titleRow.SetGravity(GravityFlags.Center);

        titleView = UiKit.Text(activity, LanguageManager.T(""), 16.5f, UiKit.TextMain, true);
        titleView.Gravity = GravityFlags.Center;
        titleView.SetSingleLine(false);
        titleRow.AddView(titleView, new LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WrapContent, 1f));

        progressBar = new ProgressBar(activity, null,
            Android.Resource.Attribute.ProgressBarStyleSmall);
        progressBar.IndeterminateTintList = ColorStateList.ValueOf(UiKit.Accent);
        progressBar.Visibility = ViewStates.Gone;
        var progressLp = new LinearLayout.LayoutParams(
            UiKit.Dp(activity, 20), UiKit.Dp(activity, 20));
        progressLp.LeftMargin = UiKit.Dp(activity, 8);
        titleRow.AddView(progressBar, progressLp);

        root.AddView(titleRow);

        body = new LinearLayout(activity);
        body.Orientation = Orientation.Vertical;
        bodyScroll = new MaxHeightScrollView(activity);
        bodyScroll.VerticalScrollBarEnabled = false;
        bodyScroll.FillViewport = false;
        bodyScroll.AddView(body, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var bodyLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        bodyLp.TopMargin = UiKit.Dp(activity, 9);
        root.AddView(bodyScroll, bodyLp);

        var buttonDivider = new View(activity);
        buttonDivider.SetBackgroundColor(UiKit.Stroke);
        var dividerLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(activity, 0.5f)));
        dividerLp.TopMargin = UiKit.Dp(activity, 18);
        root.AddView(buttonDivider, dividerLp);

        buttonRow = new LinearLayout(activity);
        buttonRow.Orientation = Orientation.Horizontal;
        buttonRow.SetGravity(GravityFlags.CenterVertical);
        var buttonLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        root.AddView(buttonRow, buttonLp);

        shell.AddView(root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Center));
        base.SetContentView(shell);
        Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        Window.SetDimAmount(0.16f);
        Window.SetGravity(GravityFlags.Center);
    }

    public void SetTitle(string title) => SetTitleText(title);

    public void SetMessage(string message) => SetMessageText(message);

    public void SetProgressVisible(bool visible)
    {
        progressBar.Visibility = visible ? ViewStates.Visible : ViewStates.Gone;
    }

    public void SetTitleText(string title)
    {
        titleView.Text = LanguageManager.Translate(title ?? "");
        titleView.Visibility = string.IsNullOrEmpty(title) ? ViewStates.Gone : ViewStates.Visible;
    }

    public void SetMessageText(string message)
    {
        if (messageScroll == null)
        {
            messageView = UiKit.Text(activity, LanguageManager.T(""), 13.5f, UiKit.TextGray);
            messageView.Gravity = GravityFlags.Center;
            messageView.SetLineSpacing(0f, 1.32f);
            messageView.SetTextIsSelectable(true);

            messageScroll = new ScrollView(activity);
            messageScroll.FillViewport = false;
            messageScroll.VerticalScrollBarEnabled = false;
            messageScroll.AddView(messageView, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            body.AddView(messageScroll, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        var text = LanguageManager.Translate(message ?? "");
        messageView.Text = text;
        var longText = text.Length > 520 || CountLines(text) > 14;
        var lp = (LinearLayout.LayoutParams)messageScroll.LayoutParameters;
        lp.Height = longText ? UiKit.Dp(activity, 260) : ViewGroup.LayoutParams.WrapContent;
        messageScroll.LayoutParameters = lp;
        messageScroll.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
    }

    static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;
        var count = 1;
        foreach (var c in text)
            if (c == '\n')
                count++;
        return count;
    }

    public void SetCustomView(View view)
    {
        if (view == null)
            return;
        body.AddView(view);
    }

    public void AddButton(string text, Color color, bool filled,
        Action<DialogInterface, int> click, bool dismissAfter = true)
    {
        var button = UiKit.Text(activity, LanguageManager.Translate(text ?? ""), 16f,
            filled && color.ToArgb() == UiKit.TextGray.ToArgb() ? UiKit.AccentDeep : color, true);
        button.Gravity = GravityFlags.Center;
        button.SetPadding(UiKit.Dp(activity, 4), 0, UiKit.Dp(activity, 4), 0);
        button.Background = UiKit.Ripple(activity, Color.Transparent, 0f,
            Color.Argb(14, 0, 0, 0));
        button.Clickable = true;
        button.Focusable = true;
        var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(activity, 50), 1f);
        buttonRow.AddView(button, lp);
        button.Click += (s, e) =>
        {
            try
            {
                click?.Invoke(null, 0);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[HamioDialog] button click failed: " + ex);
            }
            finally
            {
                if (dismissAfter)
                    Dismiss();
            }
        };
    }

    public void SetWideMode(bool wide)
    {
        wideMode = wide;
    }

    /// <summary>
    ///     自定义内容自己负责滚动时，关闭外层 bodyScroll，避免两个 ScrollView 抢手势。
    /// </summary>
    public void UseOwnScrolling()
    {
        ownScrolling = true;
        bodyScroll.Enabled = false;
        bodyScroll.MaxHeight = 0;
        bodyScroll.VerticalScrollBarEnabled = false;
    }

    public void PrepareButtons()
    {
        buttonRow.Visibility = buttonRow.ChildCount == 0 ? ViewStates.Gone : ViewStates.Visible;
        // 三个及以上动作时缩小字号，避免中文按钮在窄屏被挤断。
        if (buttonRow.ChildCount >= 3)
        {
            for (var i = 0; i < buttonRow.ChildCount; i++)
            {
                if (buttonRow.GetChildAt(i) is TextView tv)
                {
                    tv.SetTextSize(Android.Util.ComplexUnitType.Sp, 14.5f);
                    tv.SetSingleLine(true);
                    tv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                }
            }
        }
    }

    public override void Show()
    {
        PrepareButtons();
        var screenHeight = activity.Resources.DisplayMetrics.HeightPixels;
        var screenWidth = activity.Resources.DisplayMetrics.WidthPixels;
        var landscape = UiKit.IsLandscape(activity);
        // 横屏给标题、按钮留出更多空间，内容区在超出时内部滚动
        bodyScroll.MaxHeight = ownScrolling
            ? 0
            : (int)(screenHeight * (landscape ? 0.6f : 0.62f));

        base.Show();
        var maxCardWidth = wideMode
            ? (landscape ? 700 : 520)
            : 420;
        var width = Math.Min(screenWidth - UiKit.Dp(activity, 32),
            UiKit.Dp(activity, maxCardWidth));
        var cardLp = (FrameLayout.LayoutParams)root.LayoutParameters;
        cardLp.Width = Math.Max(UiKit.Dp(activity, 280), width);
        cardLp.Height = ViewGroup.LayoutParams.WrapContent;
        cardLp.Gravity = GravityFlags.Center;
        root.LayoutParameters = cardLp;

        Window.SetGravity(GravityFlags.Center);
        // 先铺满可用区域，随后按卡片实际高度精确计算窗口位置
        Window.SetLayout(ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent);
        UiKit.CenterDialogWindow(this, root, Math.Max(UiKit.Dp(activity, 280), width));
        UiKit.AnimateDialogIn(root);
    }

    public override void Dismiss()
    {
        if (dismissing)
            return;

        if (!IsShowing)
        {
            base.Dismiss();
            return;
        }

        dismissing = true;
        UiKit.AnimateDialogOut(root, () =>
        {
            try
            {
                base.Dismiss();
            }
            catch
            {
                // 页面可能已经销毁
            }
        });
    }

    internal sealed class MaxHeightScrollView : ScrollView
    {
        int maxHeight;

        public MaxHeightScrollView(Activity activity) : base(activity)
        {
        }

        public int MaxHeight
        {
            set
            {
                maxHeight = value;
                RequestLayout();
            }
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
            if (maxHeight > 0 && MeasuredHeight > maxHeight)
                SetMeasuredDimension(MeasuredWidth, maxHeight);
        }
    }

    internal sealed class Builder
    {
        readonly Activity activity;
        string title;
        string message;
        View customView;
        bool cancelable = true;
        Action<DialogInterface, int> positive;
        Action<DialogInterface, int> negative;
        Action<DialogInterface, int> neutral;
        string positiveText;
        string negativeText;
        string neutralText;

        public Builder(Activity activity)
        {
            this.activity = activity;
        }

        public Builder SetTitle(string value)
        {
            title = value;
            return this;
        }

        public Builder SetMessage(string value)
        {
            message = value;
            return this;
        }

        public Builder SetView(View view)
        {
            customView = view;
            return this;
        }

        public Builder SetCancelable(bool value)
        {
            cancelable = value;
            return this;
        }

        public Builder SetPositiveButton(string text, Action<DialogInterface, int> click)
        {
            positiveText = text;
            positive = click;
            return this;
        }

        public Builder SetNegativeButton(string text, Action<DialogInterface, int> click)
        {
            negativeText = text;
            negative = click;
            return this;
        }

        public Builder SetNeutralButton(string text, Action<DialogInterface, int> click)
        {
            neutralText = text;
            neutral = click;
            return this;
        }

        public HamioDialog Create()
        {
            var dialog = new HamioDialog(activity);
            dialog.SetCancelable(cancelable);
            dialog.SetTitleText(title);
            if (message != null)
                dialog.SetMessageText(message);
            if (customView != null)
                dialog.SetCustomView(customView);

            if (!string.IsNullOrEmpty(neutralText))
                dialog.AddButton(neutralText, UiKit.TextGray, false, neutral);
            if (!string.IsNullOrEmpty(negativeText))
                dialog.AddButton(negativeText, UiKit.TextGray, false, negative);
            if (!string.IsNullOrEmpty(positiveText))
                dialog.AddButton(positiveText, UiKit.AccentDeep, true, positive);
            dialog.PrepareButtons();
            return dialog;
        }
    }
}
