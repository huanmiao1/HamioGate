# HamioGate

Android 端《星露谷物语》SMAPI 启动器（包名 `io.hamiogate.gameloader`），基于开源项目 [NRTnarathip/SMAPI-Android-1.1.7](https://github.com/NRTnarathip) 二次开发。

- 内置/锁定 NRT SMAPI `4.5.2.6` 内核（随包内置 `SMAPI-Android-4.5.2.6.zip`）
- MiuShell 奶油白 + 天蓝清爽浅色 UI，横竖屏自适应，8 种界面语言
- 模组管理、版本隔离、下载中心（多线程分段下载、N网页面翻译与内置浏览器）
- 联机支持（内置 EasyTier/VPN 组件，原生库位于 `SMAPIGameLoader/libs/arm64-v8a/`）
- 检查更新与开屏公告：更新地址与公告由服务器控制台统一管理，「关于软件」自动识别 GitHub Releases 最新正式版/测试版（已有更新正式版时自动隐藏测试版），支持多线程下载校验并拉起系统覆盖安装

## 当前版本

- **HamioGate 1.3.1-beta.2**
- 应用版本名 `versionName = 1.3.0`，ABI：`arm64-v8a`，包格式：`apk`（Release）

## 从源码构建

环境要求：.NET 9 SDK（Android 工作负载 `maui-android` / `android`）、JDK 17、Android SDK（API 35 / build-tools 34+）。

```bash
dotnet build SMAPIGameLoader/SMAPIGameLoader.csproj -c Release -f net9.0-android -p:RuntimeIdentifiers=android-arm64 -p:AndroidPackageFormat=apk
```

签名配置位于 `SMAPIGameLoader/SMAPIGameLoader.csproj` 与 `SMAPIGameLoader/debug.keystore`（默认口令 `android`）。

## 下载

请前往右侧 **Releases** 页面下载最新正式版 `HamioGate-*.apk`，同 Release 附有完整源码压缩包，也可直接使用 GitHub 自动生成的 Source code 归档。
