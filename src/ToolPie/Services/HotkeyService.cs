using System;
using ToolPie.Core.Keys;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>全局热键注册（RegisterHotKey），支持主/备双键；解析逻辑在 ToolPie.Core。</summary>
public sealed class HotkeyService
{
    private readonly IntPtr _hwnd;
    private const int IdPrimary = 1;
    private const int IdBackup = 2;

    public HotkeyService(IntPtr hwnd) => _hwnd = hwnd;

    public string? LastError { get; private set; }

    /// <summary>本轮实际（尝试）注册的主/备热键。配置热加载以此为准与盘上比较，
    /// 而不是和内存配置比——设置窗口改热键时内存早已更新，对比内存必然相等、永不重载。</summary>
    public string? RegisteredPrimary { get; private set; }
    public string? RegisteredBackup { get; private set; }

    public bool Register(string? primary, string? backup)
    {
        UnregisterHotKey(_hwnd, IdPrimary);
        UnregisterHotKey(_hwnd, IdBackup);
        LastError = null;

        var ok = false;
        if (HotkeyParser.TryParse(primary, out var mods, out var vk))
        {
            ok = RegisterHotKey(_hwnd, IdPrimary, mods | 0x4000, vk);
            if (!ok) LastError = $"primary {primary} register failed (may be occupied)";
        }
        else
        {
            LastError = $"primary {primary} parse failed";
        }

        if (!string.IsNullOrWhiteSpace(backup) && HotkeyParser.TryParse(backup!, out var bMods, out var bVk))
        {
            if (!RegisterHotKey(_hwnd, IdBackup, bMods | 0x4000, bVk))
                LastError += $"; backup {backup} register failed";
        }

        RegisteredPrimary = primary;
        RegisteredBackup = backup;
        return ok;
    }
}
