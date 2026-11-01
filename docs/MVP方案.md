# ToolPie MVP 方案（当前主文档）

> 上一份 `docs/立项方案.md` 降级为**背景参考资料**（路线对比、覆盖能力边界、Backlog）。真正开工的依据是这份：**最小可日常使用的第一版**。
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

### 3.1 整体形态：两层 + 一条桥

```
[C# 宿主：无边框 Form + WebView2]  ←→  [React 前端：画布 + 卡片 + 组件]
        宿主只负责「系统能力」              前端只负责「长什么样」
               ↑ JSON over WebMessage ↓
```

- 宿主窗口本身就做成最终看到的那个全屏面板；WebView2 **铺满整个窗体**，没有浏览器边框。
- 前端通过 `SetVirtualHostNameToFolderMapping` 以 `https://toolpie.local/` 加载本地 `dist/`，不是 `file://`（避免一堆限制）。
- 双向只用 **`PostWebMessageAsJson` / `WebMessageReceived`** 传 JSON，不做别的。

### 3.2 F1 热键与焦点（C#，纯 P/Invoke）

```
注册：RegisterHotKey(hwnd, id, MOD_WIN | MOD_ALT, VK_SPACE)
唤起：WndProc 收到 WM_HOTKEY
      → prevHwnd = GetForegroundWindow()
      → Show() + WebView2 恢复（若挂起过）
      → SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)  ×3（间隔 50ms，防被游戏/前台顶掉）
      → SetForegroundWindow(hwnd)
收起：Hide()（或移出屏幕）+ TrySuspendAsync()（省电）
      → SetForegroundWindow(prevHwnd)
```

- **常驻隐藏、绝不现场创建窗口**，保证「按下即出」。
- **Esc 由前端捕获**后发 `shut` 给宿主。
- 注册失败（本机 PowerToys 命令面板同键）→ 托盘气泡提示 + 自动弹到设置页让用户改，再加一个备用键兜底。

### 3.3 F2 面板外观（宿主做，不用 CSS）

| 目标 | 做法 |
|---|---|
| 无边框、不入任务栏 | `FormBorderStyle.None` + `ShowInTaskbar=false` |
| 置顶/工具窗样式 | `CreateParams` 覆写加 `WS_EX_TOPMOST / WS_EX_TOOLWINDOW` |
| 全屏在当前屏 | `Bounds = Screen.FromPoint(Cursor.Position).Bounds` |
| **毛玻璃** | `SetWindowCompositionAttribute` → `ACCENT_ENABLE_ACRYLICBLURBEHIND` + 背景色（`#1E1E1E`，alpha ~ 200） |
| WebView2 透明叠加 | `DefaultBackgroundColor = Color.Transparent`，**不要用 CSS `backdrop-filter`**（全屏尺寸下那才是性能杀手） |
| 进入/退出动画 | 先用前端 CSS 做 150ms opacity+scale，宿主 window-assisted 动画留给后续觉得不够顺手时再说 |

### 3.4 F3/F4 卡片与布局（前端，React）

- 用 **`react-rnd`**（自带拖动 + 8 向缩放 + `bounds` + `grid` 吸附），MVP 阶段不要自己写拖拽 —— 一天搞定，验收再说重构。
- 组件实例数据：`{ id, type, x, y, w, h, props }` → `layout.js` 里一张数组。
- 变化后 **防抖 500ms** → `saveLayout` 给宿主落盘。
- 卡片到场 KA：先做 3 个内建类型（`apps` / `metrics` / `files`），用 `type` 做 switch 分发，`F5` 完事后加新组件只是加一个 case。

### 3.5 F5 三个组件的数据来源（都在宿主侧）

| 组件 | 宿主怎么做 | 前端怎么做 |
|---|---|---|
| **应用启动器** | 扫 `%ProgramData%\...\Start Menu\Programs` 与 `%AppData%\...\Start Menu\Programs`，取 `.lnk` / `.appref-ms` → 名字 + 图标（MVP 用 `Icon.ExtractAssociatedIcon` 提取，不够好看再说）→ 返回 JSON | 图标网格，点击 → `openPath` → 宿主 `Process.Start(UseShellExecute=true)` → **顺带自动收起面板** |
| **系统监控** | `PerformanceCounter("Processor","% Processor Time","_Total")` + `GlobalMemoryStatusEx` + **GPU 用 `nvidia-smi --query-gpu=utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits` 解析**（本机 1660S 可用） | **面板可见时** 1Hz 轮询 `getMetrics`，画数字 + 细条形图；不可见立刻停 |
| **最近文件 & 收藏** | 最近：读 `%AppData%\Microsoft\Windows\Recent\*.lnk`，用 Shell32 COM 取目标路径 + 图标；收藏：维护 `favorites.json`，**支持把文件拖进卡片收藏**（MVP 够用） | 列表，点击 → `openPath`；右键移除收藏 |

### 3.6 数据与文件落位

```
%APPDATA%\ToolPie\
  ├ settings.json    # 热键、自启、面板外观
  ├ layout.json      # 组件数组
  └ favorites.json   # 收藏
```
**所有写入 = 写 `.tmp` → `File.Move(tmp, target, overwrite:true)` 原子替换** + 保留上一版 `.bak`（写坏自动回滚，避免「白屏」）。

### 3.7 MVP 的 IPC 契约（只有 8 条，别多）

| 前端 → 宿主 | 说明 |
|---|---|
| `saveLayout` | 保存/覆盖布局 |
| `loadLayout` | 启动时拉取 |
| `listApps` | 返回开始菜单应用列表 |
| `getMetrics` | 返回一次性 CPU/内存/GPU 快照 |
| `listRecentFiles` / `getFavorites` / `toggleFavorite` | 文件组件三件套 |
| `openPath` | 打开应用/文件/URL |
| `shut` | 收起面板（含焦点还原） |
| `setHotkey` / `setAutostart` | 设置页两项 |

---

## 4. 开工顺序（每步都有可见产出）

| 步骤 | 做什么 | 做完能看见 |
|---|---|---|
| **S1** | C# 无边框窗体 + 托盘图标 + 注册 `Win+Alt+Space` | 按热键能弹出一块全屏黑窗，Esc/托盘能关 |
| **S2** | 加 WebView2 + 虚拟域名映射 + 加载静态 HTML | 窗体里出现前端页面（哪怕是 Hello） |
| **S3** | 打通 JSON 消息桥（`PostWebMessageAsJson` 往返） | 前端点按钮 → 宿主能收到并执行一件事 |
| **S4** | React 画布 + `react-rnd` + 布局持久化 | 能拖、能拉、能记得住位置 |
| **S5** | 三个组件逐个落地 | 能启动软件 / 看到 CPU-GPU / 打开最近文件 |
| **S6** | 设置页（改热键、自启）+ portable 打包 | 能当日常工具用了 |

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
