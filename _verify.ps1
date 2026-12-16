$ErrorActionPreference = "Stop"
$today = Get-Date -Format "yyyyMMdd"
$log = Join-Path $env:LOCALAPPDATA "ToolPie\logs\toolpie-$today.log"
$icons = Join-Path $env:LOCALAPPDATA "ToolPie\icons"
$cfg = Join-Path $env:APPDATA 'ToolPie\toolpie.json'
$bak = Join-Path $env:APPDATA 'ToolPie\toolpie.json.bak'
Copy-Item $cfg $bak -Force

# ---- 冷图标链路（清缓存） ----
Get-Process ToolPie -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800
if (Test-Path $icons) { Remove-Item -Recurse -Force $icons }
$startLine = (Get-Content $log | Measure-Object -Line).Lines
Start-Process 'E:\ToolPie\publish\ToolPie.exe'
Start-Sleep -Seconds 7
Start-Process 'E:\ToolPie\publish\ToolPie.exe'; Start-Sleep -Seconds 4
Write-Host "=== [A] icon cold: cached / swap / errors / degrade ==="
Get-Content $log | Select-Object -Skip $startLine |
    Select-String "icon cached|late-load swap|extract failed|shell item icon failed|ImageFailed|fast-path decode failed|retry exhausted|invalid" |
    ForEach-Object { $_.Line.Trim() }
$cached = (Get-Content $log | Select-Object -Skip $startLine | Select-String "icon cached").Count
$swaps  = (Get-Content $log | Select-Object -Skip $startLine | Select-String "late-load swap").Count
Write-Host "cached=$cached swaps=$swaps"
$first = "cfg first apps: " + ((Get-Content $cfg -Raw | ConvertFrom-Json).Apps.Apps[0].Path)
Write-Host $first

# ---- 毛玻璃探针：开→关（基线应为 true） ----
$startLine = (Get-Content $log | Measure-Object -Line).Lines
$c = (Get-Content $cfg -Raw).Replace('"Acrylic": true', '"Acrylic": false')
[System.IO.File]::WriteAllText($cfg, $c); Start-Sleep -Seconds 2
Start-Process 'E:\ToolPie\publish\ToolPie.exe'; Start-Sleep -Seconds 3
Write-Host "`n=== [B] acrylic on->off probe ==="
Get-Content $log | Select-Object -Skip $startLine |
    Select-String "backdrop applied|config reloaded|overlay reloaded" | Select-Object -Last 4 | ForEach-Object { $_.Line.Trim() }

# ---- 毛玻璃探针：关→开 ----
$startLine = (Get-Content $log | Measure-Object -Line).Lines
$c = (Get-Content $cfg -Raw).Replace('"Acrylic": false', '"Acrylic": true')
[System.IO.File]::WriteAllText($cfg, $c); Start-Sleep -Seconds 2
Start-Process 'E:\ToolPie\publish\ToolPie.exe'; Start-Sleep -Seconds 3
Write-Host "`n=== [C] acrylic off->on probe ==="
Get-Content $log | Select-Object -Skip $startLine |
    Select-String "backdrop applied|config reloaded|overlay reloaded" | Select-Object -Last 4 | ForEach-Object { $_.Line.Trim() }

# ---- 恢复 ----
Copy-Item $bak $cfg -Force; Remove-Item $bak -Force
Start-Sleep -Seconds 2
Write-Host "`n=== [D] restored ==="
"Acrylic = " + (Get-Content $cfg -Raw | ConvertFrom-Json).Window.Overlay.Acrylic