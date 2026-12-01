param([switch]$NoBuild)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

if (-not $NoBuild) {
    # 1) 正常发布 ToolPie（框架依赖，稳定版）
    Write-Host "[1/4] publish ToolPie..."
    Push-Location (Join-Path $root "src/ToolPie")
    dotnet publish -c Release -o (Join-Path $root "build/payload") -v q --nologo | Out-Null
    Pop-Location
    if ($LASTEXITCODE -ne 0) { throw "ToolPie publish failed" }
}

# 2) 压缩 payload（排除 pdb；保留隐藏符号链接指向的实体 DLL 已物理在 lib/）
Write-Host "[2/4] zip payload..."
$payloadDir = Join-Path $root "build/payload"
$zip = Join-Path $root "src/Bootstrap/payload.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $payloadDir "*") -DestinationPath $zip -CompressionLevel Optimal -Force

# 3) 发布 Bootstrap 到唯一交付目录 publish/（内嵌 payload.zip，自包含单文件）
Write-Host "[3/4] publish bootstrap..."
$publishDir = Join-Path $root "publish"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
Push-Location (Join-Path $root "src/Bootstrap")
dotnet publish -c Release -o $publishDir -v q --nologo | Out-Null
Pop-Location
if ($LASTEXITCODE -ne 0) { throw "Bootstrap publish failed" }

# 4) 完成：publish/ 中只应有一个 ToolPie.exe
Write-Host "[4/4] done."
$exe = Join-Path $publishDir "ToolPie.exe"
Write-Host "single exe: $exe  ($([math]::Round((Get-Item $exe).Length/1MB,1)) MB)"
Write-Host "files in publish/: $((Get-ChildItem $publishDir -Recurse -File).Count)"
