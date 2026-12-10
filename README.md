# HamioGate

![HamioGate](SMAPIGameLoader/Resources/Drawable/Icon.png)

HamioGate 是面向 Android 的 **SMAPI 启动器**，用于在手机上启动《星露谷物语》并管理 SMAPI 模组、Nexus 下载、联机房间和游戏内虚拟按键。

> 本项目基于 [NRTnarathip](https://github.com/NRTnarathip) 的 **SMAPI Launcher 1.1.7 源代码**修改，不是从 APK 反编译，也不是 NRT 官方发布。上游原仓库：[NRTnarathip/SMAPI-Android-Launcher](https://github.com/NRTnarathip/SMAPI-Android-Launcher)。

> 需要正版《星露谷物语》（Google Play）。不支持修改版或盗版 APK。

## 最新版本

**1.2.0 正式版** · `versionCode 1796907540` · Android 9+

- 首页横屏双栏 1:1 对称布局，页脚右对齐
- 横屏全屏沉浸，状态栏/导航条隐藏，边缘滑动呼出
- 联机页、Nexus 详情、社区、下载中心顶栏防裁切
- 页面切换改为纯淡入淡出
- 虚拟按键：键鼠模式与手柄模式均可拖动、调大小、调透明度；手柄按键文字固定，其余编辑能力与键鼠一致
- 模组管理、Nexus 下载、SMAPI 切换、EasyTier 联机、主题系统

安装包和源码压缩包见 [Releases](https://github.com/huanmiao1/HamioGate/releases)。

## 构建

环境：

- .NET SDK 9
- Android SDK（compileSdk 35）
- JDK 17

```bash
export DOTNET_ROOT=/path/to/dotnet
export PATH=$DOTNET_ROOT:$PATH
export ANDROID_HOME=/path/to/android-sdk
export ANDROID_SDK_ROOT=$ANDROID_HOME
export JAVA_HOME=/path/to/jdk17

dotnet build SMAPIGameLoader/SMAPIGameLoader.csproj -c Release
```

产物：

```text
SMAPIGameLoader/bin/Release/net9.0-android/io.hamiogate.gameloader-Signed.apk
```

## 目录

```text
SMAPIGameLoader/
├── Assets/          # 内置 SMAPI 包
├── Game/            # 游戏启动、虚拟按键、手柄注入
├── Launcher/        # 启动器、Nexus 详情、下载中心、联机页
├── Nexus/           # Nexus API 与下载引擎
├── Pages/           # 首页、模组、存档
├── UI/              # 主题、控件、弹窗
└── SMAPIGameLoader.csproj
AssemblyStore/       # 程序集存储子工程
SharedLibs/          # Harmony/MonoMod 与游戏依赖
```

## 来源与致谢

HamioGate 的工程骨架来自 **NRTnarathip 的 SMAPI Launcher 1.1.7 源代码**（上游 tag `1.1.7`），在此基础上继续开发，不是从 APK 反编译出来的重建包。

- 上游仓库：[NRTnarathip/SMAPI-Android-Launcher](https://github.com/NRTnarathip/SMAPI-Android-Launcher)
- 上游 1.1.7：<https://github.com/NRTnarathip/SMAPI-Android-Launcher/releases/tag/1.1.7>
- 感谢 [@NRTnarathip](https://github.com/NRTnarathip) 及上游贡献者

HamioGate 相对上游的主要改动：横屏双栏首页、白透液态玻璃主题、Nexus 详情与下载中心、EasyTier 联机页、SMAPI 版本管理、可编辑虚拟按键与手柄模式等。

上游与本项目均采用 GPL-3.0。

## 说明

当前版本号为 `1.2.0`。源码中的 `ApplicationVersion` 使用构建时的 Unix 时间戳生成，`ApplicationDisplayVersion` 固定为 `1.2.0`。

## License

GPL-3.0，见 [LICENSE](LICENSE)。
