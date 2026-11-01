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
                Log.Write($"bad color '{hex}', fallback to white");
            }
        }

        return Windows.UI.Color.FromArgb(a, r, g, b);
    }

    public static Microsoft.UI.Xaml.Media.SolidColorBrush Brush(string? hex, double opacity)
        => new(Parse(hex, opacity));

    private static int Hex(char c)
    {
        var v = Uri.FromHex(c);
        return v;
    }
}
