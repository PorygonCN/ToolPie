# ToolPie 冒烟测试：启动 → 热键 → 配置热加载 → 写坏保护 → 拉起应用
# 用法: powershell -ExecutionPolicy Bypass -File scripts/test-overlay.ps1
$ErrorActionPreference = 'Continue'

$Exe = if ($env:TOOLPIE_EXE) { $env:TOOLPIE_EXE } else { Join-Path $PSScriptRoot '../publish/ToolPie.exe' }
$Exe = [IO.Path]::GetFullPath($Exe)
if (-not (Test-Path $Exe)) { Write-Output "FAIL: exe not found: $Exe"; exit 1 }

$cfgDir = Join-Path $env:APPDATA 'ToolPie'
$cfgFile = Join-Path $cfgDir 'toolpie.json'
$logDir = Join-Path $env:LOCALAPPDATA 'ToolPie\logs'
$logFile = Join-Path $logDir "toolpie-$(Get-Date -Format yyyyMMdd).log"

New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
$backup = if (Test-Path $cfgFile) { Get-Content $cfgFile -Raw } else { $null }

# 测试配置：Ctrl+Alt+F12 热键、简洁画布、一个 widget
$testCfg = @{
  window = @{
    hotkey = @{ primary = 'Ctrl+Alt+F12'; backup = $null }
    canvas = @{ columns = 12; cellMinSize = 120; boundsSource = 'monitor'; paddingMode = 'center' }
    overlay = @{ acrylic = $true; acrylicTint = '#1C2635'; acrylicOpacity = 0.66; background = '#0C1320'; backgroundOpacity = 0.20; gridLineColor = '#88A7D6'; gridLineOpacity = 0.07; vignette = $true; vignetteStrength = 0.35; showGridLines = $false; animationMs = 200 }
    widget = @{ showBorder = $true; borderColor = '#7FA3D9'; borderOpacity = 0.20; borderThickness = 1; background = '#12203A'; backgroundOpacity = 0.30; glow = $true; glowColor = '#5C7FB2'; glowOpacity = 0.06; glowThickness = 3; cornerRadius = 20; boxPadding = 6; boxMargin = 6; cellSpacing = 6 }
    behavior = @{ closeOnBlankClick = $true; closeOnEscape = $true; toggleOnHotkey = $true; closeOnFocusLost = $true; closeAfterLaunch = $true; focusTargetAfterLaunch = $true; focusWaitMs = 1500; topmostOnShow = $true; fullscreenMode = 'exclusive'; trayClickAction = 'toggle' }
    config = @{ hotReload = $true; hotReloadDebounceMs = 300 }
    theme = 'dark'; windowMode = 'fullscreen'
  }
  apps = @{ apps = @(@{ id = 'notepad'; name = '记事本'; path = 'notepad.exe'; args = ''; workingDirectory = ''; runAs = $false; icon = '' }) }
  canvas = @{ widgets = @(@{ id = 'w1'; col = 0; row = 0; colSpan = 3; rowSpan = 2; apps = @('notepad') }) }
}
$testJson = $testCfg | ConvertTo-Json -Depth 10
[IO.File]::WriteAllText($cfgFile, $testJson, [Text.UTF8Encoding]::new($false))

$results = New-Object System.Collections.ArrayList
function Check($name, $ok, $detail) {
  [void]$results.Add([pscustomobject]@{ Name = $name; Ok = [bool]$ok })
  if ($ok) { Write-Output "PASS  $name  $detail" } else { Write-Output "FAIL  $name  $detail" }
}
function Get-Log { if (Test-Path $logFile) { Get-Content $logFile -Raw } else { '' } }

Get-Process ToolPie -EA SilentlyContinue | Stop-Process -Force -EA SilentlyContinue
Start-Sleep -Seconds 1
Remove-Item $logFile -Force -EA SilentlyContinue

# 自测模式：进程内部投递 WM_HOTKEY（合成按键在部分会话投递不到）
$env:TOOLPIE_SELFTEST_HOTKEY = '1'
$p = Start-Process -FilePath $Exe -PassThru
Start-Sleep -Seconds 8
$p.Refresh()
Check 'process alive after start' (-not $p.HasExited) "PID=$($p.Id)"

$log0 = Get-Log
Check 'session started' ($log0 -match 'ToolPie process start') 'session marker in log'
Check 'hotkey registered' ($log0 -match 'register hotkey .*ok=True') 'see app log'
Check 'canvas metrics computed' ($log0 -match 'canvas metrics') 'see app log'
Check 'widgets placed' ($log0 -match "placed widget 'w1'") 'widget rendered from config'
Check 'overlay created' ($log0 -match 'overlay window created') 'see app log'

# 热加载：写入带 JSONC 注释的完整配置，改变 widget 占格
$jsoncObj = $testJson | ConvertFrom-Json
$jsoncObj.canvas.widgets[0].colSpan = 4
$jsoncObj.canvas.widgets[0].rowSpan = 3
$jsonc = "// JSONC hot-reload test`n" + ($jsoncObj | ConvertTo-Json -Depth 10)
[IO.File]::WriteAllText($cfgFile, $jsonc, [Text.UTF8Encoding]::new($false))
Start-Sleep -Seconds 2
$log1 = Get-Log
Check 'config change detected' ($log1 -match 'config file changed') 'FileSystemWatcher works'
Check 'overlay hot reloaded' ($log1 -match 'reloaded from config') 'overlay rebuilt'
Check 'JSONC comment ignored' ($log1 -match "placed widget 'w1' 4x3") 'span read from commented json'

# 写坏保护：非法 JSON 不应崩溃，且拒绝热更新（保留当前有效配置，不回退默认值）
$badJson = '{ this is [ not valid json }'
[IO.File]::WriteAllText($cfgFile, $badJson, [Text.UTF8Encoding]::new($false))
Start-Sleep -Seconds 2
$p.Refresh()
Check 'survives broken config' (-not $p.HasExited) 'process still alive'
$logBad = Get-Log
Check 'broken config rejected' ($logBad -match 'config reload rejected') 'hot reload refused bad config'
Check 'bad file untouched by app' ((Get-Content $cfgFile -Raw) -eq $badJson) 'app did not overwrite/rewrite bad file'
Check 'no default fallback applied' ($logBad -notmatch 'reloaded from config.*after reject') 'previous config kept'

# 语义错误：JSON 合法但热键无效，同样拒绝
$semanticObj = $testJson | ConvertFrom-Json
$semanticObj.window.hotkey.primary = 'NotAKey'
$semanticBad = $semanticObj | ConvertTo-Json -Depth 10
[IO.File]::WriteAllText($cfgFile, $semanticBad, [Text.UTF8Encoding]::new($false))
Start-Sleep -Seconds 2
$logSem = Get-Log
Check 'semantic error rejected' (($logSem -match 'config reload rejected') -and ($logSem -match 'NotAKey')) 'invalid hotkey refused'

# 恢复配置
[IO.File]::WriteAllText($cfgFile, $testJson, [Text.UTF8Encoding]::new($false))
Start-Sleep -Seconds 2

Stop-Process -Id $p.Id -Force -EA SilentlyContinue
Get-Process ToolPie -EA SilentlyContinue | Stop-Process -Force -EA SilentlyContinue
Start-Sleep -Seconds 1
if ($backup) { [IO.File]::WriteAllText($cfgFile, $backup, [Text.UTF8Encoding]::new($false)) }

# 拉起应用自测
Get-Process notepad -EA SilentlyContinue | Stop-Process -Force -EA SilentlyContinue
Start-Sleep -Seconds 1
$res = & $Exe --selftest-launch notepad 2>&1
Start-Sleep -Seconds 2
$spawned = Get-Process notepad -EA SilentlyContinue
Check 'launch app end-to-end' ($null -ne $spawned) "notepad started ($($res -join ' '))"
Get-Process notepad -EA SilentlyContinue | Stop-Process -Force -EA SilentlyContinue

Write-Output ''
Write-Output '---- recent log ----'
Get-Content $logFile -Tail 12 -EA SilentlyContinue | ForEach-Object { Write-Output "  $_" }
$failed = @($results | Where-Object { -not $_.Ok }).Count
Write-Output ''
if ($failed -eq 0) { Write-Output '=== ALL PASSED ==='; exit 0 }
Write-Output "=== FAILED: $failed ==="; exit 1
