using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ToolPie.Services;

/// <summary>轻量 PNG 编码器：只输出 8-bit RGBA（color type 6），供图标落盘。
/// 避免为「位图存 PNG」引入整个 System.Drawing 依赖；zlib 压缩直接用 BCL 内置的 ZLibStream。</summary>
public static class Png
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>把 top-down 的 32bpp BGRA（每行 width×4 字节）编码写为 PNG 文件。
    /// 原子落盘：先写唯一临时文件再改名覆盖——读方永远看不到半截文件；
    /// 临时名带进程号+随机串，双进程/并发提取时各写各的、最后改名原子覆盖（last-wins）。</summary>
    public static void Save(string path, int width, int height, ReadOnlySpan<byte> bgra)
    {
        var tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                fs.Write(Signature);
                WriteChunk(fs, "IHDR", Ihdr(width, height));
                WriteChunk(fs, "IDAT", Deflate(width, height, bgra));
                WriteChunk(fs, "IEND", ReadOnlySpan<byte>.Empty);
                fs.Flush(flushToDisk: true);   // 改名覆盖前数据先落盘
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            // 删除失败留给下次清理；旧文件若存在仍是完整的（原子性保证）
            try { File.Delete(tmp); } catch { /* 忽略 */ }
            Log.Error("png write failed: " + ex.Message);
            throw;
        }
    }

    private static byte[] Ihdr(int w, int h)
    {
        var b = new byte[13];
        Put(b, 0, (uint)w);
        Put(b, 4, (uint)h);
        b[8] = 8;  // 位深
        b[9] = 6;  // 颜色类型：RGBA
        return b;
    }

    /// <summary>每行前置 filter=0 后做 zlib 压缩（PNG 的 IDAT 载荷）。</summary>
    private static byte[] Deflate(int w, int h, ReadOnlySpan<byte> bgra)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, true))
        {
            var rowLen = w * 4;
            var row = new byte[1 + rowLen];
            for (var y = 0; y < h; y++)
            {
                var src = bgra.Slice(y * rowLen, rowLen);
                // BGRA → RGBA（PNG 原生字节序）
                for (var x = 0; x < w; x++)
                {
                    row[1 + x * 4] = src[x * 4 + 2];
                    row[1 + x * 4 + 1] = src[x * 4 + 1];
                    row[1 + x * 4 + 2] = src[x * 4];
                    row[1 + x * 4 + 3] = src[x * 4 + 3];
                }
                z.Write(row, 0, row.Length);
            }
        }
        return ms.ToArray();
    }

    private static void WriteChunk(Stream s, string type, ReadOnlySpan<byte> data)
    {
        var len = new byte[4];
        Put(len, 0, (uint)data.Length);
        s.Write(len);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);

        var crc = Crc32(typeBytes, data);
        var cb = new byte[4];
        Put(cb, 0, crc);
        s.Write(cb);
    }

    private static void Put(byte[] b, int off, uint v)
    {
        b[off] = (byte)(v >> 24);
        b[off + 1] = (byte)(v >> 16);
        b[off + 2] = (byte)(v >> 8);
        b[off + 3] = (byte)v;
    }

    // ---- CRC-32（PNG chunk 校验） ----
    private static readonly uint[] T = BuildTable();

    private static uint[] BuildTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    private static uint Crc32(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var x in a) crc = T[(crc ^ x) & 0xFF] ^ (crc >> 8);
        foreach (var x in b) crc = T[(crc ^ x) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}