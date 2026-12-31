# HamioGate 1.2.0 — NRT 4.5.2.6 内核专版（最新）

> 本版按用户要求：**只使用 NRT 最新内核 `4.5.2.6`**，删除内置的小林哥 `4.5.2`（`SMAPI-4.5.2.zip`）和旧 `4.3.2.5`（`SMAPI-4.3.2.5.zip`）。
> 下文为上一版（双内核切换版）说明，仅供参考历史 UI/模组体检功能；内核部分以本节为准。

## 内核与宿主改动（相对上一版）

1. **唯一内置内核 `Assets/SMAPI-Android-4.5.2.6.zip`**
   - 由 NRT 官方 `NRTnarathip/SMAPI-Android` tag `4.5.2.6`（上游提交 `e1efc3e`）源码原样编译（`-c Android -p:Platform=ARM64 -p:BuildType=Release`），**未修改 NRT 内核 C# 源码**。
   - 编译时参考游戏程序集为星露谷 `1.6.15.3`。`EarlyConstants.RawApiVersionForAndroid` = `"4.5.2.6"`。
   - 打包布局与 NRT 官方 `PackSMAPIZip` 一致：16 个 SMAPI 依赖 DLL 在根目录（`VdfConverter.dll` 为 Windows-only 条件引用，Android 代码无引用故未打入）、`smapi-internal/` 含 `i18n/`、`config.json`、`blacklist.json`、`metadata.json`、`.smapi/settings.json` 默认模板、`SMAPI.version.json`。
   - `SMAPIInstaller`：内置列表只返回 NRT 包；首次启动 `EnsureRecommendedCoreOnce`（键 `hamiogate.smapi.autocore.nrt4526.v1`）自动把非 `4.5.2.6` 的旧内核替换为 NRT 并将所有 `VersionManager.Profiles` 绑定到新内核包；`IsValidSMAPIZip` 兼容 `AndroidBuildInfo`；安装时整体换入新 `smapi-internal`（保留 `config.user.json`）并清理旧根目录 SMAPI 依赖 DLL（与游戏 DLL 零交集），`.smapi/settings.json` 合并写入 `ExternalFilesDir/.smapi/`（保留用户同类型键值），重置 `cloner_state.json` 强制下次进游戏重做一次游戏 DLL 重写。
   - `VersionManager.SwitchTo` 切版本档案时优先用当前激活内核包（`ActiveBundleZipPath`），不再用档案里残留的旧 `smapi.zip` 把内核降回去。

2. **宿主契约与游戏 DLL 重写（对齐 NRT Launcher 2.4.0）**
   - `Game/Rewriter/StardewGameRewriter.cs` 采用 NRT 2.4.0 版本（仅改命名空间为 `SMAPIGameLoader.Game.Rewriter`、`hostType` 指向 `SMAPIGameLoader.SMAPIActivity`）：保留 `MainActivity.instance` 原字段类型，把外部对 `MainActivity` 的 `ldsfld` 改为调用 `SMAPIActivity.Instance` getter、字段/方法调用改为 `SMAPIActivity` 成员；`GameCloner` 写入后二次读入调用 `Validate` 校验。
   - 已在桌面 .NET 9 用真实 1.6.15.3 `StardewValley.dll` 干跑：`instance=13, members=10, locals=1` 改写成功，`StardewAudioRewriter` 执行成功，写盘重读 `Validate` 通过。
   - `SMAPIActivity` 新增/修正：`public bool IsDoingStorageMigration` 字段、`public void PromptForPermissionsIfNecessary(Action)`、`OnRequestPermissionsResult` 与权限后续回调、`PromptForPermissions` 在无需申请时正确继续流程；`IntegrateStardewMainActivity` 不再向 `MainActivity.instance` 强塞 `this`；同进程二次进入 `SMAPIActivity` 直接结束进程防止重复加载 SMAPI。
   - 新增 `Game/LauncherHostBridge.cs`：`Launcher.SMAPIActivity`（仅含静态 `Instance` 属性桥接真实 `SMAPIGameLoader.SMAPIActivity.Instance`）与 `Launcher.LauncherBuildInfo`（const 字段），供 NRT 内核 `GameActivity` / `LauncherInfo` 反射获取宿主 Activity 与构建标签。

3. **独立游戏线程（NRT 的 `GameThreadAffinity` 体系）**
   - `SMAPIInstaller.SupportsOffUiThreadRender()` 同时识别 `StardewModdingAPI.Android.Threading.GameThreadAffinity` + `MainThreadDispatcher`。
   - 新增 `Game/RenderThreadTool.cs`：Harmony 前置 `MonoGameAndroidGameView.Run()`，在 `!RenderOnUIThread` 时先调用 `Resume()`，防止 worker 线程以 `Exited_GameThread` 状态直接退出黑屏（MonoGame `Run()` IL 已核实为 `Task.Factory.StartNew` 非阻塞启动）。
   - `OnResume`/`OnPause` 中的 `OnAppResume`/`OnAppPause`/`emergencyBackup` 通过反射 `AsyncTaskDispatcher.EnqueueMainThread(Task, string)` 投递到游戏线程执行。

4. **运行时兼容补丁（均通过 Harmony 在宿主侧完成，内核 DLL 未改）**
   - 新增 `Game/NrtCoreCompat.cs`：Harmony 前置 `SCore(string modsPath, bool writeToConsole, bool? overrideDeveloperMode)` 构造函数，把被 `Program.Main` 写死的 `modsPath` 替换回 HamioGate 传入的目标目录，保住版本档案 Mods 目录隔离。
   - 保留 `Log.InstallSmapiLogFilter` 拦截 `Monitor.LogImpl` 的 Trace 级日志（NRT `LogFileManager` 仍是 `AutoFlush=true` 且 `Program.Main` 强制 `developerMode=true`，此项拦截不可去掉）；NRT 默认 `.smapi/settings.json` 中 `Adb=false`，默认不做 logcat 镜像。
   - NRT 自带游戏内 `LoadingOverlay`（读 `ErrorLogs/SMAPI-latest.txt` 实时滚动显示日志），因此 `HasStartupProgressApi()` 对 NRT 返回 `false`，不启动外层原生 `StartupOverlay` 遮挡它；也不挂旧的 `BootLogScreen`。

5. **用户须知与取舍**
   - NRT 4.5.2.6 自带的模组修复：SVE（TMXL 朝向参数）、SpaceCore（禁用失效方法）、Farm Type Manager 怪物优化、GMCM 渲染步骤、Fashion Sense 滑条、Unlockable Bundles、SaveBackup 禁用、QuickSave、Virtual Keyboard；通用重写器（DeepClone、VectorTypeConverters 等）。
   - NRT 内核**没有**小林哥那几项专属补丁：祖祖城 NPC 路线、东斯卡普理发店、山脊村对话、Automate 索引优化、SpaceCore 序列化缓存重写。SVE / 山脊村音频流式与后台解码、重写缓存、图片原图缓存是 NRT 侧的收益。
   - 回退方式：上一版 `HamioGate-1.2.0-帧率模组UI优化版.apk` 签名证书与本版一致，直接覆盖安装即可回退；模组与存档不在 `Stardew Assemblies` 中，不会被清掉。

---

# HamioGate 1.2.0（帧率 · 模组适配 · UI 综合优化版）

版本号保持 `1.2.0`，包名 `io.hamiogate.gameloader`，Release 仅打 `arm64-v8a`。

## 一、帧率优化（对照 SMAPI Mobile 0.4.4 实测根因）

1. **新增内置 4.5.2 稳帧内核（`Assets/SMAPI-4.5.2.zip`）**
   - 源自 SMAPI Mobile 0.4.4 内置 `smapi-core.zip`（`StardewModdingAPI.dll` SHA-256 前缀 `bfd44f3a4d6bac26`），重打包为带顶层目录的标准 SMAPI Android zip 布局。
   - 保留原 `SMAPI-4.3.2.5.zip` 作为经典回退内核。
   - 旧版升级首次启动自动从 4.3.2.x 迁移到 4.5.2（`SMAPIInstaller.EnsureRecommendedCoreOnce`，只执行一次；自动备份旧内核，`切换 SMAPI` 里可一键「回退上一次内核」）。
2. **独立游戏线程渲染**
   - `SMAPIActivity.OnCreate` 在 `base.OnCreate` 之前设置 `RenderOnUIThread = false`，仅在当前内核支持 `AndroidMainThread.BindGameThread` + `AndroidWindowThreadFix` 时开启（`SMAPIInstaller.SupportsOffUiThreadRender()` 通过 Cecil 缓存判断）。
   - 同时修正了旧代码 `base.OnCreate(currentBundle)` 先于 `currentBundle = bundle` 赋值的顺序错误。
3. **真正拦截 TRACE 日志（`Game/Log.cs`）**
   - 原因：SMAPI Android 的 `Program.Main` 硬编码 `overrideDeveloperMode = true`，改 `config.json` 的 `DeveloperMode` 完全无效；且 4.3.2.5 `LogFileManager` 为 `AutoFlush=true`，每条 TRACE 同步刷闪存。
   - 现通过 Harmony 在 `StardewModdingAPI.Framework.Monitor.LogImpl` 前置拦截 Trace（默认抑制，可在「性能与运行设置」关闭以恢复完整 TRACE）。
   - 游戏 `DefaultLogger.LogImpl` 去掉原先额外追加的 `Console.WriteLine` 双份输出。
4. **游戏循环防抽帧与方向平滑（`Game/GameRuntimeOptimizer.cs`）**
   - `Game.DoUpdate` 后置：`_accumulatedElapsedTime > 150ms` 清零（防一次卡顿引发连续补帧风暴）。
   - `Game.DoDraw` 后置：累加真实绘制帧计数（`FrameStats`），`FpsMeterView` 改为 1 秒 Handler 读取真实绘制帧率（替换 Choreographer 回调——独立渲染线程下 UI Choreographer 帧率不等于游戏帧率）。
   - `GameThreadOrientation`：在 `base.OnResume()` 之后禁用 MonoGame 传感器 `_orientationListener`，在游戏线程 `DoUpdate` 每 250ms 轮询方向，仅在变化且受支持时 `SetOrientation`。
   - `FrameLimiter`：`0` 恢复首次捕获的原始 `IsFixedTimeStep`/`TargetElapsedTime`，不再设 `IsFixedTimeStep=false` 导致高刷屏 Update 狂跑；新增 30/45/60 快捷档位。
5. **内核依赖预解析与加载进度（`CoreAssemblyBootstrap.cs`、`StartupOverlay.cs`）**
   - `Assembly.LoadFrom(StardewModdingAPI.dll)` 之前安装 `AssemblyResolve`：优先复用 AppDomain 已加载的同标识程序集（防 `StardewValley` / `Harmony` 双载），先查 `smapi-internal` 再查根目录。
   - 实现 `ReportStartupProgress(string, int, bool)`、`SetLoadingInputBlocked(bool)`、`ShowDiskFullDialogue()`：
     - `ReportStartupProgress` 驱动原生 Android 加载面板（新内核后台加载模组时不看黑屏/假死，ready=true 自动淡出）。
     - `SetLoadingInputBlocked` 防止 0.4.4 内核 `AndroidLoadingState` 因找不到该方法而在**每一帧**重复 `GetMethod` 反射。
   - 生命周期防崩：`OnPause`/`OnResume` 对 `Game1.OnAppPause/OnAppResume/emergencyBackup` 加保护；`OnTrimMemory`/`OnLowMemory` 清理 `MobileImagePreparation` 缓存。
6. **ColorOS / 容器兼容（`SafeScreenReceiver.cs`、`DroitongCompatibility.cs`）**
   - 锁屏未解锁时不提前唤醒游戏；忽略 `OplusScrollToTopManager` 重复注销广播异常（适配 OPPO ColorOS）。
   - 卓易通/华为容器内修正 MonoMod `PlatformDetection` 为 Android/Arm64（普通手机不触发）。

## 二、模组适配性

1. **4.5.2 内核自带模组专项补丁**：SVE、SpaceCore、SpaceCore 序列化缓存、祖祖城（Downtown Zuzu）、东斯卡普（East Scarp）、山脊村（Ridgeside）、Market Town、Automate 增量队列、Content Patcher 路径缓存、禁用 SMAPI 自动存档备份等（对应实现由内核版本精确匹配，异常由 `AndroidModFixManager` 捕获记日志而非崩游戏）。
2. **SMAPI 内核安装器修复（`SMAPIInstaller.cs`）**
   - 智能识别 zip 顶层包装目录（兼容根目录直接放 `StardewModdingAPI.dll` 的 zip，也兼容 `SMAPI-Android-x.y.z/` 包装目录），不再无脑 `Skip(1)` 剥坏 `smapi-internal/`。
   - 同级 staging 先完整解压再换入，替换整个 `smapi-internal`（保留 `config.user.json`），清理 4.3.2.5 遗留在根目录且已移入 `smapi-internal` 的旧依赖 DLL，不动游戏 DLL 与模组存档。
   - 内核切换自动备份（最近两份滚动）+ 回退二次确认 + 手动选择绑定到当前版本档案（切版本档案不会再悄悄退回旧内核）。
3. **ZIP 导入与更新（`ModPackagePlanner.cs`、`ModZipImportService.cs`、`ModManagerPage.ImportZip`）**
   - staging 放到 `ExternalFilesDir/.hg-staging`（与 Mods 同卷，`Directory.Move` 原子改名，告别跨盘慢复制与 Cross-device link）。
   - 支持外层套目录、外层内嵌多个模组 zip 的整合包一键导入；只解位于非模组目录且含 `manifest.json` 的内层 zip，绝不动模组内部资源 zip；带 zip-slip 与 zip bomb 体积/条目上限保护。
   - 按 `UniqueID` 原位替换旧模组并清理历史遗留的 `Name (2)` 多余副本，保留原相对路径（合集位置、`.mod-order.txt` 不变）、保留用户合法 `config.json`、保持原禁用状态；旧版备份到 Mods 外的 `.hg-mod-backups`（失败自动回滚）。
   - 非标准 ZIP 先弹确认，允许用户确认后原样解压（兼顾纯素材包）。
4. **模组兼容体检（`ModCompatibilityAuditor.cs` + `ModCompatibilityDialog.cs`）**
   - 检查：重复 UniqueID、必需前置缺失、前置被禁用、前置最低版本不达标、`MinimumApiVersion` 高于当前内核、`EntryDll` 缺失、`manifest.json` 损坏、内容包本体未启用/缺失（兼容 `ContentPackFor` 字符串与对象两种写法，注释 JSON 可解析）。
   - 模组页新增「体检 N」入口与列表内问题标签；体检弹窗支持「一键去重」「一键启用被禁用的前置」「只留这份」「启用前置」「禁用此模组」，操作后原地重扫不关窗。
   - 纯 .NET 逻辑已在桌面 .NET 9 跑通 30 项单元测试断言（含原位替换、保留配置、清理重复、内层 zip、父合集启用、`.mod-order` 同步、zip-slip 拦截）。

## 三、UI 与日志诊断

- 首页 ReadyCard：SMAPI 徽章显示**当前实际安装版本**（原来写死显示 4.3.2.5）且可点击切换；新增「性能」入口打开 `PerformanceCenterDialog`；「进入游戏」改天蓝渐变白字主按钮拉开层级。
- 首页第二排方卡：「日志诊断」（`LogCenterDialog`）/「兼容体检」（`ModCompatibilityDialog`）/「版本管理」；切换 SMAPI 卡片副标题动态显示当前版本。
- 切换 Tab 不再调用 `LiquidBackdrop.Invalidate()` 重算整屏三次盒式模糊（消除切页无意义重算与位图内存抖动）。
- `HamioDialog`：`AddButton` 支持 `dismissAfter:false`（复制/导出后不再关窗）、`SetWideMode`、小横屏高度预算防按钮挤出；`LogParser` 对超过约 62 万字节（Android Binder 剪贴板上限约 1MB）的内容自动导出 100% 完整 `.txt` 文件并提示路径，**绝不截断**。
- 豆包 AI 分析：小日志全量复制；超大日志自动生成完整 txt 并调起系统分享发送给豆包 App。
- 支持一键导出「诊断包 zip」（全量 SMAPI 当前/上次日志、logcat、launcher.log、SMAPI 配置、环境信息、完整模组体检报告）到 `Download/HamioGate/`。
- `ModIssueWatcher` 启动前把旧 `SMAPI-latest.txt` 改名为 `SMAPI-previous.txt` 保留上次闪退现场（原来直接删导致上次崩溃日志丢失），并适配 4.5.2 一秒批量写盘的 flush 延迟。

## 四、构建方式

```bash
export JAVA_HOME=/home/user/jdk17 ANDROID_HOME=/home/user/android-sdk ANDROID_SDK_ROOT=/home/user/android-sdk
export PATH=/home/user/jdk17/bin:/home/user/dotnet:$PATH
dotnet build SMAPIGameLoader/SMAPIGameLoader.csproj -c Release -f net9.0-android --no-restore -nodeReuse:false -p:UseSharedCompilation=false
```

## 五、授权与分发提醒

- 本包改自 NRT（SMAPI-Android，GPL-3.0）并内置了来自 SMAPI Mobile 0.4.4 的 4.5.2 SMAPI 内核（GPL-3.0 系）。
- 按你之前定下的策略：**GitHub 仓库保持私有，不要公开分发含第三方未授权再分发的二进制或内核包**；自用或私下传包测试请自行把握。
- 未在本机启动模拟器验证（按要求直出）。帧率与模组兼容需真机跑同一整合包实测确认。
