# ToolPie · 项目上下文

> 本文档把散落在会话里的结论集中起来，作为持续维护时的「工作记忆」。有新的决策/改动请同步更新。

## 定位
WinUI 3 桌面快捷启动器（托盘 + 全局热键唤出透明 Launcher 面板 + 设置窗口）。
主线目标：**以最精简代码实现全部功能，样式/功能不缩水，产物体积尽量最小，性能尽力提升**。

## 当前形态（v0.9.21）
```
publish/ToolPie.exe = 10.5MB 单文件（框架依赖）
  Launcher（~0.3MB，单文件）内嵌 payload.zip
  payload.zip = 37MB 框架依赖 ToolPie 目录压缩（10.3MB）
```
- 运行链路：Launcher → 按 payload SHA256 前 12 位解压到
  `%LOCALAPPDATA%\ToolPie\app\<hash>`（同产物只解压一次）→ 拉起内层 `ToolPie.exe`
- 外部依赖：系统需装 .NET 9 桌面运行时 + Windows App SDK 1.8
- 进程形态：双进程（Launcher + 内层），同名 `ToolPie`；单例 Mutex `Local\ToolPie.SingleInstance`
- `publish/` 只有 1 个文件

## 版本历史
| 版本 | 内容 | 提交 |
|---|---|---|
| 0.9.16 | 重构清理：删死代码/平铺转发属性/合并写盘 | `7545e02` |
| 0.9.17 | 框架依赖单文件，删 Bootstrap + payload 链路（45.2→37.3MB） | `04ccec5` |
| 0.9.18 | CanvasHost 脏标记，唤出跳过全量重建 | `759f5f7` |
| 0.9.19 | 压缩层路线：启动器内嵌 zip，37.3→10.5MB 单 exe | `077e868` |
| 0.9.20 | 修复热键重载不生效（对比实际注册值 + 按值随消息传递） | `0ea423c` |
| 0.9.21 | 图标异步提取：后台预热 + Lazy 按路径串行化 | `2c1f346` |

## 关键文件
| 文件 | 职责 |
|---|---|
| `src/Launcher/Program.cs` | 70 行自解压启动器（SHA256 缓存 + 拉起内层） |
| `src/Launcher/Launcher.csproj` | 内嵌 `payload.zip`；版本需与 ToolPie.csproj 同步 |
| `src/ToolPie/ToolPie.csproj` | 版本号；`CopyWinUIResToPublish`（Publish 后拷 xbf/pri，顶层 glob 干净构建会漏） |
| `src/ToolPie/App.xaml.cs` | OnLaunched：热键注册、ConfigWatcher、热键重载调度 |
| `src/ToolPie/Services/HotkeyService.cs` | `Register()` + `RegisteredPrimary/Backup`（重载对比基准） |
| `src/ToolPie/Services/IconService.cs` | 图标提取缓存；`GetCachedBitmap` 快路径 / `Prewarm` / Lazy 串行 |
| `src/ToolPie/Native/NativeMessageWindow.cs` | 消息线程；`WM_RELOAD_HOTKEY` 携带 `_pendingPrimary/Backup` 按值传递 |
| `src/ToolPie/Views/CanvasHost.cs` | 脏标记；构造时 `IconService.Prewarm` 全部 app 路径 |
| `src/ToolPie/Views/LauncherWidget.cs` | 格子绘制；未缓存图标先字母占位 + `LoadIconLate` 后台换图 |
| `src/ToolPie.Core/` | 配置模型/读写（JSONC 三合一）、`HotkeyParser`、`ConfigValidator` |
| `build-single.ps1` | [1/4]publish 目录→[2/4]zip→[3/4]launcher 单文件→[4/4]校验 |
| `scripts/restart.ps1` | [1/4]kill→[2/4]build-single→[3/4]start→[4/4]done（`-Inner`/`-NoBuild`） |

## 质量关卡（每次改动必跑）
1. `dotnet build src\ToolPie -c Release` → 0 警告 0 错误（Launcher 也 build）
2. `dotnet test tests\ToolPie.Tests -c Release` → 31/31
3. `scripts\restart.ps1` 全链路；确认 `publish/ToolPie.exe` 可运行
4. 版本号同步：ToolPie.csproj 与 Launcher.csproj 同版本（代码改动才 bump）
5. 提交（长中文 `-m` 可能被命令扫描器拒 → 用简短 ASCII 信息）

## 配置热加载（已验证覆盖）
链路：watcher（300ms 防抖、`.tmp` 过滤、`SuppressNext`）→ 完整校验（坏配置拒绝保留旧值）
→ 热键 diff（对比 `RegisteredPrimary`，非内存 `_config`）→ `_config=next`
→ `overlay.Reload`（主题 / 窗口模式 presenter / 整棵画布重建 / backdrop / frame）。

已实测逐类生效：样式、窗口模式、backdrop、热键、主题、组件样式。
Behavior 类（关闭行为/置顶/全屏模式等）在事件处理时读实时 `_config`，天然热生效。
⚠️ 不放行的项：`Config.HotReload`/`HotReloadDebounceMs` 只在启动时生效（watcher 只建一次）。

## 性能特性
- 唤出零重渲染：`CanvasHost` 脏标记 + 尺寸兜底（v0.9.18，实测 Show 不重建）
- 图标异步：后台预热全部 app 路径；未命中先字母占位，`LoadIconLate` 经 DispatcherQueue
  回 UI 解码换图；`Lazy(ExecutionAndPublication)` 保证同路径一次提取（避免并发写 PNG 冲突）
- 启动：单进程 0.5s 就绪被压缩层抵消回双进程，但唤出/渲染收益保留

## 已知边界 / 约束
- 裸单文件不可行：WinUI 从 exe 目录解析 `.xbf`，单文件解压在 `%TEMP%\.net\<hash>`，
  `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 重定向无效 → 压缩层是降到 ~11MB 的唯一路径
- 37MB 是架构地板：SDK 投影 23.7 + WinUI 7 + 其他投影 ~6；WinUI3 不支持 Trim，不裁剪
- 框架依赖 .NET 单文件不支持压缩（NETSDK1176）→ 压缩只能靠 Launcher
- 配置热键当前为 `Alt+Space`（VK Space）；默认模型 `Win+Alt+Space`

## 环境要点
- Windows + pwsh；`%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`
- 配置 `%APPDATA%\ToolPie\toolpie.json`（JSONC：支持注释与尾逗号）
- 图标缓存 `%LOCALAPPDATA%\ToolPie\icons\`（`j` 前缀标识 256px 版）
- WinAppSDK 1.8.251106002、net9.0-windows10.0.19041.0、win-x64、WindowsPackageType=None