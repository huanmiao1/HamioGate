# HamioGate 1.1.0 可编辑源码工程

这是 **HamioGate 1.1.0** 的可编译源码工程，不是反编译重建包，也不是只能安装的 APK。

## 版本与内容

- `ApplicationDisplayVersion`：`1.1.0`
- 包名：`io.hamiogate.gameloader`
- 内置 SMAPI：`Assets/SMAPI-4.3.2.5.zip`
- SMAPI 切换：启动页“切换 SMAPI”方卡，默认内置 4.3.2.5，可导入 zip
- 联机功能：Android 端 EasyTier 2.6.4 + VpnService 已重新接回；网络房主固定 `.1`，Android 加入者从 `.2` 顺序尝试到 `.254`
- 与 PC 1.2.1 兼容：房间仍是 `networkName + networkSecret + 6 个公共节点`；PC 端一行未改，PC 加入者仍随机 `.2–.253`
- 源码规模：`SMAPIGameLoader` 下 109 个 `.cs` 文件
- 已实际执行 `dotnet build -c Release`，构建成功，0 错误；产物约 68 MB

## 来源说明

这份工程来自云电脑上的 **1.1.0 源码快照**（`.work/hg230/Launcher/Hamio`），合并进干净的 `SMAPILoader-1.1.7` 工程骨架，并补齐了 `NexusDownloadEngine`、`NexusModDetailActivity`、`NexusDirectDownload` 以及缺失的资源图标。

它不是从 1.1.0 APK 反编译出来的：工程里有完整的 `.csproj`、`.sln`、`AssemblyStore` 子工程、`SharedLibs` 依赖和可编辑的 C# 源码。之前那套反编译重建的 `1.1.2-r3` 不再作为交付物。

需要说明的是：云电脑上没有找到 1.1.0 的原始 git 仓库，只有这份 1.1.0 源码快照；因此这是“用 1.1.0 源码快照重组的可编译工程”，不是官方原始仓库的逐提交副本。

## 构建方法

环境要求：

- .NET SDK 9（`global.json` 固定 `9.0.312`，允许 latestFeature）
- Android SDK（compileSdk 35）
- JDK 17

命令：

```bash
export DOTNET_ROOT=/home/user/dotnet
export PATH=$DOTNET_ROOT:$PATH
export ANDROID_HOME=/home/user/android-sdk
export ANDROID_SDK_ROOT=$ANDROID_HOME
export JAVA_HOME=/home/user/jdk17

dotnet build SMAPIGameLoader/SMAPIGameLoader.csproj -c Release
```

产物：

```text
SMAPIGameLoader/bin/Release/net9.0-android/io.hamiogate.gameloader-Signed.apk
```

工程已把 `MonoGame.Framework.dll`、`StardewValley.dll`、`StardewValley.GameData.dll` 收进 `SharedLibs/DependenciesDll/`，不再依赖工程目录之外的 `SMAPI-Android-1.6` 路径。

## 主要目录

```text
SMAPIGameLoader/
├── Assets/                 # SMAPI-4.3.2.5.zip
├── Game/                   # 游戏启动与注入
├── Launcher/               # 启动器、下载中心、Nexus 详情、社区入口
├── Nexus/                  # Nexus API 客户端
├── Pages/                  # 启动页、模组页、存档页等
├── UI/                     # 主题、控件、弹窗
├── Tool/                   # 工具类
└── SMAPIGameLoader.csproj
AssemblyStore/              # 程序集存储子工程
SharedLibs/                 # Harmony/MonoMod 与游戏依赖 DLL
SMAPILoader.sln
```

## 修改入口

- 改启动页/首页：`SMAPIGameLoader/Pages/LauncherPage.cs`
- 改 SMAPI 切换：`SMAPIGameLoader/Launcher/SMAPIInstaller.cs`
- 改 Nexus 下载：`SMAPIGameLoader/Nexus/`、`SMAPIGameLoader/Launcher/NexusDownloadEngine.cs`
- 改主题/控件：`SMAPIGameLoader/UI/`
- 改版本号：`SMAPIGameLoader/SMAPIGameLoader.csproj` 的 `ApplicationDisplayVersion`

## 注意

`Assets/default-version.zip`（约 350 MB 的游戏数据缓存）已从工程中移出，原始 1.1.0 APK 也不包含它。源码工程只保留 `SMAPI-4.3.2.5.zip`，避免构建出 400 MB 的异常 APK。
