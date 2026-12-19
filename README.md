# ToolPie

A minimal, fast Windows desktop launcher. It lives in the system tray, summons a translucent panel with a global hotkey, and gets you into your apps in one keypress.

> **中文版说明见 [README.zh-CN.md](README.zh-CN.md)**

![Launcher panel](docs/screenshots/launcher-demo.png)

## Features

- **Global hotkey** to summon/hide the panel (default `Win+Alt+Space`, reconfigurable & hot-reloaded)
- **Tray resident + single instance**
- Two panel modes: **frosted acrylic** (desktop see-through, tint adjustable) or **solid opaque panel**
- **Dark / light / system** themes
- **Grid anchored on a settable cell size** — `cellSize` (40–400, default 160) drives columns/rows, so tiles and icons stay the same visual scale on any resolution
- **Icons stay pixel-stable** — tile art is pinned to `cellSize × span`, never stretched when you drag a group bigger
- **Drag to re-order apps & groups**; overlapping tiles auto re-layout; drag-resize snaps to whole cells on release
- **High-res (256px) icon extraction**; `.lnk` resolved to the target program's real icon (no shortcut arrow)
- **Hot-reload config**: edit `toolpie.json` and changes apply immediately — no restart needed
- **Curated demo on first run** (8 system apps + sample todo panel); **restore defaults** button in settings
- **Two delivery forms**: a green portable single exe (config/logs/icon cache all stay next to the exe) or an MSI installer (data under your user profile)
- **Single-file green exe** (~10.5 MB each, framework-dependent)

## Screenshots

| Settings | Launcher over desktop |
|---|---|
| ![Settings window](docs/screenshots/settings.png) | ![Launcher panel](docs/screenshots/launcher-demo.png) |

## Requirements

- Windows 10/11, x64 / x86 / ARM64
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) + Windows App SDK 1.8 runtime (not bundled; keeps the single exe at ~10.5 MB)

## Getting started

1. On the **Releases** page pick a form for your architecture (`win-x64` / `win-x86` / `win-arm64`):
   - **Green / portable** — `ToolPie-win-x64-portable.exe`: drop it into any folder and run, no install needed. Everything it writes (config, logs, icon cache) stays next to the exe, so the whole tool lives in one folder.
   - **Installed** — `ToolPie-win-x64.msi`: installs to Program Files, adds a Start-menu shortcut, and keeps data under your user profile (handy for auto-start / multi-user).
2. Run it — it stays in the system tray.
3. Press `Win+Alt+Space` to toggle the launcher panel.
4. Right-click the tray icon → **Settings** to configure.

## Configuration

Where data lives depends on the form:

- **Green / portable**: `toolpie.json`, `logs\` and `icons\` are created next to the exe.
- **Installed (MSI)**: data goes to your user profile — `%APPDATA%\ToolPie\toolpie.json` (JSONC; comments & trailing commas allowed, save to hot-reload), logs at `%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`, icon cache at `%LOCALAPPDATA%\ToolPie\icons`.

The Settings → **About** page shows the actual paths.

## Build from source

Prerequisites: Visual Studio 2022 (or .NET 9 SDK + x64 toolchain), Windows App SDK 1.8 workload.

```pwsh
git clone https://github.com/PorygonCN/ToolPie.git
cd ToolPie
scripts\restart.ps1                    # build → publish single-file → run
dotnet test tests\ToolPie.Tests -c Release   # unit tests (all pass)
```

Version bumps follow SemVer (see `scripts/bump-version.ps1`); releases are tagged `vX.Y.Z` and ship with curated notes from `docs/release-notes/`.

## License

[MIT](LICENSE). Copyright (c) 2026 PorygonCN.