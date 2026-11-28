using System;
using System.Collections.Generic;
using System.IO;

namespace ToolPie.Services;

/// <summary>
/// 调试日志：分级（INFO/WARN/ERROR）、按天分文件、会话分隔、自动清理旧文件。
/// 所有日志写 %LOCALAPPDATA%\ToolPie\logs\toolpie-yyyyMMdd.log，供设置窗口一键打开。
/// 多线程（UI / 消息线程 / FileSystemWatcher）并发写，统一加锁避免行撕裂。
/// </summary>
public static class Log
{
    public static string LogDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie", "logs");

    public static bool Enabled { get; set; } = true;

    private const long MaxFileBytes = 5 * 1024 * 1024;   // 单文件 5 MB
    private const int KeepDays = 7;                      // 保留 7 天

    private static readonly object Sync = new();
    private static string? _currentFile;
    private static string? _currentDay;
    private static readonly string SessionId = Guid.NewGuid().ToString("N")[..8];

    static Log()
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            CleanOld();
        }
        catch { /* 日志目录不可用不影响主流程 */ }
    }

    private static string TodayFile()
    {
        var day = DateTime.Now.ToString("yyyyMMdd");
        if (_currentDay == day && _currentFile != null) return _currentFile;
        _currentDay = day;
        _currentFile = Path.Combine(LogDir, $"toolpie-{day}.log");
        return _currentFile;
    }

    private static void Append(string level, string message)
    {
        if (!Enabled) return;
        try
        {
            Directory.CreateDirectory(LogDir);
            var file = TodayFile();
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level,-5}] [{SessionId}] {message}\n";
            lock (Sync)
            {
                if (File.Exists(file) && new FileInfo(file).Length > MaxFileBytes)
                    File.Move(file, file.Replace(".log", $"-{DateTime.Now:HHmmss}.old.log"), true);

                using var fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var sw = new StreamWriter(fs);
                sw.Write(line);
            }
        }
        catch { /* 日志失败不影响主流程 */ }
    }

    public static void Info(string message) => Append("INFO", message);
    public static void Warn(string message) => Append("WARN", message);
    public static void Error(string message) => Append("ERROR", message);
    public static void Debug(string message) => Append("DEBUG", message);

    /// <summary>兼容旧调用：无级别视为 INFO。</summary>
    public static void Write(string message) => Info(message);

    /// <summary>新会话分隔线，在 Program 启动时调用一次。</summary>
    public static void SessionStart(string title)
        => Append("INFO", $"===== {title} (session {SessionId}) =====");

    /// <summary>读取当天日志（设置窗口预览用）。</summary>
    public static IReadOnlyList<string> ReadAll()
    {
        try { return File.ReadAllLines(TodayFile()); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>当天日志文件完整路径。</summary>
    public static string CurrentFile => TodayFile();

    private static void CleanOld()
    {
        var cutoff = DateTime.Now.AddDays(-KeepDays);
        foreach (var f in Directory.GetFiles(LogDir, "toolpie-*.log"))
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(f); // toolpie-yyyyMMdd
                var datePart = name["toolpie-".Length..];
                if (datePart.Length == 8 && DateTime.TryParseExact(datePart, "yyyyMMdd",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var d) && d < cutoff)
                    File.Delete(f);
            }
            catch { /* 忽略单个文件清理失败 */ }
        }
    }
}
