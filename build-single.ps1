# 发布唯一交付：publish\ToolPie.exe —— 框架依赖启动器（~0.3MB）内嵌压缩的 ToolPie 目录。
# 启动时解压到 %LOCALAPPDATA%\ToolPie\app\<payload哈希> 再拉起内层（按哈希缓存，同产物只解压一次）。
# 默认形态体积：37MB 内层压成 zip（~11MB）＋启动器 ~0.3MB ⇒ 最终 ~11MB 单 exe。
#
# 参数：
#   -Rid           目标架构：win-x64 / win-x86 / win-arm64（默认 win-x64）
#   -SelfContained 自包含发布：内嵌 .NET 运行时不依赖系统安装；同时设 WindowsAppSDKSelfContained，
#                  把 Windows App SDK 运行时也内嵌（否则只省 .NET 还得装 WinAppSDK）
#   -NoBuild       跳过 ToolPie 发布，直接用上次生成的 payload.zip（仅调试用）
#
# 产物：
#   publish\ToolPie.exe                —— 本机最近一次构建出的变体（restart.ps1 用它启动）
#   dist\ToolPie-<rid>[-sc].exe        —— 带上坐标名的交付件（GitHub Release 每个变体一个资产）
param(
    [switch]$NoBuild,
    [string]$Rid = "win-x64",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

$sc = if ($SelfContained) { "true" } else { "false" }
$suffix = if ($SelfContained) { "-sc" } else { "" }
$outName = "ToolPie-$Rid$suffix.exe"

if (-not $NoBuild) {
    # 1) 发布 ToolPie（目录形态），作为内嵌 payload
    Write-Host "[1/4] publish ToolPie (Rid=$Rid, SelfContained=$sc)..."
    $payloadDir = Join-Path $root "build/payload"
    # dotnet publish 不会清空输出目录：先整体删除，避免上一坐标（如自包含）遗留文件混进 zip 撑大体量
    if (Test-Path $payloadDir) { Remove-Item $payloadDir -Recurse -Force }
    Push-Location (Join-Path $root "src/ToolPie")
    dotnet publish -c Release -r $Rid --self-contained $sc -p:WindowsAppSDKSelfContained=$sc -o $payloadDir -v q --nologo | Out-Null
    Pop-Location
    if ($LASTEXITCODE -ne 0) { throw "ToolPie publish failed" }
}

# 2) 压缩 payload → src/Launcher/payload.zip
Write-Host "[2/4] zip payload..."
$zip = Join-Path $root "src/Launcher/payload.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $payloadDir "*") -DestinationPath $zip -CompressionLevel Optimal -Force

# 3) 发布 Launcher（单文件，内嵌 payload.zip）到唯一交付目录 publish/
Write-Host "[3/4] publish launcher (Rid=$Rid, SelfContained=$sc, single-file)..."
$publishDir = Join-Path $root "publish"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
Push-Location (Join-Path $root "src/Launcher")
dotnet publish -c Release -r $Rid --self-contained $sc -p:WindowsAppSDKSelfContained=$sc -o $publishDir -v q --nologo | Out-Null
Pop-Location
if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed" }
$exe = Join-Path $publishDir "ToolPie.exe"
if (-not (Test-Path $exe)) { throw "ToolPie.exe not published" }

# 4) 带坐标名复制到 dist/（Release 每个变体一个资产）；restart.ps1 仍用 publish\ToolPie.exe
Write-Host "[4/4] done."
$distDir = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
Copy-Item $exe (Join-Path $distDir $outName) -Force
Write-Host "single exe: $outName  ($([math]::Round((Get-Item $exe).Length/1MB,1)) MB)"
Write-Host "files in publish/: $((Get-ChildItem $publishDir -Recurse -File).Count)"