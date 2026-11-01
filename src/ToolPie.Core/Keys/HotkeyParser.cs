using System;
using System.Collections.Generic;

namespace ToolPie.Core.Keys;

/// <summary>把 "Win+Alt+Space" 解析为 RegisterHotKey 需要的修饰键与虚拟键。</summary>
public static class HotkeyParser
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    public static bool TryParse(string? hotkey, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(hotkey)) return false;

        var parts = hotkey.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        for (var i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "win": case "meta": modifiers |= ModWin; break;
                case "alt": modifiers |= ModAlt; break;
                case "ctrl": case "control": modifiers |= ModControl; break;
                case "shift": modifiers |= ModShift; break;
                default: return false;
            }
        }

        vk = VirtualKey(parts[^1]);
        return vk != 0;
    }

    private static readonly Dictionary<string, uint> Named = new(StringComparer.OrdinalIgnoreCase)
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

    private static uint VirtualKey(string key)
    {
        if (Named.TryGetValue(key, out var v)) return v;

        if (key.Length == 1)
        {
            var c = char.ToUpperInvariant(key[0]);
            if (c is >= 'A' and <= 'Z') return (uint)c;
            if (c is >= '0' and <= '9') return (uint)c;
            return 0;
        }

        if (key.StartsWith("F", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(key[1..], out var f) && f is >= 1 and <= 24)
            return (uint)(0x6F + f);

        return 0;
    }
}
