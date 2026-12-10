using Android.App;
using SMAPIGameLoader.UI;
using SMAPIGameLoader.Tool;
using System;
using Xamarin.Essentials;

namespace SMAPIGameLoader;

internal static class ErrorDialogTool
{
    // you will got error when you alert.Show() & Finish() it
    //example case
    // android.view.WindowLeaked: Activity crc644389b739a03c2b33.SMAPIActivity has leaked window DecorView@fd80140[Error Dialog] that was originally added here
    public static void Show(Exception exception, string title = "出现错误")
    {

        if (exception is null)
            return;

        Console.WriteLine("try show error dialog: " + exception);

        if (MainThread.IsMainThread == false)
        {
            TaskTool.RunMainThread(() =>
            {
                Show(exception, title);
            });
            return;
        }

        var dialog = new HamioDialog.Builder(ActivityTool.CurrentActivity)
            .SetTitle(title)
            .SetMessage(exception.ToString())
            .SetPositiveButton(LanguageManager.T("确定"), (s, e) => { })
            .Create();
        dialog.Show();

        Clipboard.SetTextAsync(exception.ToString());
    }
}
