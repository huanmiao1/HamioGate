using Android.App;
using Android.Content;
using SMAPIGameLoader.UI;
using SMAPIGameLoader.Launcher;
using System;

namespace SMAPIGameLoader;
internal static class EntryGame
{
    public static void LaunchGameActivity(Activity launcherActivity)
    {
        TaskTool.Run(launcherActivity, async () =>
        {
            LaunchGameActivityInternal(launcherActivity);
        });
    }

    static void LaunchGameActivityInternal(Activity launcherActivity)
    {
        //ToastNotifyTool.Notify(LanguageManager.T("Starting Game.."));
        //check game it's can launch with version

        try
        {
            if (StardewApkTool.IsGameVersionSupport == false)
            {
                ToastNotifyTool.Notify(LanguageManager.T("Not support game version: ") + StardewApkTool.CurrentGameVersion + ", please update game");
                return;
            }

            if (SMAPIInstaller.IsInstalled is false)
            {
                ToastNotifyTool.Notify(LanguageManager.T("Please install SMAPI!!"));
                return;
            }

            GameCloner.Setup();

#if DEBUG
            ToastNotifyTool.Notify(LanguageManager.T("Error can't start game on Debug Mode"));
            return;
#endif

            StartSMAPIActivity(launcherActivity);
        }
        catch (Exception ex)
        {
            ToastNotifyTool.Notify(LanguageManager.T("Error:LaunchGameActivity: ") + ex.ToString());
        }
    }
    //prevent Load Game Assembly in scope function LaunchGameActivityInternal()
    static void StartSMAPIActivity(Activity launcherActivity)
    {
        var intent = new Intent(launcherActivity, typeof(SMAPIActivity));
        intent.AddFlags(ActivityFlags.ClearTask);
        intent.AddFlags(ActivityFlags.NewTask);
        launcherActivity.StartActivity(intent);
        launcherActivity.OverridePendingTransition(
            Resource.Animation.hamio_fade_in, Resource.Animation.hamio_fade_out);
        launcherActivity.Finish();
    }
}
