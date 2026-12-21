# ToolPie

A minimal, fast Windows desktop launcher. It lives in the system tray, summons a translucent panel with a global hotkey, and gets you into your apps in one keypress.

> **中文版说明见 [README.zh-CN.md](README.zh-CN.md)**

![Launcher panel](docs/screenshots/launcher-demo.png)

## Features

- **Global hotkey** to summon/hide the panel (default `Alt+Space`, reconfigurable & hot-reloaded)
- **Tray resident + single instance**
- Two panel modes: **frosted acrylic** (desktop see-through, tint adjustable) or **solid opaque panel**
- **Dark / light / system** themes
- **Grid anchored on a settable cell size** — `cellSize` (40–400, default 64) drives columns/rows, so tiles and icons stay the same visual scale on any resolution
- **Icons stay pixel-stable** — tile art is pinned to `cellSize × span`, never stretched when you drag a group bigger
- **Drag to re-order apps & groups**; overlapping tiles auto re-layout; drag-resize snaps to whole cells on release
- **File box widget** — pin any files and folders on a panel: clicking a file opens it with its default app, clicking a folder opens that folder in Explorer; add entries from the widget menu, by drag-and-drop, or in settings
- **Widget look: global defaults + per-widget overrides** — groups, todo and file boxes share one global default appearance (border, background, radius, header, hover…); any widget can flip individual items to custom, so untouched items keep following global defaults while overridden ones stay per-widget
- **High-res (256px) icon extraction**; `.lnk` resolved to the target program's real icon (no shortcut arrow)
- **Hot-reload config**: edit `toolpie.json` and changes apply immediately — no restart needed
- **Curated demo on first run** (8 system apps + sample todo panel); **restore defaults** button in settings
- **Two delivery forms**: green portable single exe (~10.5 MB each — config/logs/icon cache all stay next to the exe, no install) or MSI installer (~7.7 MB — data under your user profile); framework-dependent, for every architecture

## Screenshots

| Settings | Launcher over desktop |
|---|---|
| ![Settings window](docs/screenshots/settings.png) | ![Launcher panel](docs/screenshots/launcher-demo.png) |

## Requirements

- Windows 10/11, x64 / x86 / ARM64
- [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) + Windows App SDK 1.8 runtime (not bundled; keeps the single exe at ~10.5 MB)

## Downloads

Each release ships **6 assets** — for every architecture (`x64` / `x86` / `ARM64`), a green portable exe and an MSI installer:

| Architecture | Green / portable (no install) | Installer (MSI) |
|---|---|---|
| x64 (most common) | `ToolPie-win-x64-portable.exe` | `ToolPie-win-x64.msi` |
| x86 (32-bit) | `ToolPie-win-x86-portable.exe` | `ToolPie-win-x86.msi` |
| ARM64 | `ToolPie-win-arm64-portable.exe` | `ToolPie-win-arm64.msi` |

- **Green / portable** — run straight from any folder: config, logs and icon cache are created next to the exe, so the whole tool is one movable folder. No install, no uninstall, nothing written to the registry.
- **Installer (MSI)** — installs to Program Files, adds a Start-menu shortcut and uninstalls via Settings → Apps; data is stored under your user profile.
- Both forms need .NET 9 Desktop Runtime + Windows App SDK 1.8 (see Requirements) and behave identically once running.

## Getting started

1. Pick your assets from the **Downloads** table above for your architecture — either the green portable exe or the MSI installer (both need .NET 9 + Windows App SDK 1.8, see Requirements).
2. Run it — it stays in the system tray.
3. Press `Alt+Space` to toggle the launcher panel.
4. Right-click the tray icon → **Settings** to configure.

## Configuration

Where data lives depends on the form:

- **Green / portable**: `toolpie.json`, `logs\` and `icons\` are created next to the exe.
- **Installed (MSI)**: data goes to your user profile — `%APPDATA%\ToolPie\toolpie.json` (JSONC; comments & trailing commas allowed, save to hot-reload), logs at `%LOCALAPPDATA%\ToolPie\logs\toolpie-YYYYMMDD.log`, icon cache at `%LOCALAPPDATA%\ToolPie\icons`.

The Settings → **About** page shows the actual paths.

## Build from source

Prerequisites: Visual Studio 2022 (or .NET 9 SDK + x64 toolchain), Windows App SDK 1.8 workload.

The default startup config is built from your own desktop icons on first run — every `.lnk`/`.url` on the desktop (user + public) is grouped into canvas widgets (≤8 per group), with a todo guide panel when few icons exist. Only when the desktop has no usable icons does it fall back to a built-in demo (system utilities + sample todos). To change that fallback, edit `src/ToolPie.Core/Config/toolpie.default.jsonc` (JSONC); no C# changes needed.

```pwsh
git clone https://github.com/PorygonCN/ToolPie.git
cd ToolPie
scripts\restart.ps1                    # build → dist single-file → run
dotnet test tests\ToolPie.Tests -c Release   # unit tests (all pass)
```

Version bumps follow SemVer (see `scripts/bump-version.ps1`); releases are tagged `vX.Y.Z` and ship with curated notes from `docs/release-notes/`.

## License

[MIT](LICENSE). Copyright (c) 2026 PorygonCN.

---

*Powered by AI.*