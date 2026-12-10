using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using SMAPIGameLoader.Nexus;
using SMAPIGameLoader.UI;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace SMAPIGameLoader.Launcher;

/// <summary>
/// 「API Key 直链」下载：不打开内置浏览器，直接拿 Nexus 直链交给多线程下载器。
/// 失败时回调 fallback，让调用方回退到原来的浏览器流程。
/// </summary>
internal static class NexusDirectDownload
{
    public static bool IsApiMode => NexusDownloadSettings.Mode == NexusDownloadMode.Api;

    public static bool TryHandle(Activity activity, NexusMod mod, NexusFile file,
        Action fallback, bool allowInstall = true)
    {
        if (!IsApiMode || activity == null || mod == null || file == null) return false;
        if (!NexusDownloadSettings.ApiReady)
        {
            var hasKey = !string.IsNullOrWhiteSpace(NexusApiKeyStore.CachedKey);
            ShowApiFallbackDialog(activity, fallback, hasKey
                ? LanguageManager.T("当前 API Key 未验证为 Premium，Nexus 不允许 API 直链下载。")
                : LanguageManager.T("还没有填写 API Key，不能使用 API 直链下载。"));
            return true;
        }
        // 附件只保存文件，不需要问安装去向，直接开始，避免再弹一层。
        if (!allowInstall)
        {
            _ = BeginAsync(activity, mod, file, false, fallback);
            return true;
        }
        ShowDialog(activity, mod, file, fallback);
        return true;
    }

    static void ShowDialog(Activity activity, NexusMod mod, NexusFile file, Action fallback)
    {
        var dialog = new HamioDialog(activity);
        dialog.SetTitle(LanguageManager.T("API 直链下载"));

        var meta = string.Join(" · ", new[]
        {
            file.DisplayName,
            file.SizeText,
            LanguageManager.T("{0} 线程", NexusDownloadSettings.Threads)
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
        dialog.SetMessage(mod.Name + "\n" + meta);

        var options = new LinearLayout(activity) { Orientation = Orientation.Vertical };

        var install = UiKit.PrimaryButton(activity,
            LanguageManager.T("下载"), 46f);
        install.Click += (s, e) =>
        {
            dialog.Dismiss();
            _ = BeginAsync(activity, mod, file, true, fallback);
        };
        options.AddView(install);

        var save = UiKit.OutlinedButton(activity,
            LanguageManager.T("下载到手机其他位置"), 44f);
        var saveLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 44));
        saveLp.TopMargin = UiKit.Dp(activity, 8);
        save.Click += (s, e) =>
        {
            dialog.Dismiss();
            _ = BeginAsync(activity, mod, file, false, fallback);
        };
        options.AddView(save, saveLp);

        var cancel = UiKit.TextButton(activity, LanguageManager.T("取消"), UiKit.TextMuted);
        cancel.Gravity = GravityFlags.Center;
        var cancelLp = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(activity, 40));
        cancelLp.TopMargin = UiKit.Dp(activity, 4);
        cancel.Click += (s, e) => dialog.Dismiss();
        options.AddView(cancel, cancelLp);

        dialog.SetCustomView(options);
        dialog.Show();
    }

    static async Task BeginAsync(Activity activity, NexusMod mod, NexusFile file,
        bool install, Action fallback)
    {
        var threads = NexusDownloadSettings.Threads;
        try
        {
            activity.RunOnUiThread(() => Toast.MakeText(activity,
                LanguageManager.T("正在获取下载直链…"), ToastLength.Short).Show());

            var key = await NexusApiKeyStore.GetAsync();
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("没有可用的 API Key。");

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var api = new NexusApiClient(http, new NexusApiOptions { ApiKey = key });
            var domain = string.IsNullOrWhiteSpace(mod.GameDomain)
                ? "stardewvalley" : mod.GameDomain;
            var link = await api.GetDownloadUrlAsync(domain, mod.ModId, file.FileId);
            if (string.IsNullOrWhiteSpace(link))
                throw new IOException("Nexus 没有返回下载直链。");

            // 能拿到直链说明 Key 有效且有下载权限，顺手刷新本地状态，
            // 避免下次再因为旧的“未验证”缓存被挡回浏览器。
            NexusApiKeyStore.MarkVerifiedPremium();

            var fileName = BuildFileName(mod, file);
            var isZip = fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

            // 安装到 Mods 时先让用户挑合集/子目录，不再默认塞进当前合集。
            if (install && isZip)
            {
                activity.RunOnUiThread(() =>
                {
                    try
                    {
                        var intent = new Intent(activity, typeof(ModInstallTargetActivity));
                        intent.PutExtra(ModInstallTargetActivity.ExtraDirectUrl, link);
                        intent.PutExtra(ModInstallTargetActivity.ExtraDirectFileName, fileName);
                        intent.PutExtra(ModInstallTargetActivity.ExtraDirectTitle,
                            string.IsNullOrWhiteSpace(mod.Name) ? fileName : mod.Name);
                        intent.PutExtra(ModInstallTargetActivity.ExtraDirectReferer,
                            $"https://www.nexusmods.com/{domain}/mods/{mod.ModId}?tab=files");
                        intent.PutExtra(ModInstallTargetActivity.ExtraDirectUserAgent,
                            new NexusApiOptions().UserAgent);
                        activity.StartActivity(intent);
                    }
                    catch (Exception ex)
                    {
                        Toast.MakeText(activity,
                            LanguageManager.T("无法选择安装合集：{0}", ex.Message),
                            ToastLength.Long).Show();
                    }
                });
                return;
            }

            var target = "";
            var record = NexusDownloadStore.Add(
                string.IsNullOrWhiteSpace(mod.Name) ? fileName : mod.Name,
                fileName, link, -1, isZip,
                !string.IsNullOrWhiteSpace(target), false,
                target, "", file.DisplayName,
                new NexusApiOptions().UserAgent, "",
                $"https://www.nexusmods.com/{domain}/mods/{mod.ModId}?tab=files");

            if (!NexusDownloadEngine.Start(activity, record))
                throw new IOException("下载任务没有启动。");

            activity.RunOnUiThread(() => Toast.MakeText(activity,
                install
                    ? LanguageManager.T("已开始下载：{0}（{1} 线程），完成后自动安装到 Mods。", fileName, threads)
                    : LanguageManager.T("已开始下载：{0}（{1} 线程），可在下载列表查看。", fileName, threads),
                ToastLength.Long).Show());
        }
        catch (Exception ex)
        {
            Console.WriteLine("[NexusDirect] " + ex);
            activity.RunOnUiThread(() =>
                ShowApiFallbackDialog(activity, fallback,
                    LanguageManager.T("API 直链下载失败：{0}", ex.Message)));
        }
    }

    static void ShowApiFallbackDialog(Activity activity, Action fallback, string detail)
    {
        if (activity == null || activity.IsFinishing) return;
        var dialog = new HamioDialog(activity);
        dialog.SetTitle(LanguageManager.T("API 直链不可用"));
        dialog.SetMessage(LanguageManager.T(
            "{0}\n\n可以改用内置浏览器；未登录 Nexus 时请先登录，否则文件页会显示 “Something went wrong”。",
            detail));
        dialog.AddButton(LanguageManager.T("浏览器下载"), UiKit.AccentDeep, true,
            (sender, args) => fallback?.Invoke());
        dialog.AddButton(LanguageManager.T("取消"), UiKit.TextMuted, false,
            (sender, args) => { });
        dialog.Show();
    }

    static string BuildFileName(NexusMod mod, NexusFile file)
    {
        var name = !string.IsNullOrWhiteSpace(file.FileName)
            ? file.FileName : file.DisplayName;
        if (string.IsNullOrWhiteSpace(name)) name = mod.Name + ".zip";
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        name = name.Trim().TrimStart('.');
        if (string.IsNullOrWhiteSpace(name)) name = "nexus-mod.zip";
        if (string.IsNullOrWhiteSpace(Path.GetExtension(name))) name += ".zip";
        return name;
    }
}
