using System;
using System.Globalization;

namespace ToolPie.Services;

/// <summary>把配置里的十六进制颜色 + 不透明度转成画刷用的颜色。</summary>
public static class UiColor
{
    /// <summary>
    /// 支持 #RGB / #RRGGBB / #AARRGGBB（alpha 一律由 opacity 决定），解析失败回退白色。
    /// </summary>
    public static Windows.UI.Color Parse(string? hex, double opacity)
    {
        var a = (byte)Math.Clamp(Math.Round(opacity * 255), 0, 255);
        byte r = 255, g = 255, b = 255;

        if (!string.IsNullOrWhiteSpace(hex))
        {
            var s = hex.Trim().TrimStart('#');
            try
            {
                if (s.Length == 3)
                {
                    r = (byte)(Hex(s[0]) * 17);
                    g = (byte)(Hex(s[1]) * 17);
                    b = (byte)(Hex(s[2]) * 17);
                }
                else if (s.Length == 6)
                {
                    r = byte.Parse(s.Substring(0, 2), NumberStyles.HexNumber);
                    g = byte.Parse(s.Substring(2, 2), NumberStyles.HexNumber);
                    b = byte.Parse(s.Substring(4, 2), NumberStyles.HexNumber);
                }
                else if (s.Length == 8)
                {
                    r = byte.Parse(s.Substring(2, 2), NumberStyles.HexNumber);
                    g = byte.Parse(s.Substring(4, 2), NumberStyles.HexNumber);
                    b = byte.Parse(s.Substring(6, 2), NumberStyles.HexNumber);
                }
            }
            catch
            {
                Log.Error($"bad color '{hex}', fallback to white");
            }
        }

        return Windows.UI.Color.FromArgb(a, r, g, b);
    }

    public static Microsoft.UI.Xaml.Media.SolidColorBrush Brush(string? hex, double opacity)
        => new(Parse(hex, opacity));

    /// <summary>把颜色转成配置串 "#RRGGBB"。</summary>
    public static string ToHex(Windows.UI.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ==================== 主题（深色 / 浅色 / 跟随系统）====================

    /// <summary>主题即浅色（light）；dark / system 都按深色渲染（跟随系统在 Windows 深色下是深色）。</summary>
    public static bool IsLight(string theme) => theme == "light";

    /// <summary>overlay 面板/程序框在浅色主题下的文字颜色，保证浅底上可读。</summary>
    public static Windows.UI.Color LabelText(string theme, double opacity)
        => Parse(IsLight(theme) ? "#1A1D21" : "#FFFFFF", opacity);

    private static int Hex(char c)
    {
        var v = Uri.FromHex(c);
        return v;
    }
}
