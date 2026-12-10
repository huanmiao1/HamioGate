using Android.App;
using SMAPIGameLoader.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xamarin.Essentials;

namespace SMAPIGameLoader.Tool;

internal class DialogTool
{
    internal static void Show(string title, string msg,
        string buttonOKName = "OK",
        string buttonCancelName = "Cancel",
        Action onClickYes = null, Action onClickCancel = null)
    {
        TaskTool.RunMainThread(() =>
        {
            var builder = new HamioDialog.Builder(ActivityTool.CurrentActivity);
            builder.SetPositiveButton(LanguageManager.T(buttonOKName), (sender, e) =>
            {
                onClickYes?.Invoke();
            });

            if (onClickCancel != null)
            {
                builder.SetNegativeButton(LanguageManager.T(buttonCancelName), (sender, e) =>
                {
                    onClickCancel();
                });
            }

            builder.SetMessage(LanguageManager.T(msg));
            builder.SetTitle(LanguageManager.T(title));

            var dialog = builder.Create();
            dialog.Show();
        });
    }
}
