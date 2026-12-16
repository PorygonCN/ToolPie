# ToolPie

一个极简、快速的 Windows 桌面启动器：常驻系统托盘，用全局热键唤出半透明面板，一键启动常用应用。

> **English version: [README.md](README.md)**

## 特性

- **全局热键**唤起/隐藏面板（默认 `Alt+Space`，可在设置中改，保存即热生效）
- **托盘常驻 + 单实例**（重复启动只唤出，不重复开进程）
- 两种面板模式：**毛玻璃**（桌面实时透出，色调 / 浓度 / 亮度可调）或 **实心面板**（无透出无模糊）
- **深色 / 浅色 / 跟随系统**主题
- **拖拽排序**应用与分组；重叠/越界的格子自动重新排布
- **高清图标提取**（256px）；`.lnk` 快捷方式会自动解析到目标程序的真实图标（不带小箭头）
- **配置热加载**：改 `toolpie.json` 保存即生效，无需重启
- **单文件发布**（约 10.5 MB，框架依赖）

## 运行环境

- Windows 10/11 x64
- [.NET 9 桌面运行时](https://dotnet.microsoft.com/download/dotnet/9.0)
- Windows App SDK 1.8 运行时

## 使用方法

1. 从 **Releases** 页面下载 `ToolPie.exe` 运行（放入自选目录，无需安装）。
2. 运行后常驻托盘。
3. 按 `Alt+Space` 唤起/隐藏启动面板。
4. 托盘右键 → **设置**进行配置。

## 配置

- `%APPDATA%\ToolPie\toolpie.json` —— JSONC 格式（支持注释与尾逗号）。保存即热加载，绝大多数设置立即生效。
- 日志：`%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`
- 图标缓存：`%LOCALAPPDATA%\ToolPie\icons`
- 设置窗口内每页有「保存后即时生效」提示；分组、主题、窗口模式、行为开关等均实测热生效。

## 从源码构建

环境要求：Visual Studio 2022（或 .NET 9 SDK + x64 工具链）、Windows App SDK 1.8 工作负载。

```pwsh
git clone https://github.com/PorygonCN/ToolPie.git
cd ToolPie
scripts\restart.ps1                    # 一键：构建 → 发布单文件 → 运行
dotnet test tests\ToolPie.Tests -c Release   # 单元测试（31 项全过）
```

版本号遵循语义化版本（SemVer，见 `scripts/bump-version.ps1`）；每个发布版本打 `vX.Y.Z` 标签。

## 开源许可

[MIT](LICENSE)。Copyright (c) 2026 PorygonCN。