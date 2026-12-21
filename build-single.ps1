# 发布唯一交付：dist\ToolPie-<rid>[-portable].exe —— 框架依赖启动器（~0.3MB）内嵌压缩的 ToolPie 目录。
# 启动时解压到 <数据根>\app\<payload哈希> 再拉起内层（按哈希缓存，同产物只解压一次）。
# 体积构成：37MB 内层压成 zip（~11MB）＋启动器 ~0.3MB ⇒ 最终 ~10.5MB 单 exe。
# 需系统安装 .NET 9 桌面运行时 + Windows App SDK 1.8（不打包运行时，体积最小）；
# 对比过自包含（内嵌 .NET + WinAppSDK，124–157MB）体积得不偿失，已砍。
#
# 参数：
#   -Rid      目标架构：win-x64 / win-x86 / win-arm64（默认 win-x64）
#   -Portable 绿色便携版：注入 PORTABLE 常量，程序/解压缓存/配置文件全部落在 exe 所在文件夹；
#             常规版（缺省）数据走用户 %APPDATA%/%LOCALAPPDATA%（MSI 安装版即此形态）
#   -NoBuild  跳过 ToolPie 发布，直接用上次生成的 payload.zip（仅调试用）
#
# 产物：
#   dist\ToolPie-<rid>[-portable].exe      —— 唯一交付件（GitHub Release 每个架构/形态一个资产、
#                                              本机每次构建覆盖同坐标名，restart.ps1 用它启动）
param(
    [switch]$NoBuild,
    [string]$Rid = "win-x64",
    [switch]$Portable
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$outName = if ($Portable) { "ToolPie-$Rid-portable.exe" } else { "ToolPie-$Rid.exe" }
$tpFlag = if ($Portable) { "-p:ToolPiePortable=true" } else { "-p:ToolPiePortable=false" }
$payloadDir = Join-Path $root "build/payload"
# Launcher 单文件先发到中间目录，再复制为 dist 的坐标名交付件（发布目录本身不落磁盘）：
$launcherOut = Join-Path $root "build/launcher"

if (-not $NoBuild) {
    # 1) 发布 ToolPie（目录形态），作为内嵌 payload
    Write-Host "[1/4] publish ToolPie (Rid=$Rid, framework-dependent, portable=$([bool]$Portable))..."
    # dotnet publish 不会清空输出目录：先整体删除，避免上一次（如其他架构）残留文件混进 zip 撑大体量
    if (Test-Path $payloadDir) { Remove-Item $payloadDir -Recurse -Force }
    Push-Location (Join-Path $root "src/ToolPie")
    dotnet publish -c Release -r $Rid --self-contained false $tpFlag -o $payloadDir -v q --nologo | Out-Null
    Pop-Location
    if ($LASTEXITCODE -ne 0) { throw "ToolPie publish failed" }
}

# 2) 压缩 payload → src/Launcher/payload.zip
Write-Host "[2/4] zip payload..."
$zip = Join-Path $root "src/Launcher/payload.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $payloadDir "*") -DestinationPath $zip -CompressionLevel Optimal -Force

# 3) 发布 Launcher（框架依赖单文件，内嵌 payload.zip）到中间目录
Write-Host "[3/4] publish launcher (Rid=$Rid, framework-dependent, single-file, portable=$([bool]$Portable))..."
if (Test-Path $launcherOut) { Remove-Item $launcherOut -Recurse -Force }
Push-Location (Join-Path $root "src/Launcher")
dotnet publish -c Release -r $Rid --self-contained false $tpFlag -o $launcherOut -v q --nologo | Out-Null
Pop-Location
if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed" }
$exe = Join-Path $launcherOut "ToolPie.exe"
if (-not (Test-Path $exe)) { throw "ToolPie.exe not published" }

# 4) 带坐标名落到 dist/（Release 每个架构一个资产；restart.ps1 也用它启动）
Write-Host "[4/4] done."
$distDir = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
Copy-Item $exe (Join-Path $distDir $outName) -Force
Write-Host "single exe: $outName  ($([math]::Round((Get-Item $exe).Length/1MB,1)) MB)"
Write-Host "in dist/: $outName ($([math]::Round((Get-Item (Join-Path $distDir $outName)).Length/1MB,1)) MB)"