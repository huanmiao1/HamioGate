# HamioGate 1.1.0 · 液态玻璃清晰化 / 二级页适配 / 开屏动画

这是 1.1.0 原布局版的液态玻璃第二批修复。保留原首页、模组页、存档页结构，以及主题设置、背景导入、描边开关、语言切换和液态玻璃总开关。

## 本轮改动

### 1. 横向色带与马赛克

- `UI/LiquidBackdrop.cs` 重写为**半分辨率 + 三次可分离盒式模糊 + 双线性放大回全屏**，`BlurBitmap` 与 `Bitmap` 同尺寸；不再把 1/10 缩略图交给 `BitmapShader` 放大。
- `UI/LiquidGlassPanel.cs` 的 `Paint` 强制 `FilterBitmap = true`；只有源图尺寸与全屏底图不一致时才设置 `LocalMatrix`，正常情况 1:1 采样。
- 不再 `Recycle` 旧底图和旧模糊图，避免旧 `BitmapShader` 采样到已回收内存；切换页面、重建 Activity 或重建 shader 时不再出现花屏/条带。
- 模糊半径按屏幕宽度自适应：半分辨率下约 `max(2, min(14, width / 120))`，比旧缩略图清晰，同时保留玻璃的雾化感。

### 2. 下载模组页 / 版本隔离页

- 下载模组页主表单卡改为 `GlassSurfaces.Card`；底部说明卡、“下载列表”按钮改为玻璃壳。
- 版本隔离页摘要卡、每个版本卡、“新增版本”“导入整合包”“导出整合包”全部改为玻璃壳；当前版本卡额外加 0.035 白色 tint。
- 版本卡的点击、重命名、删除事件仍在原控件上，玻璃壳只负责材质。

### 3. 导航栏

- 竖屏底部导航不再用采样壁纸的 `LiquidGlassPanel` 盖住列表，改为 `navShell` + `NavGlassBackground`：玻璃开启时是 `#2EFFFFFF` 低透明度白色 + 发丝边，能直接看见下方 UI；关闭时回到白色胶囊。
- 横屏左侧 `VerticalNavBar` 同样加 `railShell`，背景改为半透明玻璃壳；`VerticalNavBar` 自身背景透明，选中 pill 在玻璃开启时为半透明白。
- 选中 pill 仍保留面积和边框，保证导航状态可辨认。

### 4. 主题设置窗口

- `ThemePickerDialog` 的两个开关固定在标题下方；滚动区用 `weight = 1` 填满剩余高度。
- 窗口收小：横屏宽 `min(真实屏宽 - 64dp, 640dp)`、高 `min(真实屏高 - 96dp, 460dp)`；竖屏宽 `min(真实屏宽 - 64dp, 460dp)`、高 `min(真实屏高 - 96dp, 620dp)`。
- `UiKit.CenterDialogWindow` 的高度上限也额外留出 24dp 底部安全距离。
- `UiKit.CenterDialogWindow` 改用 `UiKit.RealScreenSize`，并把高度夹到状态栏以下，底部按钮和色板不再被顶出屏幕。
- 横屏导航栏与内容区使用同一套 `statusInset` / `navInset`，左侧导航不再整块白色竖栏覆盖页面。

### 5. 关于页 / 多语言

- “关于 HamioGate”里删除了“SMAPI 版本 / 4.3.2.5 · 可在启动页切换”整行；保留作者、辅助模型、QQ 群和项目基础。

- 补齐泰语、日语、韩语、英语、繁体界面的首页、主题设置、下载模组页、版本隔离页、下载中心和安装去向的可见文案。
- 新增 `LanguageManager.VersionDisplayName`：仅显示时把“默认版本 / 未命名版本”本地化，不改写用户目录名和实际版本数据。
- 主题背景色、强调色名称已进入语言表；`显示卡片描边`、描边说明、`Nexus API Key（可选）`、`下载列表`、`打开模组详情`、`社区`、`切换 SMAPI 版本`、`启动日志`、`SMAPI 日志`、`复制诊断信息`、`复制错误日志`、`独立模组存档` 等均已补齐。
- 底层错误/调试文案仍以中文为主，但不再出现在上述主要页面。

### 6. 开屏动画

- 开屏品牌层不再做左右留白：液态玻璃开启时不再画带边界的玻璃卡，内容直接浮在整屏模糊壁纸上，背景从两侧贯通；内容按真实测量高度垂直居中。
- 液态玻璃开启时：背景使用当前主题/自定义壁纸的 `LiquidBackdrop.BlurBitmap` 中心裁切铺满，中央品牌卡改用 `GlassSurfaces.Card`，能看到玻璃边缘折射、圆角和背后的壁纸。
- 液态玻璃关闭时：保持白色渐变背景 + 白色圆角品牌卡。
- 动画分层：背景 760ms 缩放淡入 → 品牌卡 760ms 上浮回弹 → 图标块 560ms 缩放弹入 → HamioGate 字标和“SMAPI 启动器”错开淡入 → 三个强调色加载点脉冲 → 细强调线展开 → 卡面斜向高光扫过。
- 停留后卡片轻抬、整体淡出，不再是一闪而过的白屏。

## 构建

```bash
export JAVA_HOME=/home/user/jdk17
export ANDROID_HOME=/home/user/android-sdk
export ANDROID_SDK_ROOT=/home/user/android-sdk
export PATH=/home/user/jdk17/bin:/home/user/dotnet:$PATH

/home/user/dotnet/dotnet build SMAPIGameLoader/SMAPIGameLoader.csproj \
  -c Release -f net9.0-android --no-restore \
  -nodeReuse:false -p:UseSharedCompilation=false
```

产物：`SMAPIGameLoader/bin/Release/net9.0-android/io.hamiogate.gameloader-Signed.apk`

## 验证说明

- 本轮完成 `dotnet build`：**0 errors**，88 warnings（均为原有 API 过时/未使用字段警告）。
- 模拟器为 AOSP Android 13 / API 33 x86_64，无 KVM，纯 TCG；本轮模拟器启动和安装极慢，System UI 频繁 ANR，未能在本轮拿到稳定的新截图。
- 新增“切换底部导航后主动刷新一次”：`LauncherActivity.SwitchPage` 在切到启动/模组/存档的落位动画后，清空 `LiquidBackdrop` 缓存并重建一次，玻璃面板会跟着重建 shader。
- 因此横向色带是否完全消失、导航半透明透出效果、横屏主题和横屏导航、下载/版本页玻璃、开屏动画，需要装到真机或支持 KVM 的模拟器上复核；代码已按上述根因和布局逻辑修改。
- APK 使用 debug 签名；设备上已有不同签名版本时，覆盖安装会失败，需要先卸载旧版。

### 7. 游戏加载屏（原黑底日志画面）

- SMAPI 开始加载模组时，会接管游戏的 Draw 回调画一整屏黑底日志。现在用 Harmony 前缀替换成 HamioGate 自己的加载屏（`Game/BootLogScreen.cs`，在 `SMAPIActivity.StartGameWithSMAPI` 加载 SMAPI 后安装）。
- 背景：读取 `hamiogate.theme.v1` 里的 `theme.background`，直接用主题背景色铺满，并做极轻的向下压暗。
- 右下角：旋转加载条 + “加载中”文字；左右旋转、亮度渐隐，按画布高度缩放。字体不含中文时自动退回 `LOADING`。
- 左上角：只保留 `WARN / ERROR / ALERT`，按时间顺序从上往下堆，最新一条接在最后；单行过长自动截断省略。普通 `TRACE/INFO` 不再刷屏。
- 若某一步绘制异常会自动回退到 SMAPI 原来的黑底日志，不会白屏。

### 8. 游戏内左侧右滑 Drawer

- 主题设置新增“游戏内侧滑菜单”开关，默认开启，写入 `theme.game_drawer`。
- 不再绘制游戏内悬浮球；在游戏画面左边缘约 22dp 的透明区域向右滑，滑出 Drawer。
- Drawer 目前只有“退出游戏”一个动作；点击后直接结束进程大退软件，不再只结束 `SMAPIActivity` 回启动器。
- 实现文件 `Game/GameFloatingMenu.cs`；通过 `SMAPIActivity.OnContentChanged` 挂到 `DecorView` 顶层，另有 `OnResume` 延迟兜底；抽屉打开时返回键先关抽屉。
