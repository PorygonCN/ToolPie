using System;
using System.Collections.Generic;
using System.IO;

namespace ToolPie.Services;

/// <summary>极简调试日志（用于本机排错与自动化测试取证）。</summary>
public static class Log
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie", "debug.log");

    public static bool Enabled { get; set; } = true;

    // 多个线程（UI / 消息线程 / FileSystemWatcher）会并发写日志，
    // 不加锁会出现行撕裂（半行交错），排错和自动化取证都会失真。
    private static readonly object Sync = new();

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n";
            lock (Sync)
            {
                using var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var sw = new StreamWriter(fs);
                sw.Write(line);
            }
        }
        catch { /* 日志失败不影响主流程 */ }
    }

    public static IEnumerable<string> ReadAll()
    {
        try { return File.ReadAllLines(FilePath); }
        catch { return Array.Empty<string>(); }
    }
}
