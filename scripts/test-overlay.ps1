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

$Exe = "e:\ToolPie\src\ToolPie\bin\Release\net9.0-windows10.0.19041.0\win-x64\ToolPie.exe"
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

$p = Start-Process $Exe -PassThru
Start-Sleep -Seconds 6
$p.Refresh()
Check "process alive after start" (-not $p.HasExited) "PID=$($p.Id)"

$hWnd = [T]::FindOverlay($p.Id)
Check "overlay hwnd found" ($hWnd -ne [IntPtr]::Zero) ("hwnd=0x{0:X}" -f [int64]$hWnd)

if ($hWnd -ne [IntPtr]::Zero) {
  Check "hidden at startup" (-not [T]::IsWindowVisible($hWnd)) "expected hidden"

  [T]::SendCombo()
  Start-Sleep -Milliseconds 1500
  $vis1 = [T]::IsWindowVisible($hWnd)
  Check "overlay visible after hotkey" $vis1 "IsWindowVisible=$vis1"

  Check "apps.json generated" (Test-Path (Join-Path $cfgDir "apps.json")) "default app library written"
  Check "canvas.json generated" (Test-Path (Join-Path $cfgDir "canvas.json")) "default layout written"

  $appsJson = Get-Content (Join-Path $cfgDir "apps.json") -Raw -EA SilentlyContinue
  Check "apps.json has entries" ($appsJson -match "notepad") "contains default entries"

  $log0 = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { "" }
  Check "hotkey registered" ($log0 -match "register hotkey .*ok=True") "see app log"
  Check "canvas metrics computed" ($log0 -match "canvas metrics") "see app log"
  Check "grid is 12 columns x 6 rows x 160" ($log0 -match "columns=12 rows=6 cell=160") "1920/12=160, 1080/160=6"
  Check "vertical padding applied" ($log0 -match "pad=\(0,60\)") "1080-6*160=120 split top/bottom"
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

  [T]::SendCombo()
  Start-Sleep -Milliseconds 900
  $vis2 = [T]::IsWindowVisible($hWnd)
  Check "hidden after second hotkey" (-not $vis2) "IsWindowVisible=$vis2"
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

# ---- 恢复后依然能被热键唤起 ----
[System.IO.File]::WriteAllText($windowFile, $testJson)
Start-Sleep -Milliseconds 1200
[T]::SendCombo()
Start-Sleep -Milliseconds 900
$vis3 = [T]::IsWindowVisible($hWnd)
Check "still works after recovery" $vis3 "IsWindowVisible=$vis3"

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
