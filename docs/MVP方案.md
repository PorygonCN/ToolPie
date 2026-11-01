# ToolPie MVP 方案（功能范围 · 开工依据）

> 技术栈见 `docs/技术路线.md`（.NET 9 + WinUI 3 原生）。本文件只讲**第一版做什么、怎么做**。
> 环境：自用机 · Win11 build 26300 · 单屏 · 32GB · GTX 1660S · 已装 .NET 9 SDK

---

## 1. MVP 是什么（一条剧本定死）

> 电脑开机 → 程序常驻后台（只在托盘有个图标）→ **按 `Win+Alt+Space`** → 全屏毛玻璃面板浮出 → 上面有几张卡片：**常用软件 / 系统监控 / 最近文件** → 鼠标把卡片拖到任意位置、拉成任意大小 → **Esc 或再按热键**，面板消失，**焦点回到刚才在用的窗口** → 下次开机，布局还在。

MVP 的成功标准就一条：**你自己愿意天天用它。**

---

## 2. MVP 核心功能（只做这 6 项）

| # | 功能 | 落地要点 |
|---|---|---|
| **F1** | **全局热键唤起 / 收起 + 焦点还原** | 默认 `Win+Alt+Space`；记录唤起前的前台窗口，收起时把焦点还回去；面板可见时再按热键/Esc/点击空白即收起 |
| **F2** | **全屏毛玻璃无边框面板** | 覆盖当前屏幕、不入任务栏、置顶、亚克力背景；进入/退出各约 150–200ms 的淡入淡出（先做淡入+轻微缩放） |
| **F3** | **卡片容器（Widget Card）** | 统一外壳：圆角、半透明底、标题栏、**可拖动 / 可拉伸**；所有组件套同一个壳 |
| **F4** | **自由布局 + 持久化** | 像素坐标 `{x, y, w, h}`，拖/拉时按 8px 吸附；停止操作后写 `layout.json`；重启原样恢复 |
| **F5** | **3 个起步组件**（够用就停） | ① 应用启动器 ② 系统监控（CPU/内存/GPU）③ 最近文件 & 收藏 |
| **F6** | **托盘菜单 + 开机自启 + 最小设置页** | 托盘：显示面板/设置/退出；设置页：**热键可改**、开机自启开关 |

### 明确砍掉的（MVP 之后再说）
嵌套容器 / 多页面 / 第三方组件 SDK / 文件全文索引秒搜 / 撤销重做 / 手柄触屏 / 主题商店 / 自动更新 —— **一个都不做**。

---

## 3. 实现思路（逐 个说明怎么做）

### 3.1 整体形态：单进程、单窗口

```
MainWindow(WinUI 3 无边框全屏窗口)
 ├─ Canvas（放所有组件）
 │    └─ WidgetCard × N（UserControl）
 ├─ 自绘标题栏 / 设置按钮
 └─ AppWindow 层：TopMost / SystemBackdrop(毛玻璃) / 不入任务栏
```

没有浏览器、没有 IPC 桥、没有第二进程 —— 窗口本体就是那个面板，窗口什么都直接做。

### 3.2 F1 热键与焦点（P/Invoke）

```
注册：hwnd = WindowNative.GetWindowHandle(this)
      RegisterHotKey(hwnd, id, MOD_WIN | MOD_ALT, VK_SPACE)
唤起：收到 WM_HOTKEY
      → prevHwnd = GetForegroundWindow()
      → AppWindow.Show() / Restore()
      → SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE) ×3（间隔 50ms，防被全屏应用顶掉）
      → SetForegroundWindow(hwnd)
收起：AppWindow.Hide()（窗口不销毁，内容常驻）
      → SetForegroundWindow(prevHwnd)
```

- **窗口常驻隐藏，绝不现场创建**，保证「按下即出」。
- **Esc 由面板自身捕获**（XAML 的键盘事件）后直接 `Hide()`。
- 注册失败（本机 PowerToys 命令面板同键）→ 托盘气泡提示 + 自动弹到设置页让用户改，再加一个备用键兜底。

### 3.3 F2 面板外观（WinUI 3）

| 目标 | 做法 |
|---|---|
| 无边框 | `ExtendsContentIntoTitleBar = true` + 自绘标题栏 |
| 不入任务栏 / 不进 Alt+Tab | `AppWindow.IsShownInSwitchers = false` + `AppWindowPresenter` 调整 |
| 铺满当前屏 | 取屏幕工作区尺寸 → `AppWindow.Resize` / Move（**不用 FullScreenPresenter**，它会被 DWM 特殊处理，不利于压在游戏之上） |
| **毛玻璃** | `Window.SystemBackdrop = new DesktopAcrylicBackdrop()`（Win11 原生材质） |
| 置顶 | `SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)` |
| 进出场动效 | XAML 里做 ~150ms Opacity + 轻微 Scale 的 Storyboard |

### 3.4 F3/F4 卡片与布局（XAML）

- 容器用 `Canvas`，卡片是 `UserControl`；拖拽/缩放用 **Thumb**（WPF/WinUI 通用套路，约百来行），8px 吸附自己做。
- 布局数据 `{ id, type, x, y, w, h, props }` 存内存对象树，变更防抖 500ms 落盘。
- 每种组件一个 UserControl + ViewModel；MVP 只 3 种：`AppsCard` / `MetricsCard` / `FilesCard`。

### 3.5 F5 三个组件的数据来源

| 组件 | 数据源 |
|---|---|
| **应用启动器** | 扫开始菜单两个目录的 `.lnk` / `.appref-ms`（Vanara 取图标与目标），点击 `Process.Start(UseShellExecute=true)` 并顺带收起面板 |
| **系统监控** | LibreHardwareMonitorLib 动态加载；或退路：性能计数器 + `nvidia-smi` 解析。**只在面板可见时采样（1Hz），隐藏即停** |
| **最近文件 & 收藏** | `%AppData%\Microsoft\Windows\Recent` + 自维护 `favorites.json`；点击用 `Process.Start` 打开 |

### 3.6 数据与文件落位

```
%APPDATA%\ToolPie\
  ├ settings.json    # 热键、自启、面板外观
  ├ layout.json      # 组件数组
  └ favorites.json   # 收藏
```
**所有写入 = 写 `.tmp` → `File.Move(tmp, target, overwrite:true)` 原子替换** + 保留上一版 `.bak`（写坏自动回滚，避免「白屏」）。

## 4. 开工顺序（每步都有可见产出）

| 步骤 | 做什么 | 做完能看见 |
|---|---|---|
| **S1** | WinUI 3 无边框窗口 + 毛玻璃 + 托盘 + `Win+Alt+Space` 热键 | 按热键弹出一块全屏毛玻璃，Esc/托盘能关，焦点能还原 |
| **S2** | Canvas + 一张占位卡片，能拖动/缩放 | 屏幕上能拖着一个方块跑 |
| **S3** | 布局持久化 + 启动恢复 | 关掉再开，位置还在 |
| **S4** | 应用启动器卡片 | 能点图标启动软件，并自动收起面板 |
| **S5** | 系统监控卡片（CPU/内存/GPU） | 面板出来就能看到实时数据 |
| **S6** | 最近文件/收藏卡片 + 设置页 + self-contained 打包 | 能当日常工具用了 |

S1–S3 是「能不能立起来」，**卡住就停在这里排查，不要往前堆功能**；S4–S6 是「好不好用」。

---

## 5. MVP 验收清单（打勾才能算完）

- [ ] 按 `Win+Alt+Space`：桌面、带焦点任意窗口、全屏视频三种场景都能弹出
- [ ] 收起后焦点与输入法回到原窗口（回到上次在敲的东西继续能用）
- [ ] 三个组件都能拖、能拉大小、位置重启后还在
- [ ] 隐藏状态下任务管理器看不到明显 CPU 占用，内存稳定不涨（不泄漏）
- [ ] 连开 1 小时 / 反复开关 50 次不崩、不残影、不丢夕焦点
- [ ] 布局 JSON 手工改坏 → 启动自动回滚到上一版而不是白屏

---

## 6. MVP 之后的下一步（到时候再展开）

嵌套容器（Tabs/分栏）→ 组件 SDK 与第三方组件 → 文件全量索引秒搜 → 真·独占全屏游戏的降级方案 → 外观与动效打磨。
