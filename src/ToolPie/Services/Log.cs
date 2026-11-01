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

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
        }
        catch { /* 日志失败不影响主流程 */ }
    }

    public static IEnumerable<string> ReadAll()
    {
        try { return File.ReadAllLines(FilePath); }
        catch { return Array.Empty<string>(); }
    }
}
