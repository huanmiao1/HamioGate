using Android.App;
using SMAPIGameLoader.UI;
using Android.Views;
using Android.Widget;
using System;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader;

internal static class TaskTool
{
    public static Task LastTask { get; private set; }
    public static bool IsBusy => LastTask?.IsCompleted == false;
    public static Activity LastActivity { get; private set; }
    public static void Run(Activity activity, Func<Task> func, bool showDialog = true)
    {
        if (IsBusy)
        {
            Console.WriteLine("Warn!!, current task it running, please wait");
            return;
        }

        //ready
        LastActivity = activity;
        LastTask = Task.Run(async () =>
        {
            if (showDialog)
                ShowBusyDialog();
            try
            {
                await func();
            }
            finally
            {
                if (showDialog)
                    CloseBusyDialog();
            }
        });
    }

    public static void CloseBusyDialog()
    {
        if (MainThread.IsMainThread == false)
        {
            RunMainThread(() =>
            {
                CloseBusyDialog();
            });
            return;
        }

        if (busyDialog == null)
            return;

        busyDialog.Dismiss();
        busyDialog = null;
    }
    static HamioDialog busyDialog;
    static string busyMessage;
    public static void RunMainThread(Action func)
    {
        bool doneMainThread = false;
        if (MainThread.IsMainThread == false)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                func();
                doneMainThread = true;
            });
        }
        else
        {
            func();
            doneMainThread = true;
        }

        while (!doneMainThread)
        {

        }
    }
    static void SetMessage(string msg)
    {
        if (MainThread.IsMainThread == false)
        {
            RunMainThread(() =>
            {
                SetMessage(msg);
            });
            return;
        }

        if (busyDialog is not null)
        {
            busyMessage = msg;
            busyDialog.SetMessage(msg);
        }
    }
    public static void NewLine(string msg)
    {
        Console.WriteLine("on TaskTool.NewLine: " + msg);
        RunMainThread(() =>
        {
            // 进度弹窗只显示当前步骤，避免把技术日志全部堆成一大段
            SetMessage(msg);
        });
    }
    public static void SetTitle(string title)
    {

        if (MainThread.IsMainThread == false)
        {
            RunMainThread(() =>
            {
                SetTitle(title);
            });
            return;
        }

        if (busyDialog is null)
            return;
        busyDialog.SetTitle(title);
    }
    static void ShowBusyDialog()
    {
        if (MainThread.IsMainThread == false)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                ShowBusyDialog();
            });
            return;
        }

        CloseBusyDialog();

        Console.WriteLine("try set busy dialog");
        var dialogBuilder = new HamioDialog.Builder(LastActivity);
        busyDialog = dialogBuilder.Create();
        busyDialog.SetTitle(LanguageManager.T("正在准备游戏"));
        busyDialog.SetProgressVisible(true);

        SetMessage("请稍候，正在初始化游戏资源…");
        busyDialog.SetCancelable(false);
        busyDialog.Show();
        Console.WriteLine("done set busy dialog");
    }

    internal static void ShowCloseButton(string buttonName = "确定", Action callback = null)
    {
        if (MainThread.IsMainThread == false)
        {
            RunMainThread(() =>
            {
                ShowCloseButton(buttonName, callback);
            });
            return;
        }
    }
}
