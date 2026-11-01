Write-Output "=== ToolPie S1/S2 smoke test ==="
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms

Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class T {
  public delegate bool EnumCb(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumCb cb, IntPtr l);
  [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);

  [StructLayout(LayoutKind.Sequential)]
  public struct RECT { public int L; public int T; public int R; public int B; public int W() { return R - L; } public int H() { return B - T; } }

  public static List<IntPtr> Found = new List<IntPtr>();
  public static int TargetPid = 0;
  public static bool Cb(IntPtr h, IntPtr l) {
    int pid;
    GetWindowThreadProcessId(h, out pid);
    if (pid == TargetPid) {
      StringBuilder sb = new StringBuilder(256);
      GetClassName(h, sb, 256);
      if (sb.ToString() == "WinUIDesktopWin32WindowClass") Found.Add(h);
    }
    return true;
  }
  public static IntPtr FindOverlay(int pid) {
    TargetPid = pid;
    Found.Clear();
    EnumWindows(Cb, IntPtr.Zero);
    if (Found.Count > 0) return Found[0];
    return IntPtr.Zero;
  }
  public static void SendCombo() {
    keybd_event(0x11, 0, 0, IntPtr.Zero);
    keybd_event(0x12, 0, 0, IntPtr.Zero);
    keybd_event(0x7B, 0, 0, IntPtr.Zero);
    keybd_event(0x7B, 0, 2, IntPtr.Zero);
    keybd_event(0x12, 0, 2, IntPtr.Zero);
    keybd_event(0x11, 0, 2, IntPtr.Zero);
  }
}
'@

$Exe = $env:TOOLPIE_EXE   # 可用环境变量指向被测产物（如发布目录）
if (-not $Exe) { $Exe = "e:\ToolPie\src\ToolPie\bin\Release\net9.0-windows10.0.19041.0\win-x64\ToolPie.exe" }
if (-not (Test-Path $Exe)) { Write-Output "FAIL: exe not found: $Exe"; exit 1 }

$cfgDir = Join-Path $env:APPDATA "ToolPie"
$logPath = Join-Path $env:LOCALAPPDATA "ToolPie\debug.log"
if (Test-Path $logPath) { Remove-Item $logPath -Force -EA SilentlyContinue }

New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
Remove-Item (Join-Path $cfgDir "apps.json") -Force -EA SilentlyContinue
Remove-Item (Join-Path $cfgDir "canvas.json") -Force -EA SilentlyContinue

$windowFile = Join-Path $cfgDir "window.json"
$backup = if (Test-Path $windowFile) { Get-Content $windowFile -Raw } else { $null }

$testJson = @{
  hotkey = @{ primary = "Ctrl+Alt+F12"; backup = $null }
  canvas = @{ columns = 12; cellMinSize = 120; boundsSource = "monitor"; paddingMode = "center" }
  overlay = @{ acrylic = $true; acrylicTint = "#1E1E1E"; acrylicOpacity = 0.85; cornerRadius = 8; showGridLines = $false; animationMs = 150 }
  behavior = @{ closeOnBlankClick = $true; closeOnEscape = $true; toggleOnHotkey = $true; closeOnFocusLost = $false; closeAfterLaunch = $true; focusTargetAfterLaunch = $true; focusWaitMs = 1500; trayClickAction = "toggle"; trayToggleFollowsHotkeySetting = $true }
  config = @{ hotReload = $true; hotReloadDebounceMs = 300; keepBackup = $true }
  startWithWindows = $false
} | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText($windowFile, $testJson)

$results = New-Object System.Collections.ArrayList
function Check($name, $ok, $detail) {
  [void]$results.Add([pscustomobject]@{ Name = $name; Ok = [bool]$ok; Detail = $detail })
  if ($ok) { Write-Output "PASS  $name  $detail" }
  else { Write-Output ("FAIL  {0}  {1}" -f $name, $detail) }
}

Get-Process ToolPie -EA SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force }
Start-Sleep -Seconds 1

# 自测模式：由进程内部投递 WM_HOTKEY（合成按键在部分会话里投递不到，已用独立探针验证过）
$env:TOOLPIE_SELFTEST_HOTKEY = "1"

$p = Start-Process $Exe -PassThru
Start-Sleep -Milliseconds 1000          # 此刻应仍未显示（首次投递在 1.5s）
$p.Refresh()
Check "process alive after start" (-not $p.HasExited) "PID=$($p.Id)"

$hWnd = [T]::FindOverlay($p.Id)
Check "overlay hwnd found" ($hWnd -ne [IntPtr]::Zero) ("hwnd=0x{0:X}" -f [int64]$hWnd)

if ($hWnd -ne [IntPtr]::Zero) {
  Check "hidden at startup" (-not [T]::IsWindowVisible($hWnd)) "expected hidden"

  Start-Sleep -Milliseconds 3000        # 等第一次投递（1.5s）完成
  $vis1 = [T]::IsWindowVisible($hWnd)
  Check "overlay visible after hotkey" $vis1 "IsWindowVisible=$vis1"

  Check "apps.json generated" (Test-Path (Join-Path $cfgDir "apps.json")) "default app library written"
  Check "canvas.json generated" (Test-Path (Join-Path $cfgDir "canvas.json")) "default layout written"

  $appsJson = Get-Content (Join-Path $cfgDir "apps.json") -Raw -EA SilentlyContinue
  Check "apps.json has entries" ($appsJson -match "notepad") "contains default entries"

  $log0 = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { "" }
  Check "hotkey registered" ($log0 -match "register hotkey .*ok=True") "see app log"
  Check "canvas metrics computed" ($log0 -match "canvas metrics") "see app log"
  # 与分辨率无关：抓最后一次度量，按同一套算法（向下取整 + 余量均分）反算验证
  # 取最后一次度量那一行，逐段字符串解析（不用正则，避免形状差异带来的假阴性）
  $mLine = Get-Content $logPath | Where-Object { $_ -like "*canvas metrics:*" } | Select-Object -Last 1
  if (-not $mLine) {
    Check "grid math self-consistent" $false "no metrics line in log"
    Check "leftover becomes inner padding" $false "no metrics line in log"
  } else {
    $kv = @{}
    foreach ($seg in (($mLine -replace '^.*canvas metrics:\s*', '') -split '\s+')) {
      $pair = $seg -split '=', 2
      if ($pair.Count -eq 2) { $kv[$pair[0]] = $pair[1] }
    }
    $av = $kv['avail'] -split 'x'
    $aw = [double]$av[0]; $ah = [double]$av[1]
    $pad = $kv['pad'].Trim('(', ')') -split ','
    $aCols = [int]$kv['columns']; $aRows = [int]$kv['rows']; $aCell = [double]$kv['cell']
    $aPadT = [double]$pad[1]

    $eCell = [Math]::Floor($aw / 12)              # 列数由配置 =12
    $eRows = [Math]::Floor($ah / $eCell)
    $ePadT = ($ah - $eRows * $eCell) / 2          # 余量上半
    $okMath = ($aCols -eq 12) -and ([Math]::Abs($aCell - $eCell) -lt 0.6) -and ($aRows -eq $eRows) -and ($aCell -ge 120)
    Check "grid math self-consistent" $okMath ("avail {0}x{1} → {2} cols, cell {3}, rows {4} (min 120)" -f $aw, $ah, $aCols, $aCell, $aRows)

    $okPad = ([Math]::Abs($aPadT - $ePadT) -lt 1.5) -and ([Math]::Abs(($ah - ($aPadT * 2 + $aRows * $aCell))) -lt 2)
    Check "leftover becomes inner padding" $okPad ("{0} - {1}x{2} = {3} → pad top/bottom {4}" -f $ah, $aRows, $aCell, ($ah - $aRows * $aCell), $aPadT)
  }
  Check "widgets placed" ($log0 -match "placed widget") "widgets rendered from canvas.json"

  $r = New-Object T+RECT
  [void][T]::GetClientRect($hWnd, [ref]$r)
  $sw = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width
  $sh = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height
  $ok = ([Math]::Abs($r.W() - $sw) -le 2) -and ([Math]::Abs($r.H() - $sh) -le 2)
  Check "overlay client area fills screen" $ok ("client {0}x{1} screen {2}x{3}" -f $r.W(), $r.H(), $sw, $sh)

  $ex = [int64][T]::GetWindowLongPtr($hWnd, -20)
  Check "topmost style set" (($ex -band 8) -ne 0) ("WS_EX=0x{0:X}" -f $ex)
  Check "toolwindow style set" (($ex -band 0x80) -ne 0) ("hasToolWindow={0}" -f (($ex -band 0x80) -ne 0))

  Start-Sleep -Milliseconds 4000        # 等第二次投递（toggle → 隐藏）
  $vis2 = [T]::IsWindowVisible($hWnd)
  Check "hidden after second hotkey" (-not $vis2) "IsWindowVisible=$vis2"

  $logS = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { "" }
  Check "hotkey path: show logged" ($logS -match "selftest hotkey: after show visible=True") "in-process WM_HOTKEY handled"
  Check "hotkey path: toggle logged" ($logS -match "selftest hotkey: after toggle visible=False") "toggle closes overlay"
}

# ---- JSONC 注释 + 热加载：写入带注释、小写键、改尺寸的配置 ----
$canvasFile = Join-Path $cfgDir "canvas.json"
$jsonc = @'
// this comment must be ignored (JSONC test)
{
  "Widgets": [
    { "Id": "w1", "Type": "launcher", "Col": 0, "Row": 0, "ColSpan": 3, "RowSpan": 2, "Apps": [ "notepad", "calc" ] }
  ]
}
'@
[System.IO.File]::WriteAllText($canvasFile, $jsonc)
Start-Sleep -Milliseconds 1500

$log1 = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { "" }
Check "config change detected" ($log1 -match "config file changed") "FileSystemWatcher works"
Check "overlay hot reloaded" ($log1 -match "overlay reloaded from config") "overlay rebuilt from json"
Check "JSONC comment ignored" ($log1 -match "placed widget 'w1' 3x2") "span read from commented json"

# ---- 写坏保护：塞一段非法 JSON，程序不能崩、不能白屏 ----
[System.IO.File]::WriteAllText($windowFile, "{ this is [ not valid json }")
Start-Sleep -Milliseconds 1200
$p.Refresh()
Check "survives broken config" (-not $p.HasExited) "process still alive"
Check "broken config backed up" (Test-Path "$windowFile.bad") "bad file preserved"

# ---- 恢复后依然存活且热键重新注册成功 ----
[System.IO.File]::WriteAllText($windowFile, $testJson)
Start-Sleep -Milliseconds 1500
$logR = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { "" }
Check "recovers and re-registers hotkey" ($logR -match "re-registered on message thread to 'Ctrl\+Alt\+F12' ok=True") "hotkey restored after broken config"

Stop-Process -Id $p.Id -Force -EA SilentlyContinue
Start-Sleep -Seconds 1
if ($backup) { [System.IO.File]::WriteAllText($windowFile, $backup) }

# ---- 拉起应用自测（click-to-launch 的底层链路） ----
$capsFile = Join-Path $cfgDir "canvas.json"
$appsFile = Join-Path $cfgDir "apps.json"
Get-Process notepad -EA SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force }
Start-Sleep -Seconds 1
$res = & $Exe --selftest-launch 2>&1
Start-Sleep -Seconds 2
$spawned = Get-Process notepad -EA SilentlyContinue
Check "launch app end-to-end" ($null -ne $spawned) "default app started via launcher ($($spawned.Count) process)"
Get-Process notepad -EA SilentlyContinue | ForEach-Object { Stop-Process -Id $_.Id -Force -EA SilentlyContinue }

Write-Output ""
Write-Output "---- app log ----"
if (Test-Path $logPath) { Get-Content $logPath -Tail 20 | ForEach-Object { Write-Output "  $_" } }

$failed = @($results | Where-Object { -not $_.Ok }).Count
Write-Output ""
if ($failed -eq 0) { Write-Output "=== ALL PASSED ==="; exit 0 }
Write-Output "=== FAILED: $failed ==="; exit 1
