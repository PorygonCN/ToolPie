$dir = Join-Path $env:LOCALAPPDATA "ToolPie\icons"
Get-ChildItem $dir -File | ForEach-Object {
    $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
    $sig = ($bytes[0..7] | ForEach-Object { $_.ToString("X2") }) -join " "
    $len = $bytes.Length
    $iend = if ($len -ge 12) {
        $tail = $bytes[($len-12)..($len-1)]
        # 合法的 PNG: 末尾 12 字节应为 4B长度 + "IEND" + 4B CRC
        $chunk = [System.Text.Encoding]::ASCII.GetString($tail[4..7])
        $chunk
    } else { "short" }
    "{0,-26} size={1,6}  sig=[{2}]  lastChunk=[{3}]" -f $_.Name, $len, $sig, $iend
}