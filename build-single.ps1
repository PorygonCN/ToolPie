# 发布唯一交付：publish\ToolPie.exe —— 框架依赖单文件（需系统安装 .NET 9 桌面运行时 + Windows App SDK 1.8）。
# 不再走 Bootstrap 启动器 / 内嵌 payload.zip：单进程直启，启动更快、结构更简。
# publish/ = ToolPie.exe + WinUI XAML 资源旁件（.xbf/.pri，约 3KB，必须与 exe 同目录）。
param([switch]$NoBuild)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

if (-not $NoBuild) {
    # 1) 框架依赖单文件发布（WinUI XAML 资源 .pri/.xbf 由 ToolPie.csproj 的 CopyWinUIPriToPublish 补拷）
    Write-Host "[1/3] publish ToolPie (framework-dependent single-file)..."
    Push-Location (Join-Path $root "src/ToolPie")
    dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o (Join-Path $root "publish") -v q --nologo
    Pop-Location
    if ($LASTEXITCODE -ne 0) { throw "ToolPie publish failed" }
}

# 2) 校验交付
Write-Host "[2/3] verify publish output..."
$publishDir = Join-Path $root "publish"
$exe = Join-Path $publishDir "ToolPie.exe"
if (-not (Test-Path $exe)) { throw "ToolPie.exe not published" }
$res = Get-ChildItem $publishDir -Recurse -File | Where-Object { $_.Name -like "*.xbf" -or $_.Name -like "*.pri" }

# 3) 完成
Write-Host "[3/3] done."
Write-Host "exe: $exe  ($([math]::Round((Get-Item $exe).Length/1MB,1)) MB)"
Write-Host "WinUI resources (must stay beside the exe):"
$res | ForEach-Object { "  - {0}  ({1:N1} KB)" -f $_.FullName.Replace($publishDir + '\', ''), ($_.Length/1KB) }