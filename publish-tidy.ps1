param([string]$PublishDir = (Join-Path $PSScriptRoot "publish"))

# 发布后整理：DLL 物理归到 lib/，根目录留隐藏符号链接（运行时照常从根目录加载），
# pdb 归到 symbols/。符号链接的 Hidden 属性不影响 lib/ 里的实际文件。
$ErrorActionPreference = "Stop"
if (-not (Test-Path $PublishDir)) { Write-Host "publish dir not found: $PublishDir"; exit 1 }

$linkCount = 0
New-Item (Join-Path $PublishDir "lib") -ItemType Directory -Force | Out-Null

Get-ChildItem $PublishDir -File -Filter "*.dll" -Force | Where-Object {
    ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0
} | ForEach-Object {
    $root = $_.FullName
    $dest = Join-Path $PublishDir "lib\$($_.Name)"
    [IO.File]::Copy($root, $dest, $true)
    Remove-Item $root -Force
    New-Item -ItemType SymbolicLink -Path $root -Target $dest | Out-Null
    # Hidden+System：连"显示隐藏文件"也不列出，需显式开启"显示受保护的系统文件"才可见
    (Get-Item $root -Force).Attributes = (Get-Item $root -Force).Attributes -bor [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::System
    $linkCount++
}

$symDir = Join-Path $PublishDir "symbols"
New-Item $symDir -ItemType Directory -Force | Out-Null
Get-ChildItem $PublishDir -File -Filter "*.pdb" -Force | ForEach-Object {
    Move-Item $_.FullName (Join-Path $symDir $_.Name) -Force
}

Write-Host "publish-tidy: $linkCount dlls -> lib/ (hidden symlinks in root), pdb -> symbols/"
