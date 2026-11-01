using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml.Media.Imaging;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>提取应用/快捷方式图标并缓存为 PNG（失败则由调用方降级为字母方块）。</summary>
public static class IconService
{
    public static string CacheDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie", "icons");

    public static string? GetCachedIconPath(string path)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            var name = Sha1(path) + ".png";
            var file = Path.Combine(CacheDir, name);
            if (File.Exists(file)) return file;

            var full = Path.GetFullPath(path.Replace('/', '\\'));
            var info = new SHFILEINFO { szDisplayName = "", szTypeName = "" };
            var size = System.Runtime.InteropServices.Marshal.SizeOf<SHFILEINFO>();
            var result = SHGetFileInfo(full, 0, ref info, size, SHGFI_ICON | SHGFI_LARGEICON);

            Log.Write($"icon: path='{full}' size={size} result={result} hIcon={info.hIcon} exists={File.Exists(full)}");

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

            using (var icon = System.Drawing.Icon.FromHandle(info.hIcon))
            using (var bitmap = icon.ToBitmap())
            {
                bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }

            DestroyIcon(info.hIcon);
            return file;
        }
        catch (Exception ex)
        {
            Log.Write("icon extract failed: " + ex.Message);
            return null;
        }
    }

    public static BitmapImage? GetBitmap(string path)
    {
        var file = GetCachedIconPath(path);
        if (file == null) return null;
        try
        {
            return new BitmapImage(new Uri(file));
        }
        catch
        {
            return null;
        }
    }

    private static string Sha1(string input)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
