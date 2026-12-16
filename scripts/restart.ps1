# Fixed closing step after every change: kill old ToolPie processes, build, then start the new build.
# Default: kill old -> build-single.ps1 -> start publish/ToolPie.exe (框架依赖单文件 → 解压缓存后拉起内层).
# Use -Inner to launch the dev build directly (faster iteration, skips single-file publish).
# Use -NoBuild to skip build-single.ps1 (reuse the existing publish output).
param(
    [switch]$Inner,
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

# 1) kill old processes FIRST: launcher 与内层共用进程名 ToolPie。
#    先杀能释放 publish\ToolPie.exe 与内层 exe 的文件锁并清掉单例互斥，
#    否则 build-single.ps1 无法重建 publish 目录。
Write-Host "[1/4] kill old ToolPie processes..."
Get-Process ToolPie -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if (-not $NoBuild) {
    Write-Host "[2/4] build-single.ps1 ..."
    & (Join-Path $root "build-single.ps1")
    if ($LASTEXITCODE -ne 0) { throw "build-single.ps1 failed" }
} else {
    Write-Host "[2/4] skip build (NoBuild)"
}

# target exe: publish single-file by default; -Inner picks the newest inner dev build
if ($Inner) {
    $exe = Get-ChildItem (Join-Path $root "src/ToolPie/bin") -Recurse -Filter ToolPie.exe |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
} else {
    $exe = Join-Path $root "publish/ToolPie.exe"
}
if (-not (Test-Path $exe)) { throw "exe not found: $exe" }
$exe = (Resolve-Path $exe).Path

Write-Host "[3/4] start: $exe"
Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe -Parent)
Write-Host "[4/4] done."