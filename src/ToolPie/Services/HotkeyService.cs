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

    public event Action<int>? Pressed;

    public HotkeyService(IntPtr hwnd) => _hwnd = hwnd;

    public string? LastError { get; private set; }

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

        return ok;
    }
}
