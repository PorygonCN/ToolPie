# 发布唯一交付：publish\ToolPie.exe —— 框架依赖启动器（~0.3MB）内嵌压缩的 ToolPie 目录。
# 启动时解压到 %LOCALAPPDATA%\ToolPie\app\<payload哈希> 再拉起内层（按哈希缓存，同产物只解压一次）。
# 体积构成：37MB 内层压成 zip（~11MB）＋启动器 ~0.3MB ⇒ 最终 ~11MB 单 exe。
# 需系统安装 .NET 9 桌面运行时 + Windows App SDK 1.8。
param([switch]$NoBuild)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

if (-not $NoBuild) {
    # 1) 发布框架依赖的 ToolPie（目录形态），作为内嵌 payload
    Write-Host "[1/4] publish ToolPie (framework-dependent folder)..."
    Push-Location (Join-Path $root "src/ToolPie")
    dotnet publish -c Release -r win-x64 --self-contained false -o (Join-Path $root "build/payload") -v q --nologo | Out-Null
    Pop-Location
    if ($LASTEXITCODE -ne 0) { throw "ToolPie publish failed" }
}

# 2) 压缩 payload → src/Launcher/payload.zip
Write-Host "[2/4] zip payload..."
$payloadDir = Join-Path $root "build/payload"
$zip = Join-Path $root "src/Launcher/payload.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $payloadDir "*") -DestinationPath $zip -CompressionLevel Optimal -Force

# 3) 发布 Launcher（框架依赖单文件，内嵌 payload.zip）到唯一交付目录 publish/
Write-Host "[3/4] publish launcher (framework-dependent single-file)..."
$publishDir = Join-Path $root "publish"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
Push-Location (Join-Path $root "src/Launcher")
dotnet publish -c Release -o $publishDir -v q --nologo | Out-Null
Pop-Location
if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed" }

# 4) 完成：publish/ 中应只有一个 ToolPie.exe
Write-Host "[4/4] done."
$exe = Join-Path $publishDir "ToolPie.exe"
if (-not (Test-Path $exe)) { throw "ToolPie.exe not published" }
Write-Host "single exe: $exe  ($([math]::Round((Get-Item $exe).Length/1MB,1)) MB)"
Write-Host "files in publish/: $((Get-ChildItem $publishDir -Recurse -File).Count)"