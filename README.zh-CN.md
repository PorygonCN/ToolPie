# ToolPie

一个极简、快速的 Windows 桌面启动器：常驻系统托盘，用全局热键唤出半透明面板，一键启动常用应用。

> **English version: [README.md](README.md)**

![启动面板](docs/screenshots/launcher-demo.png)

## 特性

- **全局热键**唤起/隐藏面板（默认 `Alt+Space`，可在设置中改，保存即热生效）
- **托盘常驻 + 单实例**（重复启动只唤出，不重复开进程）
- 两种面板模式：**毛玻璃**（桌面实时透出，色调可调）或 **实心面板**（无透出无模糊）
- **深色 / 浅色 / 跟随系统**主题
- **网格以「格子边长」锚点**：`cellSize`（40-400，默认 64）直接决定列数/行数，任意分辨率下格子的视觉大小一致
- **图标尺寸钉死**：图标像素 = `格子边长 × 占格数`，拖动拉大分组只会加格子，不会把图标撑大
- **拖拽排序**应用与分组；重叠/越界的格子自动重新排布；拖拽调尺寸松手后吸附到整格
- **文件窗组件**：把任意文件 / 文件夹钉在面板上——点按文件用系统默认程序打开，点按文件夹直接在资源管理器中打开该目录；可从组件右键菜单添加、拖入添加，或在设置里编辑
- **组件外观「全局默认 + 实例覆盖」**：分组 / 待办 / 文件窗三组件共用一份外观全局默认（边框、底色、圆角、标题栏、悬停等）；每个组件可对单项逐项「自定义」，未覆盖的项始终跟随全局默认改动，已覆盖的项保持本组件自己的风格
- **高清图标提取**（256px）；`.lnk` 快捷方式会自动解析到目标程序的真实图标（不带小箭头）
- **配置热加载**：改 `toolpie.json` 保存即生效，无需重启
- **首次即开即用**：内置 8 个系统应用 + 示例待办面板；设置面板提供「恢复默认」一键还原
- **双形态发布**：绿色便携版（单 exe ≈10.5MB，配置/日志/图标缓存全部落在 exe 所在文件夹，免安装）+ MSI 安装版（≈7.7MB，数据走用户目录）；框架依赖，各架构均有

## 截图

| 启动面板 | 设置窗口 |
|---|---|
| ![启动面板](docs/screenshots/launcher-demo.png) | ![设置窗口](docs/screenshots/settings.png) |

## 运行环境

- Windows 10/11，支持 x64 / x86 / ARM64
- 需 [.NET 9 桌面运行时](https://dotnet.microsoft.com/download/dotnet/9.0) + Windows App SDK 1.8 运行时（不随包分发，体积仅 ~10.5MB）

## 下载

每个版本发布 **6 个资产** —— 每个架构（x64 / x86 / ARM64）各一份「绿色便携版 exe」和一份「MSI 安装包」：

| 架构 | 绿色便携版（免安装） | 安装版（MSI） |
|---|---|---|
| x64（最常见） | `ToolPie-win-x64-portable.exe` | `ToolPie-win-x64.msi` |
| x86（32 位） | `ToolPie-win-x86-portable.exe` | `ToolPie-win-x86.msi` |
| ARM64 | `ToolPie-win-arm64-portable.exe` | `ToolPie-win-arm64.msi` |

- **绿色便携版** —— 放入任意文件夹直接运行，无需安装：配置、日志、图标缓存全部创建在 exe 同目录，整个工具就是一个文件夹，拷贝即可迁移，不写注册表，也不要卸载。
- **安装版（MSI）** —— 安装到 Program Files，创建开始菜单快捷方式，可在「设置 → 应用」中卸载；数据存放在当前用户目录下。
- 两种形态都依赖 .NET 9 桌面运行时 + Windows App SDK 1.8（见运行环境），运行后行为完全一致。

## 使用方法

1. 按上表「下载」选择对应架构的形态：绿色便携版直接运行，安装版运行 MSI 装好即可（两者都需装 .NET 9 + Windows App SDK 1.8，见运行环境）。
2. 运行后常驻托盘。
3. 按 `Alt+Space` 唤起/隐藏启动面板。
4. 托盘右键 → **设置**进行配置。

## 配置

数据位置随形态而定：

- **绿色便携版**：`toolpie.json`、`logs\`、`icons\` 直接创建在 exe 同目录下。
- **安装版（MSI）**：数据在用户目录 —— `%APPDATA%\ToolPie\toolpie.json`（JSONC，支持注释与尾逗号），保存即热加载；日志 `%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`；图标缓存 `%LOCALAPPDATA%\ToolPie\icons`。

设置窗口「程序设置 → 关于」页会显示当前实际路径。

## 从源码构建

环境要求：Visual Studio 2022（或 .NET 9 SDK + x64 工具链）、Windows App SDK 1.8 工作负载。

首次运行的默认配置会自动收**桌面图标**：桌面（用户 + 公共）上的 `.lnk/.url` 全部进应用库并按 8 个一组分成多个「我的桌面」分组；图标少时右侧附带一块待办引导面板。仅当桌面没有可用图标时才回退内置 demo（系统程序 + 待办示例），其兜底内容集中在源码单文件 `src/ToolPie.Core/Config/toolpie.default.jsonc`（JSONC）——fork 想改兜底默认直接编辑它即可，无需改 C#。

```pwsh
git clone https://github.com/PorygonCN/ToolPie.git
cd ToolPie
scripts\restart.ps1                    # 一键：构建 → 发布单文件 → 运行
dotnet test tests\ToolPie.Tests -c Release   # 单元测试（全部通过）
```

版本号遵循语义化版本（SemVer，见 `scripts/bump-version.ps1`）；每个发布版本打 `vX.Y.Z` 标签，并随包附带 `docs/release-notes/` 下的发版说明。

## 开源许可

[MIT](LICENSE)。Copyright (c) 2026 PorygonCN。

---

*Powered by AI.*