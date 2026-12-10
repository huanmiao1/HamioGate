# HamioGate 1.1.0 · 白透液态玻璃

这是已实装白透液态玻璃首页的最终源码快照（2026-12-08）。

## 视觉
- 暖白纸底：`#F0E6D6 → #E6D9C7 → #D8C9B4`，叠加等高线、蕨叶、鼠尾草/陶土色面。
- 玻璃：API 33+ 使用 C# `RuntimeShader`（AGSL）实现 SDF 圆角、边缘向内折射、RGB 色散、双瓣镜面高光和轻微模糊；API < 33 自动退回半透明白玻璃。
- 主题：`paper`（白透纸底）+ `sage`（鼠尾草），默认即此主题。

## 关键文件
- `SMAPIGameLoader/UI/LiquidBackdrop.cs`：纸底背景生成器
- `SMAPIGameLoader/UI/LiquidGlassPanel.cs`：液态玻璃面板
- `SMAPIGameLoader/UI/GlassControls.cs`：玻璃按钮/图标砖
- `SMAPIGameLoader/Pages/LauncherPage.cs`：新首页
- `SMAPIGameLoader/Launcher/LauncherActivity.cs`：底部玻璃坞、页面切换、启动绑定
- `SMAPIGameLoader/UI/ThemeManager.cs`、`UI/UiKit.cs`、`UI/SegmentedBar.cs`

## 构建（Linux）
```bash
export JAVA_HOME=/path/to/jdk17
export ANDROID_HOME=/path/to/android-sdk
export ANDROID_SDK_ROOT=$ANDROID_HOME
dotnet build SMAPIGameLoader/SMAPIGameLoader.csproj -c Release -f net9.0-android
```

产物：`SMAPIGameLoader/bin/Release/net9.0-android/io.hamiogate.gameloader-Signed.apk`

## 备份
- 本包是实装后的源码。
- 实装前原始 1.1.0 源码备份：`HamioGate-1.1.0-source-备份-20261208.zip`。
- 参考的 Liquid Glass Android v2.0.11 源码：`Liquid-Glass-Android-v2.0.11-参考源.zip`。
