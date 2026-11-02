using System;
using ToolPie.Config;
using IO = System.IO;
using Timer = System.Timers.Timer;

namespace ToolPie.Services;

/// <summary>监听配置目录，改动即防抖回调（热加载）。</summary>
public sealed class ConfigWatcher : IDisposable
{
    private readonly IO.FileSystemWatcher _watcher;
    private readonly Timer _debounce;
    private string? _pendingFile;

    public event Action<string>? Changed;

    /// <summary>供「程序内自行写盘（内存已是最新）」使用：跳过一次防抖回调，避免无谓重建。</summary>
    public static bool SuppressNext;

    public ConfigWatcher(string dir, int debounceMs = 300)
    {
        _watcher = new IO.FileSystemWatcher(dir, "*.json")
        {
            IncludeSubdirectories = false,
        };
        _watcher.Changed += OnRawChanged;
        _watcher.Created += OnRawChanged;
        _watcher.Renamed += OnRawChanged; // 原子写（tmp -> move）会触发 Renamed
        _watcher.EnableRaisingEvents = true;

        _debounce = new Timer(Math.Clamp(debounceMs, 50, 2000));
        _debounce.Elapsed += (_, _) =>
        {
            _debounce.Stop();
            var file = _pendingFile;
            _pendingFile = null;
            if (file != null) Changed?.Invoke(file);
        };
        _debounce.AutoReset = false;
    }

    private void OnRawChanged(object sender, IO.FileSystemEventArgs e)
    {
        if (e.FullPath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;
        if (SuppressNext) { SuppressNext = false; return; }
        _pendingFile = e.FullPath;
        _debounce.Stop();
        _debounce.Start();
    }

    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _debounce.Dispose();
    }
}
