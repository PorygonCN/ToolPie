# Spike 记录（技术验证数据）

> 每次技术验证把原始数字摞这儿，供后面决策复核。皆为**本机实测**（Win11 26300 / i5-10600KF 6核 / 32GB / GTX 1660S）。

---

## S-01｜WebView2 常驻开销实测（2026-11-01）

**背景**：担心 WebView2 太吃性能，需量化再决定是否采用。

### 方法
1. 采样本机**正在运行的真实 WebView2 宿主程序**的进程（`msedgewebview2.exe`），统计工作集内存与 3 秒 CPU 采样。
2. 用同内核（Edge Chromium）做内容敏感性对照：空白页 vs 全屏 `backdrop-filter: blur(40px)` + 无限旋转动画页。

### 结果 1｜WebView2 常驻进程（7 个进程）

| 进程 | 物理内存 |
|---|---|
| browser（主控） | 144.1 MB |
| renderer（渲染） | 79.1 MB |
| gpu-process | 60.8 MB |
| utility ×3 | 39.2 + 20.7 + 23.6 MB |
| crashpad-handler | 12.8 MB |
| **合计** | **380.3 MB** |

- **空闲 CPU = 0%**（3 秒采样窗口内完全为 0）→ 后台并不耗电，前提是隐藏时停掉动画与采样。
- 本机 Environ Runtime 版本：`156.0.4314.50`。

### 结果 2｜内容是 CPU 的真正变量（同内核对照）

| 页面 | CPU 占用 |
|---|---|
| 空白页 | 0.07 核（约 1.2%） |
| 全屏 `backdrop-filter:blur(40px)` + 无限旋转动画 | **0.172 核（约 2.9%）** |

**单个模糊元素就让 CPU 涨了约 2.4 倍**，而这只是一个 DOM 节点。

### 结论（已写进技术路线）
1. **常驻开销 ≈ 300–380MB（7 个进程）**，其中<｜hy_place▁holder▁no▁813｜> 7 进程**，其中 browser + gpu + utility ≈ 300MB 是「用一个 WebView2」的固定入场费，省不掉；可变部分只有 renderer（79MB 起，随 DOM 复杂度上升）。
2. **空闲 CPU ≈ 0**，不必担心后台耗电。
3. **真正的性能杀手不是 WebView2，而是页面内容**：
   → 毛玻璃/背景模糊**必须由原生窗体做**（`SetWindowCompositionAttribute`），**禁止在 CSS 里用全屏 `backdrop-filter`**（设计红线）。
4. **只开一个 WebView2 实例**、组件全部走同域虚拟映射（`toolpie.local`）→ 避免多 renderer 分裂。
5. 隐藏时 `IsVisible=false` + `TrySuspendAsync()` 进一步压到接近 0。
6. **比内存更要紧的是延迟**：冷初始化 WebView2 通常数百毫秒 → **必须开机预热常驻**，按下热键只做 Show，不做 EnsureCoreWebView2（待 S-02 实测）。
7. 退路保留：若日后真觉得重，可把 1~2 个常显组件改成原生控件，宿主层不变。

### 数据可信度说明
- 结果 1 是真实第三方 WebView2 应用的活动进程，工作集含少量共享页，实际独占略低于该值。
- 结果 2 用 Edge 做代理（Edge 自带额外 UI 进程，总量不可直接对比），**仅取「同一内核下不同页面内容的 CPU 相对差值」**，该差值有效。
