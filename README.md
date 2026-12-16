# ToolPie

A minimal, fast Windows desktop launcher. It lives in the system tray, summons a translucent panel with a global hotkey, and gets you into your apps in one keypress.

> **中文版说明见 [README.zh-CN.md](README.zh-CN.md)**

## Features

- **Global hotkey** to summon/hide the panel (default `Alt+Space`, reconfigurable & hot-reloaded)
- **Tray resident + single instance**
- Two panel modes: **frosted acrylic** (desktop see-through, tint/luminosity adjustable) or **solid opaque panel**
- **Dark / light / system** themes
- **Drag to re-order apps & groups**; overlapping tiles auto re-layout
- **High-res (256px) icon extraction**; `.lnk` resolved to the target program's real icon (no shortcut arrow)
- **Hot-reload config**: edit `toolpie.json` and changes apply immediately — no restart needed
- **Single-file release** (~10.5 MB, framework-dependent)

## Requirements

- Windows 10/11 x64
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0)
- Windows App SDK 1.8 runtime

## Getting started

1. Download `ToolPie.exe` from the **Releases** page.
2. Run it — it stays in the system tray.
3. Press `Alt+Space` to toggle the launcher panel.
4. Right-click the tray icon → **Settings** to configure.

## Configuration

- `%APPDATA%\ToolPie\toolpie.json` — JSONC (comments & trailing commas allowed). Save and it hot-reloads; most settings apply immediately.
- Logs: `%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`
- Icon cache: `%LOCALAPPDATA%\ToolPie\icons`

## Build from source

Prerequisites: Visual Studio 2022 (or .NET 9 SDK + x64 toolchain), Windows App SDK 1.8 workload.

```pwsh
git clone https://github.com/PorygonCN/ToolPie.git
cd ToolPie
scripts\restart.ps1                    # build → publish single-file → run
dotnet test tests\ToolPie.Tests -c Release   # unit tests (31 pass)
```

Version bumps follow SemVer (see `scripts/bump-version.ps1`); releases are tagged `vX.Y.Z`.

## License

[MIT](LICENSE). Copyright (c) 2026 PorygonCN.