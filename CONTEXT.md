# ToolPie · 项目上下文

> 本文档把散落在会话里的结论集中起来，作为持续维护时的「工作记忆」。有新的决策/改动请同步更新。

## 定位
WinUI 3 桌面快捷启动器（托盘 + 全局热键唤出透明 Launcher 面板 + 设置窗口）。
主线目标：**以最精简代码实现全部功能，样式/功能不缩水，产物体积尽量最小，性能尽力提升**。
已开源：GitHub `PorygonCN/ToolPie`（MIT，见 README/README.zh-CN）。

## 当前形态（dev，未发版）
```
绿色版：ToolPie-<rid>-portable.exe ≈ 10.5MB 单文件（框架依赖，编译期 PORTABLE）
  数据全部落在 exe 所在文件夹（toolpie.json / logs\ / icons\ / app\<hash>\）
安装版：ToolPie-<rid>.msi ≈ 7.7MB（WiX v4 打包框架依赖完整目录进 Program Files）
  数据走用户目录 %APPDATA%/%LOCALAPPDATA%（即 %USERPROFILE% 下）
```
- 默认 build-single.ps1 产普通版（数据走用户目录，本地 dev/restart 用）；`-Portable` 才产绿色版
- 运行链路（绿色版）：外层 Launcher → 按 payload SHA256 前 12 位解压到 `<exe目录>\app\<hash>` → 拉起内层 `ToolPie.exe`；内层经 `AppPaths` 上溯两级把数据写回 exe 所在文件夹
- 运行链路（安装版）：MSI 直接装完整目录（非压缩）到 `%ProgramFiles%\ToolPie`，`ToolPie.exe` 即真身
- 外部依赖：系统需装 .NET 9 桌面运行时 + Windows App SDK 1.8（两种形态相同）
- 绿色版双进程（Launcher + 内层）、安装版单进程；单例 Mutex `Local\ToolPie.SingleInstance`
- 自启目标路径：README 安装版 = 装目录 `ToolPie.exe`（无 launcher.path）；绿色版 = 外层 exe（launcher.path 标记）

## 版本历史
| 版本 | 内容 | 提交 |
|---|---|---|
| 0.16.0 | 发布前准备：新增发版说明 `docs/release-notes/v0.16.0.md`（亮点见文件：组件外观全局默认+实例覆盖、文件窗组件、首次默认收桌面图标、默认值调整、设置热载修复、格子边长 64）；下方 dev 行正式归入 0.16.0（版本号双 csproj 同步 0.16.0、tag v0.16.0、dev 合并 master，见 `release: v0.16.0（merge dev）`） | `b2fd774` |
| 0.16.0 | 组件外观升级「全局默认 + 实例逐项覆盖」（分组 / 待办 / 文件窗三组件共用一份 `Widget` 外观默认）：`WidgetInstance` 新增可选 `Style`（`WidgetStyleOverride`：Frame/Layout/Cell/Header/Hover 共 32 个字段全可空，null=跟随全局、只落显式项，`[JsonIgnore(WhenWritingNull)]` 不写噪声）；`WidgetStyleConfig.ForWidget(instance)` 渲染期逐字段合并「覆盖 ?? 全局默认」——全局默认改动后未覆盖项自动同步、已覆盖项保持实例值；`CanvasHost` 每组件 `_style.ForWidget(w)` 解析生效样式。设置窗口导航重构：「组件设置」下先出「全局组件默认」页（内新增「标题栏」节，Header 此前无 UI 入口），再按组件类型分「分组 / 待办 / 文件窗 → 具体设置」实例入口，两处样式说明页 `BuildTodoStylePage`/`BuildFileStylePage` 并入后删除；`WidgetSettingsDialog` 重构为两节——① 外观区（逐项「跟随 / 自定义」开关 + bool/数值/颜色行，保存回调汇总写覆盖）+ ② 特殊设置项（标题、图标尺寸、应用/待办/文件列表）；实例卡片显示「外观自立 N 项 · 其余跟随默认」；新增 `WidgetStyleOverrideTests` 7 条（无覆盖返回同一实例 / 合并解析 / 不污染全局 / 全局改动跟随未覆盖项 / 覆盖计数不含计算属性 / 序列化省略 null / JSON RoundTrip），总量 117/117、Release 常规+便携+Launcher 0 警告。需求规格/README×2/CONTEXT 同步 | `0d6cbb2` |
| 0.16.0 | 默认值两项调整：①全局热键 `Win+Alt+Space` → `Alt+Space`（`HotkeyConfig.Primary` / 内嵌 toolpie.default.jsonc / demo 参考件 / README×2 / 需求规格 / HotkeyParser 注释同步）；②组件格默认不显示应用名 `ShowLabel: true → false`（Models.cs C# 兜底 + JSONC + demo 三处事实源同步）。默认只对首次运行 / 恢复默认 / 空文件自愈生效，已有 toolpie.json 不受影响 | aa351f2 |
| 0.16.0 | 修复：设置窗口不热加载、保存会覆盖 overlay 改动——配置热加载是整实例替换（`App._config = next`），overlay 重建到新对象图，而设置窗口一直持有旧 `ConfigService`，此后它任何保存都用旧 Canvas/Widgets 写盘，把 overlay 刚改的组件尺寸盖掉。改为设置窗口持有「指向 App 当前实例」的注入器（`_cfg` 变 getter 现取现用，保存/校验永远落最新 root）；App 热载后同时调 `SettingsWindow.RefreshFromConfig()` 用盘上最新配置重建各页面数据并恢复当前导航页（导航项带全局序号，重建统一恢复选中项，越界回退第一项） | 033525a |
| 0.16.0 | 修复：文件窗点按文件/文件夹打不开——`AppLauncher.LaunchPath` 用 `Process.Start(ProcessStartInfo{UseShellExecute=true})` 打开目录/文档时由已运行的进程（常为 Explorer）消化、拿不到新进程句柄 → `Process.Start` 返回 null，旧代码把它当失败静默吞掉（成功/失败日志都不打）；改为只以「未抛异常」为成功判据：目录照常交给 Explorer、文件走默认关联程序，正常记日志与收尾（按配置关面板），不做焦点接管 | 7a9711c |
| 0.16.0 | 构建产物去 `publish/` 化：`build-single.ps1` 不再发 Launcher 到 `publish/` 目录，改为先发中间目录再带坐标名直接落 `dist/ToolPie-<rid>[-portable].exe`（本就是 Release 唯一交付件，本机与 CI 复用同一路径）；`scripts/restart.ps1` 默认启动 `dist/ToolPie-win-x64.exe`、`-Portable` 启动便携版；删除 `publish/` 目录，.gitignore / README / CONTEXT / build.yml 注释 / MSI 脚本文案同步 | 7a9711c |
| 0.16.0 | 默认「格子边长」160 → 64：面板外观→画布 NumberBox 的默认值（Models.cs C# 兜底 + 内嵌 toolpie.default.jsonc + demo 参考件三处同步），列数/行数仍由程序按画布尺寸反推（64px 时 FHD≈30 列）；同步 Models/ConfigService 注释、README/CONTEXT 的默认值说明；网格测试用的显式输入不动 | 7a9711c |
| 0.16.0 | 新组件：文件窗（画布空白右键「添加组件 → 文件窗」创建；可放任意文件 / 文件夹）——数据模型 `WidgetInstance.Files`（`List<FileEntry>`，`FileEntry{Name,Path}`，校验空路径）；点按文件用系统默认程序打开、点按文件夹在资源管理器中打开该目录（`AppLauncher.LaunchPath`，`UseShellExecute` 交给 Shell，未做焦点接管）；新视图 `FileWidget.cs` 复用分组卡片/瓷片外观，图标走 `IconService` Shell 提取、失败用 SymbolIcon 占位（文件夹=Folder 青绿 / 文件=OpenFile 淡蓝，延迟加载同款链路）；overlay 右键「添加文件 / 文件夹…」进设置弹窗、`OnDragOver`/`OnDrop` 支持拖入文件与文件夹去重收编；`WidgetSettingsDialog` 文件模式（标题 + 图标尺寸 + 文件列表 + 添加文件多选 / 添加文件夹单选）；设置面板导航加「文件窗设置」区块（样式说明页 + 具体设置）、`BuildComponentsPage` 三态过滤改显式 `w.Type` 判断、新增 `BuildFileCard`；`ConfigValidator` 类型白名单 `apps|todo|file`、`LayoutValidator` 与 todo 同跳过容量校验；新增 `ConfigValidatorTests` 2 条 + `LayoutValidatorTests` 1 条（110/110 全绿）；默认配置/兜底/示例文件窗均不动 | 1f16826 |
| 0.16.0 | 首次运行默认布局改为「自动收桌面图标多分组」：新增 `DesktopScanner`（扫用户+公共桌面 `.lnk/.url`，非递归、噪音过滤、显示名去重用户优先、根目录可注入）+ `DesktopDefaultLayout`（纯函数：8 个图标一组、12 列画布每行 3 组、容量/引用/不重叠全过校验、≤16 个图标时右侧补待办引导面板，>16 全桌面分组）；`ConfigService.AutomaticDefaultRoot()` 组合两者，接入首次运行 `Load()` / 空文件自愈 / 「恢复默认」三处；内嵌 `toolpie.default.jsonc` 语义降为「桌面无图标时的兜底」，JSONC/demo 参考件/README(CONTEXT) 同步；新增 `DesktopScannerTests`（注入临时目录）+ `DesktopDefaultLayoutTests`（数量/容量/引用/不重叠/校验/slug 唯一化）；实测 40 图标 → 5 组「我的桌面」（Chrome/Steam 在列、demo notepad 消失） | 39b3e93 |
| 0.15.0 | 发布前准备：新增发版说明 `docs/release-notes/v0.15.0.md`（绿色便携+MSI 双形态、检查更新/开机自启、默认配置 JSONC、矩阵化 CI 等 20 个 dev 提交收编为 v0.15.0）；下方 dev 行正式归入 0.15.0（dev 工作树在发版后收起） | cb5ae35 |
| 0.15.0 | 默认配置逐项注释 + JSONC 扩展名：`toolpie.default.jsonc` 每个配置项补齐用途/取值说明（数据不变，仅增注释）、内嵌文件名改 `.jsonc`（编辑器不因注释标红），README/CONTEXT/demo 参考件同步；新增「内嵌资源存在」测试防资源名失联（兜底数据与 JSONC 相同，内容测试察觉不到） | a92296f |
| 0.15.0 | 默认配置改为「源码 JSONC 单文件事实源」：新增 `src/ToolPie.Core/Config/toolpie.default.jsonc`（JSONC 注释随文件保留，嵌入资源）——`ConfigService.DefaultRoot()` 反序列化它作为首次运行 / 「恢复默认」的默认值，fork 直接改该文件即可调默认（C# 仅保留资源缺失/损坏时的兜底副本）；旧 `DefaultAppsConfig/DefaultCanvasConfig` 并入兜底；`config/demo.toolpie.json` 改为参考件并注释互指；新增 3 条 `DefaultConfigTests`（demo 内容 / 校验通过 / 返回值独立实例不共享）；实测首次运行生成的 toolpie.json 数据来自内嵌 JSON | 99e59be |
| 0.15.0 | MSI 安装包：新增 `scripts/build-msi.ps1`（WiX v4 = dotnet tool `wix 4.0.6`，MIT，已装入本机 build/wix），把框架依赖**完整目录**装进 Program Files（perMachine，x64/x86/arm64），带开始菜单快捷方式、ARP 卸载、MajorUpgrade 升级；组件 GUID 由 relPath 的 MD5(v3) 确定性生成（namespace `8E31B7A4…`），跨构建稳定；内嵌 cab 单文件、x64 实测 7.7MB；发行链路改写为**每架构双资产**：绿色版 `ToolPie-<rid>-portable.exe` + 安装版 `ToolPie-<rid>.msi`（CI matrix 已改，release 一并上传），MSI 版本号缺省读 ToolPie.csproj；实测经 msiexec 安装/卸载干净、启动后数据落 `%APPDATA%/%LOCALAPPDATA%`、Program Files 零回写 | eb48c08 |
| 0.15.0 | 绿色便携版（编译期硬编码）：新增 `AppPaths`（核心路径总入口，`PORTABLE` 常量判定形态），ConfigService/Log/IconService/UiStateStore/设置页路径与 Launcher 解压目标全部改走 AppPaths；`build-single.ps1 -Portable` 注入 `-p:ToolPiePortable=true`，配置/日志/图标缓存/内层解压全部落在 **exe 所在文件夹**（内层程序从 `<根>\app\<hash>` 上溯两级拿根），MSI/常规形态不带常量 → 维持 `%APPDATA%`/`%LOCALAPPDATA%`（`%USERPROFILE%` 下）；三个 csproj 加条件编译开关；设置「关于」页路径提示改为显示实时路径；本地实测：便携版运行后 `toolpie.json`/`logs\`/`icons\`/`app\<hash>\` 全在 exe 同目录，安装版启动后用户目录写入、Program Files 哈希对比零变化 | eb48c08 |
| 0.15.0 | 砍掉自包含变体：实测全自包含单文件需内嵌 .NET 运行时（≈80MB）+ Windows App SDK 原生运行时（≈100MB，含 App 用不到的 onnxruntime/DirectML 近 38MB），124–157MB 换「免装运行时」不划算；Release 回归框架依赖 3 件套 `ToolPie-win-x86/x64/arm64.exe`（各 ~10.5MB，需系统装 .NET 9 + WASDK 1.8）；`build-single.ps1` 移除 `-SelfContained`、保留 `-Rid` 与 payload 目录清理（该清理顺带修掉跨坐标残留文件混进 zip 撑体积的 bug），CI 矩阵由 6 格收为 3 格，README 去掉自包含说明 | `93f3522` |
| 0.15.0 | 发布矩阵化：`build-single.ps1` 参数化 `-Rid` / `-SelfContained`（自包含内嵌 .NET 运行时 + 同步 `WindowsAppSDKSelfContained` 内嵌 WinAppSDK，否则只省 .NET 还得装运行时）；CI 拆成「质量门（单跑）+ 矩阵打包 (win-x86 / win-x64 / win-arm64)×(框架依赖 / 自包含) 共 6 变体，PR 只跑质量门」+ release 一次挂全部分支资产；交付件命名 `ToolPie-<rid>[-sc].exe` 放 `dist/`，`publish\ToolPie.exe` 仍是最近一次构建变体、`restart.ps1` 不受影响；README 下载说明改为按架构 / 依赖形态挑选 | `af0ec7b` |
| 0.15.0 | 清理「悬停放大」残留配置：悬停放大渲染此前已取消（组件悬停现在只做高亮，缩放浮起只出现在长按进入排序时）；本次删除 `WidgetHoverStyle.Scale` 配置字段、设置面板「组件设置 → 悬停与动画」的「悬停放大倍数」项及其保存连线、旧版平铺迁移映射 `HoverScale→Hover.Scale`，同步清理 `config/demo.toolpie.json` 与 live toolpie.json；排序长按源格浮起改用固定缩放常量 1.05（`SortFloatScale`），行为与旧默认一致 | `0141d68` |
| 0.15.0 | 新功能：自动检查更新——设置收进「程序设置 → 关于」页（启动时自动检查开关，默认开；发现新版本时「仅提醒 / 自动下载更新」二选一 + 「立即检查更新」按钮），托盘右键菜单新增「检查更新」快捷项（手动检查：有更新按模式处理、无更新也弹「已是最新」反馈）；启动时静默查 `api.github.com/repos/PorygonCN/ToolPie/releases/latest`，仅在发现新版本时打扰；提醒模式用托盘气泡（点击气泡跳转 GitHub 发布页，新增 NIN_BALLOONUSERCLICK=0x405 处理）；自动模式下载发布资产（校验 MZ 头）后用后台 PS 脚本替换启动器并重启；检查/解析逻辑放 `ToolPie.Core.Update.UpdateCheck`（含单测），网络编排在 `UpdateService` | `c403a58` |
| 0.15.0 | 新功能：开机自启——设置面板「交互行为 → 启动」新增开关（默认关），托盘右键菜单新增「开机自启」项（勾选状态反映注册表实际状态，两处共用同一状态）；写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的「ToolPie」值，目标路径取外层启动器（Launcher 每次释放时写入 `launcher.path` 标记；不能指内层解压 exe，其目录随 payload 哈希变化、更新后失效）；配置键 `window.behavior.autoStart` 是唯一事实源，启动 / 设置保存 / 配置热加载 / 托盘切换四个入口统一同步到注册表（幂等） | `beeb861` |
| 0.14.0 | 发布前准备：README/中文说明重排（首屏真实截图、默认热键改 `Win+Alt+Space`、测试条数改「全部通过」）；新增 `docs/screenshots/`（启动面板 × 设置窗口真实截图）与发版说明 `docs/release-notes/`；CI 发版步骤在有对应版本说明文件时优先 `--notes-file`，否则退回 `--generate-notes` | `0783bf5` |
| 0.14.0 | 新功能：画布网格改为「格子边长」锚点——面板外观→画布新增**格子边长** NumberBox（40-400，默认 160），列数/行数由程序按画布尺寸反推（FHD≈12 列、4K≈24 列，任意分辨率格子视觉大小一致；组件尺寸、组内图标本就以格为单位）；`window.canvas.cellSize` 为真正可设项，`columns` 沦为渲染期回写的记录值（手工改会被下次渲染复核覆盖），移除旧 `cellMinSize`；网格变小导致 span 超界时只在渲染期局部压回、绝不写回配置（避免任意小窗口/副屏渲染把组件 span 永久改小落盘） | `8c716f2` |
| 0.14.0 | 修复：网格线外框画在 Left(columns)/Top(rows) 会右、下多外飘 1 个 BoxMargin（组件相对网格整体偏左上）；改为与内容区共用 ContentRight/ContentBottom，四边边距完全一致（附 3 条不变量单测） | `2368e04` |
| 0.14.0 | 设置面板整理：毛玻璃只留「开关 + 色调」（浓度/亮度内置固定值 0.66/0.28，不再暴露配置项，旧配置键自动清除）；晕影随背景色成组（本就按背景色向边缘加深）、版本号开关挪到「关于」、交互行为按类型重组（独占全屏并入呈现方式、「置顶与焦点」合组） | `fea948c` |
| 0.14.0 | 设置面板视觉：所有选项行统一垫一层低透明白卡片背景（圆角描边），选项名与值控件成组纵向对齐（设置窗口固定深色，5% 白 + 7% 白描边） | `e0a3902` |
| 0.14.0 | 修复图标尺寸随组件拖动变化：内部应用格像素改由**网格边长 × 占格数**锚定（`FitTilesToContent` 上限 = 天然格宽，只在内容区放不下时收缩——拉大分组只会加格子/留白，不再把图标撑大）；拖拽调尺寸吸附到占格数的整数倍（`SnapToSpan`），消灭 `ColSpan/spanX` 整除取整造成的「8→9 格图标涨 14%、一松手又变回去」的非单调抖动 | `11f737f` |
| 0.14.0 | 默认配置整理为 demo：应用库内置 8 个 Windows 全系系统程序（记事本 / 计算器 / 画图 / 文件资源管理器 / 任务管理器 / 控制面板 / 系统信息 / 字符映射表，路径稳定无需装软件）；画布预置三组件（「常用程序」「系统工具」两组应用 + 「待办清单」面板含 3 条示例、1 条已完成），布局 ≤8×4 小屏也放得下；overlay 默认开启淡网格、版本号角标默认关；另附可整体拷贝的参考件 `config/demo.toolpie.json`（与代码默认完全一致） | `7b88233` |
| 0.14.0 | 设置面板底部操作栏新增「恢复默认」：确认后整体写回内置 demo 默认（`ConfigService.ResetToDefault`），旧配置自动备份 `toolpie.json.bak`；随后重读配置并整页重建（`BuildSettingsSections` 改为可重跑、清空 `_toggles`），overlay 经 hot-reload 自动刷新 | `ed0df00` |
| 0.14.0 | 修复右下角拖拽缩放「点不动 / 抖动」：① 拖拽手柄命中区域常驻（`IsHitTestVisible=true`），`AttachHoverReveal` 只切 Opacity——指针微移触发的瞬时 `PointerExited` 不再把手柄变成“不可点”，右下角永远能按下；同时命中区 16×16→20×20、三角 12→15px；② `OnResizeDrag` 取消逐帧 `SnapToSpan` 量化、改连续跟手（不落盘不吸附），只在松手 `OnResizeEnd` 吸附一次并存档——逐帧量化让 1px 位移不响应、65px 阈值边沿来回跳，正是“拖不动 + 抖”的来源 | `949b7b1` |
| 0.9.16 | 重构清理：删死代码/平铺转发属性/合并写盘 | `7545e02` |
| 0.9.17 | 框架依赖单文件，删 Bootstrap + payload 链路（45.2→37.3MB） | `04ccec5` |
| 0.9.18 | CanvasHost 脏标记，唤出跳过全量重建 | `759f5f7` |
| 0.9.19 | 压缩层路线：启动器内嵌 zip，37.3→10.5MB 单 exe | `077e868` |
| 0.9.20 | 修复热键重载不生效（对比实际注册值 + 按值随消息传递） | `0ea423c` |
| 0.9.21 | 图标异步提取：后台预热 + Lazy 按路径串行化 | `2c1f346` |
| 0.9.22 | 图标自愈（坏缓存识别/ImageFailed 兜底重试）+ 毛玻璃关闭改实心面板 + 设置页重组 | `2fdf008` |
| 0.9.23 | 修复添加程序闪退（FileOpenPicker 回调线程续接 UI 崩溃 RPC_E_WRONG_THREAD，封回 Dispatcher）+ PNG 原子写盘（临时文件+改名，杜绝半截/占用） | `c6b1841` |
| 0.9.24 | 修复组件最右列格子被裁半拉（内部格子按画布 cellSize 硬算列宽，超出内容区；改为按 contentGrid 真实可用尺寸自适应分配，任何 BoxPadding/border/glow 配置都不溢出） | `45780e0` |
| 0.10.0 | 新功能：overlay 内图标可跨分组拖动（排序指针飞出本组边界 → 宿主接管全局幽灵 + 目标分组高亮/满员红，松手按落点格插入 `WidgetInstance.Apps` 并落盘重绘；`HitTileIndex` 用 cell→组件视觉坐标做命中，避开 BoxPadding/header 偏移） | `3f578a6` |
| 0.10.1 | 修复分组图标与桌面图标不一致（.lnk 带自定义 IconLocation 时优先用它，与资源管理器一致；图标源候选链 `IconLocation → 目标程序 → .lnk 本体`，逐候选提取首个成功；缓存布局版本 2 强制旧图标重提） | `eddc341` |
| 0.10.2 | 修复小图标渲染成居中一角（很多图标资源在 256×256 画布中央画小块内容、四周透明/淡辉光，Stretch.Uniform 只能整张缩小把它挤成小图居中；落盘前按 alpha≥96 内容边界裁剪透明留白并留 5% 边距，缓存布局 v4 强制重提） | `d389e0c` |
| 0.11.0 | 新组件：待办面板（画布右键「添加组件 → 待办面板」；输入回车/点添加入列、勾选即完成并自动隐藏但记录保留在 `WidgetInstance.Todos`；`WidgetInstance.Type=apps/todo` 区分组件类型，待办跳过应用容量校验；`CanvasHost` 泛化到共享接口 `IWidgetView`，跨组拖动/拖文件入组对待办面板放行，组/面板共用移动/缩放/右键 chrome） | `3ad479a` |
| 0.11.1 | 样式：待办行首勾选框改用自绘小号方块（15×15，系统 CheckBox 固定 20px 偏大）+ 与正文留 10px 间距；整行可点即完成（命中原比小方块大）；文本换行时勾选框对齐首行，长文本不错位 | `edc0a88` |
| 0.11.2 | 设置面板实例列表按类型区分卡片：待办卡片显示条目统计（共 N 项 / 已完成 M）不再套分组卡片（容量、图标尺寸、「编辑应用」按钮仅分组显示） | `d57b965` |
| 0.11.3 | 设置面板导航重构：`组件设置` 下拆成两个同级组件区块——「分组设置」（分组组件样式页「分组与布局/程序与悬停」+ 「具体分组设置」实例入口）与「待办设置」（待办样式说明页 + 「具体待办设置」只读概览）；实例列表页按类型独立渲染，不再混在一栏 | `ddc988c` |
| 0.11.4 | 设置面板左侧导航列宽按内容自适应（实测最宽导航项 + 边距/滚动条预留，夹在 190–380px），组名标题长时不再截断 | `4c9ef04` |
| 0.11.5 | 修复 0.11.4 导航列宽未生效：构造期元素未入树、模板/字体未就绪，测量得 0 被下限夹回 190；改为窗口 `Loaded`（已入树）后再实测并触发重排 | `f0372bc` |
| 0.11.6 | 设置面板导航重构：程序设置拆掉「热键与画布」整节——热键并入「交互行为」、画布并入「面板外观」，「关于」垫底；组件设置下每个组件恰好两个大设置——「组件设置」（分组样式融合页：分组与布局 + 程序与悬停合并为一页）与「具体设置」（实例入口），「分组设置 / 待办设置」大项标题不再计数 | `a64a6bf` |
| 0.11.7 | 组件装饰改为 hover 才显示：分组 header 的设置齿轮按钮与右下角拖拽手柄（分组/待办通用）默认透明且不响应命中，鼠标悬停到组件上才浮现、真正移出才隐藏（Exit 用坐标判界，避开 WinUI 父子元素移动的反复 Enter/Exit 闪烁） | `6561bbc` |
| 0.12.0 | 新功能：分组设置「从应用库选择」不再只有默认的记事本/计算器——后台扫开始菜单快捷方式（当前用户+所有用户，`ToolPie.Core/Apps/InstalledAppsScanner`，按解析目标去重、滤噪音、用户级优先、名称排序），选中已装程序即自动入库并挂钩分组（显示名用快捷方式名）；扫描器放 Core 纯逻辑可注入 lnk 解析器，新增 16 项单测 | `f18c335` |
| 0.13.0 | 新功能：毛玻璃关闭时改为**锐利直透纯色**（`TranslucentTintBackdrop`，PowerToys/WinUIEx TransparentTintBackdrop 同款配方）：带 alpha 的 WUC `CompositionColorBrush` 挂到窗口 `ICompositionSupportsSystemBackdrop.SystemBackdrop` 槽位，DWM blurbehind 1×1 采样区 + ExtendFrame 让合成器真正采样窗后桌面/游戏，前景逐像素透出，「背景色不透明度」=整窗透出率（0.3 即 30% 透），不透明度=1 仍是实心面板；画布直透模式只画晕影不画底色，晕影改为中心全透→四周染背景色（含透明中心改版前的实心修 `b8f0cf6`） | `91de650` |

## 关键文件
| 文件 | 职责 |
|---|---|
| `src/Launcher/Program.cs` | 70 行自解压启动器（SHA256 缓存 + 拉起内层） |
| `src/Launcher/Launcher.csproj` | 内嵌 `payload.zip`；版本需与 ToolPie.csproj 同步 |
| `src/ToolPie/ToolPie.csproj` | 版本号；`CopyWinUIResToPublish`（Publish 后拷 xbf/pri，顶层 glob 干净构建会漏） |
| `src/ToolPie/App.xaml.cs` | OnLaunched：热键注册、ConfigWatcher、热键重载调度 |
| `src/ToolPie/Services/HotkeyService.cs` | `Register()` + `RegisteredPrimary/Backup`（重载对比基准） |
| `src/ToolPie/Services/IconService.cs` | 图标提取缓存；`GetCachedBitmap` 快路径 / `Prewarm` / Lazy 串行 / PNG 骨架校验 + `InvalidateCache` 自愈 |
| `src/ToolPie.Core/Apps/InstalledAppsScanner.cs` | 枚举本机已安装程序（开始菜单快捷方式，核心在 Core 可单测）：注入 lnk 解析器、按目标去重、用户级优先、滤噪音；`IconService.ResolveLnkTarget` 供其复用 |
| `src/ToolPie/Native/NativeMessageWindow.cs` | 消息线程；`WM_RELOAD_HOTKEY` 携带 `_pendingPrimary/Backup` 按值传递 |
| `src/ToolPie/Views/CanvasHost.cs` | 脏标记；构造时 `IconService.Prewarm` 全部 app 路径；按 `WidgetInstance.Type` 分发到 `LauncherWidget`/`TodoWidget`；直透模式（`TranslucentState.Active`）只画晕影不画底色 |
| `src/ToolPie/Views/TranslucentTintBackdrop.cs` | 关毛玻璃时的锐利直透纯色 backdrop：WUC `CompositionColorBrush` 挂 SystemBackdrop 槽位 + `DwmEnableBlurBehindWindow`/`DwmExtendFrameIntoClientArea` 让 DWM 采样窗后 + 消息子类挡 `WM_ERASEBKGND`（黑刷填空）+ 监听 `WM_DWMCOMPOSITIONCHANGED` 重挂；建刷前先 `CreateDispatcherQueueController`（WUC 要求线程有 DQ） |
| `src/ToolPie/Views/TranslucentState.cs` | 直透模式状态位：画布据此决定不画不透明底色（否则把窗外钉死）；attach 成功置 true、断开置 false，失败兜底实心 |
| `src/ToolPie/Native/Win32.cs` | 全部 P/Invoke（DWM 透明/托盘图标/高清图标提取/窗口子类化 SUBCLASSPROC 等） |
| `src/ToolPie/Views/LauncherWidget.cs` | 格子绘制；未缓存先字母占位 + `LoadIconLate` 后台换图，ImageFailed 兜底重试 |
| `src/ToolPie/Views/IWidgetView.cs` | 组件通用契约（MoveDrag/MoveEnd/菜单/缩放）：宿主用同一套逻辑处理分组与待办面板 |
| `src/ToolPie/Views/TodoWidget.cs` | 待办面板：待办列表 + 底部输入条，新增/勾选经 `Changed` 落盘 |
| `src/ToolPie.Core/` | 配置模型/读写（JSONC 三合一）、`HotkeyParser`、`ConfigValidator` |
| `src/ToolPie.Core/AppPaths.cs` | 数据根目录总入口：编译期 `PORTABLE` 常量判定形态；便携=配置/日志/图标缓存/解压全部进外层 exe 所在文件夹，安装=配置走 `%APPDATA%`、日志/图标缓存走 `%LOCALAPPDATA%` |
| `src/ToolPie.Core/Config/toolpie.default.jsonc` | 兜底默认配置（嵌入资源，JSONC）：仅当桌面无可用图标时作为首次运行 / 「恢复默认」的应用库+画布；fork 改兜底默认只需编辑此文件（解析失败才退回 C# 兜底） |
| `src/ToolPie.Core/Apps/DesktopScanner.cs` | 首次运行默认的家：扫用户+公共桌面 `.lnk/.url`（显示名去重、噪音过滤、目录可注入） |
| `src/ToolPie.Core/Apps/DesktopDefaultLayout.cs` | 纯函数布局构建：桌面图标 → 应用库 + 画布多分组（8/组、12 列内 3 组/行、容量与引用自洽、≤16 图标附待办引导） |
| `build-single.ps1` | [1/4]发布 ToolPie 目录→[2/4]zip→[3/4]Launcher 单文件→[4/4]落 `dist/<rid>[-portable].exe`（`-Portable` 注入 `-p:ToolPiePortable=true` 全链路便携） |
| `scripts/build-msi.ps1` | WiX v4（dotnet tool `wix`，MIT）生成 MSI：publish 完整目录 → 生成确定性 wxs（组件 GUID = relPath 的 MD5/v3，跨构建稳定）→ `wix build`；perMachine + 开始菜单快捷方式 + MajorUpgrade + 内嵌 cab；`-WixExe` 可指路径 |
| `scripts/restart.ps1` | [1/4]kill→[2/4]build-single→[3/4]start→[4/4]done（`-Inner`/`-NoBuild`） |

## 质量关卡（每次改动必跑）
1. `dotnet build src\ToolPie -c Release` → 0 警告 0 错误（Launcher 也 build；便携改动还需 `-p:ToolPiePortable=true` 再 build 一次）
2. `dotnet test tests\ToolPie.Tests -c Release` → 64/64
3. `scripts\restart.ps1` 全链路；确认 `dist\ToolPie-win-x64.exe`（`-Portable` 为便携版）可运行
4. 改动路径时应以 `build-single.ps1 -Portable` + `build-msi.ps1` 双形态验证落盘位置（绿色版=exe 同目录，安装版=用户目录、不回写 Program Files）
5. 版本号同步：ToolPie.csproj 与 Launcher.csproj 同版本（代码改动才 bump）
6. 提交（长中文 `-m` 可能被命令扫描器拒 → 用简短 ASCII 信息）

## 版本管理（SemVer）与发布流程
版本号永远**双 csproj 同值**（ToolPie + Launcher），且发布必须打 tag。

### ⚠️ 分支纪律（用户明确要求）
- 日常功能/修复改动**永远只提交在 `dev`**，不主动合并 `master`。
- **绝不**在每次改动后提醒/触发「合并 master + bump 发版」——只有用户**明确说「发版 / release / bump」**时，才执行合并与 bump。
- 合并 master 前的默认状态：dev 累积改动，等用户开口。

| bump | 示例 | 何时用 |
|---|---|---|
| `-Patch` | 0.10.2 → 0.10.3 | 缺陷修复 / 细节打磨 |
| `-Minor` | 0.9.22 → 0.10.0 | 新功能 / 体验增强 |
| `-Major` | 0.9.22 → 1.0.0 | 破坏性变更 / 1.0 稳定版 |
| `-Version "x.y.z"` | — | 显式指定 |

发布命令（一步：同步双 csproj → 质量门 → 提交 → annotated tag → push）：
```pwsh
pwsh scripts/bump-version.ps1 -Patch -Commit -Tag -Push
```
- tag 一律 `vX.Y.Z`（annotated，带 SemVer 类型说明）；历史版本已回填。
- `scripts/bump-version.ps1 -DryRun` 可只预览目标版本。
- ⚠️ 注意：ps1 里变量不要与 `[switch]` 参数**大小写不敏感同名**（`$tag` 会撞 `-Tag`，赋值即抛 PSInvalidCastException，已踩过）。

## 配置热加载（已验证覆盖）
链路：watcher（300ms 防抖、`.tmp` 过滤、`SuppressNext`）→ 完整校验（坏配置拒绝保留旧值）
→ 热键 diff（对比 `RegisteredPrimary`，非内存 `_config`）→ `_config=next`
→ `overlay.Reload`（主题 / 窗口模式 presenter / 整棵画布重建 / backdrop / frame）。

已实测逐类生效：样式、窗口模式、backdrop、热键、主题、组件样式。
Behavior 类（关闭行为/置顶/全屏模式等）在事件处理时读实时 `_config`，天然热生效。
⚠️ 不放行的项：`Config.HotReload`/`HotReloadDebounceMs` 只在启动时生效（watcher 只建一次）。

## 设置项生效检查（v0.9.22 审计结论）
所有设置「保存即热生效，无需重启」。唯一例外见上（`Config.HotReload` 组，只启动读）。

| 分组 | 生效方式 | 备注 |
|---|---|---|
| 热键 | 立即重注册 | v0.9.20 修复（对比 RegisteredPrimary 按值传递） |
| 窗口模式（全屏/无边框/窗口） | 立即切 presenter | 日志 `window mode=`；avail 变化可验证 |
| 主题 | 立即重载 | overlay 生效；设置窗口固定深色 |
| 毛玻璃开关 | 立即 | **v0.13.0 语义**：开=磨砂透出（TunableAcrylicBackdrop）；关=锐利直透纯色（TranslucentTintBackdrop），画布不再垫底色，「背景色不透明度」即透出率，低透明度直接看到窗外桌面/游戏 |
| 毛玻璃开关/色调 | 立即 | 仅 acrylic 开启时生效；浓度/亮度已内置为固定值（不再暴露配置）；关时被忽略（改走「背景色不透明度」的直透 tint） |
| 底色/透明/网格线/晕影/版本号 | 立即 | 画布重建生效（BuildBackground） |
| 画布·格子边长 | 立即 | 重建画布按新边长反推列数（FHD≈12 / 4K≈24，格子视觉大小一致）；`window.canvas.columns` 是回写记录值，随画布尺寸变化，手工改它会被下次渲染复核覆盖 |
| 设置面板视觉 | 立即 | 每个选项行整体垫低透明白卡片背景条（`CardRow`，Row/Check/ChoiceBlock 统一复用） |
| 组件样式（边框/柔光/投影/圆角/边距/标签/悬停） | 立即 | 整棵画布重建（Reload→BuildCanvas）；实例带 `style` 覆盖时按「覆盖 ?? 全局默认」逐项解析（未覆盖项随全局改动、覆盖项保持实例值） |
| 交互开关（关闭/置顶/全屏/焦点） | 即时事件读取 | 事件处理读实时 `_config`，天然热生效 |

被修掉的历史问题：毛玻璃「关」此前是零参量 acrylic——DWM 采样模糊仍在、开关形同虚设
（v0.9.22 改为完全摘 backdrop + 画布不透明，但只能黑/实心二选一；v0.13.0 再进化为
TranslucentTintBackdrop 锐利直透，「背景色不透明度」真正透出窗外内容）/ 图标缓存坏 PNG 静默空白（v0.9.22 自愈）。

## 设置窗口结构（v0.9.22 重组为 6 页；本次升级为「全局默认 + 实例具体设置」）
- 程序设置：**热键与网格** / **面板外观** / **交互行为** / **关于**
- 组件设置：**全局组件默认**（三组件共用外观：分组外观 + 布局边距 + 标题栏 + 内部程序外观 + 悬停与动画五节）
- 组件设置下按组件类型分栏：**分组设置 / 待办设置 / 文件窗设置 → 具体设置**（每个实例卡片：占格/图标/条目 + 「外观自立 N 项」状态 + 「编辑组件」入口）
- 面板外观 → 画布节：**格子边长**（40-400，默认 64）是网格唯一锚点，列数/行数由程序反推；`window.canvas.columns` 为回写记录值（配置里可见、面板不展示）
- 每页顶部固定一行「保存后即时生效，无需重启」提示；交互页底部提示保存时机。

## 性能特性
- 唤出零重渲染：`CanvasHost` 脏标记 + 尺寸兜底（v0.9.18，实测 Show 不重建）
- 图标异步：后台预热全部 app 路径；未命中先字母占位，`LoadIconLate` 经 DispatcherQueue
  回 UI 解码换图；`Lazy(ExecutionAndPublication)` 保证同路径一次提取（避免并发写 PNG 冲突）。
  v0.9.22 自愈：缓存文件做 PNG 骨架校验（签名+IEND，坏文件自动删）；快速/延迟两条路径都挂
  `ImageFailed`（BitmapImage 解码失败是异步事件，非构造异常）→ 无效化缓存 + 字母占位 + 有界重试；
  首回提取失败会清 CachePlans 延时重试一次（Lazy 会把 null 也缓存住）
- 启动：单进程 0.5s 就绪被压缩层抵消回双进程，但唤出/渲染收益保留

## 已知边界 / 约束
- 裸单文件不可行：WinUI 从 exe 目录解析 `.xbf`，单文件解压在 `%TEMP%\.net\<hash>`，
  `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 重定向无效 → 压缩层是降到 ~11MB 的唯一路径
- 37MB 是架构地板：SDK 投影 23.7 + WinUI 7 + 其他投影 ~6；WinUI3 不支持 Trim，不裁剪
- 框架依赖 .NET 单文件不支持压缩（NETSDK1176）→ 压缩只能靠 Launcher
- 配置热键默认 `Alt+Space`（键名 Space 映射 VK Space；注意 Alt+Space 同时是 Windows 窗口系统菜单的快捷键，注册为全局热键后全局优先）
- 透出桌面有两条路径：开毛玻璃=TunableAcrylicBackdrop（直透+磨砂）；关毛玻璃=TranslucentTintBackdrop（锐利直透+纯色），
   共用 `ICompositionSupportsSystemBackdrop` 合成管线。锐利直透的关键三点（缺一不可）：
  WUC 颜色画刷挂 backdrop 槽位（alpha=透出率）、DWM blurbehind 1×1 采样区让 DWM 真采样窗后、
  消息子类挡 `WM_ERASEBKGND`（默认铺主题底色）。曾有「分层窗口黑屏/DWM 边距黑屏→锐利直透不可行」的旧结论，
  已验证该结论只因没走 DWM 采样这一步而被推翻

## 环境要点
- Windows + pwsh；`%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`
- 配置 `%APPDATA%\ToolPie\toolpie.json`（JSONC：支持注释与尾逗号）
- 图标缓存 `%LOCALAPPDATA%\ToolPie\icons\`（`j` 前缀标识 256px 版）
- WinAppSDK 1.8.251106002、net9.0-windows10.0.19041.0、win-x64、WindowsPackageType=None