$ErrorActionPreference = "Stop"
$today = Get-Date -Format "yyyyMMdd"
$log = Join-Path $env:LOCALAPPDATA "ToolPie\logs\toolpie-$today.log"
$icons = Join-Path $env:LOCALAPPDATA "ToolPie\icons"

Get-Process ToolPie -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
if (Test-Path $icons) { Remove-Item -Recurse -Force $icons }
$startLine = (Get-Content $log | Measure-Object -Line).Lines

$t0 = Get-Date
$p = Start-Process 'E:\ToolPie\publish\ToolPie.exe' -PassThru
Start-Sleep -Seconds 7   # 预热 + 首渲染 + 延迟换图

# 第二次实例触发 Show（面板可见）
$p2 = Start-Process 'E:\ToolPie\publish\ToolPie.exe' -PassThru
Start-Sleep -Seconds 4

Write-Host "=== icon-related log lines (cold) ==="
Get-Content $log | Select-Object -Skip $startLine |
    Select-String "icon cached|fast-miss|late-load swap|extract failed|shell item icon failed|Show\(\) done" |
    ForEach-Object { $_.Line.Trim() }