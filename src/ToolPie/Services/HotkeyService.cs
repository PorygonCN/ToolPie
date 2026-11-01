using System;
using System.Collections.Generic;
using ToolPie.Native;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>全局热键注册（RegisterHotKey），支持主/备双键与运行时改键。</summary>
public sealed class HotkeyService
{
    private readonly IntPtr _hwnd;
    private const int IdPrimary = 1;
    private const int IdBackup = 2;

    public event Action<int>? Pressed;

    public HotkeyService(IntPtr hwnd) => _hwnd = hwnd;

    public string? LastError { get; private set; }

    public bool Register(string primary, string? backup)
    {
        UnregisterHotKey(_hwnd, IdPrimary);
        UnregisterHotKey(_hwnd, IdBackup);

        var okPrimary = false;
        if (TryParse(primary, out var mods, out var vk))
        {
            okPrimary = RegisterHotKey(_hwnd, IdPrimary, mods | MOD_NOREPEAT, vk);
            if (!okPrimary) LastError = $"主键 {primary} 注册失败（可能被占用）";
        }
        else
        {
            LastError = $"主键 {primary} 无法解析";
        }

        if (!string.IsNullOrWhiteSpace(backup) && TryParse(backup!, out var bMods, out var bVk))
        {
            var okBackup = RegisterHotKey(_hwnd, IdBackup, bMods | MOD_NOREPEAT, bVk);
            if (!okBackup) LastError += $"\n备用键 {backup} 注册失败";
        }

        return okPrimary;
    }

    internal void Raise(int id) => Pressed?.Invoke(id);

    /// <summary>解析 "Win+Alt+Space" 形式的组合键。</summary>
    public static bool TryParse(string hotkey, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(hotkey)) return false;

        var parts = hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        var key = parts[^1];
        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "win": case "meta": modifiers |= MOD_WIN; break;
                case "alt": modifiers |= MOD_ALT; break;
                case "ctrl": case "control": modifiers |= MOD_CONTROL; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                default: return false;
            }
        }

        vk = VirtualKeyLookup(key);
        return vk != 0;
    }

    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["space"] = 0x20,
        ["spacebar"] = 0x20,
        ["enter"] = 0x0D,
        ["return"] = 0x0D,
        ["esc"] = 0x1B,
        ["escape"] = 0x1B,
        ["tab"] = 0x09,
        ["backspace"] = 0x08,
        ["delete"] = 0x2E,
        ["del"] = 0x2E,
        ["insert"] = 0x2D,
        ["home"] = 0x24,
        ["end"] = 0x23,
        ["pageup"] = 0x21,
        ["pagedown"] = 0x22,
        ["up"] = 0x26,
        ["down"] = 0x28,
        ["left"] = 0x25,
        ["right"] = 0x27,
        ["tilde"] = 0xC0,
        ["backquote"] = 0xC0,
        ["`"] = 0xC0,
        ["minus"] = 0xBD,
        ["-"] = 0xBD,
        ["plus"] = 0xBB,
        ["equals"] = 0xBB,
    };

    private static uint VirtualKeyLookup(string key)
    {
        if (NamedKeys.TryGetValue(key, out var v)) return v;

        if (key.Length == 1)
        {
            var c = char.ToUpperInvariant(key[0]);
            if (c is >= 'A' and <= 'Z') return (uint)c;
            if (c is >= '0' and <= '9') return (uint)c;
            return 0;
        }

        if (key.StartsWith("F", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(key[1..], out var f) && f is >= 1 and <= 24)
            return (uint)(0x6F + f);

        if (key.StartsWith("Num", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(key[3..], out var n) && n is >= 0 and <= 9)
            return (uint)(0x60 + n);

        return 0;
    }
}
