#release
<#
.SYNOPSIS
    ToolPie 语义化版本升级：同步 src/ToolPie 与 src/Launcher 两个 csproj 的 <Version>，
    跑质量门（Release 0 警告 + 单元测试），并按 SemVer 打 git tag（vX.Y.Z，annotated）。

    SemVer 策略（0.x 阶段）：
      -Patch  : 0.9.22 -> 0.9.23   缺陷修复 / 细节打磨
      -Minor  : 0.9.22 -> 0.10.0   新功能 / 体验增强
      -Major  : 0.9.22 -> 1.0.0    破坏性变更 / 1.0 稳定版
    版本永远双 csproj 同值；发布必须打 tag（本脚本一步完成，杜绝忘打）。

    canonical release flow:
      pwsh scripts/bump-version.ps1 -Minor -Commit -Tag -Push
#>
[CmdletBinding()]
param(
    [switch]$Major,
    [switch]$Minor,
    [switch]$Patch,
    [string]$Version,          # 显式版本，如 "0.10.0"（需符合 ^\d+\.\d+\.\d+$）
    [switch]$SkipBuild,        # 跳过构建与测试质量门（不推荐）
    [switch]$Commit,           # git commit 版本号变更
    [switch]$Tag,              # 打 annotated tag v<版本>
    [switch]$Push,             # push 提交与 tag 到 origin
    [switch]$DryRun            # 只算版本不动文件/不提交/不打 tag
)

$ErrorActionPreference = 'Stop'

if ($DryRun) { Write-Host "[dry-run] 仅预演，不修改任何文件/不提交/不打 tag" -ForegroundColor DarkYellow }

$root = Split-Path -Parent $PSScriptRoot
$fileA = Join-Path $root 'src\ToolPie\ToolPie.csproj'
$fileB = Join-Path $root 'src\Launcher\Launcher.csproj'
foreach ($f in @($fileA, $fileB)) { if (!(Test-Path $f)) { throw "missing: $f" } }

function Read-CsprojVersion([string]$file) {
    $m = Select-String -Path $file -Pattern '<Version>([^<]+)</Version>' | Select-Object -First 1
    if ($null -eq $m) { throw "no <Version> in $file" }
    return $m.Matches[0].Groups[1].Value
}

$current = Read-CsprojVersion $fileA
$curBase = ($current -replace '[-+].*$', '')
if ($curBase -notmatch '^\d+\.\d+\.\d+$') { throw "current version not SemVer: $current" }
# 不用 [version]：它按 Major.Minor.Build.Revision 四段解析，会吞掉第三段（Patch）。拆字符串最稳。
$maj = [int](($curBase -split '\.')[0])
$min = [int](($curBase -split '\.')[1])
$pat = [int](($curBase -split '\.')[2])

$modeCount = @($Major, $Minor, $Patch).Where({ $_ }).Count + $(if ($Version) { 1 } else { 0 })
if ($modeCount -ne 1) { throw 'exactly one of -Major / -Minor / -Patch / -Version required' }

if ($Version) {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "version must be MAJOR.MINOR.PATCH, got: $Version" }
    $next = $Version
} elseif ($Major) {
    $next = "$($maj + 1).0.0"
} elseif ($Minor) {
    $next = "$maj.$($min + 1).0"
} else {
    $next = "$maj.$min.$($pat + 1)"
}

if ($next -eq $current) { throw "version unchanged ($current); pick a different bump or explicit -Version" }
$tagName = "v$next"

Write-Host "current:  $current"
Write-Host "next:     $next"
Write-Host "tag:      $tagName"

if (git rev-parse -q --verify "refs/tags/$tagName") { throw "tag already exists: $tagName" }
if ($DryRun) { exit 0 }

# ---- 质量门 ----
if (-not $SkipBuild) {
    Write-Host "`n[build] dotnet build src\ToolPie -c Release ..." -ForegroundColor Cyan
    $out = dotnet build (Join-Path $root 'src\ToolPie') -c Release --nologo -v m 2>&1
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
    $bad = $out | Select-String 'warning|警告' | Where-Object { $_ -notmatch '^\s*0 (个警告|warnings)' }
    if ($bad) { throw "build produced warnings:`n" + ($bad | Select-Object -First 5) }

    Write-Host "[build] dotnet build src\Launcher -c Release ..." -ForegroundColor Cyan
    $out2 = dotnet build (Join-Path $root 'src\Launcher') -c Release --nologo -v m 2>&1
    if ($LASTEXITCODE -ne 0) { throw "launcher build failed" }

    Write-Host "[test] dotnet test tests\ToolPie.Tests -c Release ..." -ForegroundColor Cyan
    $tout = dotnet test (Join-Path $root 'tests\ToolPie.Tests') -c Release --nologo 2>&1
    if ($LASTEXITCODE -ne 0) { throw "tests failed" }
    Write-Host ($tout | Select-String '已通过|Passed!|通过' | Select-Object -First 1)
    Write-Host "quality gates passed." -ForegroundColor Green
}

# ---- 同步双 csproj ----
foreach ($f in @($fileA, $fileB)) {
    $c = Get-Content $f -Raw
    $c = $c -replace '(?m)^(\s*<Version>)[^<]*(</Version>)', "`${1}$next`${2}"
    [System.IO.File]::WriteAllText($f, $c)
    $have = Read-CsprojVersion $f
    if ($have -ne $next) { throw "failed to set version in $f (got $have)" }
}
Write-Host "`nboth csproj bumped to $next" -ForegroundColor Green

# ---- 提交 + tag ----
if ($Commit) {
    & git add -- $fileA $fileB
    & git commit -m "release: v$next" | Out-Null
    Write-Host "committed version bump."
}
if ($Tag) {
    $kind = if ($Patch) { 'patch' } elseif ($Minor) { 'minor' } elseif ($Major) { 'major' } else { 'explicit' }
    git tag -a $tagName -m "ToolPie release v$next (SemVer: $kind)"
    Write-Host "tagged $tagName"
}
if ($Push) {
    $branch = git symbolic-ref --short HEAD
    & git push origin "HEAD:$branch"
    if ($Tag) { & git push origin $tagName }
    Write-Host "pushed branch '$branch' and tag '$tagName'."
}

Write-Host "`nAll done. Next: build the publish artifact with  scripts/restart.ps1  (or build-single.ps1)" -ForegroundColor Cyan