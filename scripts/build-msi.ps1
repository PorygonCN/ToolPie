# 生成 MSI 安装包：把「完整目录」形态的 ToolPie（框架依赖 publish 目录）装进 Program Files，
# 开始菜单建快捷方式，卸载走标准 ARP。数据目录不归 MSI 管 —— 安装版由应用自身写到 %APPDATA%/%LOCALAPPDATA%
# （编译期不带 PORTABLE 常量的常规形态），即「MSI 安装版才走 %USERPROFILE%」。
#
# 依赖：WiX Toolset v4（`dotnet tool install --global wix --version 4.0.6`，MIT 免费）。
#       wix.exe 需在 PATH 中，或用 -WixExe 指定完整路径。
# 参数：
#   -Rid      win-x64 / win-x86 / win-arm64
#   -Version  产品版本（M.N.P）；缺省时从 src/ToolPie/ToolPie.csproj 读取（与双 csproj 同步版本一致）
#   -WixExe   wix.exe 完整路径（找不到时回退 PATH 里的 wix）
# 产物：dist\ToolPie-<rid>.msi（内嵌 cab，单文件）
param(
    [string]$Rid = "win-x64",
    [string]$Version = "",
    [string]$WixExe = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

if (-not $Version) {
    $csproj = Join-Path $root "src/ToolPie/ToolPie.csproj"
    $m = [regex]::Match((Get-Content $csproj -Raw), '<Version>([^<]+)</Version>')
    if (-not $m.Success) { throw "无法从 ToolPie.csproj 解析版本号（-Version 缺省来源）" }
    $Version = $m.Groups[1].Value
    Write-Host "version: $Version (from ToolPie.csproj)"
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version 必须形如 M.N.P（MSI ProductVersion 只允许数字段）: $Version" }
if ($Rid -notin @("win-x64", "win-x86", "win-arm64")) { throw "不支持的 Rid: $Rid" }
$msiArch = @{ "win-x64" = "x64"; "win-x86" = "x86"; "win-arm64" = "arm64" }[$Rid]

# 1) 发布非便携（不注入 PORTABLE）的完整目录到独立 staging（不污染 build/payload）
$payloadDir = Join-Path $root "build/msi-payload-$Rid"
if (Test-Path $payloadDir) { Remove-Item $payloadDir -Recurse -Force }
Write-Host "[1/3] publish ToolPie directory (Rid=$Rid, framework-dependent, non-portable) -> $payloadDir"
Push-Location (Join-Path $root "src/ToolPie")
dotnet publish -c Release -r $Rid --self-contained false -p:ToolPiePortable=false -o $payloadDir -v q --nologo | Out-Null
Pop-Location
if ($LASTEXITCODE -ne 0) { throw "ToolPie publish failed" }

# 2) 从 payload 目录生成 installer.wxs（文件清单 + 目录树 + 确定性组件 GUID）
Write-Host "[2/3] generate installer.wxs ..."
$wxs = Join-Path $root "build/installer-$Rid.wxs"

# 归档（UpgradeCode）固定在产品上，永远不变
$upgradeCode = "7C2E63D1-48A2-4F5B-9C01-D4A5F6B7C890"
# 组件 GUID 命名空间（每个文件一个组件，KeyPath=yes；GUID 由 relPath 哈希生成，跨构建稳定）
$guidNs = [Guid]::Parse("8E31B7A4-2C6D-4A9F-B1E5-7D0C3F6A2B84")
$dirId = @{ "" = "INSTALLFOLDER" }                      # 相对目录 → Directory Id
$dirList = @()                                          # 可用的 Directory Id 列表
$fileLines = [System.Collections.Generic.List[string]]::new()
$i = 0

# 确定性 name-based GUID（MD5(namespace|name)，v3 版本位 + RFC 4122 变体位）
function New-IdGuid([string]$name) {
    $md5 = [System.Security.Cryptography.MD5]::Create()
    $ns = $guidNs.ToByteArray()
    $nb = [Text.Encoding]::UTF8.GetBytes($name)
    $buf = New-Object byte[] ($ns.Length + $nb.Length)
    [Array]::Copy($ns, 0, $buf, 0, $ns.Length)
    [Array]::Copy($nb, 0, $buf, $ns.Length, $nb.Length)
    $h = $md5.ComputeHash($buf)
    $h[6] = (($h[6] -band 0x0F) -bor 0x30)
    $h[8] = (($h[8] -band 0x3F) -bor 0x80)
    # .NET Guid 构造函数按小端取前三个 DWORD
    return [Guid]::new(($h[3] -shl 24) -bor ($h[2] -shl 16) -bor ($h[1] -shl 8) -bor $h[0],
                       ($h[5] -shl 8) -bor $h[4],
                       ($h[7] -shl 8) -bor $h[6],
                       $h[8], $h[9], $h[10], $h[11], $h[12], $h[13], $h[14], $h[15]).ToString("B").ToUpper()
}

# 收集相对目录清单
$relDirs = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
Get-ChildItem $payloadDir -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring($payloadDir.Length).TrimStart('\')
    $d = [IO.Path]::GetDirectoryName($rel) ?? ""
    [void]$relDirs.Add($d)
}
foreach ($d in $relDirs) {
    if ($d -eq "") { continue }
    $id = "Dir_" + ($d -replace '[^A-Za-z0-9_.]', '_') + "_" + $i
    $dirId[$d] = $id
    $dirList += [pscustomobject]@{ Id = $id; Name = [IO.Path]::GetFileName($d); Rel = $d }
    $i++
}

# 文件行
$n = 0
Get-ChildItem $payloadDir -Recurse -File | Sort-Object FullName | ForEach-Object {
    $rel = $_.FullName.Substring($payloadDir.Length).TrimStart('\')
    $d = [IO.Path]::GetDirectoryName($rel) ?? ""
    $fileId = "F_" + $n
    $cid = "C_" + $n
    $guid = New-IdGuid $rel
    # -f 的逗号右操作数必须用嵌套括号包成单个方法实参，否则 .Add() 会把它当多个参数
    $fileLines.Add(('      <Component Id="{0}" Directory="{1}" Guid="{2}">' -f $cid, $dirId[$d], $guid))
    $fileLines.Add(('        <File Id="{0}" Source="{1}" KeyPath="yes" />' -f $fileId, $_.FullName))
    $fileLines.Add('      </Component>')
    $n++
}

# 组装 wxs
$progFiles = if ($msiArch -eq "x86") { "ProgramFilesFolder" } else { "ProgramFiles64Folder" }
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('<?xml version="1.0" encoding="UTF-8"?>')
[void]$sb.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
[void]$sb.AppendLine('  <Package Name="ToolPie" Manufacturer="PorygonCN" Version="' + $Version + '" UpgradeCode="' + $upgradeCode + '" Language="1033" InstallerVersion="500" Scope="perMachine" Compressed="yes">')
[void]$sb.AppendLine('    <MajorUpgrade AllowSameVersionUpgrades="yes" DowngradeErrorMessage="A newer version is already installed." />')
[void]$sb.AppendLine('    <MediaTemplate EmbedCab="yes" />
    <StandardDirectory Id="' + $progFiles + '">
      <Directory Id="INSTALLFOLDER" Name="ToolPie">')
foreach ($d in $dirList) {
    $dirLine = '      <Directory Id="{0}" Name="{1}" />' -f $d.Id, $d.Name
    [void]$sb.AppendLine($dirLine)
}
[void]$sb.AppendLine('      </Directory>
    </StandardDirectory>
    <StandardDirectory Id="ProgramMenuFolder">
      <Directory Id="ApplicationProgramsFolder" Name="ToolPie" />
    </StandardDirectory>')
[void]$sb.AppendLine('    <ComponentGroup Id="ProductComponents">')
foreach ($line in $fileLines) { [void]$sb.AppendLine($line) }
$scGuid = New-IdGuid "startmenu"
[void]$sb.AppendLine(('      <Component Id="StartMenuShortcut" Directory="ApplicationProgramsFolder" Guid="{0}">' -f $scGuid))
[void]$sb.AppendLine('        <Shortcut Id="ToolPieShorcut" Name="ToolPie" Target="[INSTALLFOLDER]ToolPie.exe" WorkingDirectory="INSTALLFOLDER" />')
[void]$sb.AppendLine('        <RemoveFolder Id="RemoveApplicationProgramsFolder" Directory="ApplicationProgramsFolder" On="uninstall" />')
[void]$sb.AppendLine('        <RegistryValue Root="HKCU" Key="Software\PorygonCN\ToolPie" Name="installed" Type="integer" Value="1" KeyPath="yes" />')
[void]$sb.AppendLine('      </Component>')
[void]$sb.AppendLine('    </ComponentGroup>')
[void]$sb.AppendLine('    <Feature Id="Main" Title="ToolPie" Level="1">')
[void]$sb.AppendLine('      <ComponentGroupRef Id="ProductComponents" />')
[void]$sb.AppendLine('    </Feature>')
[void]$sb.AppendLine('  </Package>')
[void]$sb.AppendLine('</Wix>')
[IO.File]::WriteAllText($wxs, $sb.ToString(), [Text.Encoding]::UTF8)

# 3) wix build
Write-Host "[3/3] wix build (arch=$msiArch)..."
$exe = $WixExe
if (-not $exe) {
    $cmd = Get-Command wix -ErrorAction SilentlyContinue
    if (-not $cmd) { throw "找不到 wix 命令：请先 dotnet tool install --global wix --version 4.0.6，或用 -WixExe 指路径" }
    $exe = $cmd.Source
}
$out = Join-Path $root "dist\ToolPie-$Rid.msi"
New-Item -ItemType Directory -Force -Path (Join-Path $root "dist") | Out-Null
& $exe build $wxs -arch $msiArch -o $out
if ($LASTEXITCODE -ne 0) { throw "wix build failed" }
# wix 副产品 .wixpdb 不随 Release 发布，顺带清掉
$wixpdb = [IO.Path]::ChangeExtension($out, ".wixpdb")
if (Test-Path $wixpdb) { Remove-Item $wixpdb -Force }
Write-Host "msi: $out  ($([math]::Round((Get-Item $out).Length/1MB,1)) MB)"