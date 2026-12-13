# 统一术语：把「程序组/程序框」全部改为「分组」（界面文案、提示、校验消息、注释、文档）。
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File scripts/rename-to-group.ps1
$ErrorActionPreference = "Stop"

$files = @(
    "$PSScriptRoot/../tests/ToolPie.Tests/ConfigServiceMigrationTests.cs",
    "$PSScriptRoot/../docs/需求规格.md",
    "$PSScriptRoot/../src/ToolPie.Core/Layout/LayoutValidator.cs",
    "$PSScriptRoot/../src/ToolPie.Core/Layout/GridMetrics.cs",
    "$PSScriptRoot/../src/ToolPie.Core/Config/Models.cs",
    "$PSScriptRoot/../src/ToolPie.Core/Config/ConfigValidator.cs",
    "$PSScriptRoot/../src/ToolPie.Core/Config/ConfigService.cs",
    "$PSScriptRoot/../src/ToolPie/Views/WidgetSettingsDialog.cs",
    "$PSScriptRoot/../src/ToolPie/Views/SettingsWindow.Settings.cs",
    "$PSScriptRoot/../src/ToolPie/Views/SettingsWindow.cs",
    "$PSScriptRoot/../src/ToolPie/Views/OverlayWindow.xaml.cs",
    "$PSScriptRoot/../src/ToolPie/Views/LauncherWidget.cs",
    "$PSScriptRoot/../src/ToolPie/Views/CanvasHost.cs",
    "$PSScriptRoot/../src/ToolPie/Services/UiColor.cs"
)

$enc = New-Object System.Text.UTF8Encoding($false)
foreach ($f in $files) {
    $abs = [IO.Path]::GetFullPath($f)
    if (-not (Test-Path $abs)) { Write-Warning "missing: $abs"; continue }
    $t = [IO.File]::ReadAllText($abs)
    $t = $t.Replace('程序组', '分组').Replace('程序框', '分组')
    [IO.File]::WriteAllText($abs, $t, $enc)
    Write-Host "updated: $abs"
}
Write-Host "done."