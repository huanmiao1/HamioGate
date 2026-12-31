using Android.App;
using Android.Content;
using System;
using System.Reflection;

namespace SMAPIGameLoader.Game;

/// <summary>
/// 国产 ROM（ColorOS / MIUI / OriginOS）亮屏但仍在锁屏界面时不提前唤醒游戏，
/// 避免后台音频提前播放、Surface 未就绪时恢复导致的黑屏或闪退。
/// </summary>
internal sealed class SafeScreenReceiver : BroadcastReceiver
{
    readonly BroadcastReceiver original;
    readonly FieldInfo screenLockedField;
    readonly PropertyInfo isMutedProp;
    readonly FieldInfo gameInstanceField;
    readonly PropertyInfo gameInstanceProp;
    readonly PropertyInfo windowProp;
    readonly PropertyInfo gameViewProp;
    readonly FieldInfo disposedField;
    readonly Type gameWindowType;
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static |
                             BindingFlags.Public | BindingFlags.NonPublic;

    internal SafeScreenReceiver(BroadcastReceiver original)
    {
        this.original = original;
        var asm = typeof(Microsoft.Xna.Framework.AndroidGameActivity).Assembly;
        var gameType = asm.GetType("Microsoft.Xna.Framework.Game", throwOnError: true);
        gameWindowType = asm.GetType("Microsoft.Xna.Framework.AndroidGameWindow",
            throwOnError: true);
        var viewType = asm.GetType("Microsoft.Xna.Framework.MonoGameAndroidGameView",
            throwOnError: true);
        var mpType = asm.GetType("Microsoft.Xna.Framework.Media.MediaPlayer",
            throwOnError: false);

        screenLockedField = original.GetType().GetField("ScreenLocked", All);
        isMutedProp = mpType?.GetProperty("IsMuted", All);
        gameInstanceField = gameType.GetField("Instance", All);
        gameInstanceProp = gameType.GetProperty("Instance", All);
        windowProp = gameType.GetProperty("Window", All);
        gameViewProp = gameWindowType.GetProperty("GameView", All);
        disposedField = viewType.GetField("disposed", All);
    }

    public override void OnReceive(Context context, Intent intent)
    {
        var action = intent?.Action;
        if (string.IsNullOrEmpty(action))
            return;

        try
        {
            if (action == "android.intent.action.SCREEN_ON" ||
                action == "android.intent.action.USER_PRESENT")
            {
                if (action == "android.intent.action.SCREEN_ON" &&
                    context?.GetSystemService("keyguard") is KeyguardManager km &&
                    km.InKeyguardRestrictedInputMode())
                    return;

                screenLockedField?.SetValue(null, false);
                isMutedProp?.SetValue(null, false);

                object game = gameInstanceField?.GetValue(null) ??
                    gameInstanceProp?.GetValue(null);
                var window = game != null ? windowProp?.GetValue(game) : null;
                if (window != null && gameWindowType.IsInstanceOfType(window))
                {
                    var view = gameViewProp?.GetValue(window);
                    if (view == null ||
                        (disposedField != null && (bool)disposedField.GetValue(view)))
                        return;
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] SafeScreenReceiver guard skipped: " + ex.Message);
        }

        try { original.OnReceive(context, intent); }
        catch (Exception ex)
        {
            Console.WriteLine("[HamioGate] ScreenReceiver OnReceive error: " + ex.Message);
        }
    }
}

internal sealed class ScreenUnlockCompatibility
{
    BroadcastReceiver original;
    BroadcastReceiver replacement;

    public BroadcastReceiver ForRegistration(BroadcastReceiver receiver, bool enabled)
    {
        if (!enabled || receiver == null)
            return receiver;
        if (receiver.GetType().FullName != "Microsoft.Xna.Framework.ScreenReceiver")
            return receiver;
        if (ReferenceEquals(original, receiver) && replacement != null)
            return replacement;
        try
        {
            replacement = new SafeScreenReceiver(receiver);
            original = receiver;
            return replacement;
        }
        catch
        {
            return receiver;
        }
    }

    public BroadcastReceiver ForUnregistration(BroadcastReceiver receiver)
    {
        if (ReferenceEquals(receiver, original) && replacement != null)
            return replacement;
        return receiver;
    }
}
